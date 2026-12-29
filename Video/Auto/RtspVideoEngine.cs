using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;

namespace SatControl.Video.Auto
{
    /// <summary>
    /// RTSP 实时取帧引擎（纯自研，不依赖 ffmpeg.exe）：
    /// 自研 RTSP 取流 → 自研 MPEG-TS 封装 → 按关键帧切段 → Windows 自带 TS 解析 + H.264 解码器出图。
    /// 内置断流判定、自动重连、主备通道切换。
    /// 注意：延迟约 6.5~8.6 秒，这是由相机 GOP（关键帧间隔 6 秒）决定的固有代价。
    /// </summary>
    internal sealed class RtspVideoEngine : IDisposable
    {
        private readonly string[] _urls;
        private readonly string _user;
        private readonly string _pwd;
        private readonly string _segDir;

        private Thread _runner;
        private Thread _pump;
        private RtspClient _client;
        private TsSegmentDecoder _seg;
        private volatile bool _running;

        private int _urlIdx;
        private int _failStreak;          // 连续「一次会话内一帧都没出」的次数
        private DateTime _connectedUtc = DateTime.MinValue;
        private DateTime _lastAuUtc = DateTime.MinValue;
        private long _framesSinceConnect;

        /// <summary>状态一行提示（界面 lblVideoNote 用）。</summary>
        public Action<string> Status = delegate { };
        /// <summary>最新一帧（调用方负责释放）。</summary>
        public Action<Bitmap> Frame = delegate { };

        public int Width, Height;
        public long Frames;
        public int Reconnects;
        public DateTime LastFrameUtc = DateTime.MinValue;

        /// <summary>已解码段数 / 当前帧延迟（毫秒）/ 最近一次解码错误（自检与统计用）。</summary>
        public int Segments { get { var s = _seg; return s == null ? 0 : s.Segments; } }
        public int LastLagMs { get { var s = _seg; return s == null ? 0 : s.LastLagMs; } }
        public string LastError { get { var s = _seg; return s == null ? "" : s.LastError; } }

        /// <summary>掐掉当前 TCP 会话，用于验证断流恢复（自检用）。</summary>
        public void SimulateLoss()
        {
            var c = _client;
            if (c != null) { try { c.Abort(); } catch { } }
        }

        public string CurrentUrl { get { return _urls[_urlIdx]; } }
        public int UrlCount { get { return _urls.Length; } }

        public RtspVideoEngine(string primaryUrl, string altUrl, string user, string pwd, string segDir)
        {
            if (!string.IsNullOrEmpty(altUrl) && !altUrl.Equals(primaryUrl, StringComparison.OrdinalIgnoreCase))
                _urls = new[] { primaryUrl, altUrl };
            else
                _urls = new[] { primaryUrl };
            _user = user ?? "";
            _pwd = pwd ?? "";
            _segDir = segDir;
        }

        public void Start()
        {
            if (_running) return;
            _running = true;

            _seg = new TsSegmentDecoder(_segDir);
            _seg.Log = m => Status(m);
            _seg.Start();

            _pump = new Thread(PumpLoop) { IsBackground = true, Name = "video-pump" };
            _pump.Start();
            _runner = new Thread(RunLoop) { IsBackground = true, Name = "rtsp-runner" };
            _runner.Start();
        }

        public void Stop()
        {
            _running = false;
            var c = _client;
            if (c != null) { try { c.Abort(); } catch { } }
        }

        private void RunLoop()
        {
            while (_running)
            {
                _framesSinceConnect = 0;
                _lastAuUtc = DateTime.MinValue;
                DateTime startedUtc = DateTime.UtcNow;
                _connectedUtc = startedUtc;
                bool healthy = false;

                try
                {
                    var c = new RtspClient(_urls[_urlIdx], _user, _pwd);
                    c.Log = m => Status(m);
                    c.AccessUnit = au => Feed(au);
                    _client = c;
                    c.Start();

                    while (_running)
                    {
                        Thread.Sleep(150);
                        if (!c.Running)
                        {
                            Status("RTSP 会话已结束");
                            break;
                        }
                        _lastAuUtc = c.LastAuUtc;
                        if (c.LastAuUtc == DateTime.MinValue && (DateTime.UtcNow - startedUtc).TotalSeconds > 8)
                        {
                            Status("8 秒未收到任何媒体包，判定会话失败，重连");
                            c.Abort();
                            break;
                        }
                        if (c.LastAuUtc != DateTime.MinValue && (DateTime.UtcNow - c.LastAuUtc).TotalSeconds > 3)
                        {
                            Status("超过 3 秒无图像，判定断流，重连");
                            c.Abort();
                            break;
                        }
                    }
                    healthy = _framesSinceConnect > 0;
                    try { c.Abort(); } catch { }
                }
                catch (Exception ex)
                {
                    Status("RTSP 会话异常：" + ex.Message);
                }
                try { if (_seg != null) _seg.ForceNewSegment(); } catch { }

                if (!_running) break;

                // 主通道连续两次连不上（一帧都没出）→ 切备用通道
                if (healthy) _failStreak = 0; else _failStreak++;
                if (!healthy && _failStreak >= 2 && _urls.Length > 1)
                {
                    _urlIdx = (_urlIdx + 1) % _urls.Length;
                    _failStreak = 0;
                    Status("主通道无信号，切换备用通道：" + Sanitize(_urls[_urlIdx]));
                    Thread.Sleep(300);
                }
                else
                {
                    Reconnects++;
                    Status("RTSP 中断，0.8 秒后自动重连…");
                    Thread.Sleep(800);
                }
            }
        }

        private void Feed(byte[] au)
        {
            if (!_running || au == null || au.Length == 0) return;
            _framesSinceConnect++;
            var seg = _seg;
            if (seg == null) return;
            try { seg.Feed(au, Splitters.HasIdr(au)); }
            catch (Exception ex) { Status("封装异常：" + ex.Message); }
        }

        /// <summary>把解码线程解出的最新帧搬到界面。</summary>
        private void PumpLoop()
        {
            while (_running)
            {
                Thread.Sleep(15);
                var seg = _seg;
                if (seg == null) continue;
                Bitmap bmp = null;
                try { bmp = seg.TakeLatest(); } catch { }
                if (seg.LastWidth > 0) { Width = seg.LastWidth; Height = seg.LastHeight; }
                if (bmp == null) continue;

                bool first = LastFrameUtc == DateTime.MinValue;
                LastFrameUtc = DateTime.UtcNow;
                Frames++;
                Width = bmp.Width;
                Height = bmp.Height;
                if (first)
                    Status("视频已连接（" + bmp.Width + "x" + bmp.Height + "，自研解码）");
                try { Frame(bmp); } catch { try { bmp.Dispose(); } catch { } }
            }
        }

        private static string Sanitize(string url)
        {
            var at = url.IndexOf('@');
            if (at > 7)
            {
                var proto = url.Substring(0, url.IndexOf("://") + 3);
                return proto + "***@" + url.Substring(at + 1);
            }
            return url;
        }

        public void Dispose()
        {
            Stop();
            try { if (_pump != null) _pump.Join(600); } catch { }
            try { if (_runner != null) _runner.Join(1200); } catch { }
            try { if (_seg != null) _seg.Dispose(); } catch { }
            // 退出后不留临时段目录
            try { if (Directory.Exists(_segDir)) Directory.Delete(_segDir, true); } catch { }
        }
    }
}
