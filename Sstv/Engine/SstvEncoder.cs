using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;

namespace SatControl.Sstv
{
    /// <summary>
    /// 把一张图片编码成 SSTV 音频（16bit 单声道 PCM）。
    /// 时序完全按 SstvModes 表里各模式的扫描段来写，与解码端共用同一份定义，保证自解自收时几何一致。
    /// </summary>
    internal static class SstvEncoder
    {
        public const int Fs = 44100;

        private const double FBlack = 1500.0;   // 0    → 1500Hz
        private const double FWhite = 2300.0;   // 255  → 2300Hz
        private const double FSync = 1200.0;

        /// <summary>编码整段音频。level = 峰值占满刻度的比例（0.1~1.0）。</summary>
        public static short[] Encode(Bitmap src, SstvMode mode, double level, IProgress<int> progress = null, CancellationToken ct = default)
        {
            int W = mode.Width, H = mode.Height;
            using (var fit = Fit(src, W, H))
            {
                ct.ThrowIfCancellationRequested();

                // 取出每个通道的像素值
                var chans = ReadChannels(fit, mode, W, H);
                ct.ThrowIfCancellationRequested();

                double leadMs = 20;                                     // 开头留 20ms 静音，避免播放起头被切
                double visMs = VisMs();
                double totalMs = leadMs + visMs + H * mode.LineMs + 30;
                int total = (int)Math.Round(totalMs * Fs / 1000.0) + 1;

                var pcm = new short[total];
                double amp = Math.Max(0.05, Math.Min(1.0, level)) * 32000.0;
                var w = new ToneWriter(pcm, Fs, amp);

                // 静音引导
                w.Silence((int)Math.Round(leadMs * Fs / 1000.0));
                WriteVis(w, mode);
                progress?.Report(2);

                int lineSamples = (int)Math.Round(mode.LineMs * Fs / 1000.0);
                int syncMs = SyncMs(mode);

                for (int row = 0; row < H; row++)
                {
                    ct.ThrowIfCancellationRequested();

                    int cursor = (int)Math.Round(leadMs * Fs / 1000.0 + visMs * Fs / 1000.0) + row * lineSamples;

                    // 同步脉冲
                    w.Tone(FSync, (int)Math.Round(syncMs * Fs / 1000.0));

                    if (mode.Robot36)
                    {
                        // 行结构：同步 9 + 阶跃 3 + Y 88 + 隔断 4.5 + 空白 1.5 + 色差 43 = 150ms
                        WriteGapTo(w, leadMs, visMs, row, lineSamples, 12.0);      // 同步 + 阶跃补到 12ms
                        WriteBlock(w, chans[CH_Y], row, W, W, 88.0, FBlack, FWhite);

                        bool isCb = (row & 1) == 1;
                        // 隔断：Cr 行给 1500，Cb 行给 2300（解码端按这个判定本行是哪个色差）
                        w.Tone(isCb ? FWhite : FBlack, Ms(4.5));
                        w.Tone(FBlack, Ms(1.5));
                        var cArr = isCb ? chans[CH_CB] : chans[CH_CR];
                        WriteChroma(w, cArr, row, W, 2, 43.0);
                        WritePadTo(w, leadMs, visMs, row, lineSamples);            // 补满 150ms
                    }
                    else
                    {
                        // 通用：同步脉冲之后到第一个扫描段之间都是 1500Hz 阶跃
                        w.Tone(FBlack, Ms(mode.Blocks[0].StartMs - syncMs));

                        for (int bi = 0; bi < mode.Blocks.Count; bi++)
                        {
                            var b = mode.Blocks[bi];
                            var srcArr = chans[b.Ch];
                            if (srcArr == null) continue;
                            if (b.Px < W) WriteChroma(w, srcArr, row, W, W / b.Px, b.LenMs);
                            else WriteBlock(w, srcArr, row, W, W, b.LenMs, FBlack, FWhite);

                            // 段间：Scottie 是 1200Hz 行同步，其它是 1500Hz 空白
                            double nextStart = bi + 1 < mode.Blocks.Count ? mode.Blocks[bi + 1].StartMs : mode.LineMs;
                            double gap = nextStart - (b.StartMs + b.LenMs);
                            if (gap > 1.0)
                            {
                                bool scottieGap = mode.Name.StartsWith("Scottie", StringComparison.Ordinal)
                                                 && gap > 8.0 && b.Ch != 0;
                                w.Tone(scottieGap ? FSync : FBlack, Ms(gap));
                            }
                        }
                        WritePadTo(w, leadMs, visMs, row, lineSamples);
                    }

                    if (row % 8 == 0) progress?.Report(2 + 96 * row / H);
                }

                progress?.Report(100);
                return pcm;
            }
        }

