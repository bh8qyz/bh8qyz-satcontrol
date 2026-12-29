using System;
using System.Collections.Generic;

namespace SatControl.Video.Auto
{
    /// <summary>Annex-B 裸流的拆分工具：NAL → 访问单元（AU）。</summary>
    internal static class Splitters
    {
        public static List<byte[]> SplitNals(byte[] d)
        {
            var list = new List<byte[]>();
            var starts = new List<int>();
            for (int i = 0; i + 2 < d.Length; i++)
            {
                if (d[i] == 0 && d[i + 1] == 0 && d[i + 2] == 1)
                {
                    starts.Add(i >= 1 && d[i - 1] == 0 ? i - 1 : i);
                    i += 2;
                }
            }
            for (int k = 0; k < starts.Count; k++)
            {
                int s = starts[k];
                int e = k + 1 < starts.Count ? starts[k + 1] : d.Length;
                if (e <= s) continue;
                var nal = new byte[e - s];
                Array.Copy(d, s, nal, 0, e - s);
                list.Add(nal);
            }
            return list;
        }

        public static int NalType(byte[] nal)
        {
            int i = 0;
            while (i + 2 < nal.Length && !(nal[i] == 0 && nal[i + 1] == 0 && nal[i + 2] == 1)) i++;
            int h = i + 3 < nal.Length ? i + 3 : nal.Length - 1;
            return h < 0 ? 0 : (nal[h] & 0x1F);
        }

        public static List<byte[]> GroupAus(List<byte[]> nals)
        {
            var aus = new List<byte[]>();
            var cur = new List<byte>();
            bool sawVcl = false;
            foreach (var nal in nals)
            {
                int t = NalType(nal);
                bool vcl = t == 1 || t == 5;
                if (vcl && sawVcl && cur.Count > 0)
                {
                    aus.Add(cur.ToArray());
                    cur = new List<byte>();
                    sawVcl = false;
                }
                if (!vcl && sawVcl && (t == 6 || t == 7 || t == 8 || t == 9))
                {
                    aus.Add(cur.ToArray());
                    cur = new List<byte>();
                    sawVcl = false;
                }
                cur.AddRange(nal);
                if (vcl) sawVcl = true;
            }
            if (cur.Count > 0) aus.Add(cur.ToArray());
            return aus;
        }

        public static bool HasIdr(byte[] au)
        {
            for (int i = 0; i + 3 < au.Length; i++)
                if (au[i] == 0 && au[i + 1] == 0 && au[i + 2] == 1 && (au[i + 3] & 0x1F) == 5) return true;
            return false;
        }
    }
}
