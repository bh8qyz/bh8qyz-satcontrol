using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace SatControl.Sstv
{
    internal sealed class DecodeResult
    {
        public Bitmap Image;
        public string ModeName;
        public string Log;
        public bool Truncated;
    }

    internal static class SstvDecoderEngine
    {
        // 通道编号：0=R 1=G 2=B 3=Cr 4=Cb 5=Y 6=Robot36 隔行色差
        private const int CH_R = 0, CH_G = 1, CH_B = 2, CH_CR = 3, CH_CB = 4, CH_Y = 5, CH_R36 = 6;

        public static DecodeResult Decode(string wavPath, SstvMode forcedMode, IProgress<int> progress = null, CancellationToken ct = default, bool autoLevel = true, bool slantCorrect = true)
        {
            var log = new StringBuilder();

            var x = WavReader.Read(wavPath, out int fs, out int channels);
            double duration = (double)x.Length / fs;
            log.AppendLine($"音频：{fs} Hz / {channels} 声道 / {duration:F2} 秒");

            var freq = FmDemod.Demodulate(x, fs);
            ct.ThrowIfCancellationRequested();
            progress?.Report(15);

            var smooth = FmDemod.Smooth(freq, Math.Max(2, fs / 1000)); // 1ms 平滑，用于判定同步脉冲

            var vis = VisDetector.Detect(smooth, fs, m => log.AppendLine("  · " + m));
            SstvMode mode = forcedMode;
            double imageStart = vis.ImageStart;

            if (mode == null)
            {
                if (vis.Found && vis.Code >= 0)
                {
                    mode = SstvModes.ByVis(vis.Code);
                    log.AppendLine($"VIS 识别：{vis.Note}");
                    if (vis.Note.Contains("反相"))
                        log.AppendLine("提示：这段录音的 VIS 比特极性是反的，已自动纠正。");
                }
                else if (vis.Found)
                {
                    log.AppendLine($"VIS：码值 {vis.RawCode}，不在支持列表内，改用行周期匹配。");
                }
                else
                {
                    log.AppendLine("VIS：未识别到标准 VIS 头，改用行周期匹配。");
                }
            }
            else
            {
                log.AppendLine($"手动指定模式：{mode.Name}");
            }

            progress?.Report(25);

            double scanFrom = vis.Found ? Math.Max(0, imageStart) : 0;
            var syncRuns = FindSyncRunsRobust(smooth, fs, 1200f, Math.Max(0, scanFrom - 0.05), duration);
            if (syncRuns.Count < 4)
                syncRuns = FindSyncRuns(smooth, fs, 1200, 100, 0.003);   // 退回到单点判定

            if (mode == null)
                mode = GuessModeByLinePeriod(syncRuns, duration, log);

            var lineStarts = BuildLineGrid(syncRuns, scanFrom, mode, log, out double lineScale);
            if (!slantCorrect) lineScale = 1.0;
            ct.ThrowIfCancellationRequested();
            progress?.Report(35);

            int W = mode.Width, H = mode.Height;
            var planes = new float[7][];
            for (int i = 0; i < 7; i++) planes[i] = new float[H * W];
            for (int i = 0; i < H * W; i++) { planes[CH_CR][i] = 128f; planes[CH_CB][i] = 128f; }

            bool[] chromaIsCb = new bool[H];
            bool[] chromaFound = new bool[H];
            bool[] rowBad = new bool[H];
            int decodedRows = 0;
            var scratch = new float[Math.Max(64, fs / 50)];

            for (int row = 0; row < H; row++)
            {
                ct.ThrowIfCancellationRequested();
                double t0 = lineStarts[row];
                // 整行音频都必须在文件里，否则末几行只会解出噪声（留 2ms 容差）
                if ((t0 + mode.LineMs / 1000.0 * lineScale) * fs >= x.Length + 0.002 * fs) break;

                DecodeRow(freq, fs, t0, mode, planes, row, W, chromaIsCb, chromaFound, scratch, rowBad, lineScale);
                decodedRows++;
                if ((row & 15) == 0) progress?.Report(35 + 50 * row / H);
            }

            log.AppendLine($"解码行数：{decodedRows}/{H}" + (decodedRows < H ? "（音频末尾不完整，剩余部分留黑）" : ""));

            if (mode.Robot36) FillRobot36Chroma(planes, chromaIsCb, chromaFound, W, H);

            // 空中信号常有局部时序跳变，那些行的 Y/色度采到的是别的行，画面上就是一条亮条纹。
            // 按上下都正常的行为它们做线性插值补掉。
            int repaired = RepairBrokenRows(planes, rowBad, mode, W, H, decodedRows);
            if (repaired > 0) log.AppendLine($"坏行修补：{repaired} 行按上下邻行插值");

            if (autoLevel)
            {
                double gain = ApplyAutoLevel(planes, mode, W, decodedRows);
                log.AppendLine($"自动色阶：增益 ×{gain:F2}" + (Math.Abs(gain - 1.0) > 0.05 ? "（音频电平偏小，已拉伸）" : "（电平正常）"));
            }

            progress?.Report(88);
            var bmp = ComposeBitmap(planes, mode, W, H);
            progress?.Report(100);

            return new DecodeResult { Image = bmp, ModeName = mode.Name, Log = log.ToString(), Truncated = decodedRows < H };
        }

        /// <summary>解一行。实时解码与整段解码共用这一份。</summary>
        internal static void DecodeRow(float[] freq, int fs, double t0, SstvMode mode,
            float[][] planes, int row, int W, bool[] chromaIsCb, bool[] chromaFound, float[] scratch,
            bool[] rowBad = null, double rowScale = 1.0)
        {
            // rowScale = 实测行周期 / 标称行周期。收发两端采样时钟偏差会让整行内容被拉长/压缩，
            // 表现就是画面沿一个方向斜切（竖线歪成斜线）；按实测比例缩放行内各段起止时间即可校正。
            if (rowScale < 0.9) rowScale = 0.9;
            if (rowScale > 1.1) rowScale = 1.1;
            if (mode.Robot36)
            {
                SampleBlock(freq, fs, t0 + 0.0120 * rowScale, 0.088 * rowScale, W, planes[CH_Y], row, W, scratch);
                // 4.5ms 隔断：1500Hz（黑）= R-Y，2300Hz（白）= B-Y
                float sep = FmDemod.Median(freq, (int)((t0 + 0.1002 * rowScale) * fs), (int)(0.0035 * rowScale * fs), scratch);
                chromaIsCb[row] = sep > 1900f;
                chromaFound[row] = true;
                SampleBlock(freq, fs, t0 + 0.1060 * rowScale, 0.044 * rowScale, W, planes[CH_R36], row, W, scratch);

                if (rowBad != null)
                {
                    // 分隔音只可能是 1500 或 2300；落在两者之间（或掉到 1200 同步、或高到噪声）
                    // 说明这一行采到的是别的东西，标成坏行，后面按邻行插值补掉。
                    bool okSep = (sep >= 1350f && sep <= 1700f) || sep >= 2150f;
                    float yMean = FmDemod.Median(freq, (int)((t0 + 0.014 * rowScale) * fs), (int)(0.070 * rowScale * fs), scratch);
                    bool okY = yMean >= 1350f && yMean <= 2450f;
                    if (!okSep || !okY) rowBad[row] = true;
                }
            }
            else
            {
                foreach (var b in mode.Blocks)
                {
                    double s = t0 + b.StartMs * rowScale / 1000.0;
                    if (b.Ch == CH_CR || b.Ch == CH_CB)
                    {
                        float[] half = new float[b.Px];
                        SampleBlock(freq, fs, s, b.LenMs * rowScale / 1000.0, b.Px, half, 0, b.Px, scratch);
                        float[] dst = planes[b.Ch == CH_CR ? CH_CR : CH_CB];
                        for (int i = 0; i < W; i++)
                            dst[row * W + i] = half[Math.Min(b.Px - 1, i * b.Px / W)];
                    }
                    else
                    {
                        SampleBlock(freq, fs, s, b.LenMs * rowScale / 1000.0, b.Px, planes[b.Ch], row, W, scratch);
                    }
                }
            }
        }

        /// <summary>坏行（时序跳变导致采错内容）按上下最近的好行做线性插值。</summary>
        internal static int RepairBrokenRows(float[][] planes, bool[] rowBad, SstvMode mode, int W, int H, int decodedRows)
        {
            int rows = Math.Min(H, decodedRows);
            int n = 0;
            for (int row = 0; row < rows; row++)
            {
                if (!rowBad[row]) continue;
                int up = row - 1; while (up >= 0 && rowBad[up]) up--;
                int dn = row + 1; while (dn < rows && rowBad[dn]) dn++;
                if (up < 0 && dn >= rows) continue;          // 整段都坏，交给自动色阶
                double f = up < 0 ? 1.0 : (dn >= rows ? 0.0 : (double)(row - up) / (dn - up));
                int a = up < 0 ? dn : up, b = dn >= rows ? up : dn;
                for (int p = 0; p < 7; p++)
                {
                    var pl = planes[p];
                    if (pl == null) continue;
                    for (int i = 0; i < W; i++)
                        pl[row * W + i] = (float)(pl[a * W + i] * (1 - f) + pl[b * W + i] * f);
                }
                n++;
            }
            return n;
        }

        /// <summary>Robot 36 的色差是隔行传输的（4:2:0），每两行共享同一组 Cr/Cb。</summary>
        internal static void FillRobot36Chroma(float[][] planes, bool[] chromaIsCb, bool[] found, int W, int H)
        {
            // 标准 Robot 36 的 Cr/Cb 由行号奇偶固定：逐行靠分隔音判定时，弱信号下只要一行判错，
            // 那一对行的色度就整片崩掉（表现为每隔几十行一条亮绿横纹）。所以先用全局投票定奇偶，
            // 再把每行的判定按行号统一套回去。
            int evenTot = 0, evenCb = 0, oddTot = 0, oddCb = 0;
            for (int row = 0; row < H; row++)
            {
                if (!found[row]) continue;
                if ((row & 1) == 0) { evenTot++; if (chromaIsCb[row]) evenCb++; }
                else { oddTot++; if (chromaIsCb[row]) oddCb++; }
            }
            bool? evenIsCb = null;
            if (evenTot >= 4) evenIsCb = (double)evenCb / evenTot > 0.5;
            else if (oddTot >= 4) evenIsCb = !((double)oddCb / oddTot > 0.5);
            if (evenIsCb.HasValue)
            {
                for (int row = 0; row < H; row++)
                    if (found[row]) chromaIsCb[row] = ((row & 1) == 0) == evenIsCb.Value;
            }

            for (int row = 0; row + 1 < H; row += 2)
            {
                int a = row, b = row + 1;
                if (!found[a] && !found[b]) continue;

                bool aIsCb = found[a] ? chromaIsCb[a] : !chromaIsCb[b];
                int crRow = aIsCb ? b : a;
                int cbRow = aIsCb ? a : b;
                if (!found[crRow] && found[cbRow]) { int t = crRow; crRow = cbRow; cbRow = t; }

                for (int i = 0; i < W; i++)
                {
                    if (found[crRow])
                    {
                        float v = planes[CH_R36][crRow * W + i];
                        planes[CH_CR][a * W + i] = planes[CH_CR][b * W + i] = v;
                    }
                    if (found[cbRow])
                    {
                        float u = planes[CH_R36][cbRow * W + i];
                        planes[CH_CB][a * W + i] = planes[CH_CB][b * W + i] = u;
                    }
                }
            }
        }

        /// <summary>按亮度直方图的 2%/98% 分位做拉伸，并把同一增益作用到色差上，修正接收电平偏小的问题。</summary>
        internal static double ApplyAutoLevel(float[][] planes, SstvMode mode, int W, int decodedRows)
        {
            int rows = Math.Max(1, decodedRows);
            int count = rows * W;
            var hist = new int[256];
            int total = 0;
            for (int i = 0; i < count; i++)
            {
                if (mode.YCbCr) { hist[Bin(planes[CH_Y][i])]++; total++; }
                else
                {
                    hist[Bin(planes[CH_R][i])]++; total++;
                    hist[Bin(planes[CH_G][i])]++; total++;
                    hist[Bin(planes[CH_B][i])]++; total++;
                }
            }
            if (total < 200) return 1.0;

            int lo = Percentile(hist, total, 0.02);
            int hi = Percentile(hist, total, 0.98);
            if (hi - lo < 24) return 1.0;

            double gain = 255.0 / (hi - lo);
            if (gain < 0.6) gain = 0.6;
            if (gain > 3.5) gain = 3.5;

            for (int i = 0; i < count; i++)
            {
                if (mode.YCbCr)
                {
                    planes[CH_Y][i] = (float)Math.Min(255.0, Math.Max(0.0, (planes[CH_Y][i] - lo) * gain));
                    planes[CH_CR][i] = (float)Math.Min(255.0, Math.Max(0.0, 128.0 + (planes[CH_CR][i] - 128.0) * gain));
                    planes[CH_CB][i] = (float)Math.Min(255.0, Math.Max(0.0, 128.0 + (planes[CH_CB][i] - 128.0) * gain));
                }
                else
                {
                    for (int c = 0; c <= 2; c++)
                        planes[c][i] = (float)Math.Min(255.0, Math.Max(0.0, (planes[c][i] - lo) * gain));
                }
            }
            return gain;
        }

        private static int Bin(float v)
        {
            int i = (int)(v + 0.5f);
            return i < 0 ? 0 : (i > 255 ? 255 : i);
        }

        private static int Percentile(int[] hist, int total, double p)
        {
            int target = (int)(total * p);
            int acc = 0;
            for (int i = 0; i < 256; i++)
            {
                acc += hist[i];
                if (acc >= target) return i;
            }
            return 255;
        }

        internal static Bitmap ComposeBitmap(float[][] planes, SstvMode mode, int W, int H)
        {
            var bmp = new Bitmap(W, H, PixelFormat.Format24bppRgb);
            var bd = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            try
            {
                byte[] rowBytes = new byte[bd.Stride];
                for (int y = 0; y < H; y++)
                {
                    for (int xp = 0; xp < W; xp++)
                    {
                        int idx = y * W + xp;
                        byte r, g, b;
                        if (mode.YCbCr)
                        {
                            float Y = planes[CH_Y][idx];
                            float cr = planes[CH_CR][idx] - 128f;
                            float cb = planes[CH_CB][idx] - 128f;
                            r = Clamp8(Y + 1.402f * cr);
                            g = Clamp8(Y - 0.344f * cb - 0.714f * cr);
                            b = Clamp8(Y + 1.772f * cb);
                        }
                        else
                        {
                            r = Clamp8(planes[CH_R][idx]);
                            g = Clamp8(planes[CH_G][idx]);
                            b = Clamp8(planes[CH_B][idx]);
                        }
                        int o = xp * 3;
                        rowBytes[o] = b;
                        rowBytes[o + 1] = g;
                        rowBytes[o + 2] = r;
                    }
                    Marshal.Copy(rowBytes, 0, bd.Scan0 + y * bd.Stride, rowBytes.Length);
                }
            }
            finally { bmp.UnlockBits(bd); }
            return bmp;
        }

        private static byte Clamp8(float v)
        {
            if (v < 0) return 0;
            if (v > 255) return 255;
            return (byte)(v + 0.5f);
        }

        /// <summary>在一个扫描段里逐像素取中位数，映射成 0~255。</summary>
        private static void SampleBlock(float[] f, int fs, double t0, double dur, int px, float[] dst, int row, int stride, float[] scratch)
        {
            // 收发两端对段的边界都会有零点几毫秒的误差，采样跨度留 1.5% 余量
            // （右端不越界），横向压缩不到 1%，肉眼看不出。
            double pxDur = dur / px * 0.985;
            int baseIdx = row * stride;
            for (int i = 0; i < px; i++)
            {
                // 取像素中心、只用中间 70% 的窗口：两端各有约 15% 不会被邻近
                // 的同步位/下一段扫到，避免最右一列串色。
                double center = t0 + (i + 0.5) * pxDur;
                int len = Math.Max(1, (int)(pxDur * fs * 0.7));
                int a = (int)(center * fs) - len / 2;
                if (a < 0) a = 0;
                if (a >= f.Length) { dst[baseIdx + i] = 0; continue; }
                if (a + len > f.Length) len = f.Length - a;
                float med = FmDemod.Median(f, a, len, scratch);
                float v = (med - 1500f) / 800f * 255f;
                if (v < 0) v = 0;
                if (v > 255) v = 255;
                dst[baseIdx + i] = v;
            }

            // 发送端与规范之间常有零点几毫秒的偏差，段首/段尾最后两三列会落到
            // 1500Hz 空白电平上（解出来是 0），在右边缘拉出一条杂色竖线。
            // 这里把紧扣首尾的这类像素用相邻像素顶掉，最多 6 列，不影响几何。
            int k = 0;
            while (k < 6 && dst[baseIdx + px - 1 - k] <= 2f && px - 1 - k > 0
                   && dst[baseIdx + px - 2 - k] > 2f)
            {
                dst[baseIdx + px - 1 - k] = dst[baseIdx + px - 2 - k];
                k++;
            }
            k = 0;
            while (k < 6 && dst[baseIdx + k] <= 2f && k + 1 < px
                   && dst[baseIdx + k + 1] > 2f)
            {
                dst[baseIdx + k] = dst[baseIdx + k + 1];
                k++;
            }
        }

        internal struct SyncRun { public double Start; public double LenMs; }

        /// <summary>
        /// 抗噪的同步脉冲检测：用滑动窗的均值/标准差判定「这一段真的是 1200Hz 单音」，
        /// 而不是靠单点瞬时频率落进容差（真实电波 + 噪声下单点判定几乎全被噪声打散）。
        /// </summary>
        internal static List<SyncRun> FindSyncRunsRobust(float[] f, int fs, float target, double fromSec, double toSec,
            double winMs = 5.0, double meanTol = 60.0, double stdTol = 170.0)
        {
            var list = new List<SyncRun>();
            if (f == null || f.Length < 64) return list;

            int n = f.Length;
            int w = Math.Max(8, (int)(winMs * fs / 1000.0));
            int hop = Math.Max(1, fs / 1000);
            int i0 = Math.Max(0, (int)(fromSec * fs));
            int i1 = Math.Min(n, (int)(toSec * fs));
            if (i1 - i0 < w * 2) return list;

            var ps = new double[n + 1];
            var ps2 = new double[n + 1];
            for (int i = 0; i < n; i++)
            {
                double v = f[i];
                ps[i + 1] = ps[i] + v;
                ps2[i + 1] = ps2[i] + v * v;
            }

            int half = w / 2;
            int firstC = i0 + half;
            int lastC = i1 - half;
            double meanTol2 = meanTol;
            double stdTol2 = stdTol;

            int runFirstC = -1, runLastC = -1;
            for (int c = firstC; c <= lastC; c += hop)
            {
                int a = c - half, b = a + w;
                double sum = ps[b] - ps[a];
                double sum2 = ps2[b] - ps2[a];
                double mean = sum / w;
                double var = Math.Max(0.0, sum2 / w - mean * mean);
                bool ok = Math.Abs(mean - target) <= meanTol2 && Math.Sqrt(var) <= stdTol2;

                if (ok)
                {
                    if (runFirstC < 0) { runFirstC = c; runLastC = c; }
                    else runLastC = c;
                }
                else if (runFirstC >= 0)
                {
                    AddRun(list, runFirstC, runLastC, w, hop, fs);
                    runFirstC = -1;
                }
            }
            if (runFirstC >= 0) AddRun(list, runFirstC, runLastC, w, hop, fs);
            return list;
        }

        private static void AddRun(List<SyncRun> list, int firstC, int lastC, int w, int hop, int fs)
        {
            // 窗中心从 firstC 到 lastC 都在门限内：脉冲大致从 firstC-w/2 开始，长度 ≈ (lastC-firstC)+w
            double start = (firstC - w / 2) / (double)fs;
            double lenMs = ((lastC - firstC) + w) * 1000.0 / fs;
            if (start < 0) start = 0;
            if (lenMs < 3.0 || lenMs > 30.0) return;
            list.Add(new SyncRun { Start = start, LenMs = lenMs });
        }

        internal static List<SyncRun> FindSyncRuns(float[] f, int fs, float target, float tol, double minSec)
        {
            var list = new List<SyncRun>();
            int minLen = Math.Max(2, (int)(minSec * fs));
            int n = f.Length, i = 0;
            while (i < n)
            {
                if (Math.Abs(f[i] - target) <= tol)
                {
                    int j = i;
                    while (j < n && Math.Abs(f[j] - target) <= tol) j++;
                    if (j - i >= minLen)
                        list.Add(new SyncRun { Start = (double)i / fs, LenMs = (j - i) * 1000.0 / fs });
                    i = j;
                }
                else i++;
            }
            return list;
        }

        /// <summary>用同步脉冲建立每行的起始时间，逐行就近校正，避免误差累积。
        /// lineScale 输出实测行周期/标称行周期，供行内时基缩放（斜切校正）使用。</summary>
        private static double[] BuildLineGrid(List<SyncRun> runs, double from, SstvMode mode, StringBuilder log, out double lineScale)
        {
            int H = mode.Height;
            double lineT = mode.LineMs / 1000.0;
            lineScale = 1.0;
            var starts = new double[H];
            double tol = lineT * 0.08 + 0.002;

            double bestStart = -1;
            int bestScore = -1;
            int candCount = 0;
            for (int ri = 0; ri < runs.Count; ri++)
            {
                double cand = runs[ri].Start;
                if (cand < from - 0.02) continue;
                if (cand > from + 3.0) break;
                if (++candCount > 40) break;

                int score = 0;
                for (int k = 1; k < H; k++)
                {
                    double pred = cand + k * lineT;
                    if (pred > cand + H * lineT) break;
                    if (NearestRunIndex(runs, pred, tol) >= 0) score++;
                }
                if (score > bestScore) { bestScore = score; bestStart = cand; }
            }

            if (bestStart < 0)
            {
                log.AppendLine("同步脉冲：未找到，按理想行周期解码（可能错位）。");
                for (int k = 0; k < H; k++) starts[k] = (from > 0 ? from : 0) + k * lineT;
                return starts;
            }

            log.AppendLine($"同步脉冲：首行 {bestStart:F3}s，行周期 {mode.LineMs:F2}ms，对齐 {bestScore}/{H - 1} 行。");

            // 用对齐上的同步点做一次最小二乘直线拟合：收发两端采样时钟有千分之几偏差，
            // 240 行累积下来就是十几毫秒（约 1/10 行），是竖条被拉歪、行间错位的主因。
            // 拟合出 t = a + b·k 之后按拟合值重建行起点，比逐行就近取同步稳得多。
            int used = 0;
            double sx = 0, sy = 0, sxx = 0, sxy = 0;
            for (int k = 0; k < H; k++)
            {
                double pred = bestStart + k * lineT;
                int idx = NearestRunIndex(runs, pred, tol);
                if (idx < 0) continue;
                double t = runs[idx].Start;
                sx += k; sy += t; sxx += (double)k * k; sxy += k * t;
                used++;
            }

            double a = bestStart, b = lineT;
            if (used >= 8)
            {
                double den = used * sxx - sx * sx;
                if (Math.Abs(den) > 1e-9)
                {
                    b = (used * sxy - sx * sy) / den;
                    a = (sy - b * sx) / used;
                }
            }

            // 拟合出的周期离标称太远说明对齐点里混了噪声，退回标称周期
            if (b < lineT * 0.94 || b > lineT * 1.06 || double.IsNaN(b)) b = lineT;
            if (double.IsNaN(a)) a = bestStart;
            lineScale = b / lineT;      // 斜切校正系数

            if (Math.Abs(b - lineT) > 0.00002)
                log.AppendLine($"行周期拟合：{b * 1000:F2}ms（标称 {mode.LineMs:F2}ms，用了 {used} 个同步点）");

            // 第二遍：按拟合直线重建。近处（3ms 内）有同步点就直接吸附；
            // 没有的话再放宽到 ±55ms 找一个（真实的空中信号常有上百毫秒的时序跳变，
            // 只靠全局直线会整行错位、画面出现横条），仍找不到才用预测值。
            int anchored = 0, widened = 0;
            for (int k = 0; k < H; k++)
            {
                double pred = a + b * k;
                int idx = NearestRunIndex(runs, pred, 0.003);
                if (idx >= 0) anchored++;
                else
                {
                    idx = NearestRunIndex(runs, pred, 0.055);
                    if (idx >= 0) widened++;
                }
                starts[k] = idx >= 0 ? runs[idx].Start : pred;
            }
            if (widened > 0)
                log.AppendLine($"逐行重锚：{anchored} 行就近对齐，{widened} 行在 ±55ms 内重新锚定");
            // 保证单调、且不早于扫描起点
            for (int k = 1; k < H; k++)
                if (starts[k] <= starts[k - 1]) starts[k] = starts[k - 1] + b;
            if (from > 0 && starts[0] < from - 0.02)
            {
                double shift = from - starts[0];
                for (int k = 0; k < H; k++) starts[k] += shift;
            }
            // 斜切系数：优先用最小二乘拟合的周期；拟合不可靠（同步点少/被钳回标称）时，
            // 改用逐行重锚后的首尾斜率，仍然是真实行周期的估计。
            if (used < 8 || Math.Abs(b - lineT) < 0.00002)
            {
                double slope = (starts[H - 1] - starts[0]) / Math.Max(1, H - 1);
                if (slope > lineT * 0.94 && slope < lineT * 1.06) lineScale = slope / lineT;
            }
            return starts;
        }

        private static int NearestRunIndex(List<SyncRun> runs, double t, double tol)
        {
            int best = -1;
            double bestD = double.MaxValue;
            for (int i = 0; i < runs.Count; i++)
            {
                double d = Math.Abs(runs[i].Start - t);
                if (d < bestD) { bestD = d; best = i; }
                if (runs[i].Start > t + 1.0) break;
            }
            return bestD <= tol ? best : -1;
        }

        private static SstvMode GuessModeByLinePeriod(List<SyncRun> runs, double duration, StringBuilder log)
        {
            var deltas = new List<double>();
            for (int i = 1; i < runs.Count && deltas.Count < 400; i++)
            {
                double d = runs[i].Start - runs[i - 1].Start;
                if (d > 0.03 && d < 3.0) deltas.Add(d * 1000);
            }
            if (deltas.Count == 0)
            {
                log.AppendLine("行周期：无法测量，默认按 Robot 36 解码。");
                return SstvModes.ByVis(8);
            }

            deltas.Sort();
            double median = deltas[deltas.Count / 2];
            SstvMode best = null;
            double bestErr = double.MaxValue;
            foreach (var m in SstvModes.All)
            {
                for (int mul = 1; mul <= 3; mul++)
                {
                    double err = Math.Abs(median - m.LineMs * mul);
                    if (err < bestErr) { bestErr = err; best = m; }
                }
            }
            log.AppendLine($"行周期实测约 {median:F1}ms，自动按 {best.Name} 解码（偏差 {bestErr:F1}ms）。");
            return best;
        }
    }
}