        // 通道编号与解码器一致：0=R 1=G 2=B 3=Cr 4=Cb 5=Y 6=Robot36 用（编码时不用）
        private const int CH_R = 0, CH_G = 1, CH_B = 2, CH_CR = 3, CH_CB = 4, CH_Y = 5, CH_C36 = 6;

        private static int Ms(double ms) { return (int)Math.Round(ms * Fs / 1000.0); }

        private static int SyncMs(SstvMode mode)
        {
            if (mode.Name.StartsWith("Martin", StringComparison.Ordinal)) return 5;     // 4.862ms
            if (mode.Name.StartsWith("PD", StringComparison.Ordinal)) return 20;
            return 9;
        }

        /// <summary>补 1500Hz 到本行结束（不让行与行之间留空洞）。</summary>
        private static void WritePadTo(ToneWriter w, double leadMs, double visMs, int row, int lineSamples)
        {
            int rowStart = Ms(leadMs + visMs) + row * lineSamples;
            int used = w.Pos - rowStart;
            if (used < lineSamples) w.Tone(FBlack, lineSamples - used);
        }

        /// <summary>从行起点补 1500Hz 到指定毫秒位置。</summary>
        private static void WriteGapTo(ToneWriter w, double leadMs, double visMs, int row, int lineSamples, double toMs)
        {
            int rowStart = Ms(leadMs + visMs) + row * lineSamples;
            int target = (int)Math.Round(toMs * Fs / 1000.0);
            int used = w.Pos - rowStart;
            if (used < target) w.Tone(FBlack, target - used);
        }

        /// <summary>写一整行某通道的 0~255 → 1500~2300Hz 扫频。</summary>
        private static void WriteBlock(ToneWriter w, byte[] arr, int row, int width, int px, double ms, double lo, double hi)
        {
            int n = Ms(ms);
            int baseIdx = row * width;
            w.Sweep(lo, hi, arr, baseIdx, width, px, n);
        }

        /// <summary>写半宽色差（px = 宽度一半），横向两像素取平均。</summary>
        private static void WriteChroma(ToneWriter w, byte[] arr, int row, int width, int shrink, double ms)
        {
            int n = Ms(ms);
            int px = width / shrink;
            var vals = new byte[px];
            int baseIdx = row * width;
            for (int i = 0; i < px; i++)
            {
                int sum = 0;
                for (int k = 0; k < shrink; k++) sum += arr[baseIdx + i * shrink + k];
                vals[i] = (byte)(sum / shrink);
            }
            w.Sweep(FBlack, FWhite, vals, 0, px, px, n);
        }

        /// <summary>VIS 头时长（毫秒）：300+10+300+30 + 8×30 + 30 = 910。</summary>
        public static double VisMs() { return 910.0; }

        /// <summary>整段发射时长（含 20ms 引导与尾部余量）。</summary>
        public static double TotalSeconds(SstvMode mode)
        {
            return (20 + VisMs() + mode.Height * mode.LineMs + 30) / 1000.0;
        }

