using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Ports;
using System.Text;

namespace SatControl.Control
{
    /// <summary>电台 CAT 协议：Yaesu ASCII（FT-991A）/ Icom CI-V（IC-705 等）。</summary>
    public enum RadioProtocol
    {
        /// <summary>Yaesu 二进制文本指令（FA/MD…;）。</summary>
        Yaesu,
        /// <summary>Icom CI-V 二进制帧（FE FE 地址 地址 指令 … FD）。</summary>
        IcomCiv
    }

    /// <summary>
    /// 内置电台 CAT 直控：支持两种协议——
    /// Yaesu FT-991/891（ASCII 指令 FA/MD…;）；Icom IC-705（CI-V 二进制帧）。
    /// </summary>
    public class RadioCat : IDisposable
    {
        private SerialPort _sp;
        private readonly object _lock = new object();

        private RadioProtocol _proto = RadioProtocol.Yaesu;
        private byte _rigAddr = 0xA4;   // IC-705 默认 CI-V 地址 A4h
        private const byte CtlAddr = 0xE0; // 控制器（PC）默认地址 E0h

        // CI-V 缓存：最近一次写入的 A(接收)/B(发射) 逻辑槽频率。
        // 最近写入的 A/B 槽频率记录。00/01 固定映射：00 Selected=A、01 Unselected=B（实测 active 不切槽）。
        private double _civAHz = double.NaN;
        private double _civBHz = double.NaN;

        // 最近一次 PTT 状态：置 true 后若串口异常/软件退出没来得及松键，
        // 电台会一直挂在发射上，所以 Disconnect/Dispose 必须先补一次 TX0。
        private volatile bool _pttOn;

        /// <summary>最近一次错误信息。</summary>
        public string LastError { get; private set; } = "";

        public bool Connected
        {
            get { lock (_lock) { return _sp != null && _sp.IsOpen; } }
        }

        public string Port { get; private set; } = "";
        public int Baud { get; private set; }

        /// <summary>软件侧记着的 PTT 状态（true 表示已键控未松键）。</summary>
        public bool PttOn => _pttOn;

        /// <summary>当前协议。</summary>
        public RadioProtocol Protocol { get { return _proto; } }

        /// <summary>是否 Icom CI-V 协议。</summary>
        private bool IsCiv { get { return _proto == RadioProtocol.IcomCiv; } }

        /// <summary>连接电台（默认 Yaesu 协议）。失败时返回 false 并在 LastError 写明原因。</summary>
        public bool Connect(string port, int baud) => Connect(port, baud, RadioProtocol.Yaesu);

        /// <summary>连接电台，指定协议。失败时返回 false 并在 LastError 写明原因。</summary>
        public bool Connect(string port, int baud, RadioProtocol proto)
        {
            lock (_lock)
            {
                DisconnectInternal();
                _proto = proto;
                _civAHz = double.NaN;
                _civBHz = double.NaN;
                try
                {
                    _sp = new SerialPort(port, baud, Parity.None, 8, StopBits.One)
                    {
                        ReadTimeout = 300,
                        WriteTimeout = 300,
                        Handshake = Handshake.None,
                        // CI-V 串口不经 RTS/DTR 做 PTT；Yaesu 保留握手信号
                        DtrEnable = _proto != RadioProtocol.IcomCiv,
                        RtsEnable = _proto != RadioProtocol.IcomCiv,
                        Encoding = Encoding.ASCII
                    };
                    _sp.Open();
                    Port = port;
                    Baud = baud;
                    LastError = "";
                    if (_proto == RadioProtocol.Yaesu)
                    {
                        // 初始化：AI0 退出 AI 远程控制提示（参照 OmniRig FT-991 驱动 INIT）
                        Send("AI0;");
                    }
                    return true;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    DisconnectInternal();
                    return false;
                }
            }
        }

        /// <summary>设置当前 VFO 频率（Hz）。</summary>
        public bool SetFrequency(double hz)
        {
            lock (_lock)
            {
                if (!Connected) return false;
                if (_proto == RadioProtocol.IcomCiv) return CivSetFrequencyToSlot(hz, true);
                try
                {
                    long f = (long)Math.Round(hz);
                    Send(string.Format(CultureInfo.InvariantCulture, "FA{0:D9};", f));
                    return true;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    return false;
                }
            }
        }

        /// <summary>设置模式。入参：USB/LSB/FM/CW/AM/DIG 等。</summary>
        public bool SetMode(string mode)
        {
            lock (_lock)
            {
                if (!Connected) return false;
                if (_proto == RadioProtocol.IcomCiv) return CivSetModeToSlot(mode, true);
                var code = ModeCode(mode);
                if (code == null) return true; // 未知模式不强制改写
                try
                {
                    Send("MD" + code + ";");
                    return true;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    return false;
                }
            }
        }

        /// <summary>设置 VFO-B 频率（Hz）。Split 下 B 为发射 VFO。</summary>
        public bool SetFrequencyB(double hz)
        {
            lock (_lock)
            {
                if (!Connected) return false;
                if (_proto == RadioProtocol.IcomCiv)
                {
                    // 写 B(发射) 槽：先读 active 焦点，动态选 selected/unselected，发射态焦点在 B 时也写对。
                    return CivSetFrequencyToSlot(hz, false);
                }
                try
                {
                    long f = (long)Math.Round(hz);
                    Send(string.Format(CultureInfo.InvariantCulture, "FB{0:D9};", f));
                    return true;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    return false;
                }
            }
        }

        /// <summary>
        /// 进入/退出 Split。Yaesu（FT-991A 实测）：QS; = 开异频（快速分裂），FT2; = 关异频（发射 VFO 收回 RX 侧），
        /// 读状态用 FT;；ST0/ST1/FT0/FT1 在本机一律回 ?; 不可用。CI-V：0F 11 00/01。
        /// Split 下 A=接收、B=发射；调用方用缓存避免重复切换。
        /// </summary>
        public bool SetSplit(bool on)
        {
            lock (_lock)
            {
                if (!Connected) return false;
                if (_proto == RadioProtocol.IcomCiv) return CivSplit(on);
                try
                {
                    // 先读真实状态：QS 不是 toggle（本机 QS 只负责开），所以不能盲发；
                    // 已是目标值就不动，否则按方向发对应命令，再回读校验、必要时补一次。
                    var cur = ReadSplit();
                    if (cur.HasValue && cur.Value == on) return true;
                    Send(on ? "QS;" : "FT2;");
                    var now = ReadSplit();
                    if (!now.HasValue) return true;          // 读不到只能按已下发处理
                    if (now.Value == on) return true;
                    Send(on ? "QS;" : "FT2;");
                    var again = ReadSplit();
                    return !again.HasValue || again.Value == on;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    return false;
                }
            }
        }

