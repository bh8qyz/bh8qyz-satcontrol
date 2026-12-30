using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace SatControl
{
    /// <summary>一条通联（QSO）记录。字段为标准卫星 QSO 口径，全部字符串便于表格直接编辑。</summary>
    public class QsoRecord
    {
        public string Date = "";       // YYYY-MM-DD（UTC）
        public string Time = "";       // HH:mm（UTC）
        public string Satellite = "";
        public string Freq = "";      // MHz
        public string Mode = "";
        public string Call = "";       // 对方呼号
        public string RstSent = "";    // 我发 RST
        public string RstRcvd = "";   // 我收 RST
        public string Qth = "";
        public string Name = "";       // 对方姓名（表头“我方”）
        public string Equipment = "";   // 对方设备型号
        public string Self = "";       // 己方（我方操作人）
        public string Antenna = "";    // 对方天线
        public string Power = "";      // 对方功率
        public string Qsl = "";        // QSL 交换/寄出状态
        public string Remark = "";
    }

    /// <summary>通联日志本地存储：CSV（UTF-8 BOM）读写 + CSV / ADIF 导出。不依赖第三方库。</summary>
    public static class QsoLogStore
    {
        // 界面/CSV 列序（16 列）：日期 时间 卫星 频率 模式 呼号 收 发 QTH 设备 己方 我方 天线 功率 QSL 备注
        public static readonly string[] CsvHeaders =
        {
            "日期", "时间", "卫星", "频率MHz", "模式", "对方呼号", "收RST", "发RST",
            "QTH", "设备", "己方", "我方", "天线", "功率", "QSL", "备注"
        };

        public static string DefaultPath()
        {
            var dir = Path.Combine(Application.StartupPath, "logs");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "qso-log.csv");
        }

        public static List<QsoRecord> Load(string path)
        {
            var list = new List<QsoRecord>();
            if (!File.Exists(path)) return list;
            string[] lines;
            try { lines = File.ReadAllLines(path, Encoding.UTF8); }
            catch (Exception ex)
            {
                try { SatControl.Log.Warn("[qso] 读取日志失败：" + ex.Message); } catch { }
                return list;
            }

            for (int i = 1; i < lines.Length; i++) // 跳过表头
            {
                if (string.IsNullOrWhiteSpace(lines[i])) continue;
                var f = ParseCsvLine(lines[i]);
                var r = FromFields(f);
                if (IsBlank(r)) continue;   // 丢弃未填实质信息的空壳记录
                list.Add(r);
            }
            return list;
        }

        /// <summary>按当前 16 列序解析；旧的 11 列记录按旧序兼容映射，新增字段留空。</summary>
        private static QsoRecord FromFields(string[] f)
        {
            var r = new QsoRecord();
            if (f.Length <= 11)
            {
                // 旧序：日期 时间 卫星 频率 模式 呼号 发RST 收RST 姓名 QTH 备注
                r.Date = At(f, 0); r.Time = At(f, 1); r.Satellite = At(f, 2);
                r.Freq = At(f, 3); r.Mode = At(f, 4); r.Call = At(f, 5);
                r.RstSent = At(f, 6); r.RstRcvd = At(f, 7); r.Name = At(f, 8);
                r.Qth = At(f, 9); r.Remark = At(f, 10);
            }
            else
            {
                r.Date = At(f, 0); r.Time = At(f, 1); r.Satellite = At(f, 2);
                r.Freq = At(f, 3); r.Mode = At(f, 4); r.Call = At(f, 5);
                r.RstRcvd = At(f, 6); r.RstSent = At(f, 7); r.Qth = At(f, 8);
                r.Equipment = At(f, 9); r.Self = At(f, 10); r.Name = At(f, 11);
                r.Antenna = At(f, 12); r.Power = At(f, 13); r.Qsl = At(f, 14);
                r.Remark = At(f, 15);
            }
            return r;
        }

        private static string At(string[] f, int i) => i < f.Length ? (f[i] ?? "") : "";

        public static void Save(string path, List<QsoRecord> list)
        {
            var sb = new StringBuilder();
            sb.AppendLine(string.Join(",", CsvHeaders));
            foreach (var r in list)
            {
                if (IsBlank(r)) continue;   // 空壳记录不落盘
                sb.AppendLine(string.Join(",",
                    Csv(r.Date), Csv(r.Time), Csv(r.Satellite), Csv(r.Freq), Csv(r.Mode),
                    Csv(r.Call), Csv(r.RstRcvd), Csv(r.RstSent), Csv(r.Qth), Csv(r.Equipment),
                    Csv(r.Self), Csv(r.Name), Csv(r.Antenna), Csv(r.Power), Csv(r.Qsl), Csv(r.Remark)));
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true)); // 带 BOM，Excel 中文不乱码
        }

        /// <summary>是否为空壳：除自动带出的日期/时间/卫星/频率/模式外，实质通联信息全部为空。</summary>
        public static bool IsBlank(QsoRecord r)
        {
            return string.IsNullOrWhiteSpace(r.Call)
                && string.IsNullOrWhiteSpace(r.RstRcvd)
                && string.IsNullOrWhiteSpace(r.RstSent)
                && string.IsNullOrWhiteSpace(r.Qth)
                && string.IsNullOrWhiteSpace(r.Equipment)
                && string.IsNullOrWhiteSpace(r.Self)
                && string.IsNullOrWhiteSpace(r.Name)
                && string.IsNullOrWhiteSpace(r.Antenna)
                && string.IsNullOrWhiteSpace(r.Power)
                && string.IsNullOrWhiteSpace(r.Qsl)
                && string.IsNullOrWhiteSpace(r.Remark);
        }

        /// <summary>
        /// 导出 ADIF（业余标准，可传 LoTW/eQSL/日志站）。
        /// stationCall 为本台呼号，myGrid 为本台网格（Maidenhead 6 位）。
        /// 卫星 QSO 按 LoTW 规矩补 BAND + PROP_MODE=SAT，否则上传会被判记录不完整。
        /// </summary>
        public static void ExportAdif(string path, List<QsoRecord> list, string stationCall, string myGrid = "")
        {
            var sb = new StringBuilder();
            sb.AppendLine("ADIF 3.0.0");
            sb.AppendLine("<EOH>");
            foreach (var r in list)
            {
                sb.Append(AdifTag("STATION_CALLSIGN", stationCall));
                sb.Append(AdifTag("MY_GRIDSQUARE", myGrid));
                sb.Append(AdifTag("CALL", r.Call));
                sb.Append(AdifTag("QSO_DATE", ToAdifDate(r.Date)));
                sb.Append(AdifTag("TIME_ON", ToAdifTime(r.Time)));
                sb.Append(AdifTag("FREQ", r.Freq));
                sb.Append(AdifTag("BAND", BandOf(r.Freq)));
                sb.Append(AdifTag("MODE", r.Mode));
                sb.Append(AdifTag("SAT_NAME", r.Satellite));
                if (!string.IsNullOrWhiteSpace(r.Satellite)) sb.Append(AdifTag("PROP_MODE", "SAT"));
                sb.Append(AdifTag("RST_SENT", r.RstSent));
                sb.Append(AdifTag("RST_RCVD", r.RstRcvd));
                sb.Append(AdifTag("NAME", r.Name));
                sb.Append(AdifTag("QTH", r.Qth));
                sb.Append(AdifTag("ANTENNA", r.Antenna));
                sb.Append(AdifTag("TX_PWR", r.Power));
                sb.Append(AdifTag("QSL_RCVD", r.Qsl));
                sb.Append(AdifTag("COMMENT", r.Remark));
                sb.AppendLine("<EOR>");
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        /// <summary>按频率（MHz）推 ADIF 的 BAND 名称；识别不了返回空（不写该字段）。</summary>
        public static string BandOf(string freqMHz)
        {
            double mhz;
            if (!double.TryParse((freqMHz ?? "").Trim(), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out mhz) || mhz <= 0) return "";

            // HF 业余波段（含 WARC）
            if (mhz >= 1.8 && mhz <= 2.0) return "160m";
            if (mhz >= 3.5 && mhz <= 4.0) return "80m";
            if (mhz >= 5.3 && mhz <= 5.4) return "60m";
            if (mhz >= 7.0 && mhz <= 7.3) return "40m";
            if (mhz >= 10.1 && mhz <= 10.15) return "30m";
            if (mhz >= 14.0 && mhz <= 14.35) return "20m";
            if (mhz >= 18.068 && mhz <= 18.168) return "17m";
            if (mhz >= 21.0 && mhz <= 21.45) return "15m";
            if (mhz >= 24.89 && mhz <= 24.99) return "12m";
            if (mhz >= 28.0 && mhz <= 29.7) return "10m";
            // VHF / UHF / SHF（卫星常用）
            if (mhz >= 50 && mhz <= 54) return "6m";
            if (mhz >= 144 && mhz <= 148) return "2m";
            if (mhz >= 220 && mhz <= 225) return "1.25m";
            if (mhz >= 420 && mhz <= 450) return "70cm";
            if (mhz >= 902 && mhz <= 928) return "33cm";
            if (mhz >= 1240 && mhz <= 1300) return "23cm";
            if (mhz >= 2300 && mhz <= 2450) return "13cm";
            if (mhz >= 3300 && mhz <= 3500) return "9cm";
            if (mhz >= 5650 && mhz <= 5925) return "6cm";
            if (mhz >= 10000 && mhz <= 10500) return "3cm";
            return "";
        }

        /// <summary>经纬度转 Maidenhead 6 位网格（如 27.54N/106.83E → OL39...）。</summary>
        public static string ToGrid(double lat, double lon)
        {
            if (double.IsNaN(lat) || double.IsNaN(lon)) return "";
            lon += 180.0; lat += 90.0;
            int lonField = (int)(lon / 20.0), latField = (int)(lat / 10.0);
            double lonRem = lon - lonField * 20.0, latRem = lat - latField * 10.0;
            int lonSq = (int)(lonRem / 2.0), latSq = (int)(latRem / 1.0);
            double lonSub = (lonRem - lonSq * 2.0) / (2.0 / 24.0);
            double latSub = (latRem - latSq * 1.0) / (1.0 / 24.0);
            char a = (char)('A' + lonField), b = (char)('A' + latField);
            return string.Format("{0}{1}{2}{3}{4}{5}", a, b, lonSq, latSq,
                (char)('a' + Math.Min(23, Math.Max(0, (int)lonSub))),
                (char)('a' + Math.Min(23, Math.Max(0, (int)latSub))));
        }

        private static string AdifTag(string name, string value)
        {
            value = (value ?? "").Trim();
            if (value.Length == 0) return "";
            return string.Format("<{0}:{1}>{2} ", name, Encoding.UTF8.GetByteCount(value), value);
        }

        private static string ToAdifDate(string d)
        {
            d = (d ?? "").Trim();
            if (DateTime.TryParse(d, out var dt)) return dt.ToString("yyyyMMdd");
            return d.Replace("-", "").Replace("/", "");
        }

        private static string ToAdifTime(string t)
        {
            t = (t ?? "").Trim();
            if (DateTime.TryParse(t, out var dt)) return dt.ToString("HHmm");
            return t.Replace(":", "").Replace(" ", "");
        }

        private static string Csv(string s)
        {
            s = s ?? "";
            if (s.Contains(",") || s.Contains("\"") || s.Contains("\n") || s.Contains("\r"))
                return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }

        private static string[] ParseCsvLine(string line)
        {
            var fields = new List<string>();
            var sb = new StringBuilder();
            bool inQuote = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (inQuote)
                {
                    if (c == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                        else inQuote = false;
                    }
                    else sb.Append(c);
                }
                else
                {
                    if (c == '"') inQuote = true;
                    else if (c == ',') { fields.Add(sb.ToString()); sb.Clear(); }
                    else sb.Append(c);
                }
            }
            fields.Add(sb.ToString());
            return fields.ToArray();
        }
    }
}
