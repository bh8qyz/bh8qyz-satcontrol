using System;
using System.Collections.Generic;
using System.IO;

namespace SatControl.Orbit
{
    /// <summary>
    /// 单点跟踪结果（站心坐标系）
    /// </summary>
    public class TrackResult
    {
        public bool Valid;
        public double Azimuth;      // 度，0-360
        public double Elevation;    // 度，-90 ~ 90
        public double RangeKm;      // 距离 km
        public double RangeRateMps; // 径向速度 m/s，正为远离
    }

    /// <summary>
    /// 一次过境预报（AOS / 最大仰角 / LOS）
    /// </summary>
    public class PassEntry
    {
        public DateTime RiseUtc;
        public double RiseAz;
        public double MaxEl;
        public DateTime MaxElUtc;
        public DateTime SetUtc;
        public double SetAz;
        public double DurationMin;

        public override string ToString()
        {
            return string.Format("{0:HH:mm} 升 {1,5:F1}°  最大 {2,5:F1}° {3:HH:mm}  降 {4:HH:mm}  {5:F1}分",
                RiseUtc.ToLocalTime(), RiseAz, MaxEl, MaxElUtc.ToLocalTime(),
                SetUtc.ToLocalTime(), DurationMin);
        }
    }

    /// <summary>
    /// 基于 SGP4 的自轨道解算与过境预报，不依赖 Orbitron。
    /// TLE 文件格式：每组三行——卫星名（与卫星表显示名一致）、第 1 行、第 2 行。
    /// </summary>
    public class Sgp4Tracker
    {
        private GroundSite _site;
        private readonly Dictionary<string, SgpTle> _tles =
            new Dictionary<string, SgpTle>(StringComparer.OrdinalIgnoreCase);
        // 传播器初始化较贵，按卫星缓存复用（TLE 重新加载时整体失效）
        private readonly Dictionary<string, Sgp4> _props =
            new Dictionary<string, Sgp4>(StringComparer.OrdinalIgnoreCase);

        public int TleCount => _tles.Count;

        /// <summary>最老一条 TLE 的历元距今多少天（整数，最小 0）；无 TLE 返回 -1。</summary>
        public int OldestTleDays
        {
            get
            {
                if (_tles.Count == 0) return -1;
                double max = 0;
                var now = DateTime.UtcNow;
                foreach (var t in _tles.Values)
                {
                    double d = (now - t.EpochUtc).TotalDays;
                    if (d > max) max = d;
                }
                return max < 0 ? 0 : (int)max;
            }
        }

        public Sgp4Tracker(double latDeg, double lonDeg, double altM)
        {
            _site = new GroundSite(latDeg, lonDeg, altM);
        }

        /// <summary>观测站坐标变更后重建观测点（经纬度度、海拔米）。</summary>
        public void UpdateSite(double latDeg, double lonDeg, double altM)
        {
            _site = new GroundSite(latDeg, lonDeg, altM);
        }

        public void LoadTleFile(string path)
        {
            _tles.Clear();
            _props.Clear();
            if (!File.Exists(path)) return;

            string name = null, line1 = null;
            foreach (var raw in File.ReadAllLines(path))
            {
                var t = raw.Trim();
                if (t.Length == 0 || t.StartsWith(";") || t.StartsWith("#")) continue;

                if (t.StartsWith("1 ") || t.StartsWith("2 "))
                {
                    if (t.StartsWith("1 "))
                    {
                        line1 = t;
                    }
                    else
                    {
                        if (name != null && line1 != null)
                        {
                            try { _tles[name] = SgpTle.Parse(name, line1, t); } catch { /* 跳过坏行 */ }
                        }
                        line1 = null;
                    }
                }
                else
                {
                    name = t;
                    line1 = null;
                }
            }
        }

        public bool HasTle(string satName) => satName != null && _tles.ContainsKey(satName);