        /// <summary>读取 SPLIT（异频）状态：Yaesu 用 FT;（0=simplex、1=VFO-A TX、2=VFO-B TX）；CI-V 用 0F 读。失败返回 null。</summary>
        public bool? ReadSplit()
        {
            lock (_lock)
            {
                if (!Connected) return null;
                if (_proto == RadioProtocol.IcomCiv)
                {
                    try
                    {
                        var f = CivWriteRead(new byte[] { 0x0F }, 400);
                        if (f == null || f.Length < 2) return null;
                        // 应答帧为 FE FE <控制> <电台> 0F <SPLIT> <5 字节频率>：命令体从第 4 字节起，
                        // SPLIT 位是体里紧跟 0F 的那一个（不能取 f[1]，那是 FE）。
                        if (f.Length >= 6 && f[4] == 0x0F) return f[5] != 0x00;
                        return f[1] != 0x00;
                    }
                    catch (Exception ex) { LastError = ex.Message; return null; }
                }
                try
                {
                    Send("FT;");
                    var resp = ReadReply();
                    if (resp != null && resp.StartsWith("FT") && resp.Length >= 4)
                    {
                        char c = resp[resp.Length - 2];
                        if (c == '0') return false;
                        if (c == '1' || c == '2') return true;
                    }
                    return null;
                }
                catch (Exception ex) { LastError = ex.Message; return null; }
            }
        }

        /// <summary>交换 VFO-A/B（SV;），用于手动在主/次 VFO 间切换。</summary>
        public bool ToggleVfo()
        {
            lock (_lock)
            {
                if (!Connected) return false;
                try
                {
                    Send("SV;");
                    return true;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    return false;
                }
            }
        }

        /// <summary>把 MAIN(VFO-A) 频率复制到 VFO-B（面板 A=B 键）。</summary>
        public bool CopyVfoAB()
        {
            lock (_lock)
            {
                if (!Connected) return false;
                try
                {
                    var f = ReadFrequency();
                    if (!f.HasValue) return false;
                    Send(string.Format(CultureInfo.InvariantCulture, "FB{0:D9};", (long)Math.Round(f.Value)));
                    return true;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    return false;
                }
            }
        }

        /// <summary>天线调谐器开关（AC P3：0 OFF / 1 ON）。</summary>
        public bool SetTunerOn(bool on)
        {
            lock (_lock)
            {
                if (!Connected) return false;
                try
                {
                    Send("AC00" + (on ? "1" : "0") + ";");
                    return true;
                }
                catch (Exception ex) { LastError = ex.Message; return false; }
            }
        }

        /// <summary>启动天线调谐器自动调谐（AC P3=2 Tuning Start）。对应面板 TUNE 长按。</summary>
        public bool StartTuning()
        {
            lock (_lock)
            {
                if (!Connected) return false;
                try
                {
                    Send("AC002;");
                    return true;
                }
                catch (Exception ex) { LastError = ex.Message; return false; }
            }
        }

        /// <summary>读取 RX 频偏（CLAR）开关状态，失败返回 null。</summary>
        public bool? ReadClarifier()
        {
            lock (_lock)
            {
                if (!Connected) return null;
                if (IsCiv) return null; // CI-V 无对等频偏指令
                try
                {
                    Send("RT;");
                    var resp = ReadReply();
                    if (resp != null && resp.StartsWith("RT") && resp.Length >= 4) return resp[2] == '1';
                    return null;
                }
                catch (Exception ex) { LastError = ex.Message; return null; }
            }
        }

        /// <summary>翻转 RX 频偏（CLAR）开关；返回翻转后状态，读取失败返回 null。</summary>
        public bool? ToggleClarifier()
        {
            lock (_lock)
            {
                var cur = ReadClarifier();
                if (cur == null) return null;
                bool on = !cur.Value;
                try
                {
                    Send("RT0" + (on ? "1" : "0") + ";");
                    return on;
                }
                catch (Exception ex) { LastError = ex.Message; return null; }
            }
        }

        /// <summary>VFO ⇄ 记忆频道切换（VM;）。</summary>
        public bool VfoMemoryToggle()
        {
            lock (_lock)
            {
                if (!Connected) return false;
                try { Send("VM;"); return true; }
                catch (Exception ex) { LastError = ex.Message; return false; }
            }
        }

        /// <summary>波段向上步进（BU;）。</summary>
        public bool BandUp()
        {
            lock (_lock)
            {
                if (!Connected) return false;
                try { Send("BU;"); return true; }
                catch (Exception ex) { LastError = ex.Message; return false; }
            }
        }

        /// <summary>波段向下步进（BD;）。</summary>
        public bool BandDown()
        {
            lock (_lock)
            {
                if (!Connected) return false;
                try { Send("BD;"); return true; }
                catch (Exception ex) { LastError = ex.Message; return false; }
            }
        }

        /// <summary>调取 QMB 快存频道（QR;）。</summary>
        public bool QmbRecall()
        {
            lock (_lock)
            {
                if (!Connected) return false;
                try { Send("QR;"); return true; }
                catch (Exception ex) { LastError = ex.Message; return false; }
            }
        }

        /// <summary>存入 QMB 快存频道（QI;）。</summary>
        public bool QmbStore()
        {
            lock (_lock)
            {
                if (!Connected) return false;
                try { Send("QI;"); return true; }
                catch (Exception ex) { LastError = ex.Message; return false; }
            }
        }

        /// <summary>
        /// 发射键控（PTT）。八重洲发 TX1;/TX0; 并用 TX; 回读确认；Icom CI-V 用 1C 01/00。
        /// SSTV 发射必须由软硬件一起真正进发射态，不能只放音频。
        /// </summary>
        public bool SetPtt(bool on)
        {
            lock (_lock)
            {
                if (!Connected) return false;
                try
                {
                    if (_proto == RadioProtocol.IcomCiv)
                    {
                        // IC-705 的发射开关是「1C 00 00/01」（带子命令 00）：
                        // 直接发 1C 01 会被电台回 FA（NG），实测无效。
                        var body = new byte[] { 0x1C, 0x00, (byte)(on ? 0x01 : 0x00) };
                        for (int i = 0; i < 4; i++)
                        {
                            var r = CivProbeRaw(body, 600);
                            if (CivIsOk(r) == true) { _pttOn = on; return true; }
                            System.Threading.Thread.Sleep(120);
                        }
                        return false;
                    }

                    for (int i = 0; i < 4; i++)
                    {
                        Send(on ? "TX1;" : "TX0;");
                        System.Threading.Thread.Sleep(160);
                        Send("TX;");
                        var resp = ReadReply();
                        if (resp != null && resp.StartsWith("TX") && resp.Length >= 3 && (resp[2] == '1') == on)
                        {
                            _pttOn = on;
                            return true;
                        }
                    }
                    return false;
                }
                catch (Exception ex) { LastError = ex.Message; return false; }
            }
        }

        /// <summary>Split 下按住监听发射频率（TS P1：0 OFF / 1 ON）。</summary>
        public bool SetTxw(bool on)
        {
            lock (_lock)
            {
                if (!Connected) return false;
                try
                {
                    Send("TS0" + (on ? "1" : "0") + ";");
                    return true;
                }
                catch (Exception ex) { LastError = ex.Message; return false; }
            }
        }

