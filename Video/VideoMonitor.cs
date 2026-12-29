using System;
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

        public event Action<string> OnStatus;

        public bool Connected => _connected;
        public bool ShowStamp
        {
            get => _showStamp;
            set => _showStamp = value;
        }

        public VideoMonitor(Panel host, PictureBox pb)
        {
            _host = host;
            _pb = pb;
            CleanStaleSegDirs();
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
            Report("正在连接 RTSP：" + Sanitize(primary) + "（自研解码，无 ffmpeg）");
        }

        /// <summary>把引擎解出的帧贴到 PictureBox（上一帧未贴上时丢弃本帧，避免界面排队越积越慢）。</summary>
        private void OnFrame(Bitmap bmp)
        {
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

        /// <summary>清理上次异常退出留下的段目录（超过 1 天的才删，避免影响正在运行的另一个实例）。</summary>
        private static void CleanStaleSegDirs()
        {
            try
            {
                var root = SegRoot();
                var cutoff = DateTime.Now.AddDays(-1);
                foreach (var d in Directory.GetDirectories(root))
                {
                    try
                    {
                        var t = Directory.GetLastWriteTime(d);
                        if (t < cutoff) Directory.Delete(d, true);
                    }
                    catch { }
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
            _connected = false;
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
            Disconnect();
            // 彻底断开后不要再保留媒体基础会话（引擎线程已退出）
        }
    }
}
