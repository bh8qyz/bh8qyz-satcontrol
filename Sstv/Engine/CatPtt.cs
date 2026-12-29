using System;
using System.IO.Ports;
using System.Threading;

namespace SatControl.Sstv
{
    /// <summary>
    /// 用 CAT 让电台进出发射状态。八重洲（FT-991A / FT-891 / FT-450 等）走 ASCII 指令：
    /// TX1; 进发射、TX0; 回接收、TX; 查状态、ID; 查机型。
    /// 实测：FT-991A 在发射期间 CAT 口常常不回话，所以「确认」只是尽力而为 ——
    /// 只要 TX1; 写出去过，就把 Keyed 置 true，调用方一定要调 Unkey 兜底。
    /// </summary>
    public sealed class CatPtt : IDisposable
    {
        private readonly string _port;
        private readonly int _baud;
        private SerialPort _sp;
        // 串口同一时间只能被一件事占用：窗口一打开就去识别端口，用户这时点「试一下」不能和它撞车
        private static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);

        public CatPtt(string port, int baud)
        {
            _port = port;
            _baud = baud;
        }

        public string Port { get { return _port; } }
        public int Baud { get { return _baud; } }

        /// <summary>已经写过 TX1;（或至少试过），调用方必须负责 Unkey。</summary>
        public bool Keyed { get; private set; }

        public static string[] Ports()
        {
            try { return SerialPort.GetPortNames(); } catch { return new string[0]; }
        }

        private void Open()
        {
            Close();
            // CP2105 那路 CAT 口要拉高 DTR/RTS 才认指令，实测关掉这两个就没应答
            var sp = new SerialPort(_port, _baud, Parity.None, 8, StopBits.One)
            {
                ReadTimeout = 300,
                WriteTimeout = 300,
                DtrEnable = true,
                RtsEnable = true
            };
            sp.Open();
            Thread.Sleep(120);
            sp.DiscardInBuffer();
            _sp = sp;
        }

        private void Close()
        {
            var sp = _sp;
            _sp = null;
            if (sp == null) return;
            try { if (sp.IsOpen) sp.Close(); } catch { }
            try { sp.Dispose(); } catch { }
        }

        /// <summary>发一条指令并读回话；读不到就返回空串。</summary>
        public string Talk(string cmd, int waitMs = 200)
        {
            var sp = _sp;
            if (sp == null) return "";
            try
            {
                if (!sp.IsOpen) return "";
                sp.DiscardInBuffer();
                sp.Write(cmd);
                Thread.Sleep(waitMs);
                var s = sp.ReadExisting();
                return s == null ? "" : s.Replace("\r", "").Replace("\n", "");
            }
            catch { return ""; }
        }

        /// <summary>连上串口并读机型号（ID 应为 ID0670; 之类），读不到返回空串。</summary>
        public string Identify()
        {
            Gate.Wait();
            try
            {
                try
                {
                    if (_sp == null || !_sp.IsOpen) Open();
                }
                catch { return ""; }
                return Talk("ID;", 280);
            }
            finally { Gate.Release(); }
        }

        /// <summary>一次性探测某个串口：返回机型应答（空串表示不是电台或没应答）。</summary>
        public static string Probe(string port, int baud)
        {
            var c = new CatPtt(port, baud);
            try { return c.Identify(); } catch { return ""; } finally { c.Dispose(); }
        }

        /// <summary>读当前 VFO 模式（MD0; 应答，如 MD04; = FM、MD0A; = DATA-FM）。读不到返回空串。</summary>
        public string ReadMode()
        {
            try
            {
                if (_sp == null || !_sp.IsOpen) Open();
            }
            catch { return ""; }
            var s = Talk("MD0;", 200);
            return s.StartsWith("MD0") ? s.TrimEnd(';') : "";
        }

        /// <summary>读菜单项（EX 命令），返回值字符串，如 "0"、"050"；读不到返回空串。</summary>
        public string ReadMenu(int number)
        {
            Gate.Wait();
            try
            {
                try
                {
                    if (_sp == null || !_sp.IsOpen) Open();
                }
                catch { return ""; }
                var s = "";
                for (int a = 0; a < 4; a++)
                {
                    s = Talk("EX" + number.ToString("000") + ";", 300);
                    if (s.StartsWith("EX")) break;
                    Thread.Sleep(120);
                }
                if (!s.StartsWith("EX")) return "";
                s = s.TrimEnd(';');
                if (s.Length <= 5) return "";
                return s.Substring(5);
            }
            finally { Gate.Release(); }
        }

        /// <summary>切模式，mode 形如 "MD0A"。会回读确认，不生效就重试几次（发射中切模式常常被忽略，先收回再切）。</summary>
        public bool SetMode(string mode)
        {
            try
            {
                if (_sp == null || !_sp.IsOpen) Open();
            }
            catch { return false; }
            if (string.IsNullOrEmpty(mode)) return false;

            for (int a = 0; a < 4; a++)
            {
                Gate.Wait();
                try { Talk(mode + ";", 220); } finally { Gate.Release(); }
                var now = ReadMode();
                if (now.Length == 0) return true;      // 没回读就当成功
                if (now == mode) return true;
                Thread.Sleep(200);
            }
            return false;
        }

        /// <summary>
        /// 进发射。返回 true 表示电台回话确认已是 TX1；返回 false 表示没收到确认，
        /// 但指令已写出（Keyed 已置 true，仍要 Unkey）。串口打不开时 Keyed 保持 false。
        /// </summary>
        public bool Key(int attempts = 3)
        {
            Gate.Wait();
            try { return KeyInner(attempts); }
            finally { Gate.Release(); }
        }

        private bool KeyInner(int attempts)
        {
            for (int a = 0; a < attempts; a++)
            {
                try
                {
                    if (_sp == null || !_sp.IsOpen) Open();
                }
                catch
                {
                    Thread.Sleep(150);
                    continue;
                }

                Talk("TX1;", 160);
                Keyed = true;

                for (int i = 0; i < 5; i++)
                {
                    var st = Talk("TX;", 160);
                    if (st.Contains("TX1")) return true;
                }
                Thread.Sleep(80);
            }
            return false;
        }

        /// <summary>
        /// 回接收：反复写 TX0; 直到读回 TX0 或次数用尽，最后关串口。返回是否确认收回了。
        /// </summary>
        public bool Unkey(int attempts = 8)
        {
            Gate.Wait();
            try { return UnkeyInner(attempts); }
            finally { Gate.Release(); }
        }

        private bool UnkeyInner(int attempts)
        {
            bool confirmed = false;
            for (int a = 0; a < attempts && !confirmed; a++)
            {
                try
                {
                    if (_sp == null || !_sp.IsOpen) Open();
                }
                catch
                {
                    Thread.Sleep(150);
                    continue;
                }

                Talk("TX0;", 140);
                for (int i = 0; i < 3; i++)
                {
                    var st = Talk("TX;", 150);
                    if (st.Contains("TX0")) { confirmed = true; break; }
                    Talk("TX0;", 120);
                }
                if (!confirmed) { Close(); Thread.Sleep(120); }
            }
            Keyed = false;
            Close();
            return confirmed;
        }

        public void Dispose()
        {
            if (Keyed)
            {
                try { Unkey(); } catch { }
            }
            Close();
        }
    }
}