        /// <summary>
        /// 切换表计（MS P1：0 COMP / 1 ALC / 2 PO / 3 SWR / 4 ID / 5 VDD）。
        /// </summary>
        public bool SetMeter(int idx)
        {
            lock (_lock)
            {
                if (!Connected) return false;
                idx = Math.Max(0, Math.Min(5, idx));
                try { Send("MS0" + idx + ";"); return true; }
                catch (Exception ex) { LastError = ex.Message; return false; }
            }
        }

        /// <summary>设置发射功率百分比（PC P1：5–100%，越界自动钳制）。</summary>
        public bool SetPowerPercent(int pct)
        {
            lock (_lock)
            {
                if (!Connected) return false;
                pct = Math.Max(5, Math.Min(100, pct));
                try
                {
                    Send("PC" + pct.ToString("000", CultureInfo.InvariantCulture) + ";");
                    return true;
                }
                catch (Exception ex) { LastError = ex.Message; return false; }
            }
        }

        /// <summary>设置麦增益（MG P1：0–100，越界自动钳制）。</summary>
        public bool SetMicGain(int v)
        {
            lock (_lock)
            {
                if (!Connected) return false;
                v = Math.Max(0, Math.Min(100, v));
                try
                {
                    Send("MG" + v.ToString("000", CultureInfo.InvariantCulture) + ";");
                    return true;
                }
                catch (Exception ex) { LastError = ex.Message; return false; }
            }
        }

        /// <summary>扫描开关（SC P1：0 OFF / 1 UP / 2 DOWN）。</summary>
        public bool SetScan(int mode)
        {
            lock (_lock)
            {
                if (!Connected) return false;
                mode = Math.Max(0, Math.Min(2, mode));
                try { Send("SC0" + mode + ";"); return true; }
                catch (Exception ex) { LastError = ex.Message; return false; }
            }
        }

        /// <summary>CW SPOT 亮点开关（CS P1：0 OFF / 1 ON）。注意：面板 C.S 实物为自定义键，CAT 表 CS 为 CW SPOT。</summary>
        public bool SetCwSpot(bool on)
        {
            lock (_lock)
            {
                if (!Connected) return false;
                try
                {
                    Send("CS0" + (on ? "1" : "0") + ";");
                    return true;
                }
                catch (Exception ex) { LastError = ex.Message; return false; }
            }
        }

        /// <summary>当前 VFO-A 频率与数据存入记忆频道（AM;）。对应面板 A·M 键。</summary>
        public bool StoreMemoryChannel()
        {
            lock (_lock)
            {
                if (!Connected) return false;
                try { Send("AM;"); return true; }
                catch (Exception ex) { LastError = ex.Message; return false; }
            }
        }

        /// <summary>
        /// 设置发射亚音（仅发射 ENC）。入参为 CTCSS Hz 字符串；为空/0 或识别不到编号时关闭亚音。
        /// 流程：CN 写音调编号（P1=0 固定, P2=0 CTCSS），CT P2=2 仅发射亚音。
        /// </summary>
        public bool SetCtcssEnc(string ctcssHz)
        {
            lock (_lock)
            {
                if (!Connected) return false;
                if (IsCiv) return CivSetCtcssEnc(ctcssHz);
                try
                {
                    if (string.IsNullOrWhiteSpace(ctcssHz)
                        || !double.TryParse(ctcssHz.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var hz)
                        || hz <= 0)
                    {
                        Send("CT00;"); // 关闭 CTCSS
                        return true;
                    }

                    int idx = CtcssIndex(hz);
                    if (idx < 0)
                    {
                        Send("CT00;"); // 识别不到的亚音频率，关闭而非乱设
                        return true;
                    }
                    Send(string.Format(CultureInfo.InvariantCulture, "CN00{0:000};", idx));
                    Send("CT02;"); // P1=0 固定, P2=2 CTCSS ENC（仅发射）
                    return true;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    return false;
                }
            }
        }

        /// <summary>
        /// 设置接收解亚音（电台接收端 CTCSS 解码 / 静噪）。入参为 CTCSS Hz 字符串；为空/0 或识别不到编号时关闭。
        /// Yaesu：CT01（ENC/DEC，手册无纯 DEC 选项）；CI-V：1B 01 写音调频率，16 43 开/关 Tone squelch。
        /// </summary>
        public bool SetCtcssDec(string ctcssHz)
        {
            lock (_lock)
            {
                if (!Connected) return false;
                if (IsCiv) return CivSetCtcssDec(ctcssHz);
                try
                {
                    if (string.IsNullOrWhiteSpace(ctcssHz)
                        || !double.TryParse(ctcssHz.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var hz)
                        || hz <= 0)
                    {
                        Send("CT00;"); // 关闭 CTCSS
                        return true;
                    }

                    int idx = CtcssIndex(hz);
                    if (idx < 0)
                    {
                        Send("CT00;"); // 识别不到的亚音频率，关闭而非乱设
                        return true;
                    }
                    Send(string.Format(CultureInfo.InvariantCulture, "CN00{0:000};", idx));
                    Send("CT01;"); // P1=0 固定, P2=1 CTCSS ENC/DEC（解码）
                    return true;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    return false;
                }
            }
        }
        /// 非 CI-V（Yaesu）MD 只作用于 MAIN(RX)，故先 SV 交换把 B 切到 MAIN，写模式后再 SV 换回。
        /// </summary>
        public bool SetModeB(string mode)
        {
            lock (_lock)
            {
                if (!Connected) return false;
                if (_proto == RadioProtocol.IcomCiv)
                {
                    return CivSetModeToSlot(mode, false);
                }
                var code = ModeCode(mode);
                if (code == null) return true; // 未知模式不强制改写
                try
                {
                    Send("SV;");
                    Send("MD" + code + ";");
                    Send("SV;");
                    return true;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    return false;
                }
            }
        }

        /// <summary>读取 S 表（SM0;，P1=0 固定），返回 0–255 归一化强度；未连接/读取失败返回 null。应答格式 SM0xxx;（P2 三位 000–255）。注意：FT-991A 命令必须带固定参数 0，发 SM; 会回 ?;。</summary>
        public int? ReadSMeter()
        {
            lock (_lock)
            {
                if (!Connected) return null;
                if (_proto == RadioProtocol.IcomCiv) return CivReadSMeter();
                try
                {
                    Send("SM0;");
                    var resp = ReadReply();
                    if (resp == null || !resp.StartsWith("SM")) return null;
                    // 提取应答中全部数字，取末三位作为 P2（000–255）
                    var sb = new StringBuilder();
                    foreach (var ch in resp) if (char.IsDigit(ch)) sb.Append(ch);
                    var digits = sb.ToString();
                    if (digits.Length >= 3 && int.TryParse(digits.Substring(digits.Length - 3), out var v))
                        return Math.Max(0, Math.Min(255, v));
                    return null;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    return null;
                }
            }
        }

