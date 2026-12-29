using System;
using System.IO;

namespace SatControl.Sstv
{
    /// <summary>
    /// 把实时采集到的单声道音频顺手存成 16bit WAV，便于事后核对与回调算法。
    /// 直接写 FileStream 并每两秒真正刷盘（FlushToDisk），程序被强杀也不至于整段录音丢掉。
    /// </summary>
    internal sealed class RawRecorder : IDisposable
    {
        private readonly string _path;
        private FileStream _fs;
        private long _samples;
        private long _sinceFlush;
        private readonly int _rate;
        private bool _closed;

        public string Path => _path;
        /// <summary>已写入的样本数。</summary>
        public long Samples => _samples;

        public RawRecorder(string dir, int sampleRate)
        {
            _rate = sampleRate;
            Directory.CreateDirectory(dir);
            _path = System.IO.Path.Combine(dir, $"rec_{DateTime.Now:yyyyMMdd_HHmmss}.wav");
            _fs = new FileStream(_path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
            WriteHeader();               // 先写一个合法头，边录边也能被播放器/解码器读
            _fs.Flush(true);
        }

        /// <summary>把当前长度写进 WAV 头（44 字节），文件始终是合法 WAV。</summary>
        private void WriteHeader()
        {
            long dataBytes = _samples * 2;
            var h = new byte[44];
            void S(int o, string s) { for (int i = 0; i < s.Length; i++) h[o + i] = (byte)s[i]; }
            void U32(int o, uint v) { h[o] = (byte)v; h[o + 1] = (byte)(v >> 8); h[o + 2] = (byte)(v >> 16); h[o + 3] = (byte)(v >> 24); }
            void U16(int o, ushort v) { h[o] = (byte)v; h[o + 1] = (byte)(v >> 8); }
            S(0, "RIFF"); U32(4, (uint)(36 + dataBytes)); S(8, "WAVE");
            S(12, "fmt "); U32(16, 16); U16(20, 1); U16(22, 1);
            U32(24, (uint)_rate); U32(28, (uint)(_rate * 2)); U16(32, 2); U16(34, 16);
            S(36, "data"); U32(40, (uint)dataBytes);
            _fs.Seek(0, SeekOrigin.Begin);
            _fs.Write(h, 0, 44);
            _fs.Seek(0, SeekOrigin.End);
        }

        public void Write(float[] mono)
        {
            if (_fs == null || mono == null || mono.Length == 0) return;

            var buf = new byte[mono.Length * 2];
            for (int i = 0; i < mono.Length; i++)
            {
                int v = (int)Math.Round(mono[i] * 32767.0);
                if (v > 32767) v = 32767;
                if (v < -32768) v = -32768;
                buf[2 * i] = (byte)(v & 0xFF);
                buf[2 * i + 1] = (byte)((v >> 8) & 0xFF);
            }
            _fs.Write(buf, 0, buf.Length);
            _samples += mono.Length;

            _sinceFlush += mono.Length;
            if (_sinceFlush >= _rate * 2)
            {
                _sinceFlush = 0;
                try { WriteHeader(); _fs.Flush(true); } catch { }
            }
        }

        public void Dispose()
        {
            if (_closed) return;
            _closed = true;
            if (_fs == null) return;
            try
            {
                WriteHeader();
                _fs.Flush(true);
            }
            catch { }
            try { _fs.Dispose(); } catch { }
            _fs = null;
        }
    }
}

