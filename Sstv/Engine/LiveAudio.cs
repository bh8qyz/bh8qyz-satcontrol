using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SatControl.Sstv
{
    /// <summary>
    /// 用 winmm 的 waveIn 做实时采集：4 个 100ms 缓冲轮转，用 WHDR_DONE 轮询取数据，
    /// 不走回调（回调在部分环境下拿不到消息，轮询更省事也更稳）。
    /// </summary>
    internal sealed class LiveAudio : IDisposable
    {
        private const int CALLBACK_NULL = 0;
        private const uint WHDR_DONE = 0x00000001;

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEFORMATEX
        {
            public ushort wFormatTag, nChannels;
            public uint nSamplesPerSec, nAvgBytesPerSec;
            public ushort nBlockAlign, wBitsPerSample, cbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEHDR
        {
            public IntPtr lpData;
            public uint dwBufferLength, dwBytesRecorded;
            public IntPtr dwUser;
            public uint dwFlags, dwLoops;
            public IntPtr lpNext, reserved;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WAVEINCAPS
        {
            public ushort wMid, wPid;
            public uint vDriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname;
            public uint dwFormats;
            public ushort wChannels, wReserved1;
        }

        [DllImport("winmm.dll")] private static extern int waveInGetNumDevs();
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        private static extern int waveInGetDevCaps(IntPtr uDeviceID, out WAVEINCAPS caps, int size);
        [DllImport("winmm.dll")]
        private static extern int waveInOpen(out IntPtr hwi, int uDeviceID, ref WAVEFORMATEX fmt,
            IntPtr callback, IntPtr instance, int flags);
        [DllImport("winmm.dll")] private static extern int waveInPrepareHeader(IntPtr hwi, IntPtr hdr, int size);
        [DllImport("winmm.dll")] private static extern int waveInUnprepareHeader(IntPtr hwi, IntPtr hdr, int size);
        [DllImport("winmm.dll")] private static extern int waveInAddBuffer(IntPtr hwi, IntPtr hdr, int size);
        [DllImport("winmm.dll")] private static extern int waveInStart(IntPtr hwi);
        [DllImport("winmm.dll")] private static extern int waveInStop(IntPtr hwi);
        [DllImport("winmm.dll")] private static extern int waveInReset(IntPtr hwi);
        [DllImport("winmm.dll")] private static extern int waveInClose(IntPtr hwi);

        private readonly object _lock = new object();
        private int _hdrSize;
        private IntPtr _hwi;
        private readonly List<IntPtr> _headers = new List<IntPtr>();
        private readonly List<GCHandle> _buffers = new List<GCHandle>();
        private bool _running;
        private float _rms;

        public int SampleRate { get; private set; }
        public int Channels { get; private set; }
        public string DeviceName { get; private set; } = "";
        /// <summary>本次打开的 waveIn 设备序号。</summary>
        public int DeviceIndex { get; private set; } = -1;
        public float LastRms { get { lock (_lock) return _rms; } }
        public int OpenRc { get; private set; }
        public int PrepRc { get; private set; }
        public int AddRc { get; private set; }
        public int StartRc { get; private set; }
        /// <summary>累计收到的样本数（单声道计），用来判断设备是否真的在出数据。</summary>
        public long TotalSamples { get; private set; }

        public static string[] GetDeviceNames()
        {
            int n = waveInGetNumDevs();
            var list = new string[n];
            for (int i = 0; i < n; i++)
            {
                WAVEINCAPS c;
                list[i] = waveInGetDevCaps((IntPtr)i, out c, Marshal.SizeOf(typeof(WAVEINCAPS))) == 0
                    ? (c.szPname ?? "").Trim()
                    : "设备 " + i;
            }
            return list;
        }

        /// <summary>打开指定输入设备。设备不支持单声道时按双声道打开再混单。</summary>
        public bool Open(int deviceIndex, int sampleRate = 44100)
        {
            foreach (int ch in new[] { 1, 2 })
            {
                if (TryOpen(deviceIndex, sampleRate, ch)) return true;
            }
            return false;
        }

        private bool TryOpen(int deviceIndex, int fs, int ch)
        {
            var fmt = new WAVEFORMATEX
            {
                wFormatTag = 1,                       // PCM
                nChannels = (ushort)ch,
                nSamplesPerSec = (uint)fs,
                wBitsPerSample = 16,
                nBlockAlign = (ushort)(ch * 2),
                nAvgBytesPerSec = (uint)(fs * ch * 2),
                cbSize = 0
            };

            int rc = waveInOpen(out _hwi, deviceIndex, ref fmt, IntPtr.Zero, IntPtr.Zero, CALLBACK_NULL);
            OpenRc = rc;
            if (rc != 0) return false;

            SampleRate = fs;
            Channels = ch;
            DeviceIndex = deviceIndex;
            var names = GetDeviceNames();
            DeviceName = deviceIndex >= 0 && deviceIndex < names.Length ? names[deviceIndex] : "设备 " + deviceIndex;

            _hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
            int bytes = fs * ch * 2 / 10;          // 100ms
            for (int i = 0; i < 4; i++)
            {
                var buf = new byte[bytes];
                var handle = GCHandle.Alloc(buf, GCHandleType.Pinned);
                _buffers.Add(handle);
                IntPtr hdr = Marshal.AllocHGlobal(_hdrSize);
                var h = new WAVEHDR
                {
                    lpData = handle.AddrOfPinnedObject(),
                    dwBufferLength = (uint)bytes,
                    dwFlags = 0
                };
                Marshal.StructureToPtr(h, hdr, false);
                _headers.Add(hdr);
                PrepRc = waveInPrepareHeader(_hwi, hdr, _hdrSize);
                AddRc = waveInAddBuffer(_hwi, hdr, _hdrSize);
            }
            return true;
        }

        public void Start()
        {
            if (_hwi == IntPtr.Zero) return;
            _running = true;
            StartRc = waveInStart(_hwi);
        }

        /// <summary>取走当前所有已采到的样本（单声道 float，-1~1）。</summary>
        public float[] Drain()
        {
            if (_hwi == IntPtr.Zero) return Array.Empty<float>();
            var outList = new List<float>(SampleRate / 10 + 64);

            foreach (var hdr in _headers)
            {
                var h = (WAVEHDR)Marshal.PtrToStructure(hdr, typeof(WAVEHDR));
                if ((h.dwFlags & WHDR_DONE) == 0) continue;

                int bytes = (int)h.dwBytesRecorded;
                if (bytes >= 2 && h.lpData != IntPtr.Zero)
                {
                    int total = bytes / 2;                     // 16bit 样点（含各声道）
                    var tmp = new short[total];
                    Marshal.Copy(h.lpData, tmp, 0, total);
                    int frames = total / Math.Max(1, Channels);
                    double sum = 0;
                    if (Channels == 2)
                    {
                        for (int i = 0; i < frames; i++)
                        {
                            float v = (tmp[2 * i] + tmp[2 * i + 1]) / 65536f;
                            outList.Add(v);
                            sum += v * v;
                        }
                    }
                    else
                    {
                        for (int i = 0; i < frames; i++)
                        {
                            float v = tmp[i] / 32768f;
                            outList.Add(v);
                            sum += v * v;
                        }
                    }
                    if (frames > 0)
                        lock (_lock) _rms = (float)Math.Sqrt(sum / frames);
                    TotalSamples += frames;
                }

                // 交回驱动继续录
                waveInUnprepareHeader(_hwi, hdr, _hdrSize);
                waveInPrepareHeader(_hwi, hdr, _hdrSize);
                waveInAddBuffer(_hwi, hdr, _hdrSize);
            }

            return outList.Count > 0 ? outList.ToArray() : Array.Empty<float>();
        }

        public void Stop()
        {
            _running = false;
            if (_hwi == IntPtr.Zero) return;
            try
            {
                waveInStop(_hwi);
                waveInReset(_hwi);
                foreach (var hdr in _headers) waveInUnprepareHeader(_hwi, hdr, _hdrSize);
            }
            catch { }
        }

        public void Dispose()
        {
            Stop();
            if (_hwi != IntPtr.Zero)
            {
                try { waveInClose(_hwi); } catch { }
                _hwi = IntPtr.Zero;
            }
            foreach (var h in _headers) Marshal.FreeHGlobal(h);
            _headers.Clear();
            foreach (var b in _buffers) if (b.IsAllocated) b.Free();
            _buffers.Clear();
        }
    }
}