        /// <summary>读取面板 LOCK 状态（LK;），0 未锁 / 1 锁定；失败返回 null。</summary>
        public bool? ReadLock()
        {
            lock (_lock)
            {
                if (!Connected) return null;
                if (IsCiv) return null; // CI-V 无对等 Lock 指令
                try
                {
                    Send("LK;");
                    var resp = ReadReply();
                    if (resp != null && resp.StartsWith("LK") && resp.Length >= 4)
                        return resp[2] == '1';
                    return null;
                }
                catch (Exception ex) { LastError = ex.Message; return null; }
            }
        }

        /// <summary>
        /// 读取 RI（RADIO INFORMATION）指定状态位。P1：0 HI-SWR, 3 REC, 4 PLAY, 5 VFO-A TX, 6 VFO-B TX, 7 VFO-A RX；返回 0/1，失败或该固件不支持返回 null。
        /// </summary>
        public int? ReadRi(int p1)
        {
            lock (_lock)
            {
                if (!Connected) return null;
                if (IsCiv) return null; // CI-V 无对等 RI 信息位
                try
                {
                    Send(string.Format("RI{0};", p1));
                    var resp = ReadReply();
                    if (resp != null && resp.StartsWith("RI") && resp.Length >= 4)
                        return resp[3] == '1' ? 1 : 0;
                    return null;
                }
                catch (Exception ex) { LastError = ex.Message; return null; }
            }
        }

        /// <summary>
        /// 读取 RM（READ METER）表计值，归一化 0~1。P1：1 S, 3 COMP, 4 ALC, 5 PO, 6 SWR, 7 ID, 8 VDD（0/2 跟随面板 METER 选择）；失败返回 null。应答 RM P1 P2P2P2，P2 000–255。
        /// </summary>
        public float? ReadMeterValue(int p1)
        {
            lock (_lock)
            {
                if (!Connected) return null;
                if (IsCiv)
                {
                    // CI-V 只有 15 11（发射功率表）已实测可用，其余表计未验证
                    return p1 == 2 ? CivReadMeter(0x11) : null;
                }
                try
                {
                    Send(string.Format("RM{0};", p1));
                    var resp = ReadReply();
                    if (resp == null || !resp.StartsWith("RM")) return null;
                    var sb = new StringBuilder();
                    foreach (var ch in resp) if (char.IsDigit(ch)) sb.Append(ch);
                    var digits = sb.ToString();
                    if (digits.Length >= 3 && int.TryParse(digits.Substring(digits.Length - 3), out var v))
                        return Math.Max(0f, Math.Min(1f, v / 255f));
                    return null;
                }
                catch (Exception ex) { LastError = ex.Message; return null; }
            }
        }

        /// <summary>读取发射功率百分比（PC;，005–100），失败返回 null。</summary>
        public int? ReadPowerPercent()
        {
            lock (_lock)
            {
                if (!Connected) return null;
                if (IsCiv) return null; // CI-V 未实现发射功率读取
                try
                {
                    Send("PC;");
                    var resp = ReadReply();
                    if (resp != null && resp.StartsWith("PC") && resp.Length >= 6)
                    {
                        var sb = new StringBuilder();
                        foreach (var ch in resp) if (char.IsDigit(ch)) sb.Append(ch);
                        if (int.TryParse(sb.ToString(), out var v)) return Math.Max(5, Math.Min(100, v));
                    }
                    return null;
                }
                catch (Exception ex) { LastError = ex.Message; return null; }
            }
        }

        /// <summary>读取麦增益（MG;，000–100），失败返回 null。</summary>
        public int? ReadMicGain()
        {
            lock (_lock)
            {
                if (!Connected) return null;
                if (IsCiv) return null; // CI-V 未实现麦增益读取
                try
                {
                    Send("MG;");
                    var resp = ReadReply();
                    if (resp != null && resp.StartsWith("MG") && resp.Length >= 6)
                    {
                        var sb = new StringBuilder();
                        foreach (var ch in resp) if (char.IsDigit(ch)) sb.Append(ch);
                        if (int.TryParse(sb.ToString(), out var v)) return Math.Max(0, Math.Min(100, v));
                    }
                    return null;
                }
                catch (Exception ex) { LastError = ex.Message; return null; }
            }
        }

        /// <summary>读取 RF GAIN（RG0;，000–255 归一化 0~1），失败返回 null。</summary>
        public float? ReadRfGain()
        {
            lock (_lock)
            {
                if (!Connected) return null;
                if (IsCiv) return null; // CI-V 未实现 RF 增益读取
                try
                {
                    Send("RG0;");
                    var resp = ReadReply();
                    if (resp == null || !resp.StartsWith("RG")) return null;
                    var sb = new StringBuilder();
                    foreach (var ch in resp) if (char.IsDigit(ch)) sb.Append(ch);
                    var digits = sb.ToString();
                    if (digits.Length >= 3 && int.TryParse(digits.Substring(digits.Length - 3), out var v))
                        return Math.Max(0f, Math.Min(1f, v / 255f));
                    return null;
                }
                catch (Exception ex) { LastError = ex.Message; return null; }
            }
        }

        /// <summary>读取 AF GAIN（AG0;，000–255 归一化 0~1），失败返回 null。</summary>
        public float? ReadAfGain()
        {
            lock (_lock)
            {
                if (!Connected) return null;
                if (IsCiv) return null; // CI-V 未实现 AF 增益读取
                try
                {
                    Send("AG0;");
                    var resp = ReadReply();
                    if (resp == null || !resp.StartsWith("AG")) return null;
                    var sb = new StringBuilder();
                    foreach (var ch in resp) if (char.IsDigit(ch)) sb.Append(ch);
                    var digits = sb.ToString();
                    if (digits.Length >= 3 && int.TryParse(digits.Substring(digits.Length - 3), out var v))
                        return Math.Max(0f, Math.Min(1f, v / 255f));
                    return null;
                }
                catch (Exception ex) { LastError = ex.Message; return null; }
            }
        }

        /// <summary>读取静噪电平（SQ0;，P2 000–100 归一化 0~1），失败返回 null。读命令必须带 P1=0，裸 SQ; 回 ?;。</summary>
        public float? ReadSquelch()
        {
            lock (_lock)
            {
                if (!Connected) return null;
                if (IsCiv) return null; // CI-V 未实现静噪读取
                try
                {
                    Send("SQ0;");
                    var resp = ReadReply();
                    if (resp == null || !resp.StartsWith("SQ")) return null;
                    var sb = new StringBuilder();
                    foreach (var ch in resp) if (char.IsDigit(ch)) sb.Append(ch);
                    var digits = sb.ToString();
                    if (digits.Length >= 3 && int.TryParse(digits.Substring(digits.Length - 3), out var v))
                        return Math.Max(0f, Math.Min(1f, v / 100f));
                    return null;
                }
                catch (Exception ex) { LastError = ex.Message; return null; }
            }
        }

