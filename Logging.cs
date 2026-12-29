using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SatControl
{
    /// <summary>
    /// 简易落盘日志：%LOCALAPPDATA%\SatControl\logs\yyyy-MM-dd.log，按天切分，只保留最近 7 天。
    /// 线程安全；任何写日志失败都静默（日志本身不能影响主功能）。
    /// </summary>
    public static class Log
    {
        private static readonly object Gate = new object();
        private static string _dir;
        private static int _keepDays = 7;
        private static bool _ready;

        public static string Dir
        {
            get
            {
                if (_dir != null) return _dir;
                try
                {
                    _dir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "SatControl", "logs");
                }
                catch { _dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs"); }
                return _dir;
            }
        }

        public static string CurrentFile
        {
            get { return Path.Combine(Dir, DateTime.Now.ToString("yyyy-MM-dd") + ".log"); }
        }

        /// <summary>开机初始化：建目录、清过期日志（超过 keepDays 天的文件删掉）。</summary>
        public static void Init(int keepDays = 7)
        {
            try
            {
                _keepDays = Math.Max(1, keepDays);
                Directory.CreateDirectory(Dir);
                var cutoff = DateTime.Now.Date.AddDays(-(_keepDays - 1));
                foreach (var f in Directory.GetFiles(Dir, "*.log"))
                {
                    try
                    {
                        var name = Path.GetFileNameWithoutExtension(f);
                        if (DateTime.TryParse(name, out var d) && d.Date < cutoff) File.Delete(f);
                    }
                    catch { }
                }
                _ready = true;
                Write("INFO", "日志启动，目录=" + Dir);
            }
            catch { }
        }

        public static void Info(string msg) { Write("INFO", msg); }
        public static void Warn(string msg) { Write("WARN", msg); }
        public static void Error(string msg) { Write("ERR ", msg); }
        public static void Error(string msg, Exception ex) { Write("ERR ", msg + " :: " + (ex == null ? "" : ex.GetType().Name + " " + ex.Message)); }

        private static void Write(string level, string msg)
        {
            try
            {
                if (!_ready) { try { Directory.CreateDirectory(Dir); _ready = true; } catch { return; } }
                var line = DateTime.Now.ToString("HH:mm:ss.fff") + " [" + level + "] " + msg;
                lock (Gate) { File.AppendAllText(CurrentFile, line + Environment.NewLine, Encoding.UTF8); }
            }
            catch { }
        }

        /// <summary>把一组状态文字同时写日志（供引擎的 Status 回调复用）。</summary>
        public static void Status(string tag, string msg)
        {
            Write("INFO", "[" + tag + "] " + msg);
        }
    }
}
