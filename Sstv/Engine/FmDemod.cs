using System;

namespace SatControl.Sstv
{
    /// <summary>用希尔伯特变换做 FM 解调，得到逐采样的瞬时频率（Hz）。</summary>
    internal static class FmDemod
    {
        public static float[] Demodulate(float[] x, int fs)
        {
            int n = x.Length;
            int N = Fft.NextPow2(Math.Max(n, 8));
            double[] re = new double[N];
            double[] im = new double[N];
            for (int i = 0; i < n; i++) re[i] = x[i];

            Fft.Transform(re, im, false);

            // 频域带通（零相位、长核）：只留 SSTV 的 1000~2500Hz 附近，
            // 滤掉过载削顶产生的谐波与带外噪声，否则瞬时频率会被谐波拉偏。
            for (int k = 0; k <= N / 2; k++)
            {
                double g = BandGain((double)k * fs / N);
                if (g >= 1.0) continue;
                re[k] *= g; im[k] *= g;
                int m = N - k;
                if (m > 0 && m < N && m != k) { re[m] *= g; im[m] *= g; }
            }

            // 只保留正频率，幅度加倍，得到解析信号
            for (int k = 1; k < N / 2; k++) { re[k] *= 2; im[k] *= 2; }
            for (int k = N / 2 + 1; k < N; k++) { re[k] = 0; im[k] = 0; }

            Fft.Transform(re, im, true);

            float[] f = new float[n];
            for (int i = 0; i < n - 1; i++)
            {
                // z[i+1] * conj(z[i])
                double cr = re[i + 1] * re[i] + im[i + 1] * im[i];
                double ci = im[i + 1] * re[i] - re[i + 1] * im[i];
                double d = Math.Atan2(ci, cr);
                f[i] = (float)(d * fs / (2 * Math.PI));
            }
            if (n > 1) f[n - 1] = f[n - 2];
            return f;
        }

        /// <summary>带通增益：1000~2500Hz 全通，两侧用余弦过渡带。</summary>
        private static double BandGain(double f)
        {
            const double lo = 1000, loT = 600;      // 过渡带 600→1000
            const double hi = 2500, hiT = 3200;     // 过渡带 2500→3200
            if (f <= loT || f >= hiT) return 0.0;
            if (f >= lo && f <= hi) return 1.0;
            if (f < lo) return 0.5 - 0.5 * Math.Cos(Math.PI * (f - loT) / (lo - loT));
            return 0.5 - 0.5 * Math.Cos(Math.PI * (hiT - f) / (hiT - hi));
        }

        /// <summary>滑动平均，用于稳定同步脉冲检测。</summary>
        public static float[] Smooth(float[] f, int window)
        {
            if (window < 2) return f;
            int n = f.Length;
            double[] prefix = new double[n + 1];
            for (int i = 0; i < n; i++) prefix[i + 1] = prefix[i] + f[i];
            float[] o = new float[n];
            int half = window / 2;
            for (int i = 0; i < n; i++)
            {
                int a = Math.Max(0, i - half);
                int b = Math.Min(n, i + half + 1);
                o[i] = (float)((prefix[b] - prefix[a]) / (b - a));
            }
            return o;
        }

        /// <summary>取一段的中位数，抗噪。</summary>
        public static float Median(float[] f, int start, int len, float[] scratch)
        {
            if (len <= 0) return 1500f;
            start = Math.Max(0, Math.Min(start, f.Length - 1));
            len = Math.Min(len, f.Length - start);
            if (len <= 0) return 1500f;
            if (scratch == null || scratch.Length < len) scratch = new float[len];
            Array.Copy(f, start, scratch, 0, len);
            int mid = len / 2;
            // 小数组用插入排序足够快
            for (int i = 1; i < len; i++)
            {
                float v = scratch[i];
                int j = i - 1;
                while (j >= 0 && scratch[j] > v) { scratch[j + 1] = scratch[j]; j--; }
                scratch[j + 1] = v;
            }
            return (len & 1) == 1 ? scratch[mid] : 0.5f * (scratch[mid - 1] + scratch[mid]);
        }
    }
}

