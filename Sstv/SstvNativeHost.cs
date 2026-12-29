using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;

namespace SatControl.Sstv
{
    public enum ListenState { Stopped, Listening, Error }

    /// <summary>
    /// 内建 SSTV 接收宿主：直接用 winmm 采电台 USB 声卡的音频，进程内做 FM 解调 + VIS 识别 + 逐行解码，
    /// 不拉起任何外部程序、也不截屏。对外接口保持稳定，主卡布局与接线不用动。
    /// </summary>
    public sealed class SstvNativeHost
    {
        private readonly string _saveDir;
        private LiveAudio _audio;
        private LiveDecoder _decoder;
        private Thread _pump;
        private volatile bool _running;

        private readonly object _frameLock = new object();
        private Bitmap _frame;            // 最近一帧（新的解码图/进度图）
        private int _frameSeq;            // 帧序号，用于判断是否新图
        private int _frameSeen;
        private Bitmap _retired;          // 上一帧，等主卡换掉后回收

        private float _rms, _peak;
        private DateTime _lastData = DateTime.MinValue;
        private readonly List<string> _log = new List<string>();

        public ListenState State { get; private set; } = ListenState.Stopped;

        /// <summary>输入设备名（SSTV 设置里填的名字，按包含关系匹配 waveIn 设备）。</summary>
        public string Device { get; set; } = "USB Audio CODEC";

        /// <summary>强制模式名（空 = VIS/行周期自动识别）。</summary>
        public string Mode { get; set; } = "";

        /// <summary>保留项：沿用“最低完整度”设置项，内建解码器不按完整度丢弃帧，仅记录。</summary>
        public int MinComplete { get; set; } = 50;

        /// <summary>保留项：沿用“降噪副本”设置项，内建解码器固定开启自动色阶。</summary>
        public bool CleanCopy { get; set; } = false;

        /// <summary>自动增益（自动色阶）：默认开，可在「SSTV 设置」里关掉后按原始电平出图。</summary>
        public bool AutoLevel { get; set; } = true;

        public string LastError { get; private set; } = "";
        public string[] LogSnapshot { get { lock (_log) return _log.ToArray(); } }

        /// <summary>近期 RMS 电平（0~1，来自真实音频）。</summary>
        public float VuRms { get { return _rms; } }
        /// <summary>近期峰值电平（0~1）。</summary>
        public float VuPeak { get { return _peak; } }
        /// <summary>采集是否在活动。</summary>
        public bool VuActive { get { return _running && (DateTime.Now - _lastData).TotalSeconds < 3; } }

        /// <summary>本次解码落盘的最后一帧路径（收完一整帧才有）。</summary>
        public string LastImagePath { get { return _decoder != null ? _decoder.LastSavedPath : null; } }

        /// <summary>已收到的音频总样本数，用来判断声卡是否真的在出数据。</summary>
        public long TotalSamples { get { return _audio != null ? _audio.TotalSamples : 0; } }

        public SstvNativeHost(string saveDir)
        {
            _saveDir = saveDir;
        }

        public bool IsAlive
        {
            get { return _running && _audio != null; }
        }

        // ---------- 设备匹配 ----------

