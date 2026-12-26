using System;
using System.Collections.Generic;
using System.Linq;

namespace SatControl
{
    /// <summary>选星列表分组类别。</summary>
    public enum SatGroup
    {
        FmVoice,   // 双向 · FM 语音（可发射）
        Linear,     // 双向 · 线性 SSB/CW（可发射）
        Digital,    // 数字 Digipeater（仅监听）
        Sstv,       // SSTV / 遥测（仅下行）
        Beacon,     // 音乐 / 信标 400MHz（仅监听）
        Relay       // 自定义中继（地面台）
    }

    /// <summary>选星列表的一行：卫星×转发器，或一条自定义中继。</summary>
    public class SatListEntry
    {
        /// <summary>关联主条目（回填工作副本用）。中继同样用一个 SatelliteEntry 承载。</summary>
        public SatelliteEntry Base;
        /// <summary>本行对应的频道；null 表示主条目默认频道。</summary>
        public SatChannel Channel;
        /// <summary>回填主键（主条目 Key）。</summary>
        public string Key;
        public string Name;
        public SatGroup Group;
        public string Dir;
        public string Mode;
        public double DownMHz;
        public double UpMHz;
        public string Ctcss = "";
        public string RxCtcss = "";
        /// <summary>是否可发射（有上行转发器）。</summary>
        public bool Tx;
        public bool IsRelay;
        /// <summary>同主条目是否还有其他可选频道（二级下拉）。</summary>
        public bool IsMulti;
        public List<string> Tags = new List<string>();
        /// <summary>同主条目可在二级下拉切换的频道（不含默认频道）。</summary>
        public List<SatChannel> Channels = new List<SatChannel>();

        public string GroupText => GroupLabel(Group);
        /// <summary>详情卡用短分组名，避免长文案截断。</summary>
        public string GroupShort => GroupShortLabel(Group);

        public static string GroupLabel(SatGroup g)
        {
            switch (g)
            {
                case SatGroup.FmVoice: return "双向 · FM 语音";
                case SatGroup.Linear: return "双向 · 线性 SSB/CW";
                case SatGroup.Digital: return "仅听 · 数字 Digipeater";
                case SatGroup.Sstv: return "仅听 · SSTV / 遥测";
                case SatGroup.Beacon: return "仅听 · 音乐 / 信标";
                case SatGroup.Relay: return "自定义中继";
                default: return "";
            }
        }

        public static string GroupShortLabel(SatGroup g)
        {
            switch (g)
            {
                case SatGroup.FmVoice: return "FM 语音 · 双向";
                case SatGroup.Linear: return "线性 SSB/CW · 双向";
                case SatGroup.Digital: return "数字 Digipeater · 仅听";
                case SatGroup.Sstv: return "SSTV / 遥测 · 仅下行";
                case SatGroup.Beacon: return "音乐 / 信标 · 仅听";
                case SatGroup.Relay: return "自定义中继";
                default: return "";
            }
        }

        /// <summary>仅监听组（无模拟上行，锁发射）。</summary>
        public bool IsListenGroup =>
            Group == SatGroup.Digital || Group == SatGroup.Sstv || Group == SatGroup.Beacon;
    }

    /// <summary>从 ini 条目派生选星列表：分组 / 方向 / 模式 / 标签，跨组拆行。</summary>
    public static class SatListModel
    {
        public static readonly SatGroup[] GroupOrder =
        {
            SatGroup.FmVoice, SatGroup.Linear, SatGroup.Digital,
            SatGroup.Sstv, SatGroup.Beacon, SatGroup.Relay
        };

        /// <summary>频段代号：MHz → VHF/UHF/2.4G/10G/400M。</summary>
        public static string Band(double mhz)
        {
            if (mhz <= 0) return "—";
            if (mhz < 150) return "VHF";
            if (mhz < 300) return "UHF";
            if (mhz < 403) return "400M";
            if (mhz < 470) return "UHF";
            if (mhz < 3000) return "2.4G";
            return "10G";
        }

