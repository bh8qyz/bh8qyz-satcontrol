using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace SatControl.Sstv
{
    public enum ListenState { Stopped, Listening, Error }

    /// <summary>
    /// QSSTV-Experimental GUI 后台封装：无参数启动 GUI（默认即进入 RX 接收态），
    /// 主窗移到屏幕外（最小化/隐藏 Qt 不渲染，仅移出屏可被 PrintWindow 抓到），
    /// 定时 PrintWindow 抓取主窗并裁剪左侧逐行图像帧上屏；停止即回收进程。
    /// 落盘完整帧（Autosave）作为截屏失败时的回退。
    /// </summary>
    public sealed class QsstvHost
    {
        // 图像帧裁剪归一化框（标准主窗 2016x1223 像素实测：图像 x≈12–910，上黑条下沿 y≈294，下黑条上沿 y≈970；vu 彩色电平条 x≈912 起必须剔除）
        private const float CropX = 0.006f;
        private const float CropY = 0.242f;
        private const float CropW = 0.440f;
        private const float CropH = 0.545f;

        private readonly string _exe;
        private readonly string _workDir;
        private readonly string _imgDir;
        private Process _proc;
        private IntPtr _hwnd = IntPtr.Zero;
        private readonly List<string> _log = new List<string>();
        private readonly object _diagLock = new object();
        private string _lastImageKey = "";
        private Bitmap _lastDiskBitmap;   // 落盘完整帧（回退用）
        private Bitmap _lastFrame;        // 截屏裁剪帧缓存
        private long _lastFingerprint;    // 上一裁剪帧内容指纹（内容未变则复用缓存帧，避免每帧新对象误判为新图）

        // vu 电平槽归一化标定（标准主窗 2016x1223 实测：槽内 x=922–945，上 RX 槽 y=130–565；空槽底色深灰 ~(40,40,40)，填充为绿/黄/橙/红彩色）
        private const float VuX0 = 922f / 2016f;
        private const float VuX1 = 945f / 2016f;
        private const float VuYTop = 130f / 1223f;
        private const float VuYBot = 565f / 1223f;
        private float _vuRms;
        private float _vuPeak;
        private bool _vuActive;

        public ListenState State { get; private set; } = ListenState.Stopped;
        public string Device { get; set; } = "USB Audio CODEC";
        public string Mode { get; set; } = "";        // GUI 链路读自身配置，属性保留兼容接线
        public int MinComplete { get; set; } = 10;
        public bool CleanCopy { get; set; } = false;
        public int TimeoutSeconds { get; set; } = 0;
        public string LastError { get; private set; } = "";
        public string[] LogSnapshot => _log.ToArray();

        /// <summary>从 QSSTV 主窗 vu 槽像素读出的近期电平（0~1）。</summary>
        public float VuRms { get { return _vuRms; } }
        /// <summary>近期峰值电平（0~1）。</summary>
        public float VuPeak { get { return _vuPeak; } }
        /// <summary>vu 读数是否有效（主窗已抓到）。</summary>
        public bool VuActive { get { return _vuActive; } }

        public QsstvHost(string exe, string workDir, string imgDir)
        {
            _exe = exe;
            _workDir = workDir;
            _imgDir = imgDir;
        }

        public bool IsAlive
        {
            get { return _proc != null && !_proc.HasExited; }
        }

        // ---------- Win32 ----------
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr l);
        private delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] private static extern bool MoveWindow(IntPtr h, int x, int y, int w, int hh, bool repaint);
        [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
        [DllImport("user32.dll")] private static extern int GetWindowText(IntPtr h, StringBuilder b, int n);
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int idx);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int idx, int val);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }

        private const uint WM_CLOSE = 0x0010;
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_APPWINDOW = 0x00040000;
        private const uint SWP_NOMOVE = 0x0002, SWP_NOSIZE = 0x0001, SWP_NOZORDER = 0x0004, SWP_FRAMECHANGED = 0x0020;

        // Shell 任务栏接口：TOOLWINDOW 对 Qt 窗不足以移除任务栏按钮，需主动 DeleteTab 注销
        [ComImport]
        [Guid("56FDFD10-CA3A-11CF-89B8-00A0C92923A0")]
        private sealed class TaskbarListClass { }

        [ComImport]
        [Guid("56FDFD10-A82E-48DB-A273-C0439D122761")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ITaskbarList
        {
            void HrInit();
            void AddTab(IntPtr hwnd);
            void DeleteTab(IntPtr hwnd);
            void ActivateTab(IntPtr hwnd);
            void SetActiveAlt(IntPtr hwnd);
        }

        private static object _taskbarObj;
        private static ITaskbarList Taskbar
        {
            get
            {
                if (_taskbarObj == null)
                {
                    _taskbarObj = new TaskbarListClass();
                    ((ITaskbarList)_taskbarObj).HrInit();
                }
                return (ITaskbarList)_taskbarObj;
            }
        }

        /// <summary>把窗口从任务栏/Alt-Tab 移除：去 APPWINDOW、加 TOOLWINDOW，并主动注销任务栏按钮；保留离屏渲染。</summary>
        private static void HideFromTaskbar(IntPtr h)
        {
            if (h == IntPtr.Zero) return;
            int ex = GetWindowLong(h, GWL_EXSTYLE);
            ex &= ~WS_EX_APPWINDOW;
            ex |= WS_EX_TOOLWINDOW;
            SetWindowLong(h, GWL_EXSTYLE, ex);
            SetWindowPos(h, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_FRAMECHANGED);
            try { Taskbar.DeleteTab(h); } catch { /* 接口容错 */ }
        }

        /// <summary>窗口是否已带 TOOLWINDOW（未被系统还原回任务栏样式）。</summary>
        private static bool IsHiddenFromTaskbar(IntPtr h)
        {
            if (h == IntPtr.Zero) return false;
            int ex = GetWindowLong(h, GWL_EXSTYLE);
            return (ex & WS_EX_TOOLWINDOW) != 0 && (ex & WS_EX_APPWINDOW) == 0;
        }

        // 真 RX 主窗约 2016x1223；启动中间窗/splash 约 1472x660，未达此尺寸不作为上屏帧
        private const int MinMainW = 1500;
        private const int MinMainH = 800;

        /// <summary>把 PID 下所有可见顶层窗立即移到屏外并移出任务栏（启动早期 splash/中间窗一并离屏，避免在桌面停留）。</summary>
        private static void OffscreenAll(uint pid)
        {
            EnumWindows((h, l) =>
            {
                uint p; GetWindowThreadProcessId(h, out p);
                if (p != pid || !IsWindowVisible(h)) return true;
                GetWindowRect(h, out RECT r);
                MoveWindow(h, -2000, -100, r.R - r.L, r.B - r.T, true);
                HideFromTaskbar(h);
                return true;
            }, IntPtr.Zero);
        }

        /// <summary>窗口是否已达到真 RX 主窗尺寸（启动中间窗/splash 不算）。</summary>
        private static bool IsMainReady(IntPtr h)
        {
            GetWindowRect(h, out RECT r);
            return (r.R - r.L) >= MinMainW && (r.B - r.T) >= MinMainH;
        }

        /// <summary>取 PID 下标题含主窗名、面积最大的可见顶层窗（主窗面积大于更新对话框/启动中间窗）。</summary>
        private static IntPtr FindMainWindow(uint pid)
        {
            IntPtr best = IntPtr.Zero;
            int bestArea = 0;
            EnumWindows((h, l) =>
            {
                uint p; GetWindowThreadProcessId(h, out p);
                if (p != pid || !IsWindowVisible(h)) return true;
                var t = new StringBuilder(256);
                GetWindowText(h, t, 256);
                if (t.ToString().IndexOf("QSSTV-Experimental", StringComparison.OrdinalIgnoreCase) < 0) return true;
                GetWindowRect(h, out RECT r);
                int area = (r.R - r.L) * (r.B - r.T);
                if (area > bestArea) { bestArea = area; best = h; }
                return true;
            }, IntPtr.Zero);
            return best;
        }

        /// <summary>关掉首次启动的 "Check for updates" 对话框（等价点 No）。</summary>
        private static void CloseUpdateDialog(uint pid)
        {
            EnumWindows((h, l) =>
            {
                uint p; GetWindowThreadProcessId(h, out p);
                if (p != pid) return true;
                var t = new StringBuilder(256);
                GetWindowText(h, t, 256);
                if (t.ToString().IndexOf("Check for updates", StringComparison.OrdinalIgnoreCase) >= 0)
                    SendMessage(h, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                return true;
            }, IntPtr.Zero);
        }

        /// <summary>启动前写回 QSSTV 接收设置（QSettings 注册表 RX 子键）：自动斜度校正、完整度、降噪副本。</summary>
        private void WriteRxConfig()
        {
            try
            {
                using (var root = Registry.CurrentUser.OpenSubKey(@"Software\qsstv-experimental\qsstv-experimental", true))
                {
                    if (root == null) return;
                    using (var rx = root.CreateSubKey("RX"))
                    {
                        rx.SetValue("autoSlantAdjust", "true");
                        rx.SetValue("minCompletion", Math.Max(0, Math.Min(100, MinComplete)), RegistryValueKind.DWord);
                        rx.SetValue("autoCleanCopy", CleanCopy ? "true" : "false");
                    }
                }
                Diag("RX 配置写回: autoSlant=true, minComplete=" + MinComplete + ", cleanCopy=" + CleanCopy);
            }
            catch (Exception ex)
            {
                Diag("写回 RX 配置失败: " + ex.Message);
            }
        }

        public void Start()
        {
            Stop();
            LastError = "";
            Directory.CreateDirectory(_imgDir);

            if (!File.Exists(_exe))
            {
                State = ListenState.Error;
                LastError = "找不到 QSSTV 程序：" + _exe;
                return;
            }

            // 启动前把接收设置写回 QSSTV 持久化（GUI 读自身配置）；设备完整名/模式索引待后续映射
            WriteRxConfig();

            var psi = new ProcessStartInfo
            {
                FileName = _exe,
                WorkingDirectory = _workDir,
                UseShellExecute = false,
                CreateNoWindow = false,
            };
            // 关键坑：包内缺 qoffscreen.dll，强制 offscreen 会挂起；覆盖为 windows 平台
            psi.EnvironmentVariables["QT_QPA_PLATFORM"] = "windows";

            try
            {
                _proc = Process.Start(psi);
                Diag("Start GUI (default RX)");
                uint pid = (uint)_proc.Id;

                // 高频（1ms）把出现的每个窗口立即移到屏外；等待成熟 RX 主窗出现。
                // 真正主窗句柄在 GrabFrame 时动态刷新为面积最大者。
                // 1ms 高频轮询：窗口一出现立即离屏，尽量缩短在桌面可见时间，消除启动闪烁
                for (int i = 0; i < 1200; i++)
                {
                    if (_proc == null || _proc.HasExited) break;
                    CloseUpdateDialog(pid);
                    OffscreenAll(pid);
                    _hwnd = FindMainWindow(pid);
                    if (_hwnd != IntPtr.Zero && IsMainReady(_hwnd)) break;
                    Thread.Sleep(1);
                }

                if (_hwnd == IntPtr.Zero)
                {
                    State = ListenState.Error;
                    LastError = "未找到 QSSTV 主窗口";
                    TryKill();
                    _proc = null;
                    return;
                }

                // 移出屏幕：保留初始宽高（不改尺寸，避免 Qt 布局重排），只改位置；并移出任务栏
                GetWindowRect(_hwnd, out RECT r);
                int w = r.R - r.L, h = r.B - r.T;
                MoveWindow(_hwnd, -2000, -100, w, h, true);
                HideFromTaskbar(_hwnd);
                // 等首帧渲染完成，避免把未绘制的灰/黑帧贴上主卡造成闪一下
                Thread.Sleep(200);
                // 二次注销：任务栏可能在窗口创建后延迟注册，首帧后再清一次按钮
                HideFromTaskbar(_hwnd);
                Diag("MainWindow hwnd=" + _hwnd + " " + w + "x" + h + " -> offscreen");
                State = ListenState.Listening;
            }
            catch (Exception ex)
            {
                State = ListenState.Error;
                LastError = ex.Message;
                TryKill();
                _proc = null;
                _hwnd = IntPtr.Zero;
            }
        }

        public void Stop()
        {
            try { TryKill(); }
            catch { /* 回收阶段忽略 */ }
            finally
            {
                _proc = null;
                _hwnd = IntPtr.Zero;
                State = ListenState.Stopped;
                _vuRms = 0; _vuPeak = 0; _vuActive = false;
                _lastFingerprint = 0;
            }
        }

        private void TryKill()
        {
            if (_proc != null && !_proc.HasExited)
            {
                try { _proc.CloseMainWindow(); } catch { }
                if (!_proc.WaitForExit(1500))
                {
                    try { _proc.Kill(); } catch { }
                }
            }
        }

        /// <summary>抓取主窗并裁剪左侧逐行图像帧；失败返回上一张缓存帧。</summary>
        public Bitmap GrabFrame()
        {
            if (!IsAlive) return _lastFrame ?? _lastDiskBitmap;
            uint pid = (uint)_proc.Id;
            CloseUpdateDialog(pid);
            // 周期兜底：启动后期若弹出新可见窗，一并离屏并注销任务栏，避免残留按钮
            OffscreenAll(pid);

            // 动态刷新：Qt 启动中间窗/splash 消失后，重新取面积最大的可见 RX 主窗
            var h = FindMainWindow(pid);
            if (h == IntPtr.Zero) return null;
            // 未达成熟主窗尺寸（启动中间窗/splash）：不贴主卡，避免闪一下
            if (!IsMainReady(h)) return null;
            if (h != _hwnd)
            {
                _hwnd = h;
                GetWindowRect(_hwnd, out RECT r0);
                MoveWindow(_hwnd, -2000, -100, r0.R - r0.L, r0.B - r0.T, true);
                HideFromTaskbar(_hwnd);
                Diag("hwnd refresh -> " + _hwnd);
            }
            // 周期检测：样式若被系统还原回任务栏，重新离屏并注销
            if (!IsHiddenFromTaskbar(_hwnd)) HideFromTaskbar(_hwnd);

            RECT r;
            if (!GetWindowRect(_hwnd, out r)) return _lastFrame ?? _lastDiskBitmap;
            int W = r.R - r.L, H = r.B - r.T;
            if (W <= 0 || H <= 0) return _lastFrame ?? _lastDiskBitmap;

            int cx = (int)(CropX * W);
            int cy = (int)(CropY * H);
            int cw = (int)(CropW * W);
            int ch = (int)(CropH * H);
            if (cw <= 0 || ch <= 0) return _lastFrame ?? _lastDiskBitmap;

            Bitmap full = null, frame = null;
            try
            {
                full = new Bitmap(W, H);
                using (var g = Graphics.FromImage(full))
                {
                    var dc = g.GetHdc();
                    bool ok = PrintWindow(_hwnd, dc, 3); // PW_RENDERFULLCONTENT
                    g.ReleaseHdc(dc);
                    if (!ok) return _lastFrame ?? _lastDiskBitmap;
                }

                frame = new Bitmap(cw, ch);
                using (var fg = Graphics.FromImage(frame))
                {
                    fg.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    var src = new Rectangle(cx, cy, cw, ch);
                    var dst = new Rectangle(0, 0, cw, ch);
                    fg.DrawImage(full, dst, src, GraphicsUnit.Pixel);
                }

                long fp = ComputeFingerprint(frame);
                if (_lastFrame != null && fp == _lastFingerprint)
                {
                    // 画面未变：复用缓存帧，避免每帧新对象被上层误判为新解码图
                    frame.Dispose();
                    return _lastFrame;
                }
                _lastFingerprint = fp;
                _lastFrame = frame;
                return frame;
            }
            catch (Exception ex)
            {
                Diag("GrabFrame 失败: " + ex.Message);
                return _lastFrame ?? _lastDiskBitmap;
            }
            finally
            {
                if (full != null) full.Dispose();
                // 不主动释放旧 _lastFrame：可能仍挂在 PictureBox 上，提前 Dispose 会清空画面
            }
        }

        /// <summary>帧内容轻量指纹：4×4 网格采样颜色累加，用于判断画面是否真的变化。</summary>
        private static long ComputeFingerprint(Bitmap b)
        {
            int w = b.Width, h = b.Height;
            long sum = 17;
            for (int gy = 0; gy < 4; gy++)
                for (int gx = 0; gx < 4; gx++)
                {
                    int x = gx * (w - 1) / 3, y = gy * (h - 1) / 3;
                    var c = b.GetPixel(x, y);
                    sum = sum * 31 + ((c.R << 16) | (c.G << 8) | c.B);
                }
            return sum;
        }

        /// <summary>判断 vu 槽某像素是否为信号填充（彩色/高亮），空槽深灰(40,40,40) 判为未填充。</summary>
        private static bool IsVuFilled(Color c)
        {
            int mx = Math.Max(c.R, Math.Max(c.G, c.B));
            int mn = Math.Min(c.R, Math.Min(c.G, c.B));
            float bright = (c.R + c.G + c.B) / 3f / 255f;
            return bright > 0.25f || (mx - mn) > 35;
        }

        /// <summary>扫描主窗 vu 竖槽：从底向上找填充柱顶行，按槽高比换算电平并做轻度平滑。</summary>
        private void ReadVuLevel(Bitmap full)
        {
            try
            {
                int W = full.Width, H = full.Height;
                int x0 = (int)(VuX0 * W), x1 = (int)(VuX1 * W);
                int yTop = (int)(VuYTop * H) + 6, yBot = (int)(VuYBot * H) - 4;
                if (x1 <= x0 || yBot <= yTop) { _vuActive = false; return; }

                int[] xs = { x0 + (x1 - x0) / 4, (x0 + x1) / 2, x1 - (x1 - x0) / 4 };
                int yFillTop = yBot;
                bool found = false;
                int blankRun = 0;
                for (int y = yBot; y >= yTop; y--)
                {
                    int colored = 0;
                    foreach (int x in xs) { if (IsVuFilled(full.GetPixel(x, y))) colored++; }
                    if (colored >= 2)
                    {
                        if (!found) found = true;
                        yFillTop = y;
                        blankRun = 0;
                    }
                    else if (found)
                    {
                        // 容忍 vu 槽内黑色刻度分隔横线（零星空行），连续空行超阈值才判定填充段结束
                        if (++blankRun >= 5) break;
                    }
                }
                float level = found ? (float)(yBot - yFillTop) / (yBot - yTop) : 0f;
                level = Math.Max(0f, Math.Min(1f, level));
                _vuRms = 0.6f * level + 0.4f * _vuRms;
                _vuPeak = Math.Max(level, _vuPeak * 0.7f);
                _vuActive = true;
            }
            catch { _vuActive = false; }
        }

        /// <summary>扫描落盘目录最新 PNG（Autosave 完整帧，截屏失败时回退）。</summary>
        public Bitmap TryGetLatestImage()
        {
            var dirs = new List<string> { _imgDir };
            try
            {
                var autosave = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "QSSTV-Experimental", "rx_sstv");
                if (Directory.Exists(autosave)) dirs.Add(autosave);
            }
            catch { }

            string png = null; DateTime t = DateTime.MinValue;
            foreach (var d in dirs)
            {
                if (!Directory.Exists(d)) continue;
                foreach (var f in Directory.GetFiles(d, "*.png"))
                {
                    DateTime ft;
                    try { ft = File.GetLastWriteTime(f); } catch { continue; }
                    if (ft > t) { t = ft; png = f; }
                }
            }
            if (png == null) return _lastDiskBitmap;

            string key = Path.GetFileName(png) + "|" + t.Ticks;
            if (key == _lastImageKey) return _lastDiskBitmap;

            try
            {
                using (var fs = new FileStream(png, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var loaded = new Bitmap(fs))
                {
                    _lastDiskBitmap = new Bitmap(loaded);
                }
                _lastImageKey = key;
                Diag("落盘帧 -> " + Path.GetFileName(png));
            }
            catch (Exception ex)
            {
                Diag("落盘帧读取失败: " + Path.GetFileName(png) + " : " + ex.Message);
            }
            return _lastDiskBitmap;
        }

        public string LatestImageName()
        {
            var dirs = new List<string> { _imgDir };
            try
            {
                var autosave = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "QSSTV-Experimental", "rx_sstv");
                if (Directory.Exists(autosave)) dirs.Add(autosave);
            }
            catch { }
            string png = null; DateTime t = DateTime.MinValue;
            foreach (var d in dirs)
            {
                if (!Directory.Exists(d)) continue;
                foreach (var f in Directory.GetFiles(d, "*.png"))
                {
                    DateTime ft; try { ft = File.GetLastWriteTime(f); } catch { continue; }
                    if (ft > t) { t = ft; png = f; }
                }
            }
            return png == null ? "" : Path.GetFileName(png);
        }

        private void AppendLog(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            lock (_log)
            {
                _log.Add(line);
                if (_log.Count > 200) _log.RemoveAt(0);
            }
        }

        private void Diag(string msg)
        {
            try
            {
                var line = DateTime.Now.ToString("HH:mm:ss.fff") + "  " + msg;
                AppendLog(line);
                lock (_diagLock)
                {
                    Directory.CreateDirectory(_imgDir);
                    File.AppendAllLines(Path.Combine(_imgDir, "host-debug.log"), new[] { line });
                }
            }
            catch { /* 诊断容错 */ }
        }
    }
}