        /// <summary>把 PCM 写成 16bit 单声道 WAV。</summary>
        public static void WriteWav(string path, short[] pcm, int fs)
        {
            using (var fsOut = new System.IO.FileStream(path, System.IO.FileMode.Create, System.IO.FileAccess.Write))
            using (var bw = new System.IO.BinaryWriter(fsOut))
            {
                int dataBytes = pcm.Length * 2;
                bw.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' });
                bw.Write(36 + dataBytes);
                bw.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E' });
                bw.Write(new[] { (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
                bw.Write(16);
                bw.Write((short)1);
                bw.Write((short)1);
                bw.Write(fs);
                bw.Write(fs * 2);
                bw.Write((short)2);
                bw.Write((short)16);
                bw.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' });
                bw.Write(dataBytes);
                var buf = new byte[pcm.Length * 2];
                Buffer.BlockCopy(pcm, 0, buf, 0, buf.Length);
                bw.Write(buf);
            }
        }

        private static void WriteVis(ToneWriter w, SstvMode mode)
        {
            w.Tone(1900, Ms(300));
            w.Tone(FSync, Ms(10));
            w.Tone(1900, Ms(300));
            w.Tone(FSync, Ms(30));

            int code = mode.Vis & 0x7F;
            int ones = 0;
            for (int b = 0; b < 7; b++)
            {
                bool bit = ((code >> b) & 1) != 0;
                if (bit) ones++;
                w.Tone(bit ? 1100 : 1300, Ms(30));
            }
            // 偶校验位
            w.Tone((ones & 1) == 0 ? 1300.0 : 1100.0, Ms(30));
            w.Tone(FSync, Ms(30));     // 停止位
        }

        // ---------------- 图像预处理 ----------------

        /// <summary>按模式尺寸做「等比铺满 + 居中裁切」，不变形。</summary>
        public static Bitmap Fit(Bitmap src, int W, int H)
        {
            var dst = new Bitmap(W, H, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(dst))
            {
                g.Clear(Color.Black);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;

                double sx = (double)W / src.Width, sy = (double)H / src.Height;
                double s = Math.Max(sx, sy);
                int dw = (int)Math.Ceiling(src.Width * s), dh = (int)Math.Ceiling(src.Height * s);
                int dx = (W - dw) / 2, dy = (H - dh) / 2;
                g.DrawImage(src, new Rectangle(dx, dy, dw, dh));
            }
            return dst;
        }

        /// <summary>把位图按模式拆成 5 个通道数组（未用的通道为 null）。</summary>
        private static byte[][] ReadChannels(Bitmap bmp, SstvMode mode, int W, int H)
        {
            var data = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            var rgb = new byte[W * H * 3];
            try
            {
                for (int y = 0; y < H; y++)
                    Marshal.Copy(data.Scan0 + y * data.Stride, rgb, y * W * 3, W * 3);
            }
            finally { bmp.UnlockBits(data); }

            var ch = new byte[7][];
            ch[CH_R] = new byte[W * H];
            ch[CH_G] = new byte[W * H];
            ch[CH_B] = new byte[W * H];
            ch[CH_Y] = new byte[W * H];
            ch[CH_CR] = new byte[W * H];
            ch[CH_CB] = new byte[W * H];

            for (int i = 0, p = 0; i < W * H; i++, p += 3)
            {
                byte b = rgb[p], g = rgb[p + 1], r = rgb[p + 2];
                ch[CH_B][i] = b;
                ch[CH_G][i] = g;
                ch[CH_R][i] = r;

                double y = 0.299 * r + 0.587 * g + 0.114 * b;
                double cr = 128.0 + 0.713 * (r - y);
                double cb = 128.0 + 0.564 * (b - y);
                ch[CH_Y][i] = Clamp(y);
                ch[CH_CR][i] = Clamp(cr);
                ch[CH_CB][i] = Clamp(cb);
            }

            // 按模式只留下真正用到的通道
            var result = new byte[7][];
            if (mode.Robot36)
            {
                result[CH_Y] = ch[CH_Y];
                result[CH_CR] = ch[CH_CR];
                result[CH_CB] = ch[CH_CB];
            }
            else if (mode.YCbCr)
            {
                result[CH_Y] = ch[CH_Y];
                result[CH_CR] = ch[CH_CR];
                result[CH_CB] = ch[CH_CB];
            }
            else
            {
                result[CH_R] = ch[CH_R];
                result[CH_G] = ch[CH_G];
                result[CH_B] = ch[CH_B];
            }
            return result;
        }

        private static byte Clamp(double v)
        {
            if (v < 0) return 0;
            if (v > 255) return 255;
            return (byte)(v + 0.5);
        }

        // ---------------- 频率写入器 ----------------

        private sealed class ToneWriter
        {
            private readonly short[] _buf;
            private readonly int _fs;
            private readonly double _amp;
            private double _phase;
            public int Pos { get; private set; }

            public ToneWriter(short[] buf, int fs, double amp)
            {
                _buf = buf; _fs = fs; _amp = amp;
            }

            public void Silence(int n)
            {
                Pos = Math.Min(_buf.Length, Pos + n);
            }

            public void Tone(double freq, int n)
            {
                double step = 2 * Math.PI * freq / _fs;
                for (int i = 0; i < n; i++)
                {
                    if (Pos >= _buf.Length) return;
                    _buf[Pos++] = (short)Math.Round(Math.Sin(_phase) * _amp);
                    _phase += step;
                    if (_phase > 4 * Math.PI) _phase -= 4 * Math.PI;
                }
            }

            /// <summary>在一段时长内把 px 个像素值线性扫过 1500~2300Hz。</summary>
            public void Sweep(double lo, double hi, byte[] arr, int baseIdx, int stride, int px, int n)
            {
                if (n <= 0) return;
                double scale = (hi - lo) / 255.0;
                double step = (double)px / n;
                for (int i = 0; i < n; i++)
                {
                    if (Pos >= _buf.Length) return;
                    double t = i * step;
                    int i0 = (int)t;
                    double frac = t - i0;
                    int i1 = i0 + 1 < px ? i0 + 1 : i0;
                    double v = arr[baseIdx + i0] * (1 - frac) + arr[baseIdx + i1] * frac;
                    double f = lo + v * scale;
                    _buf[Pos++] = (short)Math.Round(Math.Sin(_phase) * _amp);
                    _phase += 2 * Math.PI * f / _fs;
                    if (_phase > 4 * Math.PI) _phase -= 4 * Math.PI;
                }
            }
        }
    }
}