        /// <summary>派生方向标签。双向：发段/收段；仅听：收段。</summary>
        public static string DeriveDir(double down, double up, string hint)
        {
            if (!string.IsNullOrWhiteSpace(hint)) return hint.Trim();
            if (up > 0) return Band(up) + "/" + Band(down);
            return Band(down);
        }

        /// <summary>派生显示模式。双向条目 RF 模式优先；仅听条目备注图像/信标优先。</summary>
        public static string DeriveMode(string downMode, string note, string transponder, bool transmit)
        {
            var n = note ?? "";
            var m = (downMode ?? "").Trim().ToUpperInvariant();
            switch (m)
            {
                case "USB":
                case "LSB": return "SSB";
                case "CW": return "CW";
                case "AM": return "AM";
            }
            if (transmit)
            {
                if (m == "FM") return "FM";
                if (m == "DIG") return "DIG";
            }
            // 仅听：图像/信标优先于数字模式显示
            if (n.IndexOf("SSDV", StringComparison.OrdinalIgnoreCase) >= 0) return "SSDV";
            if (n.IndexOf("SSTV", StringComparison.OrdinalIgnoreCase) >= 0) return "SSTV";
            if (n.IndexOf("信标", StringComparison.OrdinalIgnoreCase) >= 0) return "信标";
            if (m == "DIG") return "DIG";
            if (m == "FM") return "FM";
            if ((transponder ?? "").Trim() == "线性") return "SSB";
            return m;
        }

