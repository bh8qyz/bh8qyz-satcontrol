using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace SatControl
{
    internal static class Program
    {
        // PER_MONITOR_AWARENESS_CONTEXT_V2
        private static readonly IntPtr DpiAwarenessV2 = new IntPtr(-4);

        [DllImport("user32.dll")]
        private static extern IntPtr SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [STAThread]
        private static void Main()
        {
            // 进程启动最早期强制 PerMonitorV2 高 DPI，须早于任何窗口/控件创建
            SetProcessDpiAwarenessContext(DpiAwarenessV2);

            ApplicationConfiguration.Initialize();

            // 单实例：两个进程同时抢 CAT/云台串口会互相踢线，还会各写一遍 peizhi.ini。
            // 第二次启动把已有窗口叫到前台，然后自己退出。
            bool createdNew;
            using (var mutex = new Mutex(true, @"Local\SatControl_BH8QYZ_SingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    ActivateRunningInstance();
                    return;
                }

                RunApp();
            }
        }

        private static void RunApp()
        {
            // 落盘日志（%LOCALAPPDATA%\SatControl\logs，按天切、保留 7 天）
            try { SatControl.Log.Init(7); } catch { }

            var log = Path.Combine(Path.GetTempPath(), "SatControl.log");
            void Dump(string src, object ex)
            {
                try { File.AppendAllText(log, DateTime.Now.ToString("HH:mm:ss.fff") + " [" + src + "] " + ex + Environment.NewLine); } catch { }
                try { SatControl.Log.Error("[" + src + "] " + ex); } catch { }
            }

            AppDomain.CurrentDomain.UnhandledException += (s, e) => Dump("Unhandled", e.ExceptionObject);
            Application.ThreadException += (s, e) => Dump("Thread", e.Exception);

            try
            {
                Application.Run(new Form1());
            }
            catch (Exception ex)
            {
                Dump("Main", ex);
                MessageBox.Show(ex.ToString(), "BH8QYZ的业余卫星追踪软件 启动异常");
            }
        }

        /// <summary>把已经在跑的实例提到前台（相同进程名的另一个进程）。</summary>
        private static void ActivateRunningInstance()
        {
            try
            {
                var self = Process.GetCurrentProcess();
                foreach (var p in Process.GetProcessesByName(self.ProcessName))
                {
                    if (p.Id == self.Id) continue;
                    if (p.MainWindowHandle == IntPtr.Zero) continue;
                    ShowWindow(p.MainWindowHandle, 9);       // SW_RESTORE
                    SetForegroundWindow(p.MainWindowHandle);
                    return;
                }
            }
            catch { }
        }
    }
}
