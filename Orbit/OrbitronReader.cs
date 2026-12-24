using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;

namespace SatControl.Orbit
{
    public class OrbitronData
    {
        public bool Found;
        public double? Azimuth;
        public double? Elevation;
    }

    /// <summary>
    /// 方式 B：读取 Orbitron 窗口文本，尽力解析方位/仰角。
    /// 说明：Orbitron 不同版本控件布局有差异，正则按常见 "Az 123.4 / El 45.6" 写法匹配；
    /// 若解析不到，结果 Found=false，回退到 SGP4 数据源。
    /// </summary>
    public static class OrbitronReader
    {
        private delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr hWnd, EnumProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern int GetWindowTextLength(IntPtr hWnd);

        public static OrbitronData Read()
        {
            var data = new OrbitronData();

            IntPtr hWnd = FindWindow(null, "Orbitron");
            if (hWnd == IntPtr.Zero) hWnd = FindByTitleContains("Orbitron");
            if (hWnd == IntPtr.Zero) return data;

            var texts = new List<string>();
            EnumChildWindows(hWnd, (h, l) =>
            {
                var len = GetWindowTextLength(h);
                if (len > 0)
                {
                    var sb = new StringBuilder(len + 1);
                    GetWindowText(h, sb, sb.Capacity);
                    texts.Add(sb.ToString());
                }
                return true;
            }, IntPtr.Zero);

            var joined = string.Join(" | ", texts);

            var mAz = Regex.Match(joined, @"(?:Az(?:imuth)?|方位)[^\d\-]*([\-0-9.]+)", RegexOptions.IgnoreCase);
            var mEl = Regex.Match(joined, @"(?:El(?:evation)?|仰角)[^\d\-]*([\-0-9.]+)", RegexOptions.IgnoreCase);

            if (mAz.Success && double.TryParse(mAz.Groups[1].Value, out var az))
            {
                data.Azimuth = az;
                data.Found = true;
            }
            if (mEl.Success && double.TryParse(mEl.Groups[1].Value, out var el))
            {
                data.Elevation = el;
                data.Found = true;
            }
            return data;
        }

        private static IntPtr FindByTitleContains(string part)
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows((h, l) =>
            {
                var len = GetWindowTextLength(h);
                if (len > 0)
                {
                    var sb = new StringBuilder(len + 1);
                    GetWindowText(h, sb, sb.Capacity);
                    if (sb.ToString().IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        found = h;
                        return false;
                    }
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }
    }
}
