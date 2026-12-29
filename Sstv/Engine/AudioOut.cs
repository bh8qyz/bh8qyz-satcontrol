using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SatControl.Sstv
{
    /// <summary>
    /// 用 winmm waveOut 播放（SSTV 发射用）。跟 LiveAudio 一样走 CALLBACK_NULL + 轮询，
    /// 一次把整段音频切成若干块全部入队，靠 waveOutGetPosition 报进度。
    /// </summary>
    internal sealed class AudioOut : IDisposable
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WAVEOUTCAPS
        {
            public ushort wMid, wPid;
            public uint vDriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szPname;
            public uint dwFormats, wChannels, wReserved1, dwSupport;
        }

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

        [StructLayout(LayoutKind.Sequential)]
        private struct MMTIME
        {
            public uint wType;
            public uint val1, val2;      // TIME_SAMPLES 时 val1 = 采样数
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MMTIME_SAMPLES
        {
            public uint wType;
            public uint samples;
        }

        [DllImport("winmm.dll")] private static extern int waveOutGetNumDevs();
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        private static extern int waveOutGetDevCaps(IntPtr uDeviceID, ref WAVEOUTCAPS caps, int size);
        [DllImport("winmm.dll")]
        private static extern int waveOutOpen(out IntPtr hwo, IntPtr uDeviceID, ref WAVEFORMATEX pwfx, IntPtr dwCallback, IntPtr dwInstance, uint fdwOpen);
        [DllImport("winmm.dll")] private static extern int waveOutPrepareHeader(IntPtr hwo, IntPtr hdr, int size);
        [DllImport("winmm.dll")] private static extern int waveOutWrite(IntPtr hwo, IntPtr hdr, int size);
        [DllImport("winmm.dll")] private static extern int waveOutReset(IntPtr hwo);
        [DllImport("winmm.dll")] private static extern int waveOutUnprepareHeader(IntPtr hwo, IntPtr hdr, int size);
        [DllImport("winmm.dll")] private static extern int waveOutClose(IntPtr hwo);
        [DllImport("winmm.dll")] private static extern int waveOutGetPosition(IntPtr hwo, IntPtr pmmt, int size);

        private const uint CALLBACK_NULL = 0;
        private const uint WHDR_DONE = 0x00000001;
        private const uint WAVE_MAPPER = unchecked((uint)-1);
        private const uint TIME_SAMPLES = 0x00000002;

        private IntPtr _hwo = IntPtr.Zero;
        private readonly List<IntPtr> _headers = new List<IntPtr>();
        private readonly List<IntPtr> _buffers = new List<IntPtr>();
        private int _fs;
        private long _totalSamples;

        public bool IsOpen => _hwo != IntPtr.Zero;
        public int DeviceIndex { get; private set; }
        public string DeviceName { get; private set; }

        public static string[] GetDeviceNames()
        {
            int n = waveOutGetNumDevs();
            var list = new string[Math.Max(0, n)];
            for (int i = 0; i < n; i++)
            {
                var caps = new WAVEOUTCAPS();
                if (waveOutGetDevCaps(new IntPtr(i), ref caps, Marshal.SizeOf(typeof(WAVEOUTCAPS))) == 0)
                    list[i] = caps.szPname;
                else list[i] = $"播放设备 {i}";
            }
            return list;
        }

        public bool Open(int deviceIndex, int sampleRate)
        {
            Close();
            _fs = sampleRate;
            _totalSamples = 0;
            DeviceIndex = deviceIndex;

            var fmt = new WAVEFORMATEX
            {
                wFormatTag = 1,                 // PCM
                nChannels = 1,
                nSamplesPerSec = (uint)sampleRate,
                wBitsPerSample = 16,
                nBlockAlign = 2,
                nAvgBytesPerSec = (uint)(sampleRate * 2),
                cbSize = 0
            };
            IntPtr dev = deviceIndex < 0 ? new IntPtr(unchecked((int)WAVE_MAPPER)) : new IntPtr(deviceIndex);
            int rc = waveOutOpen(out IntPtr h, dev, ref fmt, IntPtr.Zero, IntPtr.Zero, CALLBACK_NULL);
            if (rc != 0)
            {
                _hwo = IntPtr.Zero;
                return false;
            }
            _hwo = h;

            var names = GetDeviceNames();
            DeviceName = deviceIndex >= 0 && deviceIndex < names.Length ? names[deviceIndex] : "默认播放设备";
            return true;
        }

        /// <summary>把整段 PCM 切块入队，立刻开始播放。</summary>
        public void Play(short[] pcm)
        {
            if (_hwo == IntPtr.Zero || pcm == null || pcm.Length == 0) return;

            int chunk = _fs;                       // 每块 1 秒
            int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));

            for (int off = 0; off < pcm.Length; off += chunk)
            {
                int n = Math.Min(chunk, pcm.Length - off);
                int bytes = n * 2;
                IntPtr buf = Marshal.AllocHGlobal(bytes);
                short[] slice = new short[n];
                Array.Copy(pcm, off, slice, 0, n);
                Marshal.Copy(slice, 0, buf, n);

                IntPtr hdr = Marshal.AllocHGlobal(hdrSize);
                var h = new WAVEHDR { lpData = buf, dwBufferLength = (uint)bytes };
                Marshal.StructureToPtr(h, hdr, false);

                int rc = waveOutPrepareHeader(_hwo, hdr, hdrSize);
                if (rc == 0) rc = waveOutWrite(_hwo, hdr, hdrSize);
                if (rc != 0)
                {
                    Marshal.FreeHGlobal(hdr);
                    Marshal.FreeHGlobal(buf);
                    break;
                }
                _buffers.Add(buf);
                _headers.Add(hdr);
                _totalSamples += n;
            }
        }

        /// <summary>已经播放出去的采样数。</summary>
        public long PlayedSamples
        {
            get
            {
                if (_hwo == IntPtr.Zero) return 0;
                IntPtr p = Marshal.AllocHGlobal(12);
                try
                {
                    var mm = new MMTIME_SAMPLES { wType = TIME_SAMPLES };
                    Marshal.StructureToPtr(mm, p, false);
                    if (waveOutGetPosition(_hwo, p, 12) != 0) return 0;
                    var r = (MMTIME_SAMPLES)Marshal.PtrToStructure(p, typeof(MMTIME_SAMPLES));
                    return r.samples;
                }
                finally { Marshal.FreeHGlobal(p); }
            }
        }

        public bool Finished
        {
            get
            {
                if (_hwo == IntPtr.Zero || _totalSamples == 0) return true;
                int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
                foreach (var hdr in _headers)
                {
                    var h = (WAVEHDR)Marshal.PtrToStructure(hdr, typeof(WAVEHDR));
                    if ((h.dwFlags & WHDR_DONE) == 0) return false;
                }
                return true;
            }
        }

        public void Stop()
        {
            if (_hwo == IntPtr.Zero) return;
            try { waveOutReset(_hwo); } catch { }
        }

        public void Close()
        {
            if (_hwo != IntPtr.Zero)
            {
                try { waveOutReset(_hwo); } catch { }
                int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
                foreach (var hdr in _headers)
                {
                    try { waveOutUnprepareHeader(_hwo, hdr, hdrSize); } catch { }
                    Marshal.FreeHGlobal(hdr);
                }
                _headers.Clear();
                foreach (var b in _buffers) Marshal.FreeHGlobal(b);
                _buffers.Clear();
                try { waveOutClose(_hwo); } catch { }
                _hwo = IntPtr.Zero;
            }
        }

        public void Dispose() { Close(); }
    }
}

