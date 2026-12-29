using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using SatControl.Video.Auto;

namespace SatControl.Video
{
    /// <summary>
    /// 视频监控（RTSP 球机）：自研取流解码链路，不依赖 ffmpeg.exe。
    /// 自研 RTSP 客户端 → 自研 MPEG-TS 封装 → 按关键帧切段 → Windows 自带 TS 解析 + H.264 解码器出图。
    /// 负责把帧贴到界面、时间戳叠加、拍照保存。
    /// 固有代价：画面延迟约 6.5~8.6 秒（相机 GOP 6 秒决定，非缺陷）。
    /// </summary>
    public class VideoMonitor : IDisposable
    {
        private readonly Panel _host;
        private readonly PictureBox _pb;
        private bool _showStamp = false;
        private bool _connected;
        private string _rtspUrl;
        private RtspVideoEngine _engine;
        private volatile bool _uiPending;

        private Label _overlay;              // 重连遮罩（盖在画面上，非侵入，不改布局）
        private System.Windows.Forms.Timer _watch;
        private long _lastFrameTick;         // 最近一帧到达时刻（TickCount64）
        private long _connTick;              // 点击连接的时刻（还没出首帧时用来算等待时长）
        private int _tidyTick;               // 每 60 秒做一次段目录/配额清理

        public event Action<string> OnStatus;

        public bool Connected => _connected;
        /// <summary>追帧丢弃的旧段数（解码跟不上时只留最新一段）。</summary>
        public int DroppedSegments { get { var e = _engine; return e == null ? 0 : e.Dropped; } }
        public long Frames { get { var e = _engine; return e == null ? 0 : e.Frames; } }
        public int LastLagMs { get { var e = _engine; return e == null ? 0 : e.LastLagMs; } }
        public bool ShowStamp
        {
            get => _showStamp;
            set => _showStamp = value;
        }

        public VideoMonitor(Panel host, PictureBox pb)
        {
            _host = host;
            _pb = pb;
            CreateOverlay();
            CleanStaleSegDirs();
        }

        /// <summary>重连遮罩：透明业务不可用，改用一个和画面同尺寸的深色 Label 盖在 PictureBox 上，不参与布局计算。</summary>
        private void CreateOverlay()
        {
            try
            {
                if (_host == null) return;
                _overlay = new Label
                {
                    Name = "lblVideoOverlay",
                    Text = "",
                    AutoSize = false,
                    TextAlign = ContentAlignment.MiddleCenter,
                    ForeColor = Color.FromArgb(235, 240, 248),
                    BackColor = Color.FromArgb(18, 24, 34),
                    Font = new Font("Microsoft YaHei", 10.5F, FontStyle.Bold),
                    Visible = false
                };
                _host.Controls.Add(_overlay);
                _overlay.BringToFront();
                _overlay.Bounds = _pb != null ? _pb.Bounds : _host.ClientRectangle;
                _pb.SizeChanged += (s, e) => { if (_overlay != null && !_overlay.IsDisposed) _overlay.Bounds = _pb.Bounds; };

                _watch = new System.Windows.Forms.Timer { Interval = 500 };
                _watch.Tick += (s, e) => UpdateOverlay();
                _watch.Start();
            }
            catch { }
        }

        private void UpdateOverlay()
        {
            try
            {
                if (_overlay == null || _overlay.IsDisposed) return;
                if (++_tidyTick % 120 == 0) { try { CleanStaleSegDirs(); } catch { } }
                if (!_connected) { _overlay.Visible = false; return; }
                long baseTick = _lastFrameTick != 0 ? _lastFrameTick : _connTick;
                double idle = baseTick == 0 ? 0 : (Environment.TickCount64 - baseTick) / 1000.0;
                if (_lastFrameTick == 0)
                {
                    // 还没收到过任何一帧：从点击连接算起，超过 3 秒就把等待时间也告诉用户
                    _overlay.Text = idle >= 3.0
                        ? "正在连接视频…\r\n已 " + idle.ToString("0.0") + " 秒"
                        : "正在连接视频…";
                    _overlay.Visible = true;
                    _overlay.BringToFront();
                    return;
                }
                if (idle >= 3.0)
                {
                    _overlay.Text = "画面中断，正在重连…" + "\r\n已 " + idle.ToString("0.0") + " 秒";
                    _overlay.Visible = true;
                }
                else
                {
                    _overlay.Visible = false;
                }
                if (_overlay.Visible) _overlay.BringToFront();
            }
            catch { }
        }

