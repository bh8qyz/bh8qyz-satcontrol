using System;

namespace SatControl.Sstv
{
    internal sealed class VisResult
    {
        public bool Found;
        public int RawCode = -1;          // 7 位数据（LSB 在前）
        public int Code = -1;             // 校正后（识别为合法模式）
        public double ImageStart;         // 图像开始时间（秒，用于找第一行同步）
        public string Note = "";
    }

    /// <summary>
    /// VIS 头识别：1900Hz 前导 300ms → 1200Hz 间隔 10ms → 1900Hz 300ms → 起始位(1200, 30ms)
    /// → 7 个数据位(1100=0 / 1300=1，每比特 30ms) → 奇偶位 → 停止位(1200)。
    /// 做法是在前几秒里逐个 1ms 位置试解，靠「解出来的码是合法模式 + 奇偶校验通过」定案，
    /// 比先找脉冲边界更抗毛刺。
    /// </summary>
    internal static class VisDetector
    {
        private const int Tol1900 = 170;

        public static VisResult Detect(float[] f, int fs, Action<string> trace = null)
        {
            var r = new VisResult();
            int n = f.Length;
            double total = (double)n / fs;
            double scanEnd = Math.Min(3.0, total - 0.35);
            var scratch = new float[Math.Max(256, (int)(0.03 * fs) + 8)];

            for (double t = 0.02; t < scanEnd; t += 0.001)
            {
                // 起始位之前约 250~300ms 应该是 1900Hz 前导（录音被截掉开头时按实际长度放低要求）
                double leaderFrom = Math.Max(0, t - 0.30);
                if (t - leaderFrom < 0.12) continue;
                if (!MostlyAround(f, fs, leaderFrom, t - 0.035, 1900, Tol1900, 0.80)) continue;

                // 起始位：紧邻 t 之前的 30ms 是 1200Hz
                float sb = FmDemod.Median(f, (int)((t - 0.026) * fs), (int)(0.020 * fs), scratch);
                if (Math.Abs(sb - 1200f) > 95f) continue;

                if (!TryDecodeBits(f, fs, t, scratch, out int bits)) continue;

                int code = bits & 0x7F;
                int parity = (bits >> 7) & 1;
                int ones = 0;
                for (int i = 0; i < 7; i++) if (((code >> i) & 1) != 0) ones++;
                bool parityOk = ((ones + parity) % 2) == 0;

                int resolved = -1;
                string note = "";
                if (SstvModes.ByVis(code) != null && parityOk)
                {
                    resolved = code;
                    note = $"数据位 {Bin(code)}（十进制 {code}），奇偶校验通过";
                }
                else if (SstvModes.ByVis(0x7F & ~code) != null)
                {
                    int inv = 0x7F & ~code;
                    resolved = inv;
                    note = $"数据位 {Bin(code)} 按位取反后为 {Bin(inv)}（十进制 {inv}），匹配到 {SstvModes.ByVis(inv).Name}";
                }

                if (resolved < 0) continue;

                r.Found = true;
                r.RawCode = code;
                r.Code = resolved;
                r.ImageStart = t + 8 * 0.030 + 0.030;
                r.Note = note + (parityOk ? "" : "；奇偶位不匹配，按反相处理");
                trace?.Invoke($"VIS @{t:F3}s：{r.Note}");
                return r;
            }

            trace?.Invoke("VIS：前 3 秒内没有找到可解的模式码");
            return r;
        }

        private static string Bin(int v)
        {
            return Convert.ToString(v, 2).PadLeft(7, '0');
        }

        /// <summary>从 t 开始按 30ms 一格取 8 个比特，每个比特取中间 20ms 的中位频率。</summary>
        private static bool TryDecodeBits(float[] f, int fs, double t, float[] scratch, out int bits)
        {
            bits = 0;
            int n = f.Length;
            for (int k = 0; k < 8; k++)
            {
                double bs = t + k * 0.030 + 0.005;
                double be = bs + 0.020;
                int a = (int)(bs * fs), len = (int)((be - bs) * fs);
                if (a + len >= n) return false;
                float med = FmDemod.Median(f, a, len, scratch);
                if (med < 980f || med > 1420f) return false;    // 超出 1100/1300 的容差范围
                if (Math.Abs(med - 1200f) < 55f) return false;  // 落在 1200 附近，不是有效比特
                if (med > 1200f) bits |= 1 << k;
            }
            return true;
        }

        private static bool MostlyAround(float[] f, int fs, double t0, double t1, float target, float tol, double fraction)
        {
            if (t0 < 0) t0 = 0;
            int a = (int)(t0 * fs);
            int b = Math.Min(f.Length, (int)(t1 * fs));
            if (b - a < 10) return false;
            int ok = 0;
            for (int i = a; i < b; i++) if (Math.Abs(f[i] - target) <= tol) ok++;
            return (double)ok / (b - a) >= fraction;
        }
    }
}