        /// <summary>
        /// 派生分组。双向条目（有上行）只按转发器类型分 FM / 线性，备注里的信标/图像/数字字样不干扰；
        /// 仅听条目再细分：信标 → 图像(SSTV/SSDV) → 数字 digipeater。
        /// </summary>
        public static SatGroup DeriveGroup(double down, double up, string downMode, string transponder, string note)
        {
            var n = note ?? "";
            var m = (downMode ?? "").Trim().ToUpperInvariant();
            bool tx = up > 0 && (m == "FM" || m == "USB" || m == "LSB" || m == "CW" || m == "AM");
            bool linear = (transponder ?? "").Trim() == "线性" || m == "USB" || m == "LSB" || m == "CW";

            // 双向：仅分 FM / 线性
            if (tx) return linear ? SatGroup.Linear : SatGroup.FmVoice;

            // 仅听：信标（400MHz 段、音乐信标、纯信标状态）
            bool beacon = (down >= 400 && down < 410)
                || n.IndexOf("音乐", StringComparison.OrdinalIgnoreCase) >= 0
                || (n.IndexOf("信标", StringComparison.OrdinalIgnoreCase) >= 0
                    && n.IndexOf("SSDV", StringComparison.OrdinalIgnoreCase) < 0
                    && n.IndexOf("SSTV", StringComparison.OrdinalIgnoreCase) < 0 && m != "DIG");
            if (beacon) return SatGroup.Beacon;

            // 仅听：图像下行（SSTV/SSDV）优先于数字
            bool sstv = n.IndexOf("SSDV", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("SSTV", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Robot", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("机器人", StringComparison.OrdinalIgnoreCase) >= 0
                || m == "SSTV" || m == "SSDV";
            if (sstv) return SatGroup.Sstv;

            // 仅听：数字 digipeater / APRS
            bool digital = m == "DIG"
                || n.IndexOf("APRS", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("digipeater", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("分组", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("AX.25", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("数字", StringComparison.OrdinalIgnoreCase) >= 0;
            if (digital) return SatGroup.Digital;

            return SatGroup.Sstv;
        }

        private static List<string> BuildTags(SatListEntry e)
        {
            var tags = new List<string>();
            var n = !string.IsNullOrWhiteSpace(e.Channel?.Label) ? e.Channel.Label : (e.Base?.Note ?? "");
            if (e.IsRelay) tags.Add("地面台");
            else if (!e.Tx) tags.Add("仅听");
            if (!string.IsNullOrEmpty(e.Ctcss)) tags.Add("PL" + e.Ctcss);
            if (e.Base != null && e.Base.Inverting) tags.Add("倒相");
            if (n.IndexOf("无星历", StringComparison.OrdinalIgnoreCase) >= 0) tags.Add("无星历");
            if ((e.Mode == "SSTV" || e.Mode == "SSDV") && n.IndexOf("Robot36", StringComparison.OrdinalIgnoreCase) >= 0) tags.Add("Robot36");
            if (n.IndexOf("待核", StringComparison.OrdinalIgnoreCase) >= 0) tags.Add("待核");
            return tags;
        }

        /// <summary>
        /// 由卫星表 + 中继表构建列表行。主条目归主组；频道行按自身模式/备注跨组拆分。
        /// </summary>
        public static List<SatListEntry> Build(List<SatelliteEntry> sats, List<SatelliteEntry> relays)
        {
            var list = new List<SatListEntry>();

            foreach (var sat in sats ?? Enumerable.Empty<SatelliteEntry>())
            {
                if (sat == null) continue;
                // 主条目行
                var mainGroup = DeriveGroup(sat.DownMHz, sat.UpMHz, sat.DownMode, sat.Transponder, sat.Note);
                bool mainTx = (mainGroup == SatGroup.FmVoice || mainGroup == SatGroup.Linear) && sat.UpMHz > 0;
                var main = new SatListEntry
                {
                    Base = sat,
                    Key = sat.Key,
                    Name = sat.Name,
                    DownMHz = sat.DownMHz,
                    UpMHz = sat.UpMHz,
                    Ctcss = sat.Ctcss,
                    RxCtcss = sat.RxCtcss,
                    Tx = mainTx,
                    IsRelay = false,
                    Dir = DeriveDir(sat.DownMHz, mainTx ? sat.UpMHz : 0, sat.Dir),
                    Mode = DeriveMode(sat.DownMode, sat.Note, sat.Transponder, mainTx),
                    Group = mainGroup,
                    Channels = sat.AltChannels ?? new List<SatChannel>(),
                    IsMulti = (sat.AltChannels?.Count ?? 0) > 0
                };
                main.Tags = BuildTags(main);
                list.Add(main);

                // 频道行跨组拆分（默认频道已在主条目，其余频道各成一行）
                if (sat.AltChannels != null)
                {
                    foreach (var ch in sat.AltChannels)
                    {
                        if (ch == null) continue;
                        var chNote = ch.Label;
                        var chGroup = DeriveGroup(ch.DownMHz, ch.UpMHz, ch.DownMode, sat.Transponder, chNote);
                        bool chTx = (chGroup == SatGroup.FmVoice || chGroup == SatGroup.Linear) && ch.UpMHz > 0;
                        var ce = new SatListEntry
                        {
                            Base = sat,
                            Channel = ch,
                            Key = sat.Key,
                            Name = sat.Name,
                            DownMHz = ch.DownMHz,
                            UpMHz = ch.UpMHz,
                            Ctcss = sat.Ctcss,
                            RxCtcss = sat.RxCtcss,
                            Tx = chTx,
                            IsRelay = false,
                            Dir = DeriveDir(ch.DownMHz, chTx ? ch.UpMHz : 0, ""),
                            Mode = DeriveMode(ch.DownMode, chNote, sat.Transponder, chTx),
                            Group = chGroup,
                            Channels = sat.AltChannels,
                            IsMulti = true
                        };
                        ce.Tags = BuildTags(ce);
                        ce.Tags.Add(ch.Label);
                        list.Add(ce);
                    }
                }
            }

            foreach (var relay in relays ?? Enumerable.Empty<SatelliteEntry>())
            {
                if (relay == null) continue;
                var re = new SatListEntry
                {
                    Base = relay,
                    Key = relay.Key,
                    Name = relay.Name,
                    DownMHz = relay.DownMHz,
                    UpMHz = relay.UpMHz,
                    Ctcss = relay.Ctcss,
                    RxCtcss = relay.RxCtcss,
                    Tx = relay.UpMHz > 0,
                    IsRelay = true,
                    Dir = DeriveDir(relay.DownMHz, relay.UpMHz, relay.Dir),
                    Mode = string.IsNullOrWhiteSpace(relay.DownMode) ? "FM" : relay.DownMode,
                    Group = SatGroup.Relay
                };
                re.Tags = BuildTags(re);
                list.Add(re);
            }
            return list;
        }
    }
}