        /// <summary>读取天线调谐器状态（AC00;，P3：0 OFF / 1 ON / 2 Tuning）。ON 或 Tuning 均视为启用；失败返回 null。</summary>
        public bool? ReadTuner()
        {
            lock (_lock)
            {
                if (!Connected) return null;
                if (IsCiv) return null; // CI-V 未实现调谐器读取
                try
                {
                    Send("AC00;");
                    var resp = ReadReply();
                    if (resp != null && resp.StartsWith("AC") && resp.Length >= 5)
                        return resp[resp.Length - 2] == '1' || resp[resp.Length - 2] == '2';
                    return null;
                }
                catch (Exception ex) { LastError = ex.Message; return null; }
            }
        }

        /// <summary>读取前置放大状态（PA0;，P2：0=IPO / 1=AMP1 / 2=AMP2），返回 0/1/2；失败返回 null。</summary>
        public int? ReadPreAmp()
        {
            lock (_lock)
            {
                if (!Connected) return null;
                if (IsCiv) return null; // CI-V 未实现前置放大读取
                try
                {
                    Send("PA0;");
                    var resp = ReadReply();
                    if (resp != null && resp.StartsWith("PA") && resp.Length >= 5)
                    {
                        var d = resp[resp.Length - 2];
                        if (d >= '0' && d <= '2') return d - '0';
                    }
                    return null;
                }
                catch (Exception ex) { LastError = ex.Message; return null; }
            }
        }

        /// <summary>读取 RF 衰减器状态（RA0;，P2：0 OFF / 1 ON）；部分固件回 ?;，失败返回 null。</summary>
        public bool? ReadAttenuator()
        {
            lock (_lock)
            {
                if (!Connected) return null;
                if (IsCiv) return null; // CI-V 未实现衰减器读取
                try
                {
                    Send("RA0;");
                    var resp = ReadReply();
                    if (resp != null && resp.StartsWith("RA") && resp.Length >= 5)
                        return resp[resp.Length - 2] == '1';
                    return null;
                }
                catch (Exception ex) { LastError = ex.Message; return null; }
            }
        }

        /// <summary>读取 VOX 开关（VX;，0 OFF / 1 ON；对应屏上 D.VOX 图标）；失败返回 null。</summary>
        public bool? ReadVox()
        {
            lock (_lock)
            {
                if (!Connected) return null;
                if (IsCiv) return null; // CI-V 未实现 VOX 读取
                try
                {
                    Send("VX;");
                    var resp = ReadReply();
                    if (resp != null && resp.StartsWith("VX") && resp.Length >= 4)
                        return resp[resp.Length - 2] == '1';
                    return null;
                }
                catch (Exception ex) { LastError = ex.Message; return null; }
            }
        }

        /// <summary>读取 MAIN(VFO-A) 模式，返回 USB/LSB/CW/FM/AM/DIG 等显示名，失败返回 null。读命令必须带 P1=0（MD0;），裸 MD; 电台回 ?;。</summary>
        public string ReadMode()
        {
            lock (_lock)
            {
                if (!Connected) return null;
                if (_proto == RadioProtocol.IcomCiv) return CivReadMode();
                try
                {
                    Send("MD0;");
                    var resp = ReadReply();
                    if (resp != null && resp.StartsWith("MD") && resp.Length >= 5)
                        return ModeName(resp.Substring(2, 2));
                    return null;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    return null;
                }
            }
        }

        /// <summary>
        /// 读取 VFO-B 模式。MD 只作用于 MAIN，故先 SV 交换把 B 切到 MAIN，读回后再 SV 换回；
        /// 该交换路径需真机复核。失败返回 null。
        /// </summary>
        public string ReadModeB()
        {
            lock (_lock)
            {
                if (!Connected) return null;
                if (_proto == RadioProtocol.IcomCiv)
                {
                    if (!CivSelectVfo(1)) return null;
                    string bMode;
                    try { bMode = CivReadMode(); } finally { CivSelectVfo(0); }
                    return bMode;
                }
                string name = null;
                try
                {
                    Send("SV;");
                    Send("MD0;");
                    var resp = ReadReply();
                    if (resp != null && resp.StartsWith("MD") && resp.Length >= 4)
                        name = ModeName(resp.Substring(2, 2));
                    return name;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    return null;
                }
                finally
                {
                    try { Send("SV;"); } catch { }
                }
            }
        }

        /// <summary>读取当前 VFO 频率（Hz），失败返回 null。</summary>
        public double? ReadFrequency()
        {
            lock (_lock)
            {
                if (!Connected) return null;
                if (_proto == RadioProtocol.IcomCiv) return CivReadFrequency();
                try
                {
                    Send("FA;");
                    var resp = ReadReply();
                    if (resp != null && resp.StartsWith("FA") && resp.Length >= 11)
                    {
                        var digits = resp.Substring(2, 9);
                        if (long.TryParse(digits, out var hz)) return hz;
                    }
                    return null;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    return null;
                }
            }
        }

        /// <summary>读取 VFO-B（发射 VFO）频率（Hz），失败返回 null。</summary>
        public double? ReadFrequencyB()
        {
            lock (_lock)
            {
                if (!Connected) return null;
                if (_proto == RadioProtocol.IcomCiv)
                {
                    if (!CivSelectVfo(1)) return null;
                    double? f;
                    try { f = CivReadFrequency(); } finally { CivSelectVfo(0); }
                    return f;
                }
                try
                {
                    Send("FB;");
                    var resp = ReadReply();
                    if (resp != null && resp.StartsWith("FB") && resp.Length >= 11)
                    {
                        var digits = resp.Substring(2, 9);
                        if (long.TryParse(digits, out var hz)) return hz;
                    }
                    return null;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    return null;
                }
            }
        }

        /// <summary>Yaesu CTCSS 音调表：编号 000-049 对应 Hz（手册 Table 1）。</summary>
        private static readonly double[] CtcssTable =
        {
            67.0, 69.3, 71.9, 74.4, 77.0, 79.7, 82.5, 85.4, 88.5, 91.5,
            94.8, 97.4, 100.0, 103.5, 107.2, 110.9, 114.8, 118.8, 123.0, 127.3,
            131.8, 136.5, 141.3, 146.2, 151.4, 156.7, 159.8, 162.2, 165.5, 167.9,
            171.3, 173.8, 177.3, 179.9, 183.5, 186.2, 189.9, 192.8, 196.6, 199.5,
            203.5, 206.5, 210.7, 218.1, 225.7, 229.1, 233.6, 241.8, 250.3, 254.1
        };

        /// <summary>Hz 就近匹配 CTCSS 编号，容差 0.25 Hz；匹配不到返回 -1。</summary>
        private static int CtcssIndex(double hz)
        {
            int best = -1; double bestDiff = 0.25;
            for (int i = 0; i < CtcssTable.Length; i++)
            {
                double d = Math.Abs(CtcssTable[i] - hz);
                if (d < bestDiff) { bestDiff = d; best = i; }
            }
            return best;
        }

