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
        private DateTime _lostUtc = DateTime.MinValue;   // 本次中断起始时刻（用于恢复后报告中断时长）
        private long _framesSinceConnect;
        private int _backoffSec = 1;      // 重连退避：1→2→4→8→15 秒，出图后复位

        /// <summary>状态一行提示（界面 lblVideoNote 用）。</summary>
        public Action<string> Status = delegate { };
        /// <summary>最新一帧（调用方负责释放）。</summary>
        public Action<Bitmap> Frame = delegate { };

        private void Report(string msg) { try { Status(msg); } catch { } }

        private void Note(string msg) { try { SatControl.Log.Status("video", msg); } catch { } }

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
        /// <summary>追帧丢弃的旧段数（解码跟不上时只留最新一段）。</summary>
        public int Dropped { get { var s = _seg; return s == null ? 0 : s.DroppedSegments; } }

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
                    c.Log = m => Note(m);
                    c.AccessUnit = au => Feed(au);
                    _client = c;
                    c.Start();

                    while (_running)
                    {
                        Thread.Sleep(150);
                        if (!c.Running)
                        {
                            Report("RTSP 会话已结束");
                            Note("RTSP 会话已结束");
                            break;
                        }
                        _lastAuUtc = c.LastAuUtc;
                        if (c.LastAuUtc == DateTime.MinValue && (DateTime.UtcNow - startedUtc).TotalSeconds > 8)
                        {
                            Report("8 秒未收到任何媒体包，判定会话失败，重连");
                            Note("8 秒无媒体包，判定会话失败（url=" + Sanitize(_urls[_urlIdx]) + "）");
                            c.Abort();
                            break;
                        }
                        if (c.LastAuUtc != DateTime.MinValue && (DateTime.UtcNow - c.LastAuUtc).TotalSeconds > 3)
                        {
                            Report("超过 3 秒无图像，判定断流，重连");
                            Note(string.Format("超过 3 秒无图像，判定断流（距上一包 {0:0.0}s）",
                                (DateTime.UtcNow - c.LastAuUtc).TotalSeconds));
                            c.Abort();
                            break;
                        }
                    }
                    healthy = _framesSinceConnect > 0;
                    try { c.Abort(); } catch { }
                }
                catch (Exception ex)
                {
                    Report("RTSP 会话异常：" + ex.Message);
                    Note("RTSP 会话异常：" + ex.Message);
                }
                try { if (_seg != null) _seg.ForceNewSegment(); } catch { }

                if (!_running) break;
                if (_lostUtc == DateTime.MinValue) _lostUtc = DateTime.UtcNow;

                // 主通道连续两次连不上（一帧都没出）→ 切备用通道
                if (healthy) _failStreak = 0; else _failStreak++;
                if (!healthy && _failStreak >= 2 && _urls.Length > 1)
                {
                    _urlIdx = (_urlIdx + 1) % _urls.Length;
                    _failStreak = 0;
                    Report("主通道无信号，已切备用通道");
                    Note("切换备用通道：" + Sanitize(_urls[_urlIdx]));
                    Thread.Sleep(300);
                }
                else
                {
                    Reconnects++;
                    double lost = (DateTime.UtcNow - _lostUtc).TotalSeconds;
                    // 退避重连：相机断电时不刷屏、不空转，间隔 1→2→4→8→15 秒封顶
                    if (_framesSinceConnect > 0) _backoffSec = 1;
                    Report(string.Format("RTSP 中断，{0} 秒后重连（已中断 {1:0.0} 秒）", _backoffSec, lost));
                    Note(string.Format("RTSP 中断，第 {0} 次重连（已中断 {1:0.0}s，退避 {2}s）", Reconnects, lost, _backoffSec));
                    Thread.Sleep(_backoffSec * 1000);
                    _backoffSec = Math.Min(15, _backoffSec * 2);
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
            catch (Exception ex) { Report("封装异常：" + ex.Message); Note("封装异常：" + ex.Message); }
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
                    Report("视频已连接（" + bmp.Width + "x" + bmp.Height + "，自研解码）");
                if (_lostUtc != DateTime.MinValue)
                {
                    double lost = (DateTime.UtcNow - _lostUtc).TotalSeconds;
                    _lostUtc = DateTime.MinValue;
                    Report(string.Format("视频已恢复（中断 {0:0.0} 秒）", lost));
                    Note(string.Format("视频恢复，中断 {0:0.0}s，累计重连 {1} 次，追帧丢弃 {2} 段", lost, Reconnects, Dropped));
                }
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
