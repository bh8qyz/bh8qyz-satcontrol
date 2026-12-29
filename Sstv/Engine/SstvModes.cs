using System;
using System.Collections.Generic;

namespace SatControl.Sstv
{
    /// <summary>一个扫描段：从行起点算起的偏移（毫秒）开始，时长（毫秒），采样点数，写入哪个通道。</summary>
    internal sealed class Block
    {
        public int Ch;          // 0=R 1=G 2=B 3=Cr 4=Cb
        public double StartMs, LenMs;
        public int Px;          // 采样点数（可以小于图像宽度，解码时横向放大）
        public Block(int ch, double s, double l, int px) { Ch = ch; StartMs = s; LenMs = l; Px = px; }
    }

    internal sealed class SstvMode
    {
        public string Name;
        public int Vis;            // VIS 码
        public int Width, Height;
        public double LineMs;
        public bool YCbCr;         // true=亮度色差，false=RGB(G-B-R)
        public bool Robot36;       // 隔行色差 + 4:2:0
        public List<Block> Blocks = new List<Block>();

        public override string ToString() { return $"{Name}  {Width}×{Height}"; }
    }

    internal static class SstvModes
    {
        public const string AutoName = "自动识别";

        public static readonly List<SstvMode> All = Build();

        private static List<SstvMode> Build()
        {
            var list = new List<SstvMode>();

            // ---- Robot 36：320×240，150ms/行，Y + 隔行色差（R-Y / B-Y 交替），色彩 4:2:0 ----
            var r36 = new SstvMode
            {
                Name = "Robot 36",
                Vis = 8,
                Width = 320,
                Height = 240,
                LineMs = 150.0,
                YCbCr = true,
                Robot36 = true
            };
            r36.Blocks.Add(new Block(5, 12.0, 88.0, 320));   // 通道 5 = 亮度 Y
            r36.Blocks.Add(new Block(6, 106.0, 44.0, 320));  // 通道 6 = 隔行色差，由 4.5ms 隔断电平判定 Cr/Cb
            list.Add(r36);

            // ---- Robot 72：320×240，300ms/行 ----
            var r72 = New("Robot 72", 12, 320, 240, 300.0, true);
            r72.Blocks.Add(new Block(5, 18.0, 138.0, 320));
            r72.Blocks.Add(new Block(3, 159.0, 69.0, 320));
            r72.Blocks.Add(new Block(4, 231.0, 69.0, 320));
            list.Add(r72);

            // ---- Martin M1 / M2：逐行 G-B-R ----
            list.Add(Martin("Martin M1", 44, 320, 256, 446.446, 5.434, 146.432, 0.572));
            list.Add(Martin("Martin M2", 40, 160, 256, 226.798, 5.434, 73.216, 0.572));

            // ---- Scottie S1 / S2 / DX：G - 9ms 同步 - B - 9ms 同步 - R ----
            list.Add(Scottie("Scottie S1", 60, 320, 256, 138.24));
            list.Add(Scottie("Scottie S2", 56, 160, 256, 88.064));
            list.Add(Scottie("Scottie DX", 76, 320, 256, 345.6));

            // ---- PD 系列：Y-Cr-Cb，色差半宽 ----
            list.Add(Pd("PD 50", 93, 320, 240, 91.52));
            list.Add(Pd("PD 90", 95, 320, 240, 170.24));
            list.Add(Pd("PD 120", 94, 640, 480, 121.6));
            list.Add(Pd("PD 160", 96, 512, 384, 195.854));
            list.Add(Pd("PD 180", 97, 640, 480, 183.04));
            list.Add(Pd("PD 240", 98, 640, 480, 244.48));

            return list;
        }

        private static SstvMode New(string name, int vis, int w, int h, double line, bool ycbcr)
        {
            return new SstvMode { Name = name, Vis = vis, Width = w, Height = h, LineMs = line, YCbCr = ycbcr };
        }

        private static SstvMode Martin(string name, int vis, int w, int h, double line, double firstStart, double chMs, double gap)
        {
            var m = New(name, vis, w, h, line, false);
            double s = firstStart;
            m.Blocks.Add(new Block(1, s, chMs, w)); s += chMs + gap;   // G
            m.Blocks.Add(new Block(2, s, chMs, w)); s += chMs + gap;   // B
            m.Blocks.Add(new Block(0, s, chMs, w));                    // R
            return m;
        }

        private static SstvMode Scottie(string name, int vis, int w, int h, double chMs)
        {
            var m = New(name, vis, w, h, 10.5 + chMs * 3 + 18.0, false);
            m.Blocks.Add(new Block(1, 10.5, chMs, w));                     // G
            m.Blocks.Add(new Block(2, 10.5 + chMs + 9.0, chMs, w));        // B
            m.Blocks.Add(new Block(0, 10.5 + 2 * (chMs + 9.0), chMs, w));  // R
            return m;
        }

        private static SstvMode Pd(string name, int vis, int w, int h, double yMs)
        {
            var m = New(name, vis, w, h, 22.08 + yMs * 2, true);
            m.Blocks.Add(new Block(5, 22.08, yMs, w));                     // Y
            m.Blocks.Add(new Block(3, 22.08 + yMs, yMs / 2, w / 2));       // Cr
            m.Blocks.Add(new Block(4, 22.08 + yMs * 1.5, yMs / 2, w / 2)); // Cb
            return m;
        }

        public static SstvMode ByVis(int vis)
        {
            foreach (var m in All) if (m.Vis == vis) return m;
            return null;
        }

        public static SstvMode ByName(string name)
        {
            foreach (var m in All) if (string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)) return m;
            return null;
        }
    }
}