        /// <summary>Yaesu MD 模式码：01 LSB, 02 USB, 03 CW, 04 FM, 05 AM, 06 DIG-L, 09 DIG-U。</summary>
        private static string ModeCode(string mode)
        {
            switch ((mode ?? "").Trim().ToUpperInvariant())
            {
                case "LSB": return "01";
                case "USB": return "02";
                case "CW": return "03";
                case "FM": return "04";
                case "AM": return "05";
                case "DIG":
                case "DIGL": return "06";
                case "DIGU": return "09";
                case "DATA-FM":
                case "DATAFM": return "0A";
                default: return null;
            }
        }

        /// <summary>Yaesu MD 模式码反查为显示名；无法识别返回 null。</summary>
        private static string ModeName(string code)
        {
            switch ((code ?? "").Trim())
            {
                case "01": return "LSB";
                case "02": return "USB";
                case "03": return "CW";
                case "04": return "FM";
                case "05": return "AM";
                case "06": case "09": return "DIG";
                case "0A": return "DATA-FM";
                default: return null;
            }
        }

        // ==================== Icom CI-V 二进制协议（IC-705 等） ====================
        // 帧：FE FE [电台地址] [控制器地址] [指令] [参数…] FD；OK=FB，NG=FA。
        // IC-705 默认电台地址 A4h，控制器 E0h。

        private byte[] CivFrame(params byte[] body)
        {
            var f = new List<byte> { 0xFE, 0xFE, _rigAddr, CtlAddr };
            if (body != null && body.Length > 0) f.AddRange(body);
            f.Add(0xFD);
            return f.ToArray();
        }

        /// <summary>写一帧 CI-V 并读取应答帧（去前缀/地址/FD 后的原始字节）；超时返回 null。</summary>
        private byte[] CivWriteRead(byte[] body, int timeoutMs = 300)
        {
            if (_sp == null || !_sp.IsOpen) throw new InvalidOperationException("电台未连接");
            try { _sp.DiscardInBuffer(); } catch { }
            var frame = CivFrame(body);
            _sp.Write(frame, 0, frame.Length);
            var resp = CivReadFrame(body, timeoutMs);
            LogCiv(body, resp);
            return resp;

        }

        /// <summary>探针用：裸发 CI-V body 并取回应答帧（仅诊断/测试程序调用）。</summary>
        public byte[] CivProbeRaw(byte[] body, int timeoutMs = 300)
        {
            lock (_lock) { return CivWriteRead(body, timeoutMs); }
        }

        /// <summary>探针用：Hz 打包 BCD（暴露给测试程序组帧）。</summary>
        public static byte[] ProbeHzToBcd(double hz) => HzToBcd(hz);

        /// <summary>CI-V 发帧诊断日志
        private static void LogCiv(byte[] body, byte[] resp = null)
        {
            try
            {
                var hex = BitConverter.ToString(body ?? Array.Empty<byte>()).Replace("-", " ");
                string rx = "";
                if (resp != null && resp.Length >= 5)
                    rx = "  resp=" + BitConverter.ToString(resp).Replace("-", " ");
                else if (resp == null) rx = "  resp=null";
                var p = Path.Combine(Path.GetTempPath(), "SatControl_radio.log");
                File.AppendAllText(p, DateTime.Now.ToString("HH:mm:ss.fff") + "  CI-V " + hex + rx + Environment.NewLine);
            }
            catch { }
        }

        /// <summary>读至收到完整 Echo+应答帧；Echo Back 会回显所发帧，需拆分并挑出电台→控制器的应答帧。按命令号匹配，避免挑到上一条命令残留帧。</summary>
        private byte[] CivReadFrame(byte[] body, int timeoutMs)
        {
            var bytes = new List<byte>();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            bool gotFirst = false;
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                int b;
                try { b = _sp.ReadByte(); } catch { break; }
                if (b < 0) continue;
                bytes.Add((byte)b);
                if (b == 0xFD)
                {
                    if (gotFirst) break; // 第二帧 FD：应答帧到齐
                    gotFirst = true;
                    // Echo 之后给应答帧一点到达时间，随后继续读到第二个 FD 或超时
                    var wait = System.Diagnostics.Stopwatch.StartNew();
                    while (wait.ElapsedMilliseconds < 60) { }
                }
            }
            if (bytes.Count == 0) return null;

            // 按 FE FE 起点拆分所有 ... FD 帧（FD 不计入帧体）
            var frames = new List<byte[]>();
            for (int i = 0; i < bytes.Count; i++)
            {
                if (bytes[i] == 0xFE && i + 1 < bytes.Count && bytes[i + 1] == 0xFE)
                {
                    int j = i;
                    while (j < bytes.Count && bytes[j] != 0xFD) j++;
                    if (j < bytes.Count)
                    {
                        frames.Add(bytes.GetRange(i, j - i).ToArray());
                        i = j;
                    }
                }
            }
            if (frames.Count == 0) return null;

            // 命令号：读类(03/15/26 读)应答帧体首字节=命令号；写类应答首字节=FB/FA。
            byte cmd = body != null && body.Length > 0 ? body[0] : (byte)0;
            bool isRead = cmd == 0x03 || cmd == 0x15 || cmd == 0x26;
            bool MatchCmd(byte[] fr)
            {
                if (fr.Length < 5) return false;
                if (fr[2] != CtlAddr || fr[3] != _rigAddr) return false;
                return isRead ? fr[4] == cmd : fr[4] == 0xFB || fr[4] == 0xFA;
            }

            byte[] picked = null;
            for (int k = frames.Count - 1; k >= 0; k--)
                if (MatchCmd(frames[k])) { picked = frames[k]; break; }
            if (picked == null) // 命令号没对上，兜底再挑 E0/A4 地址帧
            {
                for (int k = frames.Count - 1; k >= 0; k--)
                {
                    var fr = frames[k];
                    if (fr.Length >= 4 && fr[2] == CtlAddr && fr[3] == _rigAddr) { picked = fr; break; }
                }
            }
            picked ??= frames[frames.Count - 1];
            try { _sp.DiscardInBuffer(); } catch { } // 丢弃本命令之后串入的残留字节，避免污染下一条
            return picked;
        }

        /// <summary>FB=OK / FA=NG；数据应答返回 null。</summary>
        private static bool? CivIsOk(byte[] frame)
        {
            if (frame == null || frame.Length < 5) return null;
            switch (frame[4])
            {
                case 0xFB: return true;
                case 0xFA: return false;
                default: return null;
            }
        }

        /// <summary>5 字节 BCD（低位在前）解析为 Hz。</summary>
        private static double BcdToHz(byte[] b)
        {
            if (b == null || b.Length < 5) return 0;
            double hz = 0;
            double[] mult = { 1, 10, 100, 1000, 10000, 100000, 1000000, 10000000, 100000000, 1000000000 };
            for (int i = 0; i < 5; i++)
            {
                hz += (b[i] & 0x0F) * mult[i * 2];
                hz += ((b[i] >> 4) & 0x0F) * mult[i * 2 + 1];
            }
            return hz;
        }

