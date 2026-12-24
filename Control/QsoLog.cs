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
            catch { return list; }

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

        /// <summary>导出 ADIF（业余标准，可传 LoTW/eQSL/日志站）。stationCall 为本台呼号。</summary>
        public static void ExportAdif(string path, List<QsoRecord> list, string stationCall)
        {
            var sb = new StringBuilder();
            sb.AppendLine("ADIF 3.0.0");
            sb.AppendLine("<EOH>");
            foreach (var r in list)
            {
                sb.Append(AdifTag("STATION_CALLSIGN", stationCall));
                sb.Append(AdifTag("CALL", r.Call));
                sb.Append(AdifTag("QSO_DATE", ToAdifDate(r.Date)));
                sb.Append(AdifTag("TIME_ON", ToAdifTime(r.Time)));
                sb.Append(AdifTag("FREQ", r.Freq));
                sb.Append(AdifTag("MODE", r.Mode));
                sb.Append(AdifTag("SAT_NAME", r.Satellite));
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