        /// <summary>把设置里的设备名（可能是 NAudio 的“麦克风 (4- USB Audio CODEC)”写法）匹配到 waveIn 设备序号。</summary>
        public static int ResolveDeviceIndex(string want)
        {
            var names = LiveAudio.GetDeviceNames();
            if (names.Length == 0) return -2;                       // 系统没有输入设备

            if (string.IsNullOrWhiteSpace(want)) return 0;
            want = want.Trim();

            for (int i = 0; i < names.Length; i++)
                if (string.Equals(names[i], want, StringComparison.OrdinalIgnoreCase)) return i;

            // 包含匹配：可能同时命中“麦克风 (2- USB Audio CODEC)”与“麦克风 (4- USB Audio CODEC)”，
            // 取靠后的那个（Windows 枚举里带 4- 编号的才是 FT-991A 那路），并在日志里报出实际用哪个。
            int hit = -1;
            for (int i = 0; i < names.Length; i++)
            {
                if (names[i].IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    want.IndexOf(names[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    hit = i;
            }
            if (hit >= 0) return hit;

            // 再退一步：比核心词（去掉“麦克风/线路/Line/Microphone”之类的包装词）
            string core = want;
            int lp = core.IndexOf('(');
            if (lp >= 0) core = core.Substring(0, lp);
            core = core.Trim();
            if (core.Length >= 3)
                for (int i = 0; i < names.Length; i++)
                    if (names[i].IndexOf(core, StringComparison.OrdinalIgnoreCase) >= 0) return i;

            // 最后按 USB 声卡的常见写法兜一下（同样取靠后的那路）
            int fb = -1;
            for (int i = 0; i < names.Length; i++)
                if (names[i].IndexOf("USB Audio CODEC", StringComparison.OrdinalIgnoreCase) >= 0) fb = i;
            if (fb >= 0) return fb;

            return -1;
        }

        public static string[] InputDeviceNames() { return LiveAudio.GetDeviceNames(); }

        // ---------- 生命周期 ----------

        public void Start()
        {
            Stop();
            LastError = "";
            Directory.CreateDirectory(_saveDir);

            int idx = ResolveDeviceIndex(Device);
            if (idx == -2)
            {
                State = ListenState.Error;
                LastError = "系统没有可用的录音设备";
                return;
            }
            if (idx < 0)
            {
                State = ListenState.Error;
                LastError = "找不到录音设备：" + Device + "（可选：" + string.Join(" / ", LiveAudio.GetDeviceNames()) + "）";
                return;
            }

            var audio = new LiveAudio();
            if (!audio.Open(idx, 44100))
            {
                State = ListenState.Error;
                LastError = string.Format("打开录音设备失败（waveIn 返回 {0}）：{1}", audio.OpenRc, LiveAudio.GetDeviceNames()[idx]);
                audio.Dispose();
                return;
            }

            var forced = string.IsNullOrWhiteSpace(Mode) ? null : SstvModes.ByName(Mode);
            var decoder = new LiveDecoder(audio.SampleRate, forced, AutoLevel, _saveDir);
            decoder.FrameReady += OnFrameReady;
            decoder.Status += s => Log(s);
            decoder.Start();

            _audio = audio;
            _decoder = decoder;
            _audio.Start();
            _running = true;
            _lastData = DateTime.Now;
            _rms = 0; _peak = 0;
            State = ListenState.Listening;
            Log($"开始接收：{audio.DeviceName} / {audio.SampleRate}Hz / 模式={(forced == null ? "自动识别" : forced.Name)}");

            _pump = new Thread(Pump) { IsBackground = true, Name = "SatControl-SstvRx" };
            _pump.Start();
        }

        private void Pump()
        {
            while (_running)
            {
                float[] block = null;
                try { block = _audio != null ? _audio.Drain() : null; } catch { }
                if (block != null && block.Length > 0)
                {
                    double sum = 0, peak = 0;
                    for (int i = 0; i < block.Length; i++)
                    {
                        float v = block[i];
                        sum += v * v;
                        double a = Math.Abs(v);
                        if (a > peak) peak = a;
                    }
                    float rms = (float)Math.Sqrt(sum / block.Length);
                    _rms = 0.5f * rms + 0.5f * _rms;
                    _peak = (float)Math.Max(peak, _peak * 0.85f);
                    _lastData = DateTime.Now;
                    try { _decoder?.Push(block); } catch { }
                }
                Thread.Sleep(block != null && block.Length > 0 ? 8 : 30);
            }
        }

        private void OnFrameReady(Bitmap bmp, string msg, bool final, string path)
        {
            if (bmp == null) return;
            lock (_frameLock)
            {
                // 主卡只比引用，新的图必须是新的对象；旧对象等主卡换掉后再回收
                _retired = _frame;
                _frame = bmp;
                _frameSeq++;
            }
            if (final && !string.IsNullOrEmpty(path)) Log("整帧落盘：" + Path.GetFileName(path));
            else if (!string.IsNullOrEmpty(msg)) Log(msg);
        }

        public void Stop()
        {
            _running = false;
            try { _pump?.Join(1200); } catch { }
            _pump = null;
            try { _decoder?.Dispose(); } catch { }
            _decoder = null;
            try { _audio?.Dispose(); } catch { }
            _audio = null;
            State = ListenState.Stopped;
            _rms = 0; _peak = 0;
        }

        // ---------- 取图 ----------

        /// <summary>取最近一帧；内容没变时返回同一个对象（主卡据此判断"有没有新图"）。</summary>
        public Bitmap GrabFrame()
        {
            lock (_frameLock)
            {
                if (_retired != null && _frameSeen != _frameSeq - 1)
                {
                    try { _retired.Dispose(); } catch { }
                    _retired = null;
                }
                if (_frame == null) return null;
                _frameSeen = _frameSeq;
                return _frame;
            }
        }

        /// <summary>最近一帧（GrabFrame 的回退口径，等价于取缓存帧）。</summary>
        public Bitmap TryGetLatestImage() { return GrabFrame(); }

        public string LatestImageName()
        {
            var p = LastImagePath;
            return string.IsNullOrEmpty(p) ? "" : Path.GetFileName(p);
        }

        private void Log(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            var s = DateTime.Now.ToString("HH:mm:ss.fff") + "  " + line;
            lock (_log)
            {
                _log.Add(s);
                if (_log.Count > 200) _log.RemoveAt(0);
                try
                {
                    Directory.CreateDirectory(_saveDir);
                    File.AppendAllLines(Path.Combine(_saveDir, "host-debug.log"), new[] { s });
                }
                catch { }
            }
        }
    }
}

