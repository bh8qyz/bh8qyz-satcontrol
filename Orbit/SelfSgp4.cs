using System;
using System.Collections.Generic;
using System.Globalization;

namespace SatControl.Orbit
{
    /// <summary>三维向量（km / km·s⁻¹）。</summary>
    public struct Vec3
    {
        public double X, Y, Z;
        public Vec3(double x, double y, double z) { X = x; Y = y; Z = z; }
        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public override string ToString() => string.Format(CultureInfo.InvariantCulture, "({0:F3},{1:F3},{2:F3})", X, Y, Z);
    }

    /// <summary>两行根数（TLE）与解析字段，角度已转弧度、平均角速度转 rad/min。</summary>
    public sealed class SgpTle
    {
        public string Name;
        public int SatNum;
        public DateTime EpochUtc;          // TLE 历元（UTC）
        public double Inclo;               // 倾角 rad
        public double Nodeo;               // 升交点赤经 rad
        public double Ecco;                // 偏心率
        public double Argpo;               // 近地点幅角 rad
        public double Mo;                  // 平近点角 rad
        public double NoKozai;             // 平均角速度 rad/min（kozai）
        public double Bstar;               // 阻力项 1/earth radii
        public int RevNumber;
        public string Raw1, Raw2;          // 原始两行文本（供参考实现复用）

        public const double Deg2Rad = Math.PI / 180.0;

        /// <summary>按固定列宽解析一行 TLE；失败抛异常。</summary>
        public static SgpTle Parse(string name, string l1, string l2)
        {
            if (l1 == null || l2 == null) throw new ArgumentNullException();
            l1 = l1.PadRight(69); l2 = l2.PadRight(69);
            if (l1[0] != '1' || l2[0] != '2') throw new FormatException("TLE 行标识不正确");

            var t = new SgpTle { Name = (name ?? "").Trim(), Raw1 = l1, Raw2 = l2 };
            t.SatNum = int.Parse(l1.Substring(2, 5).Trim(), CultureInfo.InvariantCulture);

            // 历元：YYDDD.DDDDDDDD
            int yy = int.Parse(l1.Substring(18, 2).Trim(), CultureInfo.InvariantCulture);
            double dayOfYear = double.Parse(l1.Substring(20, 12).Trim(), CultureInfo.InvariantCulture);
            int year = yy < 57 ? 2000 + yy : 1900 + yy;
            t.EpochUtc = new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(dayOfYear - 1.0);

            t.Bstar = ParseExp(l1.Substring(53, 8));

            t.Inclo = double.Parse(l2.Substring(8, 8).Trim(), CultureInfo.InvariantCulture) * Deg2Rad;
            t.Nodeo = double.Parse(l2.Substring(17, 8).Trim(), CultureInfo.InvariantCulture) * Deg2Rad;
            t.Ecco = double.Parse("0." + l2.Substring(26, 7).Trim(), CultureInfo.InvariantCulture);
            t.Argpo = double.Parse(l2.Substring(34, 8).Trim(), CultureInfo.InvariantCulture) * Deg2Rad;
            t.Mo = double.Parse(l2.Substring(43, 8).Trim(), CultureInfo.InvariantCulture) * Deg2Rad;
            t.NoKozai = double.Parse(l2.Substring(52, 11).Trim(), CultureInfo.InvariantCulture) * 2.0 * Math.PI / 1440.0;
            string rev = l2.Substring(63, 5).Trim();
            t.RevNumber = rev.Length > 0 ? int.Parse(rev, CultureInfo.InvariantCulture) : 0;
            return t;
        }

        /// <summary>解析 TLE 的紧凑指数（如 " 33604-4" / "-11606-4"）。</summary>
        private static double ParseExp(string s)
        {
            s = s.Trim();
            if (s.Length == 0) return 0;
            char sign = '+';
            if (s[0] == '-' || s[0] == '+') { sign = s[0]; s = s.Substring(1).Trim(); }
            if (s.Length < 6) return 0;
            string mant = s.Substring(0, s.Length - 2);
            string expPart = s.Substring(s.Length - 2);
            double m = double.Parse("0." + mant, CultureInfo.InvariantCulture);
            int e = int.Parse(expPart.Trim().Replace("+", ""), CultureInfo.InvariantCulture);
            double v = m * Math.Pow(10, e);
            return sign == '-' ? -v : v;
        }