        /// <summary>Hz 打包为 5 字节 BCD（低位在前）。</summary>
        private static byte[] HzToBcd(double hz)
        {
            long v = (long)Math.Round(hz);
            var d = new int[10];
            for (int i = 0; i < 10; i++) { d[i] = (int)(v % 10); v /= 10; }
            var b = new byte[5];
            for (int i = 0; i < 5; i++) b[i] = (byte)((d[i * 2 + 1] << 4) | d[i * 2]);
            return b;
        }

        private double? CivReadFrequency()
        {
            try
            {
                var f = CivWriteRead(new byte[] { 0x03 });
                if (f == null || f.Length < 10) return null;
                var b = new byte[5];
                Array.Copy(f, 5, b, 0, 5);
                return BcdToHz(b);
            }
            catch (Exception ex) { LastError = ex.Message; return null; }
        }

        /// <summary>
        /// 写频率到指定逻辑槽。targetIsA=true 写 A(Selected)，false 写 B(Unselected)。
        /// 探针实测：空闲与按住 PTT 发射态，03 读回的 active 始终是 A，焦点不切 B；
        /// 故 00/01 用固定映射（00=Selected=A，01=Unselected=B），不再读 03 猜焦点——
        /// 一旦读到拆帧/残留带到的对面槽单帧，动态映射会把两槽对调写反，造成屏幕横跳。
        /// </summary>
        private bool CivSetFrequencyToSlot(double hz, bool targetIsA)
        {
            byte sel = targetIsA ? (byte)0x00 : (byte)0x01; // 00 Selected=A / 01 Unselected=B
            try
            {
                var body = new List<byte> { 0x25, sel };
                body.AddRange(HzToBcd(hz));
                var ok = CivIsOk(CivWriteRead(body.ToArray()));
                if (ok != false) { if (targetIsA) _civAHz = hz; else _civBHz = hz; }
                return ok != false;
            }
            catch (Exception ex) { LastError = ex.Message; return false; }
        }

        /// <summary>写模式/滤波到指定逻辑槽（targetIsA=A Selected，false=B Unselected），固定映射 26 00/01。</summary>
        private bool CivSetModeToSlot(string mode, bool targetIsA)
        {
            var pair = CivModePair(mode);
            if (pair == null) return true; // 未知模式不强制改写
            byte sel = targetIsA ? (byte)0x00 : (byte)0x01;
            try
            {
                var ok = CivIsOk(CivWriteRead(new byte[]
                    // 26 sel=00 Selected / 01 Unselected；末字节 01=FIL1(BW15K)
                    { 0x26, sel, pair.Value.code, pair.Value.data, 0x01 }));
                return ok != false;
            }
            catch (Exception ex) { LastError = ex.Message; return false; }
        }

        private bool CivSetFrequency(double hz)
        {
            try
            {
                var body = new List<byte> { 0x05 };
                body.AddRange(HzToBcd(hz));
                var ok = CivIsOk(CivWriteRead(body.ToArray()));
                return ok != false;
            }
            catch (Exception ex) { LastError = ex.Message; return false; }
        }

        /// <summary>命令 25：直接写未选中 VFO（Split 下即 B）频率，不切换当前显示 VFO。</summary>
        private bool CivSetUnselectedFrequency(double hz)
        {
            try
            {
                var body = new List<byte> { 0x25, 0x01 }; // 01=Unselected VFO
                body.AddRange(HzToBcd(hz));
                var ok = CivIsOk(CivWriteRead(body.ToArray()));
                return ok != false;
            }
            catch (Exception ex) { LastError = ex.Message; return false; }
        }

        private bool CivSelectVfo(int vfo) // 0=VFO-A, 1=VFO-B
        {
            try
            {
                var ok = CivIsOk(CivWriteRead(new byte[] { 0x07, (byte)vfo }));
                return ok != false;
            }
            catch (Exception ex) { LastError = ex.Message; return false; }
        }

        private bool CivSplit(bool on)
        {
            try
            {
                // 0F 01=Set Split ON, 0F 00=Set Split OFF（IC-705 命令表；11/12 为 DUP-/+，勿混用）
                var cur = ReadSplit();
                if (cur.HasValue && cur.Value == on) return true;
                var ok = CivIsOk(CivWriteRead(new byte[] { 0x0F, on ? (byte)0x01 : (byte)0x00 }));
                if (ok == false) return false;
                var now = ReadSplit();
                if (!now.HasValue || now.Value == on) return true;
                CivWriteRead(new byte[] { 0x0F, on ? (byte)0x01 : (byte)0x00 });   // 再写一次兜底
                var again = ReadSplit();
                return !again.HasValue || again.Value == on;
            }
            catch (Exception ex) { LastError = ex.Message; return false; }
        }

        /// <summary>CI-V 发射亚音（CTCSS ENC）：1B 00 写音调频率，16 42 01 开 Repeater tone / 00 关。</summary>
        private bool CivSetCtcssEnc(string ctcssHz)
        {
            try
            {
                double hz = 0;
                bool off = string.IsNullOrWhiteSpace(ctcssHz)
                    || !double.TryParse(ctcssHz.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out hz)
                    || hz <= 0;
                if (off)
                {
                    CivWriteRead(new byte[] { 0x16, 0x42, 0x00 }); // 关 Repeater tone
                    return true;
                }
                int idx = CtcssIndex(hz);
                if (idx < 0)
                {
                    CivWriteRead(new byte[] { 0x16, 0x42, 0x00 }); // 识别不到频率，关闭而非乱设
                    return true;
                }
                double tone = CtcssTable[idx];
                // 3 字节 BCD：字节1=00；字节2 高半=100Hz 低半=10Hz；字节3 高半=1Hz 低半=0.1Hz
                int v = (int)Math.Round(tone * 10); // 0.1 Hz 单位
                int d01 = v % 10;            // 0.1 Hz
                int d1 = (v / 10) % 10;      // 1 Hz
                int d10 = (v / 100) % 10;    // 10 Hz
                int d100 = (v / 1000) % 10;  // 100 Hz
                byte b2 = (byte)((d100 << 4) | d10);
                byte b3 = (byte)((d1 << 4) | d01);
                CivWriteRead(new byte[] { 0x1B, 0x00, 0x00, b2, b3 });
                CivWriteRead(new byte[] { 0x16, 0x42, 0x01 }); // Repeater tone 发射亚音编码
                return true;
            }
            catch (Exception ex) { LastError = ex.Message; return false; }
        }

