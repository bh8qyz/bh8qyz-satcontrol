using System;
using System.Collections.Generic;

namespace SatControl
{
    /// <summary>
    /// 卫星的一个可用频道/转发器模式。
    /// 同一颗卫星可有多个频道（如 ISS 语音/分组/中继，AO-7 Mode A/B）。
    /// </summary>
    public class SatChannel
    {
        public string Label = "默认";
        public double DownMHz;
        public double UpMHz;
        public string DownMode = "USB";
        public string UpMode = "LSB";

        public SatChannel() { }

        public SatChannel(string label, double down, double up, string dm, string um)
        {
            Label = label; DownMHz = down; UpMHz = up; DownMode = dm; UpMode = um;
        }

        public override string ToString() => Label;
    }

    /// <summary>
    /// 业余卫星参数条目。
    /// ini 字段顺序：名称|下行MHz|上行MHz|下行模式|上行模式|转发器类型|倒相|备注
    /// 模式：USB / LSB / CW / FM / DIG；转发器：线性 / FM；倒相：是 / 否
    /// 附加频道行：主键#1=标签|下行|上行|下行模式|上行模式（挂在同主键卫星下）
    /// </summary>
    public class SatelliteEntry
    {
        public string Key;
        public string Name;
        public double DownMHz;
        public double UpMHz;
        public string DownMode = "USB";
        public string UpMode = "LSB";
        public string Transponder = "线性";
        public bool Inverting;
        public string Note = "";
        /// <summary>CTCSS/PL 亚音频率（Hz），无则为空。</summary>
        public string Ctcss = "";
        /// <summary>接收解亚音（中继下行 CTCSS，电台接收端解码），仅自定义中继可能有；无则为空。</summary>
        public string RxCtcss = "";
        /// <summary>频段方向标签（V/U、U/V、V/V、UHF、VHF、400M、GEO 等）；卫星由派生规则补，中继由用户填写。</summary>
        public string Dir = "";
        /// <summary>是否自定义中继（地面台，无 TLE）。</summary>
        public bool IsRelay = false;

        /// <summary>附加频道（不含默认频道）。</summary>
        public List<SatChannel> AltChannels = new List<SatChannel>();

        public static SatelliteEntry Parse(string key, string value)
        {
            var e = new SatelliteEntry { Key = key };
            var p = value.Split('|');
            if (p.Length < 3) return null;

            e.Name = p[0].Trim();
            e.DownMHz = double.Parse(p[1].Trim());
            e.UpMHz = double.Parse(p[2].Trim());

            if (p.Length >= 5)
            {
                e.DownMode = p[3].Trim();
                e.UpMode = p[4].Trim();
            }
            else if (p.Length == 4)
            {
                e.DownMode = p[3].Trim();
                e.UpMode = p[3].Trim();
            }

            if (p.Length >= 6) e.Transponder = p[5].Trim();
            if (p.Length >= 7) e.Inverting = IsTrue(p[6]);
            if (p.Length >= 8) e.Note = p[7].Trim();
            if (p.Length >= 9) e.Ctcss = p[8].Trim();
            if (p.Length >= 10) e.RxCtcss = p[9].Trim();

            // 备注里写了亚音时自动补到 CTCSS 字段（兼容 "67Hz"、"CTCSS 67Hz"、"PL 88.5Hz" 等写法）
            if (string.IsNullOrEmpty(e.Ctcss))
            {
                var m = System.Text.RegularExpressions.Regex.Match(e.Note, @"(\d+(?:\.\d+)?)\s*Hz");
                if (m.Success) e.Ctcss = m.Groups[1].Value;
            }
            return e;
        }

        /// <summary>解析一条附加频道（标签|下行|上行|下行模式|上行模式）。</summary>
        public static SatChannel ParseChannel(string value)
        {
            var p = value.Split('|');
            if (p.Length < 3) return null;
            var ch = new SatChannel
            {
                Label = p[0].Trim(),
                DownMHz = double.Parse(p[1].Trim()),
                UpMHz = double.Parse(p[2].Trim())
            };
            if (p.Length >= 5) { ch.DownMode = p[3].Trim(); ch.UpMode = p[4].Trim(); }
            else if (p.Length == 4) { ch.DownMode = p[3].Trim(); ch.UpMode = p[3].Trim(); }
            return ch;
        }

        private static bool IsTrue(string s)
        {
            s = s.Trim().ToLower();
            return s == "是" || s == "true" || s == "yes" || s == "1" || s == "y";
        }

        /// <summary>默认频道。</summary>
        public SatChannel DefaultChannel =>
            new SatChannel("默认", DownMHz, UpMHz, DownMode, UpMode);

        /// <summary>全部可选频道（默认 + 附加）。</summary>
        public List<SatChannel> AllChannels()
        {
            var list = new List<SatChannel> { DefaultChannel };
            list.AddRange(AltChannels);
            return list;
        }

        /// <summary>把某频道的频率/模式写入本条目，供跟踪与显示使用。</summary>
        public void ApplyChannel(SatChannel ch)
        {
            if (ch == null) return;
            DownMHz = ch.DownMHz;
            UpMHz = ch.UpMHz;
            DownMode = ch.DownMode;
            UpMode = ch.UpMode;
        }

        public string ModeText => string.Format("下行 {0} / 上行 {1}", DownMode, UpMode);

        public override string ToString() => Name;
    }
}