        /// <summary>历元距 1949-12-31 00:00 的天数（SGP4 内部使用）。</summary>
        public double EpochDays1949 => (EpochUtc - new DateTime(1949, 12, 31, 0, 0, 0, DateTimeKind.Utc)).TotalDays;
    }

    /// <summary>
    /// 自研 SGP4 传播器（Vallado 2006 / Spacetrack Report #3 公式），近地轨道。
    /// 说明：本版为近地 SGP4，不含 SDP4 的日月长周期修正项，深空目标精度见对比报告。
    /// </summary>
    public sealed class Sgp4
    {
        public const double RadiusEarthKm = 6378.135;
        public const double Mu = 398600.8;
        public static readonly double Xke = 60.0 / Math.Sqrt(RadiusEarthKm * RadiusEarthKm * RadiusEarthKm / Mu);
        public const double J2 = 0.001082616;
        public const double J3 = -0.00000253881;
        public const double J4 = -0.00000165597;
        public static readonly double J3oj2 = J3 / J2;
        public static readonly double Vkmpersec = RadiusEarthKm * Xke / 60.0;
        private const double TwoPi = 2.0 * Math.PI;
        private const double X2O3 = 2.0 / 3.0;

        // —— 初始化后的常量 ——
        private readonly SgpTle _tle;
        private double _noUnkozai, _ao, _con41, _con42, _cosio, _cosio2, _sinio, _eccsq, _omeosq, _rteosq;
        private double _c1, _c2, _c3, _c4, _c5, _eta, _etasq, _eeta, _psisq, _tsi, _sfour, _qzms24, _pinvsq;
        private double _mdot, _argpdot, _nodedot, _omgcof, _xmcof, _nodecf, _t2cof, _xlcof, _aycof, _delmo, _sinmao;
        private double _x7thm1, _x1mth2;
        private double _d2, _d3, _d4, _t3cof, _t4cof, _t5cof;
        private int _isimp;
        public bool NearEarth { get; private set; }
        public bool InitOk { get; private set; }
        public string InitError { get; private set; }
        public double PerigeeKm { get; private set; }
        public double PeriodMin => TwoPi / _tle.NoKozai;

        public Sgp4(SgpTle tle)
        {
            _tle = tle;
            try { Init(); InitOk = true; }
            catch (Exception ex) { InitOk = false; InitError = ex.Message; }
        }

        private static double Pow(double x, double y) => Math.Pow(x, y);