        /// <summary>单点站心解算（自研 SGP4 传播 + 自研站心换算）。</summary>
        private void Eval(SgpTle tle, DateTime utc,
            out double azDeg, out double elDeg, out double rangeKm, out double rangeRateMps)
        {
            if (!_props.TryGetValue(tle.Name, out var prop))
            {
                prop = new Sgp4(tle);
                _props[tle.Name] = prop;
            }
            if (!prop.InitOk) throw new InvalidOperationException("SGP4 初始化失败：" + prop.InitError);

            double tsince = (utc - tle.EpochUtc).TotalMinutes;
            Vec3 pos, vel;
            prop.Propagate(tsince, out pos, out vel);
            _site.LookAngles(pos, vel, Sgp4.JulianDate(utc),
                out azDeg, out elDeg, out rangeKm, out rangeRateMps);
        }

        public TrackResult Track(string satName, DateTime utc)
        {
            var res = new TrackResult();
            if (string.IsNullOrEmpty(satName) || !_tles.TryGetValue(satName, out var tle)) return res;

            try
            {
                double az, el, range, rr;
                Eval(tle, utc, out az, out el, out range, out rr);
                res.Azimuth = az;
                res.Elevation = el;
                res.RangeKm = range;
                res.RangeRateMps = rr;     // 自研换算直接给出 m/s
                res.Valid = true;
            }
            catch
            {
                res.Valid = false;
            }
            return res;
        }

        /// <summary>
        /// 预报未来 hours 小时内仰角超过 minEl 的过境。
        /// </summary>
        public List<PassEntry> PredictPasses(string satName, DateTime fromUtc, double minEl, int hours, int stepSec = 30)
        {
            var result = new List<PassEntry>();
            if (string.IsNullOrEmpty(satName) || !_tles.TryGetValue(satName, out var tle)) return result;

            var end = fromUtc.AddHours(hours);
            var t = fromUtc;
            bool inPass = false;
            PassEntry pass = null;

            while (t < end)
            {
                double el = double.NaN, az = double.NaN;
                try
                {
                    double range, rangeRate;
                    Eval(tle, t, out az, out el, out range, out rangeRate);
                }
                catch { /* 单点解算失败，跳过该时刻 */ }

                if (!double.IsNaN(el))
                {
                    if (el >= minEl)
                    {
                        if (!inPass)
                        {
                            inPass = true;
                            pass = new PassEntry
                            {
                                RiseUtc = t,
                                RiseAz = az,
                                MaxEl = el,
                                MaxElUtc = t
                            };
                        }
                        else if (pass != null)
                        {
                            if (el > pass.MaxEl) { pass.MaxEl = el; pass.MaxElUtc = t; }
                        }
                    }
                    else if (inPass && pass != null)
                    {
                        pass.SetUtc = t;
                        pass.SetAz = az;
                        pass.DurationMin = (pass.SetUtc - pass.RiseUtc).TotalMinutes;
                        result.Add(pass);
                        inPass = false;
                        pass = null;
                    }
                }

                t = t.AddSeconds(stepSec);
            }

            if (inPass && pass != null)
            {
                pass.SetUtc = t;
                pass.DurationMin = (pass.SetUtc - pass.RiseUtc).TotalMinutes;
                result.Add(pass);
            }

            return result;
        }

        /// <summary>
        /// 取最近一次（或当前正在进行）过境在地平以上的完整 (az, el) 序列，供 3D 视图绘制预报弧。
        /// 若当前正在过境则收集当前段；尚未过境则收集下一段；离开地平后停止。
        /// </summary>
        public List<(double Az, double El)> PredictPassTrack(string satName, DateTime fromUtc, double minEl, int hours, int stepSec = 15)
        {
            var pts = new List<(double Az, double El)>();
            if (string.IsNullOrEmpty(satName) || !_tles.TryGetValue(satName, out var tle)) return pts;

            var end = fromUtc.AddHours(hours);
            var t = fromUtc;
            bool inPass = false;

            while (t < end)
            {
                double el = double.NaN, az = double.NaN;
                try
                {
                    double range, rangeRate;
                    Eval(tle, t, out az, out el, out range, out rangeRate);
                }
                catch { /* 单点解算失败，跳过 */ }

                if (!double.IsNaN(el))
                {
                    if (el >= minEl)
                    {
                        inPass = true;
                        pts.Add((az, el));
                    }
                    else if (inPass)
                    {
                        break; // 本次过境结束
                    }
                }

                t = t.AddSeconds(stepSec);
            }

            return pts;
        }
    }
}
