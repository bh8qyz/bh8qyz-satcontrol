using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SatControl.Video
{
    /// <summary>
    /// 视频监控：支持 HTTP/MJPEG 网络摄像头轮询取流，以及本地 VFW(avicap32) 摄像头预览。
    /// 负责帧解码、时间戳叠加、拍照保存。
    /// </summary>
    public class VideoMonitor : IDisposable
    {
        private readonly Panel _host;
        private readonly PictureBox _pb;
        private IntPtr _capWnd = IntPtr.Zero;
        private CancellationTokenSource _cts;
        private HttpClient _http;
        private bool _showStamp = false;
        private bool _connected;
        private Process _ffmpeg;
        private string _ffmpegErr;
        private string _rtspUrl;
        private string _ffPath;
        private bool _rtspAutoReconnect;
        private readonly System.Collections.Generic.List<string> _rtspUrls = new System.Collections.Generic.List<string>();
        private int _rtspIdx;
        private int _rtspRetries;
        private DateTime _lastFrameUtc = DateTime.MinValue;
        private DateTime _lastWarnUtc = DateTime.MinValue;
        private bool _announcedConnected;
        private System.Threading.Timer _watchdog;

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
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        }

        // ---------- 本地摄像头（VFW / avicap32） ----------
        private const int WM_CAP_START = 0x0400;
        private const int WM_CAP_DRIVER_CONNECT = WM_CAP_START + 10;
        private const int WM_CAP_DRIVER_DISCONNECT = WM_CAP_START + 11;
        private const int WM_CAP_SET_PREVIEW = WM_CAP_START + 50;
        private const int WM_CAP_SET_PREVIEWRATE = WM_CAP_START + 52;
        private const int WM_CAP_SET_SCALE = WM_CAP_START + 51;
        private const int WS_CHILD = 0x40000000;
        private const int WS_VISIBLE = 0x10000000;

        [DllImport("avicap32.dll", CharSet = CharSet.Ansi)]
        private static extern IntPtr capCreateCaptureWindowA(string lpszWindowName, int dwStyle,
            int x, int y, int w, int h, IntPtr hWndParent, int nID);

        [DllImport("user32.dll")]
        private static extern bool DestroyWindow(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

        [DllImport("avicap32.dll", CharSet = CharSet.Ansi)]
        private static extern bool capGetDriverDescriptionA(int wDriver, StringBuilder lpszName,
            int cbName, StringBuilder lpszVer, int cbVer);

        /// <summary>枚举本机 VFW 摄像头驱动名称。</summary>
        public static string[] GetLocalDrivers()
        {
            var names = new System.Collections.Generic.List<string>();
            for (int i = 0; i < 10; i++)
            {
                var name = new StringBuilder(256);
                var ver = new StringBuilder(256);
                if (capGetDriverDescriptionA(i, name, name.Capacity, ver, ver.Capacity) && name.Length > 0)
                    names.Add(name.ToString());
                else
                    break;
            }
            return names.ToArray();
        }

        public void ConnectLocal(int driverIndex)
        {
            Disconnect();
            try
            {
                _capWnd = capCreateCaptureWindowA("SatControlCam",
                    WS_CHILD | WS_VISIBLE, 0, 0, _host.Width, _host.Height, _host.Handle, 0);
                if (_capWnd == IntPtr.Zero) { Report("创建摄像头窗口失败"); return; }

                var ok = SendMessage(_capWnd, WM_CAP_DRIVER_CONNECT, driverIndex, 0);
                if (ok == IntPtr.Zero) { Report("无法连接本地摄像头 #" + driverIndex); DestroyWindow(_capWnd); _capWnd = IntPtr.Zero; return; }

                SendMessage(_capWnd, WM_CAP_SET_SCALE, 1, 0);
                SendMessage(_capWnd, WM_CAP_SET_PREVIEW, 1, 0);
                SendMessage(_capWnd, WM_CAP_SET_PREVIEWRATE, 50, 0);
                _connected = true;
                Report("本地摄像头已连接（驱动 #" + driverIndex + "）");
            }
            catch (Exception ex)
            {
                Report("本地摄像头连接异常：" + ex.Message);
            }
        }

        // ---------- 网络摄像头（HTTP 快照轮询 / MJPEG 实时流） ----------
        public async Task ConnectHttpAsync(string url, string user, string pwd, bool liveStream)
        {
            Disconnect();
            if (string.IsNullOrWhiteSpace(url)) { Report("请输入摄像头 HTTP 地址"); return; }

            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _connected = true;
            Report("正在连接：" + url);

            await Task.Run(async () =>
            {
                if (liveStream) await RunMjpegAsync(url, user, pwd, token).ConfigureAwait(false);
                else await RunSnapshotAsync(url, user, pwd, token).ConfigureAwait(false);
            }, token).ConfigureAwait(false);
        }

        // ---------- RTSP 球机（ffmpeg 解码 H.264 → JPEG 帧） ----------
        public void ConnectRtsp(string hostOrUrl, string user, string pwd)
        {
            Disconnect();
            if (string.IsNullOrWhiteSpace(hostOrUrl)) { Report("请输入 RTSP 地址"); return; }

            var primary = BuildRtspUrl(hostOrUrl, user, pwd);
            _rtspUrls.Clear();
            _rtspUrls.Add(primary);
            var alt = primary.Replace("ch00_0", "ch00_1");
            if (!alt.Equals(primary, StringComparison.OrdinalIgnoreCase)) _rtspUrls.Add(alt);
            _rtspIdx = 0;
            _rtspRetries = 0;
            _rtspUrl = _rtspUrls[0];
            _ffPath = FindFfmpeg();
            if (_ffPath == null) { Report("未找到 ffmpeg.exe（需随程序附带 ffmpeg 目录）"); return; }

            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _connected = true;
            _rtspAutoReconnect = true;
            Report("正在连接 RTSP：" + Sanitize(_rtspUrl));

            StartRtspFfmpeg();
            StartRtspReader(token);
            // 独立看门狗：stdout 读取被阻塞时也能按时杀掉挂死进程并触发重连/备用通道
            _watchdog?.Dispose();
            _watchdog = new System.Threading.Timer(OnWatchdog, null, 3000, 3000);
        }

        /// <summary>启动 stdout 读取任务。重连后必须随新进程一起重启，否则新进程 stdout 无人读取、管道写满阻塞。</summary>
        private void StartRtspReader(CancellationToken token)
        {
            _ = Task.Run(() => ReadRtspStreamAsync(token), token);
        }

        /// <summary>独立看门狗：长时间无视频帧即重启 ffmpeg（不依赖读取循环是否在跑）。</summary>
        private void OnWatchdog(object state)
        {
            try
            {
                if (!_connected || !_rtspAutoReconnect || _cts == null || _cts.IsCancellationRequested) return;
                if (_ffmpeg == null) return;
                var stalled = (DateTime.UtcNow - _lastFrameUtc).TotalSeconds;
                if (stalled > 6 && !_ffmpeg.HasExited)
                {
                    Report("无视频帧 " + (int)stalled + "s，重启取流…");
                    try { _ffmpeg.Kill(); } catch { }
                }
            }
            catch { }
        }

        private void StartRtspFfmpeg()
        {
            try
            {
                _lastFrameUtc = DateTime.UtcNow;
                _lastWarnUtc = DateTime.MinValue;
                _ffmpegErr = null;
                // UDP 拉流（TCP 在本链路会会话卡死、30s 无帧超时）；去音频减负；
                // ignore_err/discardcorrupt 让解码器忽略偶发坏包、尽量出帧；
                // 输出 MJPEG 裸流到 stdout，由后台任务按帧解析；8fps 抽帧 + 缩到 640 宽，减轻 2.4G 带宽与 CPU。
                var args = "-rtsp_transport udp -an -err_detect ignore_err -fflags +discardcorrupt " +
                           "-analyzeduration 2000000 -probesize 500000 " +
                           "-i \"" + _rtspUrl +
                           "\" -vf fps=8,scale=640:-2 -q:v 6 -f mjpeg -";
                _ffmpeg = new Process();
                _ffmpeg.StartInfo.FileName = _ffPath;
                _ffmpeg.StartInfo.Arguments = args;
                _ffmpeg.StartInfo.WorkingDirectory = Path.GetDirectoryName(_ffPath);
                _ffmpeg.StartInfo.UseShellExecute = false;
                _ffmpeg.StartInfo.CreateNoWindow = true;
                _ffmpeg.StartInfo.RedirectStandardOutput = true;
                _ffmpeg.StartInfo.RedirectStandardError = true;
                _ffmpeg.EnableRaisingEvents = true;
                // 异步排空 stderr，避免管道缓冲区写满导致 ffmpeg 阻塞；只保留真正的错误/连接信息
                _ffmpeg.ErrorDataReceived += (s, e) =>
                {
                    if (e.Data == null) return;
                    var d = e.Data.Trim();
                    if (d.StartsWith("ffmpeg version") || d.Contains("libpostproc") ||
                        d.Contains("configuration:") || d.StartsWith("  ") && d.Contains("lib"))
                        return;
                    _ffmpegErr = d;
                };
                _ffmpeg.Exited += (s, e) => OnFfmpegExited();
                _ffmpeg.Start();
                _ffmpeg.BeginErrorReadLine();
            }
            catch (Exception ex)
            {
                Report("ffmpeg 启动失败：" + ex.Message);
                _connected = false;
                _rtspAutoReconnect = false;
            }
        }

        private void OnFfmpegExited()
        {
            if (!_rtspAutoReconnect || _cts == null || _cts.IsCancellationRequested) return;
            var tail = string.IsNullOrEmpty(_ffmpegErr) ? "" : " · " + _ffmpegErr;
            // 主通道连续两次拉不起时，自动切换备用通道（ch00_1）再试
            _rtspRetries++;
            if (_rtspRetries >= 2 && _rtspUrls.Count > 1)
            {
                _rtspIdx = 1 - _rtspIdx;
                _rtspRetries = 0;
                _rtspUrl = _rtspUrls[_rtspIdx];
                Report("主通道无信号，切换备用通道：" + Sanitize(_rtspUrl));
            }
            else
            {
                Report("RTSP 中断" + tail + "，0.8 秒后自动重连…");
            }
            try
            {
                _ = Task.Run(async () =>
                {
                    await Task.Delay(800).ConfigureAwait(false);
                    if (!_rtspAutoReconnect || _cts == null || _cts.IsCancellationRequested) return;
                    try { _ffmpeg?.Dispose(); } catch { }
                    _ffmpeg = null;
                    StartRtspFfmpeg();
                    StartRtspReader(_cts.Token);
                });
            }
            catch { }
        }

        private async Task ReadRtspStreamAsync(CancellationToken token)
        {
            var acc = new System.Collections.Generic.List<byte>();
            var buf = new byte[8192];
            try
            {
                var proc = _ffmpeg;
                if (proc == null) return;
                var stream = proc.StandardOutput.BaseStream;
                while (!token.IsCancellationRequested && proc != null && !proc.HasExited)
                {
                    int n;
                    try { n = await stream.ReadAsync(buf, 0, buf.Length, token).ConfigureAwait(false); }
                    catch { break; }
                    if (n <= 0) break;
                    for (int i = 0; i < n; i++) acc.Add(buf[i]);
                    DrainJpeg(acc);

                    // 长时间无新帧：提示 ffmpeg 最近报错，便于诊断
                    var stalled = (DateTime.UtcNow - _lastFrameUtc).TotalSeconds;
                    if (stalled > 10 && proc != null && !proc.HasExited &&
                        (DateTime.UtcNow - _lastWarnUtc).TotalSeconds > 10)
                    {
                        _lastWarnUtc = DateTime.UtcNow;
                        Report("无视频帧 " + (int)stalled + "s" +
                            (string.IsNullOrEmpty(_ffmpegErr) ? "" : " · " + _ffmpegErr));
                    }
                    // 看门狗：进程仍在但长时间无帧（会话挂死且超时未触发），主动杀掉触发自动重连/备用通道
                    if (stalled > 6 && proc != null && !proc.HasExited)
                    {
                        try { proc.Kill(); } catch { }
                    }
                }
            }
            catch { }
        }

        private static string FindFfmpeg()
        {
            var appDir = Application.StartupPath;
            foreach (var sub in new[] { "ffmpeg", Path.Combine("tools", "ffmpeg") })
            {
                var p = Path.Combine(appDir, sub, "ffmpeg.exe");
                if (File.Exists(p)) return p;
            }
            var alt = @"C:\Program Files (x86)\VmsTools\ffmpegExe\ffmpeg.exe";
            if (File.Exists(alt)) return alt;
            return File.Exists("ffmpeg.exe") ? "ffmpeg.exe" : null;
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

        private static string BuildUrl(string url, string user, string pwd)
        {
            if (string.IsNullOrWhiteSpace(user)) return url;
            var sep = url.Contains("?") ? "&" : "?";
            return url + sep + "user=" + Uri.EscapeDataString(user) + "&pwd=" + Uri.EscapeDataString(pwd);
        }

        private static HttpRequestMessage BuildRequest(string url, string user, string pwd)
        {
            var req = new HttpRequestMessage(HttpMethod.Get, BuildUrl(url, user, pwd));
            if (!string.IsNullOrWhiteSpace(user))
            {
                var cred = Convert.ToBase64String(Encoding.UTF8.GetBytes(user + ":" + pwd));
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", cred);
            }
            return req;
        }

        // 快照模式：定时拉取单张 JPEG
        private async Task RunSnapshotAsync(string url, string user, string pwd, CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using (var req = BuildRequest(url, user, pwd))
                    using (var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
                    {
                        if (!resp.IsSuccessStatusCode)
                        {
                            Report("HTTP " + (int)resp.StatusCode + "：地址或鉴权有误");
                        }
                        else
                        {
                            var bytes = await resp.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
                            var jpg = ExtractJpeg(bytes);
                            if (jpg != null) DecodeFrame(jpg);
                            else Report("未从响应中识别到 JPEG 帧");
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (!token.IsCancellationRequested) Report("取流失败：" + ex.Message);
                }
                try { await Task.Delay(500, token).ConfigureAwait(false); }
                catch (TaskCanceledException) { break; }
            }
        }

        // MJPEG 实时流：长连接增量解析 JPEG 帧
        private async Task RunMjpegAsync(string url, string user, string pwd, CancellationToken token)
        {
            var acc = new System.Collections.Generic.List<byte>();
            var buf = new byte[8192];

            while (!token.IsCancellationRequested)
            {
                try
                {
                    using (var req = BuildRequest(url, user, pwd))
                    using (var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
                    {
                        if (!resp.IsSuccessStatusCode)
                        {
                            Report("HTTP " + (int)resp.StatusCode + "：流地址或鉴权有误");
                            await Task.Delay(2000, token).ConfigureAwait(false);
                            continue;
                        }

                        var stream = await resp.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                        acc.Clear();
                        Report("已连接实时流，等待画面…");

                        while (!token.IsCancellationRequested)
                        {
                            int n = await stream.ReadAsync(buf, 0, buf.Length, token).ConfigureAwait(false);
                            if (n == 0) break;
                            for (int i = 0; i < n; i++) acc.Add(buf[i]);
                            DrainJpeg(acc);
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (!token.IsCancellationRequested) Report("流中断：" + ex.Message);
                }
                if (!token.IsCancellationRequested)
                {
                    try { await Task.Delay(1000, token).ConfigureAwait(false); }
                    catch (TaskCanceledException) { break; }
                }
            }
        }

        private void DrainJpeg(System.Collections.Generic.List<byte> acc)
        {
            // 只保留缓冲里最新的一帧：积压的旧帧直接丢弃，避免卡顿后旧帧排队追着放（快进跳变）
            byte[] last = null;
            while (true)
            {
                int start = IndexOf(acc, 0xFF, 0xD8, 0);
                if (start < 0) { if (acc.Count > 131072) acc.RemoveRange(0, acc.Count - 131072); break; }
                if (start > 0) acc.RemoveRange(0, start);

                int end = IndexOf(acc, 0xFF, 0xD9, 2);
                if (end < 0) return;

                var len = end + 2;
                last = new byte[len];
                acc.CopyTo(0, last, 0, len);
                acc.RemoveRange(0, len);
            }
            if (last != null)
            {
                _lastFrameUtc = DateTime.UtcNow;
                DecodeFrame(last);
            }
        }

        private static int IndexOf(System.Collections.Generic.List<byte> data, byte b1, byte b2, int from)
        {
            for (int i = from; i < data.Count - 1; i++)
            {
                if (data[i] == b1 && data[i + 1] == b2) return i;
            }
            return -1;
        }

        private static byte[] ExtractJpeg(byte[] data)
        {
            int start = -1;
            for (int i = 0; i < data.Length - 1; i++)
            {
                if (data[i] == 0xFF && data[i + 1] == 0xD8) { start = i; break; }
            }
            if (start < 0) return null;

            int end = -1;
            for (int i = data.Length - 2; i > start; i--)
            {
                if (data[i] == 0xFF && data[i + 1] == 0xD9) { end = i + 2; break; }
            }
            if (end < 0) return null;

            var len = end - start;
            var jpg = new byte[len];
            Array.Copy(data, start, jpg, 0, len);
            return jpg;
        }

        private void DecodeFrame(byte[] jpg)
        {
            Bitmap bmp;
            try
            {
                // 过短/截断的损坏帧直接丢弃，保留上一帧，避免花屏马赛克上屏
                if (jpg == null || jpg.Length < 500) return;
                using (var ms = new MemoryStream(jpg))
                using (var img = Image.FromStream(ms))
                {
                    bmp = new Bitmap(img);
                }
            }
            catch
            {
                return; // 解码失败：丢弃该帧，不覆盖上一帧
            }
            if (_showStamp) DrawStamp(bmp);
            if (!_announcedConnected) { _announcedConnected = true; Report("视频已连接"); }

            if (_host.IsDisposed) return;
            _host.BeginInvoke((Action)(() =>
            {
                if (_pb.IsDisposed) return;
                var old = _pb.Image;
                _pb.Image = bmp;
                old?.Dispose();
            }));
        }

        private void DrawStamp(Bitmap bmp)
        {
            using (var g = Graphics.FromImage(bmp))
            using (var font = new Font("Consolas", 11F, FontStyle.Bold))
            {
                var text = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                var size = g.MeasureString(text, font);
                var x = 8; var y = 8;
                g.DrawString(text, font, Brushes.Black, x + 1, y + 1);
                g.DrawString(text, font, Brushes.White, x, y);
            }
        }

        // ---------- 拍照 / 断开 ----------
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

                // 本地 VFW 窗口：从屏幕拷贝当前画面
                if (_capWnd != IntPtr.Zero)
                {
                    using (var bmp = new Bitmap(_host.Width, _host.Height))
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.CopyFromScreen(_host.PointToScreen(Point.Empty), Point.Empty, _host.Size);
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
            _rtspAutoReconnect = false;
            _announcedConnected = false;
            try { _watchdog?.Dispose(); } catch { }
            _watchdog = null;
            try { _cts?.Cancel(); } catch { }
            try { _cts?.Dispose(); } catch { }
            _cts = null;

            if (_ffmpeg != null)
            {
                try { if (!_ffmpeg.HasExited) _ffmpeg.Kill(); } catch { }
                try { _ffmpeg.Dispose(); } catch { }
                _ffmpeg = null;
            }
            if (_capWnd != IntPtr.Zero)
            {
                try { SendMessage(_capWnd, WM_CAP_DRIVER_DISCONNECT, 0, 0); } catch { }
                DestroyWindow(_capWnd);
                _capWnd = IntPtr.Zero;
            }

            if (_pb.Image != null) { var old = _pb.Image; _pb.Image = null; old.Dispose(); }
        }

        private void Report(string msg)
        {
            OnStatus?.Invoke(msg);
        }

        public void Dispose()
        {
            Disconnect();
            _http?.Dispose();
        }
    }
}
