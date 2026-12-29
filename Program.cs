using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SatControl
{
    internal static class Program
    {
        // PER_MONITOR_AWARENESS_CONTEXT_V2
        private static readonly IntPtr DpiAwarenessV2 = new IntPtr(-4);

        [DllImport("user32.dll")]
        private static extern IntPtr SetProcessDpiAwarenessContext(IntPtr value);

        [STAThread]
        private static void Main()
        {
            // 进程启动最早期强制 PerMonitorV2 高 DPI，须早于任何窗口/控件创建
            SetProcessDpiAwarenessContext(DpiAwarenessV2);

            ApplicationConfiguration.Initialize();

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
    }
}