        /// <summary>CI-V 接收解亚音（CTCSS Tone squelch）：1B 01 写音调频率，16 43 01 开 / 00 关。</summary>
        private bool CivSetCtcssDec(string ctcssHz)
        {
            try
            {
                double hz = 0;
                bool off = string.IsNullOrWhiteSpace(ctcssHz)
                    || !double.TryParse(ctcssHz.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out hz)
                    || hz <= 0;
                if (off)
                {
                    CivWriteRead(new byte[] { 0x16, 0x43, 0x00 }); // 关 Tone squelch
                    return true;
                }
                int idx = CtcssIndex(hz);
                if (idx < 0)
                {
                    CivWriteRead(new byte[] { 0x16, 0x43, 0x00 }); // 识别不到频率，关闭而非乱设
                    return true;
                }
                double tone = CtcssTable[idx];
                int v = (int)Math.Round(tone * 10); // 0.1 Hz 单位
                int d01 = v % 10;
                int d1 = (v / 10) % 10;
                int d10 = (v / 100) % 10;
                int d100 = (v / 1000) % 10;
                byte b2 = (byte)((d100 << 4) | d10);
                byte b3 = (byte)((d1 << 4) | d01);
                CivWriteRead(new byte[] { 0x1B, 0x01, 0x00, b2, b3 });
                CivWriteRead(new byte[] { 0x16, 0x43, 0x01 }); // Tone squelch 接收解码
                return true;
            }
            catch (Exception ex) { LastError = ex.Message; return false; }
        }

        /// <summary>软件显示名 → CI-V 模式码 + data 位（0=常规, 1=数字/D）。</summary>
        private static (byte code, byte data)? CivModePair(string mode)
        {
            switch ((mode ?? "").Trim().ToUpperInvariant())
            {
                case "LSB": return (0x00, 0x00);
                case "USB": return (0x01, 0x00);
                case "AM": return (0x02, 0x00);
                case "CW": return (0x03, 0x00);
                case "RTTY": return (0x04, 0x01);
                case "FM": return (0x05, 0x00);
                case "FM-D":
                case "FMD":
                case "DATA-FM":
                case "DATAFM": return (0x05, 0x01); // IC-705 的 FM 数据模式，USB 音频才进调制器
                case "AM-D":
                case "AMD": return (0x02, 0x01);
                case "USB-D":
                case "USBD": return (0x01, 0x01);
                case "LSB-D":
                case "LSBD": return (0x00, 0x01);
                case "CW-R": return (0x07, 0x00);
                case "DIG":
                case "DIGL":
                case "DIGU": return (0x01, 0x01); // USB-D
                default: return null;
            }
        }

        private static string CivModeName(byte code, byte data)
        {
            switch (code)
            {
                case 0x00: return data == 1 ? "LSB-D" : "LSB";
                case 0x01: return data == 1 ? "USB-D" : "USB";
                case 0x02: return data == 1 ? "AM-D" : "AM";
                case 0x03: return "CW";
                case 0x04: return "RTTY";
                case 0x05: return data == 1 ? "FM-D" : "FM";
                case 0x07: return "CW-R";
                case 0x08: return "RTTY-R";
                default: return null;
            }
        }

        private bool CivSetMode(string mode)
        {
            var pair = CivModePair(mode);
            if (pair == null) return true; // 未知模式不强制改写
            try
            {
                var ok = CivIsOk(CivWriteRead(new byte[]
                    // 26 00 数据末字节为滤波器选择：01=FIL1(BW15K)，02=FIL2，03=FIL3(BW7K)；业余语音通联选宽带 FIL1
                    { 0x26, 0x00, pair.Value.code, pair.Value.data, 0x01 }));
                return ok != false;
            }
            catch (Exception ex) { LastError = ex.Message; return false; }
        }

        /// <summary>命令 26：直接写未选中 VFO（Split 下即 B）的模式/滤波器，不切换当前显示 VFO。</summary>
        private bool CivSetUnselectedMode(string mode)
        {
            var pair = CivModePair(mode);
            if (pair == null) return true; // 未知模式不强制改写
            try
            {
                var ok = CivIsOk(CivWriteRead(new byte[]
                    // 26 01=Unselected VFO；末字节 01=FIL1(BW15K)
                    { 0x26, 0x01, pair.Value.code, pair.Value.data, 0x01 }));
                return ok != false;
            }
            catch (Exception ex) { LastError = ex.Message; return false; }
        }

        private string CivReadMode()
        {
            try
            {
                var f = CivWriteRead(new byte[] { 0x26, 0x00 });
                // 应答 FE FE E0 A4 26 00 [mode][data][filter] FD
                if (f == null || f.Length < 8) return null;
                return CivModeName(f[6], f[7]);
            }
            catch (Exception ex) { LastError = ex.Message; return null; }
        }

        /// <summary>读 CI-V 表计（15 子命令，如 11=发射功率表），返回 0~1；失败返回 null。</summary>
        private float? CivReadMeter(byte sub)
        {
            try
            {
                var f = CivWriteRead(new byte[] { 0x15, sub }, 400);
                // 应答 FE FE E0 A4 15 sub [bcd 2 字节] FD
                if (f == null || f.Length < 8) return null;
                int v = (f[6] & 0x0F) * 100 + ((f[7] >> 4) & 0x0F) * 10 + (f[7] & 0x0F);
                return Math.Max(0f, Math.Min(1f, v / 255f));
            }
            catch (Exception ex) { LastError = ex.Message; return null; }
        }

        private int? CivReadSMeter()        {
            try
            {
                var f = CivWriteRead(new byte[] { 0x15, 0x02 });
                // 应答 FE FE E0 A4 15 02 [bcd d0][bcd d1] FD
                if (f == null || f.Length < 8) return null;
                var sb = new StringBuilder();
                for (int i = 6; i < 8 && i < f.Length; i++)
                {
                    sb.Append((f[i] >> 4) & 0x0F);
                    sb.Append(f[i] & 0x0F);
                }
                if (int.TryParse(sb.ToString(), out var v))
                    return Math.Max(0, Math.Min(255, v));
                return null;
            }
            catch (Exception ex) { LastError = ex.Message; return null; }
        }

        private void Send(string cmd)
        {
            if (_sp == null || !_sp.IsOpen) throw new InvalidOperationException("电台未连接");
            try { _sp.DiscardInBuffer(); } catch { } // 清掉上一条命令残留应答，避免交错串到本次读取
            var bytes = Encoding.ASCII.GetBytes(cmd);
            _sp.Write(bytes, 0, bytes.Length);
        }

        private string ReadReply()
        {
            // 读到结束符 ';' 或超时
            var sb = new StringBuilder();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 300)
            {
                int b = _sp.ReadByte();
                if (b < 0) continue;
                sb.Append((char)b);
                if (b == ';') break;
            }
            return sb.ToString().Trim();
        }

        public void Disconnect()
        {
            lock (_lock) DisconnectInternal();
        }

        private void DisconnectInternal()
        {
            // 断链前先补一次松键：SSTV 发射中关软件/串口异常时，不能让电台停在发射状态
            try { if (_pttOn) { SetPtt(false); SatControl.Log.Warn("[cat] 断开前补发松键 TX0/1C 00 00"); } } catch { }
            try { _sp?.Close(); } catch { }
            _sp?.Dispose();
            _sp = null;
            _pttOn = false;
        }

        public void Dispose() => DisconnectInternal();
    }
}