        private void Init()
        {
            double ecco = _tle.Ecco, inclo = _tle.Inclo, noKozai = _tle.NoKozai, argpo = _tle.Argpo, mo = _tle.Mo;
            _eccsq = ecco * ecco;
            _omeosq = 1.0 - _eccsq;
            _rteosq = Math.Sqrt(_omeosq);
            _cosio = Math.Cos(inclo);
            _cosio2 = _cosio * _cosio;

            double ak = Pow(Xke / noKozai, X2O3);
            double d1 = 0.75 * J2 * (3.0 * _cosio2 - 1.0) / (_rteosq * _omeosq);
            double del = d1 / (ak * ak);
            double adel = ak * (1.0 - del * del - del * (1.0 / 3.0 + 134.0 * del * del / 81.0));
            del = d1 / (adel * adel);
            _noUnkozai = noKozai / (1.0 + del);
            _ao = Pow(Xke / _noUnkozai, X2O3);

            _sinio = Math.Sin(inclo);
            double po = _ao * _omeosq;
            _con42 = 1.0 - 5.0 * _cosio2;
            _con41 = -_con42 - _cosio2 - _cosio2;
            double posq = po * po;
            double rp = _ao * (1.0 - ecco);
            PerigeeKm = (rp - 1.0) * RadiusEarthKm;
            NearEarth = PeriodMin < 225.0;

            double ss = 78.0 / RadiusEarthKm + 1.0;
            _qzms24 = Pow((120.0 - 78.0) / RadiusEarthKm, 4);
            if (PerigeeKm < 156.0)
            {
                double sfour = PerigeeKm - 78.0;
                if (PerigeeKm < 98.0) sfour = 20.0;
                _qzms24 = Pow((120.0 - sfour) / RadiusEarthKm, 4);
                _sfour = sfour / RadiusEarthKm + 1.0;
            }
            else
            {
                _sfour = ss;
            }

            _pinvsq = 1.0 / posq;
            _tsi = 1.0 / (_ao - _sfour);
            _eta = _ao * ecco * _tsi;
            _etasq = _eta * _eta;
            _eeta = ecco * _eta;
            _psisq = Math.Abs(1.0 - _etasq);
            double coef = _qzms24 * Pow(_tsi, 4);
            double coef1 = coef / Pow(_psisq, 3.5);
            _c2 = coef1 * _noUnkozai * (_ao * (1.0 + 1.5 * _etasq + _eeta * (4.0 + _etasq))
                  + 0.375 * J2 * _tsi / _psisq * _con41 * (8.0 + 3.0 * _etasq * (8.0 + _etasq)));
            _c1 = _tle.Bstar * _c2;

            _c3 = 0.0;
            if (ecco > 1.0e-4)
                _c3 = coef * _tsi * J3oj2 * _noUnkozai * _sinio / ecco;

            double coef2 = _ao * _omeosq;
            _c4 = 2.0 * _noUnkozai * coef1 * coef2 *
                  (_eta * (2.0 + 0.5 * _etasq) + ecco * (0.5 + 2.0 * _etasq)
                   - J2 * _tsi / coef2 * (-3.0 * _con41 * (1.0 - 2.0 * _eeta + _etasq * (1.5 - 0.5 * _eeta))
                     + 0.75 * _con42 * (2.0 * _etasq - _eeta * (1.0 + _etasq)) * Math.Cos(2.0 * argpo)));
            _c5 = 2.0 * coef1 * coef2 * (1.0 + 2.75 * (_etasq + _eeta) + _eeta * _etasq);

            double cosio4 = _cosio2 * _cosio2;
            double temp1 = 1.5 * J2 * _pinvsq * _noUnkozai;
            double temp2 = 0.5 * temp1 * J2 * _pinvsq;
            double temp3 = -0.46875 * J4 * _pinvsq * _pinvsq * _noUnkozai;
            _mdot = _noUnkozai + 0.5 * temp1 * _rteosq * _con41
                    + 0.0625 * temp2 * _rteosq * (13.0 - 78.0 * _cosio2 + 137.0 * cosio4);
            _argpdot = -0.5 * temp1 * _con42 + 0.0625 * temp2 * (7.0 - 114.0 * _cosio2 + 395.0 * cosio4)
                       + temp3 * (3.0 - 36.0 * _cosio2 + 49.0 * cosio4);
            double xhdot1 = -temp1 * _cosio;
            _nodedot = xhdot1 + (0.5 * temp2 * (4.0 - 19.0 * _cosio2) + 2.0 * temp3 * (3.0 - 7.0 * _cosio2)) * _cosio;
            _omgcof = _tle.Bstar * _c3 * Math.Cos(argpo);
            _xmcof = 0.0;
            if (Math.Abs(ecco) > 1.0e-4) _xmcof = -X2O3 * coef * _tle.Bstar / _eeta;
            _nodecf = 3.5 * _omeosq * xhdot1 * _c1;
            _t2cof = 1.5 * _c1;
            double temp4 = Math.Abs(_cosio + 1.0);
            if (temp4 < 1.5e-12) temp4 = 1.5e-12;
            _xlcof = -0.25 * J3oj2 * _sinio * (3.0 + 5.0 * _cosio) / temp4;
            _aycof = -0.5 * J3oj2 * _sinio;
            _delmo = Pow(1.0 + _eta * Math.Cos(mo), 3);
            _sinmao = Math.Sin(mo);
            _x7thm1 = 7.0 * _cosio2 - 1.0;
            _x1mth2 = 1.0 - _cosio2;

            // 简化模式判定：近地点低于 220 km（地心距 1+220/R）时忽略高阶阻力项
            _isimp = (_ao * (1.0 - ecco) < 1.0 + 220.0 / RadiusEarthKm) ? 1 : 0;

            if (_isimp != 1)
            {
                double cc1sq = _c1 * _c1;
                _d2 = 4.0 * _ao * _tsi * cc1sq;
                double temp = _d2 * _tsi * _c1 / 3.0;
                _d3 = (17.0 * _ao + _sfour) * temp;
                _d4 = 0.5 * temp * _ao * _tsi * (221.0 * _ao + 31.0 * _sfour) * _c1;
                _t3cof = _d2 + 2.0 * cc1sq;
                _t4cof = 0.25 * (3.0 * _d3 + _c1 * (12.0 * _d2 + 10.0 * cc1sq));
                _t5cof = 0.2 * (3.0 * _d4 + 12.0 * _c1 * _d3 + 6.0 * _d2 * _d2 + 15.0 * cc1sq * (2.0 * _d2 + cc1sq));
            }
            else
            {
                _d2 = _d3 = _d4 = _t3cof = _t4cof = _t5cof = 0.0;
            }
        }

