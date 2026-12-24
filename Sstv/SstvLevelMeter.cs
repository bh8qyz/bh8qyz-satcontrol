using System;
using System.Collections.Generic;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace SatControl.Sstv
{
    /// <summary>
    /// 声卡实时电平采集（WASAPI 共享模式）：按设备名匹配捕获端点，计算近期 RMS / Peak（0~1）。
    /// 用共享混音流而非 WinMM 独占通道，避免解码子进程占用声卡后第二客户端被压成静音；
    /// 与 QSSTV 子进程并行采集，打不开设备则静默降级（Active=false），不影响解码主链路。
    /// </summary>
    public sealed class SstvLevelMeter : IDisposable
    {
        private string _deviceName;
        private WasapiCapture _wave;
        private MMDevice _device;
        private readonly object _lock = new object();
        private float _rms;
        private float _peak;
        private float _smoothRms;
        private float _smoothPeak;
        private bool _active;
        private readonly string _logDir;
        private int _diagBlocks;

        /// <summary>采集设备名（子串匹配），可在开始前修改。</summary>
        public string DeviceName
        {
            get { lock (_lock) return _deviceName; }
            set { lock (_lock) _deviceName = string.IsNullOrWhiteSpace(value) ? "USB Audio CODEC" : value; }
        }

        /// <summary>近期 RMS（0~1）。</summary>
        public float LevelRms { get { lock (_lock) return _rms; } }
        /// <summary>近期峰值（0~1）。</summary>
        public float LevelPeak { get { lock (_lock) return _peak; } }
        /// <summary>采集是否正常进行中。</summary>
        public bool Active { get { lock (_lock) return _active; } }

        public SstvLevelMeter(string deviceName, string logDir = null)
        {
            _deviceName = string.IsNullOrWhiteSpace(deviceName) ? "USB Audio CODEC" : deviceName;
            _logDir = logDir;
        }

        private void Diag(string msg)
        {
            if (string.IsNullOrEmpty(_logDir)) return;
            try
            {
                System.IO.Directory.CreateDirectory(_logDir);
                System.IO.File.AppendAllLines(
                    System.IO.Path.Combine(_logDir, "host-debug.log"),
                    new[] { DateTime.Now.ToString("HH:mm:ss.fff") + "  [meter] " + msg });
            }
            catch { /* 诊断容错 */ }
        }

        /// <summary>枚举本机可用录音输入设备名（供设置下拉框使用）。</summary>
        public static string[] ListInputDevices()
        {
            var list = new List<string>();
            try
            {
                var enumerator = new MMDeviceEnumerator();
                var cols = enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
                for (int i = 0; i < cols.Count; i++) list.Add(cols[i].FriendlyName);
            }
            catch { /* 枚举失败返回空列表，由调用方回退 */ }
            return list.ToArray();
        }

        private static bool NameMatches(string cap, string target)
        {
            if (string.IsNullOrWhiteSpace(cap) || string.IsNullOrWhiteSpace(target)) return false;
            // 双向子串：注册表/ini 存完整本地名（麦克风 (4- USB Audio CODEC )），
            // 端点 FriendlyName 也可能是完整名；任一方向包含即视为匹配。
            if (cap.IndexOf(target, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (target.IndexOf(cap, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private MMDevice ResolveDevice()
        {
            try
            {
                var enumerator = new MMDeviceEnumerator();
                var cols = enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
                Diag("wasapi capture devices=" + cols.Count + " target=[" + _deviceName + "]");
                MMDevice fallback = null;
                for (int i = 0; i < cols.Count; i++)
                {
                    var d = cols[i];
                    if (i == 0) fallback = d;
                    bool match = d.FriendlyName != null && NameMatches(d.FriendlyName, _deviceName);
                    Diag("  [" + i + "] [" + d.FriendlyName + "] match=" + match);
                    if (match) return d;
                }
                Diag("未匹配，回退设备 0");
                return fallback;
            }
            catch (Exception ex) { Diag("枚举设备失败: " + ex.Message); return null; }
        }

        public void Start()
        {
            Stop();
            try
            {
                _device = ResolveDevice();
                _wave = _device != null ? new WasapiCapture(_device) : new WasapiCapture();
                _wave.DataAvailable += OnDataAvailable;
                _wave.StartRecording();
                lock (_lock) { _active = true; _rms = 0; _peak = 0; _smoothRms = 0; _smoothPeak = 0; _diagBlocks = 0; }
                Diag("wasapi capture 已启动: " + (_device != null ? _device.FriendlyName : "默认设备") +
                     " " + _wave.WaveFormat.SampleRate + "Hz/" + _wave.WaveFormat.BitsPerSample + "bit/" + _wave.WaveFormat.Channels + "ch enc=" + _wave.WaveFormat.Encoding);
            }
            catch (Exception ex)
            {
                _wave = null;
                _device = null;
                lock (_lock) { _active = false; }
                Diag("wasapi 打开失败: " + ex.Message);
            }
        }

        public void Stop()
        {
            try
            {
                if (_wave != null)
                {
                    _wave.DataAvailable -= OnDataAvailable;
                    _wave.StopRecording();
                    _wave.Dispose();
                }
                if (_device != null) _device.Dispose();
            }
            catch { /* 回收阶段忽略 */ }
            finally
            {
                _wave = null;
                _device = null;
                lock (_lock) { _active = false; _rms = 0; _peak = 0; _smoothRms = 0; _smoothPeak = 0; }
            }
        }

        private static float ReadSample(byte[] buffer, int offset, int bits, WaveFormatEncoding encoding)
        {
            switch (bits)
            {
                case 16:
                    return (short)(buffer[offset] | (buffer[offset + 1] << 8)) / 32768f;
                case 32:
                    if (offset + 4 > buffer.Length) return 0f;
                    if (encoding == WaveFormatEncoding.IeeeFloat)
                        return BitConverter.ToSingle(buffer, offset);
                    // 32bit PCM 整数：按有符号 int32 归一化，避免被误当浮点解读
                    return BitConverter.ToInt32(buffer, offset) / 2147483648f;
                case 24:
                    // 24bit 兜底：按低 16bit 近似（罕见）
                    return (short)(buffer[offset] | (buffer[offset + 1] << 8)) / 32768f;
                default:
                    return 0f;
            }
        }

        private void OnDataAvailable(object sender, WaveInEventArgs e)
        {
            if (e.BytesRecorded <= 0 || _wave == null) return;
            var fmt = _wave.WaveFormat;
            int channels = Math.Max(1, fmt.Channels);
            int bytesPerSample = Math.Max(1, fmt.BitsPerSample / 8);
            int frames = e.BytesRecorded / (bytesPerSample * channels);
            if (frames <= 0) return;

            double sum = 0;
            float peak = 0;
            for (int f = 0; f < frames; f++)
            {
                double chSum = 0;
                for (int c = 0; c < channels; c++)
                {
                    int off = (f * channels + c) * bytesPerSample;
                    chSum += ReadSample(e.Buffer, off, fmt.BitsPerSample, fmt.Encoding);
                }
                float v = (float)(chSum / channels);
                sum += v * v;
                if (Math.Abs(v) > peak) peak = Math.Abs(v);
            }
            float rms = (float)Math.Sqrt(sum / frames);
            lock (_lock)
            {
                // 块级电平做轻度时间平滑，避免块间忽高忽低；新值权重偏高，保证电平条跟随信号实时跳动
                _smoothRms = 0.70f * rms + 0.30f * _smoothRms;
                _smoothPeak = Math.Max(peak, _smoothPeak * 0.70f);
                _rms = _smoothRms;
                _peak = _smoothPeak;
                if (++_diagBlocks % 20 == 0) Diag("采集块 rms=" + rms.ToString("0.000") + " peak=" + peak.ToString("0.000") + " smooth=" + _smoothRms.ToString("0.000"));
            }
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