        // ---------- RTSP 球机（自研取流 + 系统 H.264 解码） ----------
        public void ConnectRtsp(string hostOrUrl, string user, string pwd)
        {
            Disconnect();
            if (string.IsNullOrWhiteSpace(hostOrUrl)) { Report("请输入 RTSP 地址"); return; }

            var primary = BuildRtspUrl(hostOrUrl, user, pwd);
            var alt = primary.Replace("ch00_0", "ch00_1");
            _rtspUrl = primary;

            var segDir = Path.Combine(SegRoot(), Guid.NewGuid().ToString("N").Substring(0, 8));
            _engine = new RtspVideoEngine(primary, alt, user, pwd, segDir);
            _engine.Status = m => Report(m);
            _engine.Frame = OnFrame;
            _engine.Start();

            _connected = true;
            _lastFrameTick = 0;
            _connTick = Environment.TickCount64;
            Report("正在连接视频…");
            Log.Info("[video] 连接 " + Sanitize(primary) + " 段目录=" + segDir);
        }

        /// <summary>把引擎解出的帧贴到 PictureBox（上一帧未贴上时丢弃本帧，避免界面排队越积越慢）。</summary>
        private void OnFrame(Bitmap bmp)
        {
            _lastFrameTick = Environment.TickCount64;
            if (_showStamp) { try { DrawStamp(bmp); } catch { } }
            if (_host == null || _host.IsDisposed || _pb == null || _pb.IsDisposed) { bmp.Dispose(); return; }
            if (_uiPending) { bmp.Dispose(); return; }
            _uiPending = true;
            try
            {
                _host.BeginInvoke((Action)(() =>
                {
                    try
                    {
                        if (_pb.IsDisposed) { bmp.Dispose(); return; }
                        var old = _pb.Image;
                        _pb.Image = bmp;
                        if (old != null && !ReferenceEquals(old, bmp)) old.Dispose();
                    }
                    finally { _uiPending = false; }
                }));
            }
            catch
            {
                _uiPending = false;
                bmp.Dispose();
            }
        }

        // ---------- 临时段目录（%LOCALAPPDATA%，退出即清） ----------
        private static string SegRoot()
        {
            var root = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SatControl", "rtspseg");
            try { Directory.CreateDirectory(root); } catch { }
            return root;
        }

        private const long SegQuotaBytes = 1536L * 1024 * 1024;   // 段目录总配额 1.5 GB

        /// <summary>清理段目录：上次异常退出留下的（超过 1 天 / 闲置超过 10 分钟）直接删；再按总配额淘汰最旧的。</summary>
        private static void CleanStaleSegDirs(string current = null)
        {
            try
            {
                var root = SegRoot();
                var cutoffOld = DateTime.Now.AddDays(-1);
                var cutoffIdle = DateTime.Now.AddMinutes(-10);
                var dirs = new List<(string path, DateTime write, long size)>();
                foreach (var d in Directory.GetDirectories(root))
                {
                    try
                    {
                        if (current != null &&
                            string.Equals(Path.GetFullPath(d), Path.GetFullPath(current), StringComparison.OrdinalIgnoreCase))
                            continue;
                        var t = Directory.GetLastWriteTime(d);
                        if (t < cutoffOld || t < cutoffIdle)
                        {
                            try { Directory.Delete(d, true); } catch { }
                            continue;
                        }
                        long size = 0;
                        try
                        {
                            foreach (var f in Directory.GetFiles(d, "*.ts"))
                            {
                                try { size += new FileInfo(f).Length; } catch { }
                            }
                        }
                        catch { }
                        dirs.Add((d, t, size));
                    }
                    catch { }
                }

                long total = 0;
                foreach (var x in dirs) total += x.size;
                if (total <= SegQuotaBytes) return;
                dirs.Sort((a, b) => a.write.CompareTo(b.write));
                foreach (var x in dirs)
                {
                    if (total <= SegQuotaBytes) break;
                    Log.Warn(string.Format("[video] 段目录超配额，删除最旧 {0}（{1} MB）", Path.GetFileName(x.path), x.size / 1048576));
                    try { Directory.Delete(x.path, true); total -= x.size; } catch { }
                }
            }
            catch { }
        }