        /// <summary>调试用：导出初始化后的关键常量。</summary>
        public string DumpInit()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "ao={0:F9} no={1:F12} c1={2:E6} c2={3:E6} c3={4:E6} c4={5:E6} c5={6:E6} isimp={7} sfour={8:F9} eta={9:F9} mdot={10:F9} argpdot={11:F9} nodedot={12:F9}",
                _ao, _noUnkozai, _c1, _c2, _c3, _c4, _c5, _isimp, _sfour, _eta, _mdot, _argpdot, _nodedot);
        }

        /// <summary>从历元起 tsince 分钟后的 TEME 位置(km)/速度(km/s)。</summary>
        public void Propagate(double tsince, out Vec3 pos, out Vec3 vel)
        {
            if (!InitOk) throw new InvalidOperationException("SGP4 初始化失败：" + InitError);
            double ecco = _tle.Ecco;
            double xmdf = _tle.Mo + _mdot * tsince;
            double argpdf = _tle.Argpo + _argpdot * tsince;
            double nodedf = _tle.Nodeo + _nodedot * tsince;
            double argpm = argpdf;
            double mm = xmdf;
            double t2 = tsince * tsince;
            double nodem = nodedf + _nodecf * t2;
            double tempa = 1.0 - _c1 * tsince;
            double tempe = _tle.Bstar * _c4 * tsince;
            double templ = _t2cof * t2;

            if (_isimp != 1)
            {
                double delomg = _omgcof * tsince;
                double delmt = 1.0 + _eta * Math.Cos(xmdf);
                double delm = _xmcof * (delmt * delmt * delmt - _delmo);
                double tempDel = delomg + delm;
                mm = xmdf + tempDel;
                argpm = argpdf - tempDel;
                double t3 = t2 * tsince;
                double t4 = t3 * tsince;
                tempa = tempa - _d2 * t2 - _d3 * t3 - _d4 * t4;
                tempe = tempe + _tle.Bstar * _c5 * (Math.Sin(mm) - _sinmao);
                templ = templ + _t3cof * t3 + t4 * (_t4cof + tsince * _t5cof);
            }

            double nm = _noUnkozai;
            double em = ecco;
            double inclm = _tle.Inclo;
            if (nm <= 0.0) throw new InvalidOperationException("平均角速度非正");
            double am = Pow(Xke / nm, X2O3) * tempa * tempa;
            nm = Xke / Pow(am, 1.5);
            em -= tempe;
            if (em >= 1.0 || em < -0.001) throw new InvalidOperationException("偏心率越界：" + em);
            if (em < 1.0e-6) em = 1.0e-6;

            mm += _noUnkozai * templ;
            double xlm = mm + argpm + nodem;
            double emsq = em * em;

            nodem = Fmod2Pi(nodem);
            argpm = Fmod2Pi(argpm);
            xlm = Fmod2Pi(xlm);
            mm = Fmod2Pi(xlm - argpm - nodem);

            double sinim = Math.Sin(inclm), cosim = Math.Cos(inclm);
            double ep = em, xincp = inclm, argpp = argpm, nodep = nodem, mp = mm;
            double sinip = sinim, cosip = cosim;

            double axnl = ep * Math.Cos(argpp);
            double tempd = 1.0 / (am * (1.0 - ep * ep));
            double aynl = ep * Math.Sin(argpp) + tempd * _aycof;
            double xl = mp + argpp + nodep + tempd * _xlcof * axnl;

            // 解开普勒方程
            double u = Fmod2Pi(xl - nodep);
            double eo1 = u;
            double tem5 = 9999.9;
            int ktr = 1;
            double sineo1 = 0, coseo1 = 0;
            while (Math.Abs(tem5) >= 1.0e-12 && ktr <= 10)
            {
                sineo1 = Math.Sin(eo1);
                coseo1 = Math.Cos(eo1);
                tem5 = 1.0 - coseo1 * axnl - sineo1 * aynl;
                tem5 = (u - aynl * coseo1 + axnl * sineo1 - eo1) / tem5;
                if (Math.Abs(tem5) >= 0.95) tem5 = tem5 > 0.0 ? 0.95 : -0.95;
                eo1 += tem5;
                ktr++;
            }

            double ecose = axnl * coseo1 + aynl * sineo1;
            double esine = axnl * sineo1 - aynl * coseo1;
            double el2 = axnl * axnl + aynl * aynl;
            double pl = am * (1.0 - el2);
            if (pl < 0.0) throw new InvalidOperationException("半通径为负");

            double rl = am * (1.0 - ecose);
            double rdotl = Math.Sqrt(am) * esine / rl;
            double rvdotl = Math.Sqrt(pl) / rl;
            double betal = Math.Sqrt(1.0 - el2);
            double temp = esine / (1.0 + betal);
            double sinu = am / rl * (sineo1 - aynl - axnl * temp);
            double cosu = am / rl * (coseo1 - axnl + aynl * temp);
            double su = Math.Atan2(sinu, cosu);
            double sin2u = (cosu + cosu) * sinu;
            double cos2u = 1.0 - 2.0 * sinu * sinu;
            double tmp = 1.0 / pl;
            double temp1 = 0.5 * J2 * tmp;
            double temp2 = temp1 * tmp;

            double mrt = rl * (1.0 - 1.5 * temp2 * betal * _con41) + 0.5 * temp1 * _x1mth2 * cos2u;
            su -= 0.25 * temp2 * _x7thm1 * sin2u;
            double xnode = nodep + 1.5 * temp2 * cosip * sin2u;
            double xinc = xincp + 1.5 * temp2 * cosip * sinip * cos2u;
            double mvt = rdotl - nm * temp1 * _x1mth2 * sin2u / Xke;
            double rvdot = rvdotl + nm * temp1 * (_x1mth2 * cos2u + 1.5 * _con41) / Xke;

            double sinsu = Math.Sin(su), cossu = Math.Cos(su);
            double snod = Math.Sin(xnode), cnod = Math.Cos(xnode);
            double sini = Math.Sin(xinc), cosi = Math.Cos(xinc);
            double xmx = -snod * cosi, xmy = cnod * cosi;
            double ux = xmx * sinsu + cnod * cossu;
            double uy = xmy * sinsu + snod * cossu;
            double uz = sini * sinsu;
            double vx = xmx * cossu - cnod * sinsu;
            double vy = xmy * cossu - snod * sinsu;
            double vz = sini * cossu;

            double r = mrt * RadiusEarthKm;
            pos = new Vec3(r * ux, r * uy, r * uz);
            vel = new Vec3((mvt * ux + rvdot * vx) * Vkmpersec,
                           (mvt * uy + rvdot * vy) * Vkmpersec,
                           (mvt * uz + rvdot * vz) * Vkmpersec);
        }

        private static double Fmod2Pi(double x)
        {
            x = x % TwoPi;
            if (x < 0) x += TwoPi;
            return x;
        }

        /// <summary>格林尼治恒星时（弧度），输入 UTC 儒略日。</summary>
        public static double Gstime(double jdUt1)
        {
            double tut1 = (jdUt1 - 2451545.0) / 36525.0;
            double temp = -6.2e-6 * tut1 * tut1 * tut1 + 0.093104 * tut1 * tut1
                          + (876600.0 * 3600.0 + 8640184.812866) * tut1 + 67310.54841;
            temp = (temp * (Math.PI / 180.0) / 240.0) % TwoPi;
            if (temp < 0) temp += TwoPi;
            return temp;
        }

        public static double JulianDate(DateTime utc)
        {
            return utc.ToOADate() + 2415018.5;
        }
    }

    /// <summary>站点坐标与站心视角（方位/仰角/距离/距离变化率）。</summary>
    public sealed class GroundSite
    {
        public double LatDeg, LonDeg, AltM;
        private readonly Vec3 _siteEcef;
        private const double A = 6378.135;          // WGS72 长半轴（与 SGP4 常数一致）
        private const double F = 1.0 / 298.26;
        private const double OmegaEarth = 7.2921151467e-5;   // 地球自转角速度 rad/s

        public GroundSite(double latDeg, double lonDeg, double altM)
        {
            LatDeg = latDeg; LonDeg = lonDeg; AltM = altM;
            double lat = latDeg * Math.PI / 180.0, lon = lonDeg * Math.PI / 180.0;
            double e2 = 2 * F - F * F;
            double sinLat = Math.Sin(lat), cosLat = Math.Cos(lat);
            double n = A / Math.Sqrt(1 - e2 * sinLat * sinLat);
            double h = altM / 1000.0;
            double x = (n + h) * cosLat * Math.Cos(lon);
            double y = (n + h) * cosLat * Math.Sin(lon);
            double z = (n * (1 - e2) + h) * sinLat;
            _siteEcef = new Vec3(x, y, z);
        }

        public void LookAngles(Vec3 eci, Vec3 eciVel, double jdUtc,
            out double azDeg, out double elDeg, out double rangeKm, out double rangeRateMps)
        {
            double gmst = Sgp4.Gstime(jdUtc);
            double cosG = Math.Cos(gmst), sinG = Math.Sin(gmst);

            var rEcef = new Vec3(cosG * eci.X + sinG * eci.Y, -sinG * eci.X + cosG * eci.Y, eci.Z);
            // 速度换到地固系：v_ecef = R·v_eci − ω×r_ecef（ω 为地球自转角速度，rad/s，结果 km/s）
            double vx = cosG * eciVel.X + sinG * eciVel.Y;
            double vy = -sinG * eciVel.X + cosG * eciVel.Y;
            double vz = eciVel.Z;
            var vEcef = new Vec3(vx + OmegaEarth * rEcef.Y, vy - OmegaEarth * rEcef.X, vz);

            var rho = rEcef - _siteEcef;
            rangeKm = rho.Length;
            // 距离变化率：视线方向与（相对）速度点积
            rangeRateMps = (rho.X * vEcef.X + rho.Y * vEcef.Y + rho.Z * vEcef.Z) / rangeKm * 1000.0;

            double lat = LatDeg * Math.PI / 180.0, lon = LonDeg * Math.PI / 180.0;
            double sinLat = Math.Sin(lat), cosLat = Math.Cos(lat);
            double sinLon = Math.Sin(lon), cosLon = Math.Cos(lon);

            // ECEF -> ENU
            double east = -sinLon * rho.X + cosLon * rho.Y;
            double north = -sinLat * cosLon * rho.X - sinLat * sinLon * rho.Y + cosLat * rho.Z;
            double up = cosLat * cosLon * rho.X + cosLat * sinLon * rho.Y + sinLat * rho.Z;

            elDeg = Math.Asin(up / rangeKm) * 180.0 / Math.PI;
            azDeg = Math.Atan2(east, north) * 180.0 / Math.PI;
            if (azDeg < 0) azDeg += 360.0;
        }
    }
}