        private static string BuildRtspUrl(string hostOrUrl, string user, string pwd)
        {
            if (hostOrUrl.TrimStart().StartsWith("rtsp://", StringComparison.OrdinalIgnoreCase))
                return hostOrUrl.Trim();
            if (!string.IsNullOrWhiteSpace(user))
                return "rtsp://" + Uri.EscapeDataString(user) + ":" + Uri.EscapeDataString(pwd) + "@" + hostOrUrl.Trim();
            return "rtsp://" + hostOrUrl.Trim();
        }

        private static string Sanitize(string url)
        {
            // 状态显示中隐藏密码
            var at = url.IndexOf('@');
            if (at > 7)
            {
                var proto = url.Substring(0, url.IndexOf("://") + 3);
                return proto + "***@" + url.Substring(at + 1);
            }
            return url;
        }

        private void DrawStamp(Bitmap bmp)
        {
            using (var g = Graphics.FromImage(bmp))
            using (var font = new Font("Consolas", 11F, FontStyle.Bold))
            {
                var text = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                var x = 8; var y = 8;
                g.DrawString(text, font, Brushes.Black, x + 1, y + 1);
                g.DrawString(text, font, Brushes.White, x, y);
            }
        }

        // ---------- 拍照 / 断开 ----------
        /// <summary>拍照：保存当前预览帧（与原版一致）。</summary>
        public bool Snapshot(string path)
        {
            try
            {
                if (_pb.Image != null)
                {
                    using (var bmp = new Bitmap(_pb.Image))
                    {
                        bmp.Save(path, ImageFormat.Jpeg);
                    }
                    return true;
                }
                return false;
            }
            catch
            {
                return false;
            }
        }

        public void Disconnect()
        {
            if (_connected) Log.Info("[video] 断开连接，累计帧=" + Frames);
            _connected = false;
            _lastFrameTick = 0;
            try { if (_overlay != null && !_overlay.IsDisposed) { _overlay.Visible = false; } } catch { }
            var eng = _engine;
            _engine = null;
            if (eng != null)
            {
                try { eng.Dispose(); } catch { }
            }
            _uiPending = false;

            if (_pb != null && !_pb.IsDisposed && _pb.Image != null)
            {
                var old = _pb.Image;
                _pb.Image = null;
                old.Dispose();
            }
            CleanStaleSegDirs();
        }

        private void Report(string msg)
        {
            OnStatus?.Invoke(msg);
        }

        public void Dispose()
        {
            try { if (_watch != null) { _watch.Stop(); _watch.Dispose(); _watch = null; } } catch { }
            Disconnect();
            try { if (_overlay != null && !_overlay.IsDisposed) { _overlay.Parent.Controls.Remove(_overlay); _overlay.Dispose(); _overlay = null; } } catch { }
            // 彻底断开后不要再保留媒体基础会话（引擎线程已退出）
        }

        /// <summary>抓拍默认保存目录：程序目录\video\shots\。</summary>
        public static string ShotsDir()
        {
            var d = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "video", "shots");
            try { Directory.CreateDirectory(d); } catch { }
            return d;
        }
    }
}

