using System;
using System.Collections.Generic;
using System.Globalization;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.IO.Ports;
using System.Net.Http;
using System.Windows.Forms;
using SatControl.Control;
using SatControl.Orbit;
using SatControl.Video;
using SatControl.Sstv;

namespace SatControl
{
    public partial class Form1 : Form
    {
        // 测试版序号：每出一次 dev 测试版递增，成品发布前清除
        private const string AppVersion = "V0.1.0";
        private SerialPort _serial;
        private RadioCat _radio;    // 内置电台 CAT 直控（串口直连，替代外置 OmniRig）
        private RoundedGroupBox grpReserved; // 第三行通联日志卡（与上卡等宽）
        private readonly List<QsoRecord> _qsoList = new List<QsoRecord>();
        private Panel _qsoBar;
        private Panel _qsoPageBar;     // 底部翻页条
        private TableLayoutPanel _qsoForm; // 单条记录表单网格（按模板 5×5）
        private TextBox _txtDate, _txtTime, _txtSat, _txtFreq, _txtMode, _txtCall;
        private TextBox _txtQth, _txtSelf, _txtOther, _txtEquip, _txtAnt, _txtPwr;
        private TextBox _txtQsl, _txtRcvd, _txtSent, _txtRemark;
        private Button _btnQsoAdd, _btnQsoDel, _btnQsoCsv, _btnQsoAdif;
        private Button _btnQsoPrev, _btnQsoNext;
        private Label _lblQsoPage;
        private int _qsoPage;          // 当前记录索引（0 基）
        private bool _auto = false;
        private bool _portOpen = false;

        // 实时轨道
        private double _satAz, _satEl, _satRange, _satVel;

        // 卫星表
        private readonly List<SatelliteEntry> _sats = new List<SatelliteEntry>();
        /// <summary>自定义中继条目（地面台，无 TLE），持久化到 peizhi.ini [中继] 段。</summary>
        private readonly List<SatelliteEntry> _relays = new List<SatelliteEntry>();
        private SatelliteEntry _cur;
        private bool _suppressTransp;

        /// <summary>主卡当前星名显示（只读框，样式与上下行频率框一致）+ 选星按钮（新分组选星面板入口）。</summary>
        private System.Windows.Forms.TextBox lblSatName;
        private Button btnPickSat;
        private SatellitePickerForm _pickerDlg;

        /// <summary>自定义中继条目主键（无 TLE 的地面中继，频率/亚音由用户填写）。</summary>
        private const string CustomRelayKey = "__CUSTOM__";
        /// <summary>常用发射 CTCSS 亚音频点（Hz），首项“关闭”为空。</summary>
        private static readonly string[] CtcssFrequencies =
        {
            "67.0", "71.9", "74.4", "77.0", "79.7", "82.5", "85.4", "88.5",
            "91.5", "94.8", "97.4", "100.0", "103.5", "107.2", "110.9", "114.8",
            "118.8", "123.0", "127.3", "131.8", "136.5", "141.3", "146.2", "151.4",
            "156.7", "162.2", "167.9", "173.8", "179.9", "186.2", "192.8", "203.5",
            "210.7", "218.1", "225.7", "233.6", "241.8", "250.3"
        };

        private double _offsetAngle = 0;
        private double _minEl = 0, _maxEl = 90;
        private string _serialPort;
        private int _serialBaud = 9600;
        private string _radioStatus = "未连接";
        private bool _radioBusy = false;
        private string _lastOrbitStatus = "";
        private double _lastRigFreq = double.NaN;
        private int _lastRigMode = -1;
        private double _lastRigTxFreq = double.NaN;
        private int _lastRigTxMode = -1;
        private bool _lastSplitOn = false;
        private string _lastCtcss = "";
        private string _lastRxCtcss = "";
        private string _radioPort = "COM4";
        private int _radioBaud = 38400;
        private RadioProtocol _radioProto = RadioProtocol.Yaesu;

        // 扩展设置：云台速度 / 归位 / 电台 / 频率覆盖
        // Pelco-D 下发档位（内部保留，界面不再显示）；随动按误差在 8~该档之间比例变速
        private int _panSpeed = 32, _tiltSpeed = 32;
        // 每度耗时 s/°（秒/度）：水平/垂直，由界面速度框直接填写；ω=1/perDeg 供开环积分
        private double _perDegPan, _perDegTilt;
        private byte _homePreset = 1;
        private double _homeAz = 0, _homeEl = 0;
        private bool _autoRth = false;
        private string _rigModel = "";
        private string _callSign = "BH8QYZ";
        private int _rigIndex = 1;
        private bool _rthActive = false;
        private bool _wasTracking = false;
        private bool _freqEditLock;
        private bool _loadingGimbal;
        private bool _loadingQth;
        private readonly Dictionary<string, (double Down, double Up, string Ctcss)> _freqOverrides =
            new Dictionary<string, (double, double, string)>(StringComparer.OrdinalIgnoreCase);

        // 观测站
        private double _qthLat = 0, _qthLon = 0, _qthAltM = 800;
        private Sgp4Tracker _tracker;

        // 云台（仅 PELCO-D）
        private byte _pelcoAddr = 1;
        // 开环跟踪用的假定天线指向（无编码器反馈，仅作粗略推算）
        private double _antAz, _antEl;
        // 闭环位置回传：NaN 表示当前无有效回传
        private double _fbAz = double.NaN, _fbEl = double.NaN;
        // 标定角速度（°/s）：行程角度 ÷ 实测耗时；缺省为实测标定值，标定后覆盖
        private double _omegaPan = 9.34, _omegaTilt = 1.55;
        // 标定行程角度（°）：水平两端限位之间、俯仰 0~90
        private double _spanPan = 355.0, _spanTilt = 90.0;
        // 档位→实测角速度(°/s) 表：PELCO-D 低档转速非线性，不能按满速线性折算；
        // 未测档位回退满速线性兜底。键=速度字节(8~32)。
        private SortedDictionary<int, double> _panOmegaTable = new();
        private SortedDictionary<int, double> _tiltOmegaTable = new();
        // 测速可选档位（低档~满速）
        private static readonly int[] CalibLevels = { 8, 12, 16, 24, 32 };
        // 水平机械限位方位角（软件坐标系，北0顺时针）：限位A=归位方位，限位B 由 ini 配置；
        // 两限位之间的 5° 弧为盲区（不可动），随动选向不得穿过盲区。
        private double _limAzB = 319.0;
        // 前馈提前量（秒）：云台目标取未来该秒数后的 SGP4 位置，补偿开环跟随滞后；0=关闭纯位置跟随
        private double _leadSec = 0.3;
        // 随动时间积分用的上次时刻
        private DateTime _lastTrackTime = DateTime.MinValue;
        // 位置回传无应答轮询计数（节流写日志）
        private int _noFbPoll;
        // 到位连续确认计数：连续两拍进入死区才判定到达，避免开环单拍误判
        private int _arriveHold;
        // 云台目标（由主循环每拍更新，快速随动环直接取用）
        private double _tgtAz, _tgtEl;
        private bool _tgtValid;
        private bool _gimbalArrived;
        private System.Windows.Forms.Timer _gimbalTimer;
        // 手动方向盘按住持续转动：保持方向与重复发送定时器
        private System.Windows.Forms.Timer _manualHoldTimer;
        private byte _manualDir;
        private bool _manualHolding;
        // 测速标定状态
        private DateTime _calibStart;
        private bool _calibRunning;
        private System.Windows.Forms.Timer _calibTimer;
        private byte _calibDir;
        private byte _calibSpeed;

        // 模拟过境：虚拟 UTC 时间与开关
        private bool _sim;
        private DateTime _simUtc;
        private DateTime _simSetUtc;

        // 内建 SSTV 接收宿主（进程内解调解码）：主卡显解码图 + 实时电平条，按钮手动开始/停止
        private SstvNativeHost _sstvHost;
        private SstvLevelMeter _sstvMeter;
        private PictureBox _sstvImage;
        private PictureBox _sstvLevel;
        private Button _btnSstvRx;
        private Button _btnSstvTx;
        private Button _btnSstvSettings;
        private Bitmap _sstvTestCard;
        private Timer _sstvTimer;
        private string _sstvLogDir;
        private int _sstvUiDiag;
        private DateTime _sstvPulse = DateTime.MinValue; // 最近一次收到解码帧的时刻（电平脉冲用）
        private float _smeterLevel = -1f;   // 电台 S 表归一化电平 0~1，-1 表示未读到/未连电台
        private int _smeterTick;            // S 表回读降频计数
        // SSTV 设置（持久化到 peizhi.ini [SSTV]）
        private string _sstvDevice = "USB Audio CODEC";
        private string _sstvMode = "";        // 空 = 自动检测
        private int _sstvMinComplete = 50;
        private bool _sstvCleanCopy = false;
        private bool _sstvAutoLevel = true;      // 自动增益/自动色阶，默认开

        // 多普勒实时频移（Hz）
        private double _fdDownHz, _fdUpHz;
        private const double LightSpeed = 299792458.0;
        private VideoMonitor _video;
        private bool _videoAutoConnect;      // 启动软件时是否自动连接视频（peizhi.ini [视频] 自动连接）
        private string _urlRaw = "";
        private Panel _pnlSky;
        private Sky3DView _sky3D;
        private Model3DView _rocket3D;
        private Model3DView _station3D;
        private readonly List<Label> _skyLabels = new List<Label>();
        private RoundedGroupBox _grpRigScreen;
        private Panel _pnlRigScreen;
        private readonly List<Button> _rigModeButtons = new List<Button>();
        private Button _btnRigSplit, _btnRigVfo;
        // 电台屏随动缓存：A(收)/B(发) 频率 Hz、是否有上行、亚音是否启用、收发模式
        private double _scrRxHz, _scrTxHz;
        private bool _scrHasTx, _scrCtcssOn;
        private string _scrModeRx = "", _scrModeTx = "";
        private int _modePollTick;
        private int _freqPollTick;
        // 真机回读状态：LOCK / CLAR 开关、PO 发射功率归一化、当前 TX/RX VFO、HI-SWR 告警、静噪电平
        private bool? _scrLock, _scrClar;
        private float? _scrPoLevel, _scrAlcLevel;
        private int _scrTxVfo; // 0 未知, 5=VFO-A TX, 6=VFO-B TX
        private bool? _scrRxActive, _scrHiSWR;
        private float? _scrSquelch;
        // 屏上图标行状态：TUNER / ATT / 前置放大(0 IPO,1 AMP1,2 AMP2) / D.VOX；功率% 与麦增益（底部软键副读数）
        private bool? _scrTunerOn, _scrAttOn, _scrVoxOn;
        private int? _scrPa;
        private int? _scrPowerPct, _scrMicGain;
        private int _statusPollTick;
        // 本地模拟动态频谱/瀑布（待机无声卡信号时演示用；真机接声卡后可切回引擎源）
        private Bitmap _simWater, _simSpec;
        private readonly Random _simRng = new Random();
        private double _simPeak1 = 0.35, _simPeak2 = 0.62;
        private Timer _rigAnim;
        private readonly List<Button> _rigPanelButtons = new List<Button>();
        // 二级对话框承载的电台 / 云台参数组；主列只保留状态与运动控制
        private System.Windows.Forms.Control[] _paramsGroups;
        private Form _paramsDlg;
        // 设备连接状态卡（主列）
        private RoundedGroupBox grpConn;
        private Label lblConnRadio, lblConnGimbal, lblConnVideo;
        private Button btnConnRadio, btnConnGimbal, btnConnVideo;
        private Button btnRigSettings, btnGimbalSettings, btnVideoSettings;
        // 电台 / 云台 / 视频参数二级弹窗（控件复用实例，挂到弹窗上）
        private Form _rigDlg, _gimDlg, _vidDlg;
        // 实时读数卡内的视频状态消息行（原视频卡底部状态条迁入）
        private Label lblVideoNote;
        // 运动控制十字中心圆点（装饰，不可点）
        private Label _ctrlCenterDot;
        // 过境预报多列表格（替代旧 ListBox）
        private DataGridView _dgPass;
        private bool _clarOn, _txwOn, _cwSpotOn, _scanOn;
        // 界面固定深色主题（不再提供主题切换下拉）
        private string _themeKey = Themes.Dark;
        private static ThemeSkin _skin;

        // 顶部状态条 / 底部电台控制条（通栏窄条）
        private Panel _topBar;
        private Label lblTopRadio, lblTopGimbal, lblTopVideo, lblTopPass, lblTopClock;
        private Panel _bottomBar;
        private Label lblBotTitle, lblBotA, lblBotB, lblBotMode;
        private Panel _botSpec;
        private Label _lblVideoUrl;
        private bool _uiReady;
        private readonly List<(double Az, double El)> _skyTrack = new List<(double, double)>();

        public Form1()
        {
            InitializeComponent();
            DoubleBuffered = true;
            WindowState = FormWindowState.Normal;
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(1180, 800);
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                var resName = Array.Find(asm.GetManifestResourceNames(), n => n.EndsWith("app.ico"));
                if (resName != null)
                {
                    using var icoStream = asm.GetManifestResourceStream(resName);
                    if (icoStream != null) Icon = new Icon(icoStream);
                }
                else
                {
                    var candidates = new[]
                    {
                        Path.Combine(Application.StartupPath, "app", "app.ico"),
                        Path.Combine(Application.StartupPath, "app.ico")
                    };
                    foreach (var icoPath in candidates)
                    {
                        if (File.Exists(icoPath)) { Icon = new Icon(icoPath); break; }
                    }
                }
            }
            catch { /* 图标缺失时回退系统默认图标 */ }
            InitUi();
            LoadConfig();
            // 开环推算起点：以归位方位/仰角作为天线初始指向，避免开机八木指向 0°
            _antAz = Norm360(_homeAz); _antEl = _homeEl;
            _tracker = new Sgp4Tracker(_qthLat, _qthLon, _qthAltM);
            _tracker.LoadTleFile(Path.Combine(Application.StartupPath, "tle.txt"));
            LoadSatFreq();
            LoadQsoLog();
            UpdateStatus();
            UpdateTitle();
            ApplyLayout();
            // 推迟到 Load（句柄已创建）再应用主题，避免输入框背景在句柄创建前被系统重置为白底
            this.Load += (s, e) => ApplyTheme(_themeKey);

            // 启动后台查一次 GitHub 最新 Release，发现新版只写状态栏，不打扰操作
            this.Load += async (s, e) => await CheckLatestReleaseAsync();
            // 电台设置几个输入框的读屏/自动化名原先跟着框内文字跑（型号框被读成“发射频率”），这里显式命名
            this.Load += (s, e) =>
            {
                try
                {
                    if (txtRigModel != null) txtRigModel.AccessibleName = "电台型号";
                    if (cmbRigIndex != null) cmbRigIndex.AccessibleName = "CAT 串口";
                    if (cmbRadioBaud != null) cmbRadioBaud.AccessibleName = "通信波特率";
                    if (txtRigRx != null) txtRigRx.AccessibleName = "接收频率 MHz";
                    if (txtRigTx != null) txtRigTx.AccessibleName = "发射频率 MHz";
                }
                catch { }
            };
            SstvHousekeeping();
        }

        /// <summary>对比 GitHub 最新 Release 与本地版本，只在状态栏提示。</summary>
        private async System.Threading.Tasks.Task CheckLatestReleaseAsync()
        {
            try
            {
                using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("SatControl/" + AppVersion.TrimStart('V', 'v'));
                    // 本项目按 pre-release 发布，/releases/latest 会漏掉，取列表自己比版本号
                    var json = await http.GetStringAsync("https://api.github.com/repos/bh8qyz/bh8qyz-satcontrol/releases?per_page=10");
                    string best = "";
                    using (var doc = System.Text.Json.JsonDocument.Parse(json))
                    {
                        foreach (var rel in doc.RootElement.EnumerateArray())
                        {
                            if (!rel.TryGetProperty("tag_name", out var tag)) continue;
                            var v = (tag.GetString() ?? "").Trim();
                            if (v.Length == 0) continue;
                            if (best.Length == 0 || CompareVer(v, best) > 0) best = v;
                        }
                    }
                    if (best.Length == 0) return;
                    if (CompareVer(best, AppVersion) > 0)
                    {
                        _newerVersion = best;
                        SatControl.Log.Info("[update] GitHub 最新 " + best + "，本地 " + AppVersion + "，状态栏已提示");
                        UpdateStatus();
                        UpdateRadioStatus();
                    }
                    else
                    {
                        SatControl.Log.Info("[update] 已是最新：GitHub " + best + " / 本地 " + AppVersion);
                    }
                }
            }
            catch (Exception ex) { SatControl.Log.Info("[update] 检查更新失败（可忽略）：" + ex.Message); }
        }

        /// <summary>把 "V0.0.10" 这类版本串逐段比较，返回 &gt;0 表示 a 比 b 新。</summary>
        private static int CompareVer(string a, string b)
        {
            static int[] Parts(string v)
            {
                v = (v ?? "").Trim().TrimStart('V', 'v');
                var seg = v.Split('.');
                var r = new int[3];
                for (int i = 0; i < 3 && i < seg.Length; i++) int.TryParse(seg[i], out r[i]);
                return r;
            }
            var pa = Parts(a); var pb = Parts(b);
            for (int i = 0; i < 3; i++)
                if (pa[i] != pb[i]) return pa[i].CompareTo(pb[i]);
            return 0;
        }

        /// <summary>SSTV 落盘目录保洁：解码图超过 500 张时只删 30 天以前最旧的，tx-debug.log 超过 2 MB 就重开。</summary>
        private void SstvHousekeeping()
        {
            try
            {
                var dir = Path.Combine(Application.StartupPath, "sstv", "incoming");
                if (!Directory.Exists(dir)) return;

                var pics = Directory.GetFiles(dir, "*.png");
                if (pics.Length > 500)
                {
                    var old = pics.Select(f => new FileInfo(f))
                                  .Where(f => (DateTime.Now - f.LastWriteTime).TotalDays > 30)
                                  .OrderBy(f => f.LastWriteTime)
                                  .Take(pics.Length - 400)
                                  .ToList();
                    foreach (var f in old) { try { f.Delete(); } catch { } }
                    if (old.Count > 0) SatControl.Log.Info(string.Format("[sstv] 清理 {0} 张 30 天前的解码图，剩余 {1} 张", old.Count, pics.Length - old.Count));
                }

                var log = Path.Combine(dir, "tx-debug.log");
                if (File.Exists(log) && new FileInfo(log).Length > 2L * 1024 * 1024)
                    File.Delete(log);
            }
            catch (Exception ex) { SatControl.Log.Warn("[sstv] 保洁失败：" + ex.Message); }
        }

        /// <summary>刷新主窗口标题。</summary>
        private void UpdateTitle()
        {
            Text = "BH8QYZ的业余卫星追踪软件 · 测试版 " + AppVersion;
        }

        // ---------- 界面主题（固定深色测控台，不再提供切换） ----------
        private void ApplyTheme(string key = null)
        {
            _themeKey = Themes.Dark;
            var skin = Themes.DarkSkin();
            _skin = skin;

            BackColor = skin.FormBg;

            ApplyThemeControl(this, skin);

            if (_sstvImage != null) _sstvImage.BackColor = skin.Pad;
            if (pbVideo != null) pbVideo.BackColor = skin.Pad;
            if (pnlVideo != null) pnlVideo.BackColor = skin.Pad;

            RefreshStateButtons();
        }

        /// <summary>把二级弹窗定位到主窗客户区中心（手动居中，避免 CenterParent 在多屏/高 DPI 下偏出屏幕）。</summary>
        private void CenterDialog(Form dlg)
        {
            var r = this.Bounds;
            dlg.StartPosition = FormStartPosition.Manual;
            dlg.Location = new Point(
                r.Left + Math.Max(0, (r.Width - dlg.Width) / 2),
                r.Top + Math.Max(0, (r.Height - dlg.Height) / 2));
        }

        /// <summary>按当前连接/激活状态重刷状态按钮颜色，避免主题切换后残留旧配色。</summary>
        private void RefreshStateButtons()
        {
            if (btnBind != null) SetActive(btnBind, _radio != null && _radio.Connected);
            // 视频连接按钮保持普通按钮样式，不做连接态高亮填充
            if (btnOpen != null) SetActive(btnOpen, _portOpen);
            if (btnAuto != null) SetActive(btnAuto, _auto);

            SetConnLabel(lblConnRadio, "电台", _radio != null && _radio.Connected);
            SetConnLabel(lblConnGimbal, "云台", _portOpen);
            SetConnLabel(lblConnVideo, "视频", _video != null && _video.Connected);
            SetConnText(btnConnRadio, _radio != null && _radio.Connected);
            SetConnText(btnConnGimbal, _portOpen);
            SetConnText(btnConnVideo, _video != null && _video.Connected);
            RefreshTopBar();
        }

        /// <summary>连接小按钮文案：已连显示「断开连接」，未连显示「连接」。</summary>
        private static void SetConnText(Button b, bool on)
        {
            if (b == null) return;
            b.Text = on ? "断开连接" : "连接";
        }

        private void SetConnLabel(Label lbl, string name, bool on)
        {
            if (lbl == null) return;
            lbl.Text = "● " + name + " " + (on ? "已连" : "未连");
            lbl.ForeColor = on ? Color.FromArgb(90, 200, 120) : Color.FromArgb(220, 90, 90);
        }

        /// <summary>刷新顶部状态条（电台 / 云台 / 视频 / 目标 / 时钟）与底部 VFO 控制条。</summary>
        private void RefreshTopBar()
        {
            bool rigOn = _radio != null && _radio.Connected;
            bool gimbalOn = _portOpen;
            bool videoOn = _video != null && _video.Connected;
            SetConnLabel(lblTopRadio, "电台", rigOn);
            SetConnLabel(lblTopGimbal, "云台", gimbalOn);
            SetConnLabel(lblTopVideo, "视频", videoOn);

            if (lblTopPass != null)
            {
                lblTopPass.ForeColor = lblTopRadio != null ? lblTopRadio.ForeColor : Color.Gray;
                lblTopPass.Text = "目标 " + (_cur != null && !string.IsNullOrEmpty(_cur.Name) ? _cur.Name : "等待过境");
            }

            if (lblTopClock != null)
            {
                var utc = DateTime.UtcNow;
                var loc = DateTime.Now;
                lblTopClock.Text = string.Format("UTC {0:HH:mm:ss}   本地 {1:HH:mm:ss}", utc, loc);
                lblTopClock.ForeColor = Color.FromArgb(159, 179, 200);
                lblTopClock.TextAlign = ContentAlignment.MiddleRight;
            }

            // 底部电台控制条：VFO-A 下行 / VFO-B 上行，模式取当前转发器
            if (lblBotTitle != null) lblBotTitle.Text = "电台控制条";
            if (lblBotA != null)
            {
                double fa = _cur != null ? _cur.DownMHz : 0;
                lblBotA.Text = fa > 0 ? "VFO-A " + fa.ToString("F3") : "VFO-A ——";
            }
            if (lblBotB != null)
            {
                double fb = _cur != null ? _cur.UpMHz : 0;
                lblBotB.Text = fb > 0 ? "VFO-B " + fb.ToString("F3") : "VFO-B ——";
            }
            if (lblBotMode != null)
            {
                string m = _cur != null && !string.IsNullOrEmpty(_cur.DownMode) ? _cur.DownMode : "FM";
                string ct = _cur != null ? (_cur.Ctcss ?? "").Trim() : "";
                lblBotMode.Text = string.IsNullOrEmpty(ct) ? m : "TX " + ct + " " + m;
            }
        }

        private void ApplyThemeControl(System.Windows.Forms.Control parent, ThemeSkin skin)
        {
            foreach (System.Windows.Forms.Control c in parent.Controls)
            {
                if (c is RoundedGroupBox gb)
                {
                    gb.BackColor = skin.CardBg;
                    gb.ForeColor = skin.Text;
                    gb.BorderColor = skin.CardBorder;
                }
                else if (c is System.Windows.Forms.GroupBox grp)
                {
                    grp.BackColor = skin.FormBg;
                    grp.ForeColor = skin.Text;
                }
                else if (c is RadioButton rb)
                {
                    rb.BackColor = skin.FormBg;
                    rb.ForeColor = skin.Text;
                }
                else if (c is Label lbl)
                {
                    lbl.ForeColor = IsAccentLabel(lbl.Name)
                        ? skin.Accent
                        : (lbl.Name == "lblStatus" || lbl.Name == "lblMotto" ? skin.Text : skin.SubText);
                }
                else if (c is System.Windows.Forms.TextBox tb)
                {
                    if (tb.Name == "txtAz" || tb.Name == "txtEl")
                    {
                        // 实时读数：纯文本只读显示，去掉输入框外框、底色融入卡片
                        tb.BorderStyle = System.Windows.Forms.BorderStyle.None;
                        tb.BackColor = skin.CardBg;
                        tb.ForeColor = skin.Text;
                    }
                    else
                    {
                        tb.BackColor = skin.InputBg;
                        tb.ForeColor = skin.InputText;
                    }
                }
                else if (c is System.Windows.Forms.ComboBox cb)
                {
                    // Standard 样式下拉框背景由系统绘制、不跟随 BackColor；改为 Flat 后框体背景/文字才随主题
                    cb.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
                    cb.BackColor = skin.InputBg;
                    cb.ForeColor = skin.InputText;
                }
                else if (c is System.Windows.Forms.NumericUpDown nud) { nud.BackColor = skin.InputBg; nud.ForeColor = skin.InputText; }
                else if (c is CheckBox chk) { chk.BackColor = skin.CardBg; chk.ForeColor = skin.Text; }
                else if (c is Button btn)
                {
                    bool primary = IsPrimaryButton(btn.Name);
                    btn.UseVisualStyleBackColor = false;
                    btn.FlatStyle = FlatStyle.Flat;
                    if (btn.Name == "btnPickSat")
                    {
                        btn.BackColor = Color.FromArgb(56, 130, 220);
                        btn.ForeColor = Color.White;
                    }
                    else
                    {
                        btn.BackColor = primary ? skin.Accent : skin.ButtonBg;
                        btn.ForeColor = primary ? Color.White : skin.ButtonText;
                    }
                    btn.FlatAppearance.BorderColor = skin.CardBorder;
                    btn.FlatAppearance.BorderSize = 1;
                }
                else if (c is ListBox lb) { lb.BackColor = skin.InputBg; lb.ForeColor = skin.Text; }
                else if (c is Panel p && (p.Name == "pnlVideo" || p.Name == "pnlScope"))
                {
                    p.BackColor = skin.Pad;
                }
                ApplyThemeControl(c, skin);
            }
        }

        /// <summary>对话框统一套主题：先设窗体自身底色/字色，再递归子控件，保证与主页面风格一致。</summary>
        private void ApplyDialogTheme(Form dlg, ThemeSkin skin)
        {
            if (dlg == null || skin == null) return;
            dlg.BackColor = skin.FormBg;
            dlg.ForeColor = skin.Text;
            ApplyThemeControl(dlg, skin);
        }

        /// <summary>深色主题单按钮提示框，替代系统浅色 MessageBox（与主界面风格一致）。</summary>
        private void ShowDarkMessage(string title, string text)
        {
            var skin = _skin ?? Themes.DarkSkin();
            var dlg = new Form
            {
                Text = title,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                AutoScaleMode = AutoScaleMode.None,
                MaximizeBox = false,
                MinimizeBox = false,
                ClientSize = new Size(580, 252),
                Font = new Font("Microsoft YaHei UI", 9F),
                BackColor = skin.FormBg,
                ForeColor = skin.Text
            };

            var icon = new Label
            {
                Width = 76,
                Dock = DockStyle.Left,
                Padding = new Padding(16, 0, 0, 0),
                ForeColor = Color.FromArgb(230, 170, 60),
                Font = new Font("Microsoft YaHei UI", 24F),
                TextAlign = ContentAlignment.MiddleCenter,
                Text = "⚠"
            };
            var lbl = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Padding = new Padding(6, 28, 24, 12),
                ForeColor = skin.Text,
                Font = new Font("Microsoft YaHei UI", 10F),
                TextAlign = ContentAlignment.MiddleLeft,
                Text = text
            };
            var content = new Panel { Dock = DockStyle.Fill, BackColor = skin.FormBg };
            content.Controls.Add(lbl);
            content.Controls.Add(icon);

            var bar = new Panel { Dock = DockStyle.Bottom, Height = 64, BackColor = skin.FormBg };
            var btn = new Button
            {
                Text = "确定",
                DialogResult = DialogResult.OK,
                FlatStyle = FlatStyle.Flat,
                Size = new Size(120, 44),
                UseVisualStyleBackColor = false
            };
            bar.Controls.Add(btn);
            btn.Location = new Point((dlg.ClientSize.Width - btn.Width) / 2, (bar.Height - btn.Height) / 2);

            dlg.Controls.Add(content);
            dlg.Controls.Add(bar);
            ApplyDialogTheme(dlg, skin);
            // 主题套用后再定主按钮配色，避免被递归按钮分支覆盖
            btn.BackColor = skin.Accent;
            btn.ForeColor = Color.White;
            btn.FlatAppearance.BorderColor = skin.CardBorder;
            dlg.ShowDialog(this);
        }

        /// <summary>深色主题双按钮确认框：点确认按钮返回 true，点「取消」/关闭返回 false。</summary>
        private bool ShowDarkConfirm(string title, string text, string okText = "删除", bool danger = true)
        {
            var skin = _skin ?? Themes.DarkSkin();
            // 文本变长时按实际排版高度撑开窗，避免长文案被裁掉
            int textW = 660 - 76 - 30;
            using (var measureFont = new Font("Microsoft YaHei UI", 10F))
            {
                var textSize = TextRenderer.MeasureText(text ?? "", measureFont, new Size(textW, 4000),
                    TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
                int clientH = Math.Max(252, 64 + 40 + textSize.Height + 14);
                return ShowDarkConfirmCore(title, text, okText, danger, skin, clientH);
            }
        }

        private bool ShowDarkConfirmCore(string title, string text, string okText, bool danger, ThemeSkin skin, int clientH)
        {
            var dlg = new Form
            {
                Text = title,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                AutoScaleMode = AutoScaleMode.None,
                MaximizeBox = false,
                MinimizeBox = false,
                ClientSize = new Size(660, clientH),
                Font = new Font("Microsoft YaHei UI", 9F),
                BackColor = skin.FormBg,
                ForeColor = skin.Text
            };

            var icon = new Label
            {
                Width = 76,
                Dock = DockStyle.Left,
                Padding = new Padding(16, 0, 0, 0),
                ForeColor = Color.FromArgb(230, 170, 60),
                Font = new Font("Microsoft YaHei UI", 24F),
                TextAlign = ContentAlignment.MiddleCenter,
                Text = "⚠"
            };
            var lbl = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Padding = new Padding(6, 28, 24, 12),
                ForeColor = skin.Text,
                Font = new Font("Microsoft YaHei UI", 10F),
                TextAlign = ContentAlignment.MiddleLeft,
                Text = text
            };
            var content = new Panel { Dock = DockStyle.Fill, BackColor = skin.FormBg };
            content.Controls.Add(lbl);
            content.Controls.Add(icon);

            var bar = new Panel { Dock = DockStyle.Bottom, Height = 64, BackColor = skin.FormBg };
            var btnCancel = new Button
            {
                Text = "取消",
                DialogResult = DialogResult.Cancel,
                FlatStyle = FlatStyle.Flat,
                Size = new Size(120, 44),
                UseVisualStyleBackColor = false
            };
            var btnOk = new Button
            {
                Text = okText,
                DialogResult = DialogResult.OK,
                FlatStyle = FlatStyle.Flat,
                Size = new Size(120, 44),
                UseVisualStyleBackColor = false
            };
            bar.Controls.Add(btnCancel);
            bar.Controls.Add(btnOk);
            int gap = 16;
            int right = dlg.ClientSize.Width - 24;
            btnOk.Location = new Point(right - btnOk.Width, (bar.Height - btnOk.Height) / 2);
            btnCancel.Location = new Point(btnOk.Left - gap - btnCancel.Width, (bar.Height - btnCancel.Height) / 2);

            dlg.Controls.Add(content);
            dlg.Controls.Add(bar);
            ApplyDialogTheme(dlg, skin);
            // 主题套用后再定按钮配色，避免被递归按钮分支覆盖
            if (danger)
            {
                btnOk.BackColor = Color.FromArgb(180, 60, 60);
                btnOk.ForeColor = Color.White;
            }
            else
            {
                btnOk.BackColor = skin.Accent;
                btnOk.ForeColor = Color.White;
            }
            btnOk.FlatAppearance.BorderColor = skin.CardBorder;
            btnCancel.BackColor = skin.ButtonBg;
            btnCancel.ForeColor = skin.ButtonText;
            btnCancel.FlatAppearance.BorderColor = skin.CardBorder;
            return dlg.ShowDialog(this) == DialogResult.OK;
        }

        private static bool IsAccentLabel(string name)
        {
            return name == "lblDoppler" || name == "lblNote";
        }

        private static bool IsPrimaryButton(string name)
        {
            // 归位 / 视频连接按钮与其他普通按钮同色，不使用青色主按钮填充
            return name == "btnBind" || name == "btnOpen";
        }

        // ---------- 界面初始化 ----------
        private void InitUi()
        {
            // 顶部状态条 / 底部电台控制条：通栏窄条，位置尺寸由 ApplyLayout 统一摆定
            _topBar = new Panel { BackColor = Color.FromArgb(22, 34, 48), Padding = new Padding(12, 0, 12, 0) };
            Controls.Add(_topBar);
            lblTopRadio = MakeTopLabel("电台");
            lblTopGimbal = MakeTopLabel("云台");
            lblTopVideo = MakeTopLabel("视频未连");
            lblTopPass = MakeTopLabel("等待过境");
            lblTopClock = new Label
            {
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleRight,
                ForeColor = Color.FromArgb(232, 241, 255),
                Font = new Font("Microsoft YaHei", 9F)
            };
            _topBar.Controls.AddRange(new System.Windows.Forms.Control[]
            {
                lblTopRadio, lblTopGimbal, lblTopVideo, lblTopPass, lblTopClock
            });

            _bottomBar = new Panel { BackColor = Color.FromArgb(22, 34, 48), Padding = new Padding(12, 0, 12, 0) };
            Controls.Add(_bottomBar);
            lblBotTitle = new Label { AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.FromArgb(159, 179, 200), Font = new Font("Microsoft YaHei", 9F) };
            lblBotA = new Label { AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.FromArgb(232, 241, 255), Font = new Font("Consolas", 10F, FontStyle.Bold) };
            lblBotB = new Label { AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.FromArgb(232, 241, 255), Font = new Font("Consolas", 10F, FontStyle.Bold) };
            lblBotMode = new Label
            {
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Color.FromArgb(159, 179, 200),
                BackColor = Color.FromArgb(22, 34, 48),
                Font = new Font("Microsoft YaHei", 9F, FontStyle.Bold)
            };
            // 底部条右侧彩色频谱小柱（装饰，与电台屏频谱呼应）
            _botSpec = new Panel { BackColor = Color.FromArgb(22, 34, 48) };
            _botSpec.Paint += BotSpec_Paint;
            _bottomBar.Controls.AddRange(new System.Windows.Forms.Control[]
            {
                lblBotTitle, lblBotA, lblBotB, lblBotMode, _botSpec
            });

            // 旧标语条不再随主界面铺开；隐藏保留
            lblMotto.Visible = false;

            // 电台 / 云台参数组：常驻第三行左右两栏（二级对话框入口保留，风格统一深色）
            _paramsGroups = new System.Windows.Forms.Control[] { grpRig, grpSerial };

            cmbBaud.Items.AddRange(new object[] { 4800, 9600, 19200, 38400, 57600, 115200 });
            cmbBaud.SelectedIndex = 1;
            cmbRadioBaud.Items.AddRange(new object[] { 4800, 9600, 19200, 38400, 57600, 115200 });

            RefreshPortList();
            RefreshRadioPortList();

            timer1.Interval = 1000;
            timer1.Tick += Timer1_Tick;
            timer1.Start();   // 始终刷新姿态/多普勒，自动转向仅控制云台动作

            // 云台快速随动环：250ms 一拍，单独驱动方位/俯仰，避免主循环 1s 间隔造成滞后
            _gimbalTimer = new System.Windows.Forms.Timer { Interval = 250 };
            _gimbalTimer.Tick += GimbalTimer_Tick;
            _gimbalTimer.Start();

            btnLoad.Click += (s, e) => LoadSatFreq();
            btnOpen.Click += (s, e) => OpenSerial();
            btnBind.Click += (s, e) => ConnectRadio();
            btnAuto.Click += (s, e) => StartAuto();
            btnStop.Click += (s, e) => StopAuto();
            btnSim.Click += (s, e) => ToggleSim();
            btnTle.Click += async (s, e) => await UpdateTleAsync();
            btnHome.Click += (s, e) => StartRth(manual: true);

            // 测速标定按钮：放在「自动转向」正下方；代码新建需按 DPI 手动缩放坐标尺寸
            double dpiCal = DeviceDpi / 96.0;
            var btnCalib = new Button
            {
                Text = "测速标定",
                Location = new Point((int)(15 * dpiCal), (int)(50 * dpiCal)),
                Size = new Size((int)(100 * dpiCal), (int)(26 * dpiCal)),
                Tag = "calib"
            };
            btnCalib.Click += (s, e) => OpenCalibration();
            grpCtrl.Controls.Add(btnCalib);

            // 内嵌坐标 / 电台：改动即时写回字段并持久化
            numLat.ValueChanged += (s, e) => ApplyQthUiToFields();
            numLon.ValueChanged += (s, e) => ApplyQthUiToFields();
            numAlt.ValueChanged += (s, e) => ApplyQthUiToFields();
            numMinEl.ValueChanged += (s, e) => ApplyQthUiToFields();
            numMaxEl.ValueChanged += (s, e) => ApplyQthUiToFields();
            txtRigModel.TextChanged += (s, e) => ApplyRigUiToFields();
            cmbRigIndex.SelectedIndexChanged += (s, e) => ApplyRigUiToFields();
            cmbRadioBaud.SelectedIndexChanged += (s, e) => ApplyRigUiToFields();

            // 句柄创建后再回填内嵌控件，避免数值框空白
            this.Load += (s, e) => SyncQthUiFromFields();

            // 内嵌云台参数：改动即时写回字段并持久化
            numGAddr.ValueChanged += (s, e) => ApplyGimbalUiToFields();
            numPanSpeed.ValueChanged += (s, e) => ApplyGimbalUiToFields();
            numTiltSpeed.ValueChanged += (s, e) => ApplyGimbalUiToFields();
            numOffset.ValueChanged += (s, e) => ApplyGimbalUiToFields();
            numHomePreset.ValueChanged += (s, e) => ApplyGimbalUiToFields();
            numHomeAz.ValueChanged += (s, e) => ApplyGimbalUiToFields();
            numHomeEl.ValueChanged += (s, e) => ApplyGimbalUiToFields();
            chkAutoRth.CheckedChanged += (s, e) => ApplyGimbalUiToFields();

            // 句柄创建后再回填内嵌控件，避免数值框空白
            this.Load += (s, e) => SyncGimbalUiFromFields();

            txtDown.TextChanged += (s, e) => OnManualFreqChanged(true);
            txtUp.TextChanged += (s, e) => OnManualFreqChanged(false);
            txtDown.Leave += OnFreqBoxLeave;
            txtUp.Leave += OnFreqBoxLeave;

            // 方向盘：按住期间持续发转动帧，松手/移出发停止帧（Pelco-D 运动帧需重复下发才保持转动）
            btnUp.MouseDown += (s, e) => StartManualHold(PelcoD.TiltUp);
            btnDown.MouseDown += (s, e) => StartManualHold(PelcoD.TiltDown);
            btnLeft.MouseDown += (s, e) => StartManualHold(PelcoD.PanLeft);
            btnRight.MouseDown += (s, e) => StartManualHold(PelcoD.PanRight);
            btnUp.MouseUp += (s, e) => StopManualHold();
            btnDown.MouseUp += (s, e) => StopManualHold();
            btnLeft.MouseUp += (s, e) => StopManualHold();
            btnRight.MouseUp += (s, e) => StopManualHold();
            btnUp.MouseLeave += (s, e) => StopManualHold();
            btnDown.MouseLeave += (s, e) => StopManualHold();
            btnLeft.MouseLeave += (s, e) => StopManualHold();
            btnRight.MouseLeave += (s, e) => StopManualHold();

            cmbSat.SelectedIndexChanged += CmbSat_SelectedIndexChanged;
            cmbTransp.SelectedIndexChanged += CmbTransp_SelectedIndexChanged;
            cmbCtcss.SelectedIndexChanged += CmbCtcss_SelectedIndexChanged;

            InitSstv();
            InitVideo();
            InitSkyMap();
            InitRigScreen();
            BuildConnCard();
            InitPassGrid();

            ReorganizeLeftGroups();
            _uiReady = true;
        }

        /// <summary>主列「设备连接」状态卡：电台 / 云台 / 视频连接状态 + 每行连接入口 + 二级参数入口。</summary>
        private void BuildConnCard()
        {
            grpConn = new RoundedGroupBox { Text = "设备连接", TabStop = false, Name = "grpConn" };
            lblConnRadio = MakeConnLabel("电台");
            lblConnGimbal = MakeConnLabel("云台");
            lblConnVideo = MakeConnLabel("视频");

            btnConnRadio = MakeConnButton("电台", "连接", (s, e) => ConnectRadio());
            btnConnGimbal = MakeConnButton("云台", "连接", (s, e) => OpenSerial());
            btnConnVideo = MakeConnButton("视频", "连接", async (s, e) => await ToggleVideoAsync());
            btnRigSettings = MakeConnButton("电台设置", "电台设置", (s, e) => OpenRigSettings());
            btnGimbalSettings = MakeConnButton("云台设置", "云台设置", (s, e) => OpenGimbalSettings());
            btnVideoSettings = MakeConnButton("视频设置", "视频设置", (s, e) => OpenVideoSettings());

            grpConn.Controls.Add(lblConnRadio);
            grpConn.Controls.Add(lblConnGimbal);
            grpConn.Controls.Add(lblConnVideo);
            grpConn.Controls.Add(btnConnRadio);
            grpConn.Controls.Add(btnConnGimbal);
            grpConn.Controls.Add(btnConnVideo);
            grpConn.Controls.Add(btnRigSettings);
            grpConn.Controls.Add(btnGimbalSettings);
            grpConn.Controls.Add(btnVideoSettings);

            // 原视频监控卡底部「连接 / 设置」按钮收进设备连接卡，原位卡只留画面
            foreach (var c in new System.Windows.Forms.Control[] { btnVideoConnect, btnVideoSnap })
            { if (c != null) { c.Parent?.Controls.Remove(c); c.Visible = false; } }
            Controls.Add(grpConn);
        }

        /// <summary>设备连接卡每行右侧的小按钮（连接 / 断开 / 设置入口）。</summary>
        private Button MakeConnButton(string name, string text, EventHandler onClick)
        {
            var b = new Button
            {
                Text = text,
                Name = "btnConn" + name,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Microsoft YaHei", 8.5F),
                Cursor = Cursors.Hand,
                Tag = "conn"
            };
            b.FlatAppearance.BorderColor = Color.FromArgb(70, 96, 124);
            b.FlatAppearance.BorderSize = 1;
            b.Click += onClick;
            return b;
        }

        private Label MakeConnLabel(string name)
        {
            return new Label
            {
                Text = "● " + name + " 未连",
                AutoSize = false,
                Height = 22,
                Font = new Font("Microsoft YaHei", 9F),
                Name = "lblConn" + name
            };
        }

        /// <summary>顶部状态条标签：圆点 + 名称，圆点颜色由刷新逻辑按状态覆盖。</summary>
        private Label MakeTopLabel(string name)
        {
            return new Label
            {
                Text = "● " + name,
                AutoSize = false,
                Height = 22,
                ForeColor = Color.FromArgb(232, 241, 255),
                Font = new Font("Microsoft YaHei", 9F),
                Name = "lblTop" + name
            };
        }

        /// <summary>过境预报多列表格：分列对齐，首行（最近过境）绿色高亮。</summary>
        private void InitPassGrid()
        {
            _dgPass = new DataGridView
            {
                Name = "dgPass",
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
                BackgroundColor = Color.FromArgb(15, 27, 42),
                BorderStyle = BorderStyle.None,
                GridColor = Color.FromArgb(42, 58, 77),
                Font = new Font("Microsoft YaHei", 8.5F)
            };
            _dgPass.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(22, 34, 48);
            _dgPass.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(159, 179, 200);
            _dgPass.ColumnHeadersDefaultCellStyle.Font = new Font("Microsoft YaHei", 8.5F, FontStyle.Bold);
            _dgPass.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            _dgPass.DefaultCellStyle.BackColor = Color.FromArgb(15, 27, 42);
            _dgPass.DefaultCellStyle.ForeColor = Color.FromArgb(232, 241, 255);
            _dgPass.DefaultCellStyle.SelectionBackColor = Color.FromArgb(42, 58, 77);
            _dgPass.DefaultCellStyle.SelectionForeColor = Color.FromArgb(232, 241, 255);
            _dgPass.DefaultCellStyle.WrapMode = DataGridViewTriState.False;
            _dgPass.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False;
            _dgPass.EnableHeadersVisualStyles = false;
            _dgPass.RowTemplate.Height = 20;
            _dgPass.ColumnHeadersHeight = 24;
            _dgPass.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;

            string[] heads = { "本地时间", "升方位", "最大仰角", "降时间", "过境时长" };
            double dPass = DeviceDpi / 96.0;
            int[] widths = { 60, 60, 64, 60, 60 };
            for (int i = 0; i < heads.Length; i++)
                _dgPass.Columns.Add("col" + i, heads[i]);
            for (int i = 0; i < widths.Length; i++)
            {
                _dgPass.Columns[i].Width = (int)(widths[i] * dPass);
                _dgPass.Columns[i].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
                _dgPass.Columns[i].HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            }
            grpPass.Controls.Add(_dgPass);
            lstPass.Visible = false;

            // 过境卡标题栏右侧的星历年龄（只新增一个小标签，不动任何既有控件的位置与尺寸）
            _lblTleAge = new Label
            {
                Name = "lblTleAge",
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleRight,
                ForeColor = Color.FromArgb(159, 179, 200),
                Font = new Font("Microsoft YaHei", 8.5F),
                BackColor = Color.Transparent,
                Text = ""
            };
            grpPass.Controls.Add(_lblTleAge);
            _lblTleAge.BringToFront();

            // 单击某次过境 → 状态栏给出这次过境的完整参数；双击 → 云台按这次过境峰值指向
            _dgPass.CellClick += (s, e) => SelectPassRow(e.RowIndex);
            _dgPass.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) PointAtPass(e.RowIndex); };
        }

        /// <summary>过境卡标题栏右侧的「星历 N 天」标签（超过 7 天提示更新）。</summary>
        private Label _lblTleAge;

        private void UpdateTleAgeLabel()
        {
            if (_lblTleAge == null || _lblTleAge.IsDisposed) return;
            if (_tracker == null) { _lblTleAge.Text = ""; return; }
            int age = _tracker.OldestTleDays;
            if (age < 0) { _lblTleAge.Text = ""; return; }
            _lblTleAge.Text = age > 7
                ? string.Format("星历 {0} 天 · 建议更新", age)
                : string.Format("星历 {0} 天", age);
            _lblTleAge.ForeColor = age > 7 ? Color.FromArgb(255, 176, 96) : Color.FromArgb(159, 179, 200);
        }

        /// <summary>过境预报缓存：与表格行一一对应，供点击定位/模拟过境使用。</summary>
        private List<PassEntry> _passesCache;
        private int _selPassIdx = -1;
        /// <summary>已选过境的紧凑摘要，挂在状态栏尾巴上（实时刷新每秒重写状态栏，必须跟着一起重画才不会被冲掉）。</summary>
        private string _selPassText = "";

        /// <summary>点选某次过境：状态栏带出该次过境的峰值与时长，模拟过境/双击指向都按这一次走。</summary>
        private void SelectPassRow(int rowIndex)
        {
            if (_passesCache == null || rowIndex < 0 || rowIndex >= _passesCache.Count)
            {
                _selPassIdx = -1;
                _selPassText = "";
                UpdateRadioStatus();
                return;
            }
            _selPassIdx = rowIndex;
            var p = _passesCache[rowIndex];
            _selPassText = string.Format("过境#{0} {1:MM-dd HH:mm} 峰值{2:F0}° 时长{3:F0}分",
                rowIndex + 1, p.MaxElUtc.ToLocalTime(), p.MaxEl, p.DurationMin);
            UpdateRadioStatus();
        }

        /// <summary>双击过境：让云台直接指向该次过境最大仰角时的方位/仰角（不启动跟踪）。</summary>
        private void PointAtPass(int rowIndex)
        {
            if (_passesCache == null || rowIndex < 0 || rowIndex >= _passesCache.Count) return;
            var p = _passesCache[rowIndex];
            // 峰值方位用该次过境升/落方位的中间角近似，仰角取最大仰角
            double az = Norm360(MidAzimuth(p.RiseAz, p.SetAz));
            double el = Math.Max(0, p.MaxEl);
            _tgtAz = az;
            _tgtEl = el;
            _tgtValid = true;
            _selPassText = string.Format("指向过境#{0} {1:F0}°/{2:F0}°", rowIndex + 1, az, el);
            UpdateRadioStatus();
        }

        /// <summary>两个方位角的中间角（处理跨 0°/360°）。</summary>
        private static double MidAzimuth(double a, double b)
        {
            double d = ((b - a) % 360 + 540) % 360 - 180;
            return (a + d / 2 + 360) % 360;
        }

        /// <summary>二级参数入口：电台 / 云台参数已常驻主界面第三行左右两栏；本弹窗为同深色风格说明窗。</summary>
        private void OpenParamsDialog()
        {
            if (_paramsDlg != null && !_paramsDlg.IsDisposed) { _paramsDlg.Activate(); return; }

            var skin = _skin ?? Themes.DarkSkin();
            var dlg = new Form
            {
                Text = "电台 / 云台 参数",
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.Manual,
                AutoScaleMode = AutoScaleMode.None,
                MaximizeBox = false,
                MinimizeBox = false,
                Width = 420,
                Height = 260,
                Font = new Font("Microsoft YaHei", 9F),
                BackColor = skin.FormBg,
                ForeColor = skin.Text
            };
            var pb = this.Bounds;
            dlg.Location = new Point(pb.Left + (pb.Width - dlg.Width) / 2, pb.Top + (pb.Height - dlg.Height) / 2);

            var tip = new Label
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(20),
                ForeColor = skin.Text,
                Font = new Font("Microsoft YaHei", 10F),
                TextAlign = ContentAlignment.MiddleCenter,
                Text = "电台参数、云台参数已在主界面第三行左右两栏常驻显示。\n\n电台：型号 / 序号 / 波特率 / 收发频率 / 绑定\n云台：串口 / 波特率 / 地址 / 转速 / 偏角 / 归位预设"
            };
            var btnOk = new Button
            {
                Text = "关闭",
                FlatStyle = FlatStyle.Flat,
                DialogResult = DialogResult.OK,
                Size = new Size(110, 30),
                Margin = new Padding(0, 0, 0, 12)
            };
            var bar = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = skin.FormBg };
            bar.Controls.Add(btnOk);
            btnOk.Location = new Point((dlg.ClientSize.Width - btnOk.Width) / 2, 10);
            dlg.Controls.Add(tip);
            dlg.Controls.Add(bar);
            ApplyThemeControl(dlg, skin);

            dlg.FormClosing += (s, e) => { _paramsDlg = null; };
            _paramsDlg = dlg;
            dlg.Show(this);
        }

        // ---------- 左栏五分组：站点与卫星 / 电台 / 云台 / 云台控制 / 状态监控 ----------
        private void ReorganizeLeftGroups()
        {
            double d = DeviceDpi / 96.0;
            void Move(System.Windows.Forms.Control c, System.Windows.Forms.Control parent, int x, int y, int w = 0, int h = 0)
            {
                if (c == null) return;
                c.Parent?.Controls.Remove(c);
                parent.Controls.Add(c);
                c.Location = new Point((int)(x * d), (int)(y * d));
                if (w > 0) c.Width = (int)(w * d);
                if (h > 0) c.Height = (int)(h * d);
            }

            // ---- 站点与卫星：字段逐行竖排（标签左、控件右对齐）；转发器频道行与备注行隐藏，后台逻辑保留 ----
            Move(lblLat, grpSat, 14, 33); Move(numLat, grpSat, 100, 30, 120);
            Move(lblLon, grpSat, 14, 56); Move(numLon, grpSat, 100, 53, 120);
            Move(lblAlt, grpSat, 14, 79); Move(numAlt, grpSat, 100, 76, 120);
            Move(lblSat, grpSat, 14, 102);
            cmbSat.Visible = false;
            EnsureSatPickerControls();
            Move(lblSatName, grpSat, 100, 99, 122, 19);
            Move(btnPickSat, grpSat, 228, 99, 88, 19);
            Move(lblDown, grpSat, 14, 125); Move(txtDown, grpSat, 100, 122, 216);
            Move(lblUp, grpSat, 14, 148); Move(txtUp, grpSat, 100, 145, 216);
            Move(lblCtcss, grpSat, 14, 171); Move(cmbCtcss, grpSat, 100, 168, 120);
            Move(btnLoad, grpSat, 14, 194, 92, 26);
            Move(btnTle, grpSat, 114, 194, 92, 26);
            Move(btnSim, grpSat, 214, 194, 92, 26);
            if (lblTransp != null) { lblTransp.Visible = false; cmbTransp.Visible = false; }
            if (lblNote != null) lblNote.Visible = false;

            // ---- 设备连接卡：每行状态 + 右侧连接小按钮 + 参数设置入口 ----
            Move(lblConnRadio, grpConn, 14, 30, 100, 22);
            Move(lblConnGimbal, grpConn, 14, 56, 100, 22);
            Move(lblConnVideo, grpConn, 14, 82, 100, 22);
            Move(btnConnRadio, grpConn, 118, 28, 58, 24);
            Move(btnConnGimbal, grpConn, 118, 54, 58, 24);
            Move(btnConnVideo, grpConn, 118, 80, 58, 24);
            Move(btnRigSettings, grpConn, 180, 28, 66, 24);
            Move(btnGimbalSettings, grpConn, 180, 54, 66, 24);
            Move(btnVideoSettings, grpConn, 180, 80, 66, 24);

            // ---- 实时读数（只读）：逐行竖排 ----
            Move(lblAz, grpConfig, 14, 31); Move(txtAz, grpConfig, 100, 28, 130);
            Move(lblEl, grpConfig, 14, 57); Move(txtEl, grpConfig, 100, 54, 130);
            Move(lblDoppler, grpConfig, 14, 83, 200, 18);
            Move(lblDiff, grpConfig, 14, 109, 200, 17);
            // FM/FM 模式行不再显示（后台赋值逻辑保留）
            if (lblMode != null) { lblMode.Visible = false; lblMode.Parent?.Controls.Remove(lblMode); }
            Move(lblStatus, grpConfig, 14, 135, 300, 20);

            // ---- 运动控制：顶行 自动转向·停止·归位；中部十字（中心圆点装饰）；测速标定底部居中 ----
            Move(btnAuto, grpCtrl, 12, 22, 100, 28);
            Move(btnStop, grpCtrl, 118, 22, 100, 28);
            Move(btnHome, grpCtrl, 224, 22, 100, 28);
            Move(btnUp, grpCtrl, 118, 62, 60, 28);
            Move(btnLeft, grpCtrl, 58, 98, 60, 28);
            Move(btnRight, grpCtrl, 178, 98, 60, 28);
            Move(btnDown, grpCtrl, 118, 134, 60, 28);
            if (_ctrlCenterDot == null)
            {
                _ctrlCenterDot = new Label
                {
                    Text = "●",
                    AutoSize = false,
                    Enabled = false,
                    ForeColor = Color.FromArgb(120, 132, 146),
                    BackColor = Color.Transparent,
                    TextAlign = ContentAlignment.MiddleCenter,
                    Font = new Font("Microsoft YaHei", 9F)
                };
                grpCtrl.Controls.Add(_ctrlCenterDot);
            }
            Move(_ctrlCenterDot, grpCtrl, 126, 100, 24, 24);
            foreach (System.Windows.Forms.Control c in grpCtrl.Controls)
            {
                if (c.Tag is string s && s == "calib") { Move(c, grpCtrl, 125, 196, 100, 26); break; }
            }

            // ---- 电台参数控件：收进「电台设置」二级弹窗，原位卡留空占位 ----
            foreach (var c in new System.Windows.Forms.Control[] {
                lblRigModel, txtRigModel, lblRigIndex, cmbRigIndex,
                lblRadioBaud, cmbRadioBaud, lblRigRx, txtRigRx, lblRigTx, txtRigTx })
            { if (c != null) { c.Parent?.Controls.Remove(c); c.Visible = false; } }

            // ---- 云台参数控件：收进「云台设置」二级弹窗，原位卡留空占位 ----
            // 注：自动回位勾选框 chkAutoRth 已置于运动控制卡，不随本卡搬迁
            foreach (var c in new System.Windows.Forms.Control[] {
                lblPort, cmbPort, lblBaud, cmbBaud, lblGAddr, numGAddr,
                lblOffset, numOffset, lblHomePreset, numHomePreset, lblHomeAz, numHomeAz,
                lblHomeEl, numHomeEl, lblPan, numPanSpeed, lblPanOmega, lblTilt, numTiltSpeed,
                lblTiltOmega })
            { if (c != null) { c.Parent?.Controls.Remove(c); c.Visible = false; } }
            grpRig.Size = new Size((int)(340 * d), (int)(210 * d));
            grpSerial.Size = new Size((int)(340 * d), (int)(290 * d));

            // 废弃旧组：原坐标/电台混合组、原云台参数独立组；电台/云台参数原位留空作待定预留卡
            grpQth.Visible = false;
            grpGimbal.Visible = false;
            grpRig.Visible = true;
            grpRig.Text = "长征运载火箭 3D";
            grpSerial.Visible = true;
            grpSerial.Text = "中国空间站 3D";

            // 两张预留卡各嵌一个可交互三维模型（拖拽旋转 / 滚轮缩放）
            try
            {
                _rocket3D = new Model3DView(ModelKind.Rocket) { Dock = DockStyle.None, BackColor = Color.FromArgb(16, 32, 52) };
                grpRig.Controls.Add(_rocket3D);
                _station3D = new Model3DView(ModelKind.Station) { Dock = DockStyle.None, BackColor = Color.FromArgb(16, 32, 52) };
                grpSerial.Controls.Add(_station3D);
            }
            catch { /* GL 上下文不可用时保持空卡 */ }

            // 通联日志卡：卡内可编辑表格 + 按钮条（新增 / 删除 / 导出 CSV / 导出 ADIF）
            if (grpReserved == null)
            {
                var skin = _skin ?? Themes.DarkSkin();
                grpReserved = new RoundedGroupBox { Text = "通联日志", Name = "grpReserved" };
                Controls.Add(grpReserved);
                ApplyThemeControl(grpReserved, skin);
                InitQsoLogGrid();
            }
            grpReserved.Visible = true;
        }

        /// <summary>构建通联日志表单（单条记录一页，按模板 5×5 网格），深色主题，字段可直接编辑。</summary>

        private void InitQsoLogGrid()
        {
            var d = DeviceDpi / 96.0;
            var cardBg = _skin != null ? _skin.CardBg : Color.FromArgb(22, 34, 48);
            var inputBg = _skin != null ? _skin.InputBg : Color.FromArgb(15, 27, 42);
            var textCol = _skin != null ? _skin.Text : Color.FromArgb(232, 241, 255);

            // 操作按钮条（顶部）
            _qsoBar = new Panel { Dock = DockStyle.Top, Height = (int)(32 * d), BackColor = cardBg };
            _btnQsoAdd = MakeQsoButton("新增", "QsoAdd");
            _btnQsoDel = MakeQsoButton("删除", "QsoDel");
            _btnQsoCsv = MakeQsoButton("导出 CSV", "QsoCsv");
            _btnQsoAdif = MakeQsoButton("导出 ADIF", "QsoAdif");
            _qsoBar.Controls.Add(_btnQsoAdd);
            _qsoBar.Controls.Add(_btnQsoDel);
            _qsoBar.Controls.Add(_btnQsoCsv);
            _qsoBar.Controls.Add(_btnQsoAdif);

            // 底部翻页条
            _qsoPageBar = new Panel { Dock = DockStyle.Bottom, Height = (int)(28 * d), BackColor = cardBg };
            _btnQsoPrev = MakeQsoButton("◀ 上一条", "QsoPrev");
            _btnQsoNext = MakeQsoButton("下一条 ▶", "QsoNext");
            _lblQsoPage = new Label
            {
                Dock = DockStyle.None,
                Font = new Font("Microsoft YaHei", 8.5F, FontStyle.Bold),
                ForeColor = textCol,
                BackColor = cardBg,
                TextAlign = ContentAlignment.MiddleCenter
            };
            _qsoPageBar.Controls.Add(_btnQsoPrev);
            _qsoPageBar.Controls.Add(_lblQsoPage);
            _qsoPageBar.Controls.Add(_btnQsoNext);

            // 单条记录表单网格（按模板 5 列 × 5 行）；网格底色即格间细缝
            var gridLine = ControlPaint.Light(_skin != null ? _skin.CardBorder : Color.FromArgb(42, 58, 77), 0.5f);
            _qsoForm = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = gridLine,
                Margin = new Padding(0),
                Padding = new Padding(6),
                ColumnCount = 5,
                RowCount = 5
            };
            for (int c = 0; c < 5; c++)
                _qsoForm.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20f));
            // 三视觉行垂直均分：r0 第一块占 1/3；r1+r2、r3+r4 各为第二、三块，各占 1/3
            _qsoForm.RowStyles.Add(new RowStyle(SizeType.Percent, 33.34f));
            _qsoForm.RowStyles.Add(new RowStyle(SizeType.Percent, 16.665f));
            _qsoForm.RowStyles.Add(new RowStyle(SizeType.Percent, 16.665f));
            _qsoForm.RowStyles.Add(new RowStyle(SizeType.Percent, 16.665f));
            _qsoForm.RowStyles.Add(new RowStyle(SizeType.Percent, 16.665f));

            // 模板坐标：(标签, 框, 行, 列, 列跨, 行跨)
            AddField(_qsoForm, "日期", out _txtDate, 0, 0, 1, 1);
            AddField(_qsoForm, "时间", out _txtTime, 0, 1, 1, 1);
            AddField(_qsoForm, "卫星", out _txtSat, 0, 2, 1, 1);
            AddField(_qsoForm, "频率", out _txtFreq, 0, 3, 1, 1);
            AddField(_qsoForm, "模式", out _txtMode, 0, 4, 1, 1);
            AddField(_qsoForm, "呼号", out _txtCall, 1, 0, 1, 2);
            // 信号报告区块贯通两行（下含 己方/我方 子栏）
            AddSectionWithSubs(_qsoForm, "信号报告", "己方", out _txtSelf, "我方", out _txtOther, 1, 1, 2);
            AddField(_qsoForm, "QTH", out _txtQth, 1, 3, 1, 2);
            AddField(_qsoForm, "设备", out _txtEquip, 1, 4, 1, 2);
            AddField(_qsoForm, "天线", out _txtAnt, 3, 0, 1, 2);
            AddField(_qsoForm, "功率", out _txtPwr, 3, 1, 1, 2);
            // QSL 区块贯通两行（下含 收/发 子栏）；独立确认值控件保留实例兼容旧记录
            _txtQsl = new TextBox();
            AddSectionWithSubs(_qsoForm, "QSL", "收", out _txtRcvd, "发", out _txtSent, 3, 2, 2);
            AddField(_qsoForm, "备注", out _txtRemark, 3, 4, 1, 2);
            _txtRemark.Multiline = true;
            _txtRemark.AcceptsReturn = true;
            _txtRemark.ScrollBars = System.Windows.Forms.ScrollBars.None;

            foreach (var box in new[] { _txtDate, _txtTime, _txtSat, _txtFreq, _txtMode, _txtCall,
                _txtQth, _txtSelf, _txtOther, _txtEquip, _txtAnt, _txtPwr, _txtQsl, _txtRcvd, _txtSent, _txtRemark })
                box.Leave += (s, e) => WriteBackCurrent();

            _btnQsoAdd.Click += (s, e) => AddQsoRow();
            _btnQsoDel.Click += (s, e) => DeleteQsoRow();
            _btnQsoCsv.Click += (s, e) => ExportQsoCsv();
            _btnQsoAdif.Click += (s, e) => ExportQsoAdif();
            _btnQsoPrev.Click += (s, e) => PrevQso();
            _btnQsoNext.Click += (s, e) => NextQso();

            grpReserved.Controls.Add(_qsoForm);
            grpReserved.Controls.Add(_qsoPageBar);
            grpReserved.Controls.Add(_qsoBar);
            _qsoBar.Resize += (s, e) => LayoutQsoButtons();
            _qsoPageBar.Resize += (s, e) => LayoutQsoPage();
            LayoutQsoButtons();
            LayoutQsoPage();
        }

        /// <summary>在表单网格格内放一个「标签 + 输入框」组合。</summary>
        private void AddField(TableLayoutPanel panel, string label, out TextBox box, int row, int col, int colSpan, int rowSpan)
        {
            var d = DeviceDpi / 96.0;
            var inputBg = _skin != null ? _skin.InputBg : Color.FromArgb(15, 27, 42);
            var textCol = _skin != null ? _skin.InputText : Color.FromArgb(232, 241, 255);
            var tagBg = _skin != null ? _skin.ButtonBg : Color.FromArgb(31, 48, 70);
            var tagText = _skin != null ? _skin.SubText : Color.FromArgb(159, 179, 200);
            // 跨行标签条高度 = 分组标题条 + 子标签条总高（36），使普通框与子栏框顶对齐、等高；单行字段用 24
            int lblH = rowSpan > 1 ? (int)(36 * d) : (int)(24 * d);
            var p = new Panel { Dock = DockStyle.Fill, Margin = new Padding(1), BackColor = tagBg };
            var lbl = new Label
            {
                Text = label,
                Dock = DockStyle.Top,
                Height = lblH,
                Font = new Font("Microsoft YaHei", 9F, FontStyle.Bold),
                ForeColor = tagText,
                BackColor = tagBg,
                TextAlign = ContentAlignment.MiddleCenter,
                Margin = new Padding(2, 0, 2, 0),
                Padding = new Padding(0)
            };
            box = new TextBox
            {
                Dock = DockStyle.Fill,
                BackColor = inputBg,
                ForeColor = textCol,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Microsoft YaHei", 8F),
                Margin = new Padding(2)
            };
            // 解除 TextBox 高度锁定（不允许回车换行），使输入框 Dock Fill 填满格子、不露底色；
            // 跨行框同样靠此撑满两行。
            box.Multiline = true;
            box.AcceptsReturn = false;
            box.ScrollBars = System.Windows.Forms.ScrollBars.None;
            // Fill 控件须在 Z 顺序最前（索引 0），否则会盖住 Top 标签
            p.Controls.Add(box);
            p.Controls.Add(lbl);
            p.Controls.SetChildIndex(box, 0);
            panel.Controls.Add(p, col, row);
            if (colSpan > 1) panel.SetColumnSpan(p, colSpan);
            if (rowSpan > 1) panel.SetRowSpan(p, rowSpan);
        }

        /// <summary>贯通两行的分组标题区块：顶部标题条，下半并排两个子栏（标签 + 输入框）。</summary>
        private void AddSectionWithSubs(TableLayoutPanel panel, string title,
            string sub1, out TextBox box1, string sub2, out TextBox box2,
            int row, int col, int colSpan)
        {
            var tagBg = _skin != null ? _skin.ButtonBg : Color.FromArgb(31, 48, 70);
            var tagText = _skin != null ? _skin.SubText : Color.FromArgb(159, 179, 200);
            var d = DeviceDpi / 96.0;
            var outer = new Panel { Dock = DockStyle.Fill, Margin = new Padding(1), BackColor = tagBg };
            var titleLbl = new Label
            {
                Text = title,
                Dock = DockStyle.Top,
                Height = (int)(18 * d),
                Font = new Font("Microsoft YaHei", 9F, FontStyle.Bold),
                ForeColor = tagText,
                BackColor = tagBg,
                TextAlign = ContentAlignment.MiddleCenter,
                Margin = new Padding(2, 0, 2, 0),
                Padding = new Padding(0)
            };
            var subGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0),
                Padding = new Padding(0),
                BackColor = tagBg
            };
            subGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            subGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            subGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            box1 = MakeSubField(subGrid, sub1, 0, 0);
            box2 = MakeSubField(subGrid, sub2, 0, 1);
            outer.Controls.Add(subGrid);
            outer.Controls.Add(titleLbl);
            outer.Controls.SetChildIndex(subGrid, 0);
            panel.Controls.Add(outer, col, row);
            if (colSpan > 1) panel.SetColumnSpan(outer, colSpan);
            panel.SetRowSpan(outer, 2);
        }

        /// <summary>贯通区块内的一个子栏：小标签条 + 深色输入框。</summary>
        private TextBox MakeSubField(TableLayoutPanel parent, string label, int row, int col)
        {
            var inputBg = _skin != null ? _skin.InputBg : Color.FromArgb(15, 27, 42);
            var textCol = _skin != null ? _skin.InputText : Color.FromArgb(232, 241, 255);
            var tagBg = _skin != null ? _skin.ButtonBg : Color.FromArgb(31, 48, 70);
            var tagText = _skin != null ? _skin.SubText : Color.FromArgb(159, 179, 200);
            var d = DeviceDpi / 96.0;
            var p = new Panel { Dock = DockStyle.Fill, Margin = new Padding(1), BackColor = tagBg };
            var lbl = new Label
            {
                Text = label,
                Dock = DockStyle.Top,
                Height = (int)(18 * d),
                Font = new Font("Microsoft YaHei", 8.5F, FontStyle.Bold),
                ForeColor = tagText,
                BackColor = tagBg,
                TextAlign = ContentAlignment.MiddleCenter,
                Margin = new Padding(1, 0, 1, 0),
                Padding = new Padding(0)
            };
            var box = new TextBox
            {
                Dock = DockStyle.Fill,
                BackColor = inputBg,
                ForeColor = textCol,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Microsoft YaHei", 8F),
                Margin = new Padding(1)
            };
            box.Multiline = true;
            box.AcceptsReturn = false;
            box.ScrollBars = System.Windows.Forms.ScrollBars.None;
            p.Controls.Add(box);
            p.Controls.Add(lbl);
            p.Controls.SetChildIndex(box, 0);
            parent.Controls.Add(p, col, row);
            return box;
        }

        private void LayoutQsoButtons()
        {
            if (_qsoBar == null || _btnQsoAdd == null) return;
            int w = _qsoBar.ClientSize.Width;
            int gap = (int)(4 * DeviceDpi / 96.0);
            int bw = (w - gap * 3) / 4;
            Button[] btns = { _btnQsoAdd, _btnQsoDel, _btnQsoCsv, _btnQsoAdif };
            for (int i = 0; i < 4; i++)
                btns[i].SetBounds(i * (bw + gap), 2, bw, _qsoBar.Height - 4);
        }

        /// <summary>翻页条：上一条左、页码居中、下一条右。</summary>
        private void LayoutQsoPage()
        {
            if (_qsoPageBar == null) return;
            int h = _qsoPageBar.Height;
            int bw = (int)(86 * DeviceDpi / 96.0);
            _btnQsoPrev.SetBounds(2, 2, bw, h - 4);
            _btnQsoNext.SetBounds(_qsoPageBar.ClientSize.Width - bw - 2, 2, bw, h - 4);
            _lblQsoPage.SetBounds(bw + 4, 0, _qsoPageBar.ClientSize.Width - bw * 2 - 8, h);
        }

        private Button MakeQsoButton(string text, string tag)
        {
            var btnBg = _skin != null ? _skin.ButtonBg : Color.FromArgb(31, 48, 70);
            var btnHover = _skin != null ? ControlPaint.Light(btnBg, 0.18f) : Color.FromArgb(44, 64, 90);
            var border = _skin != null ? _skin.CardBorder : Color.FromArgb(42, 58, 77);
            var textCol = _skin != null ? _skin.ButtonText : Color.FromArgb(232, 241, 255);
            var isDel = tag == "QsoDel";
            var b = new Button
            {
                Text = text,
                Tag = tag,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Microsoft YaHei", 8.5F, FontStyle.Bold),
                ForeColor = isDel ? Color.FromArgb(232, 120, 120) : textCol,
                BackColor = btnBg,
                Cursor = Cursors.Hand,
                TextAlign = ContentAlignment.MiddleCenter,
                Margin = new Padding(2)
            };
            b.FlatAppearance.BorderColor = border;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.MouseOverBackColor = btnHover;
            b.FlatAppearance.MouseDownBackColor = ControlPaint.Dark(btnBg, 0.1f);
            return b;
        }

        // ---------- 通联日志数据（本地 logs\qso-log.csv，即时落盘） ----------
        private static string QsoLogPath => QsoLogStore.DefaultPath();

        /// <summary>把一条记录填入表单各输入框。</summary>
        private void FillForm(QsoRecord r)
        {
            _txtDate.Text = r.Date;
            _txtTime.Text = r.Time;
            _txtSat.Text = r.Satellite;
            _txtFreq.Text = r.Freq;
            _txtMode.Text = r.Mode;
            _txtCall.Text = r.Call;
            _txtRcvd.Text = r.RstRcvd;
            _txtSent.Text = r.RstSent;
            _txtQth.Text = r.Qth;
            _txtEquip.Text = r.Equipment;
            _txtSelf.Text = r.Self;
            _txtOther.Text = r.Name;
            _txtAnt.Text = r.Antenna;
            _txtPwr.Text = r.Power;
            _txtQsl.Text = r.Qsl;
            _txtRemark.Text = r.Remark;
        }

        private void ClearForm()
        {
            foreach (var box in new[] { _txtDate, _txtTime, _txtSat, _txtFreq, _txtMode, _txtCall,
                _txtRcvd, _txtSent, _txtQth, _txtEquip, _txtSelf, _txtOther, _txtAnt, _txtPwr, _txtQsl, _txtRemark })
                box.Text = "";
        }

        /// <summary>从表单各输入框读回一条记录。</summary>
        private QsoRecord ReadForm()
        {
            return new QsoRecord
            {
                Date = _txtDate.Text.Trim(),
                Time = _txtTime.Text.Trim(),
                Satellite = _txtSat.Text.Trim(),
                Freq = _txtFreq.Text.Trim(),
                Mode = _txtMode.Text.Trim(),
                Call = _txtCall.Text.Trim(),
                RstRcvd = _txtRcvd.Text.Trim(),
                RstSent = _txtSent.Text.Trim(),
                Qth = _txtQth.Text.Trim(),
                Equipment = _txtEquip.Text.Trim(),
                Self = _txtSelf.Text.Trim(),
                Name = _txtOther.Text.Trim(),
                Antenna = _txtAnt.Text.Trim(),
                Power = _txtPwr.Text.Trim(),
                Qsl = _txtQsl.Text.Trim(),
                Remark = _txtRemark.Text.Trim()
            };
        }

        /// <summary>渲染当前记录：填框、更新页码与翻页按钮启用态。</summary>
        private void RenderCurrent()
        {
            int n = _qsoList.Count;
            if (_qsoPage > n - 1) _qsoPage = Math.Max(0, n - 1);
            if (_qsoPage < 0) _qsoPage = 0;

            if (n == 0) ClearForm();
            else FillForm(_qsoList[_qsoPage]);

            _lblQsoPage.Text = n == 0 ? "无记录" : $"第 {_qsoPage + 1} / {n} 条";
            _btnQsoPrev.Enabled = _qsoPage > 0;
            _btnQsoNext.Enabled = _qsoPage < n - 1;
        }

        /// <summary>把当前表单回写到记录并落盘（编辑失焦/翻页/导出前调用）。</summary>
        private void WriteBackCurrent()
        {
            if (_qsoList.Count == 0) return;
            if (_qsoPage < 0 || _qsoPage >= _qsoList.Count) return;
            _qsoList[_qsoPage] = ReadForm();
            try { QsoLogStore.Save(QsoLogPath, _qsoList); } catch { }
        }

        /// <summary>启动时把本地日志读回表单。</summary>
        private void LoadQsoLog()
        {
            _qsoList.Clear();
            _qsoList.AddRange(QsoLogStore.Load(QsoLogPath));
            _qsoPage = 0;
            RenderCurrent();
        }

        /// <summary>新增一条记录：自动带出当前 UTC 日期时间、卫星、频率、模式。</summary>
        private void AddQsoRow()
        {
            WriteBackCurrent();
            var utc = DateTime.UtcNow;
            string sat = _cur != null && !string.IsNullOrEmpty(_cur.Name) ? _cur.Name : "";
            string freq = _cur != null && _cur.DownMHz > 0 ? _cur.DownMHz.ToString("F2") : "";
            string mode = _cur != null && !string.IsNullOrEmpty(_cur.DownMode) ? _cur.DownMode : "";
            var rec = new QsoRecord
            {
                Date = utc.ToString("yyyy-MM-dd"),
                Time = utc.ToString("HH:mm"),
                Satellite = sat,
                Freq = freq,
                Mode = mode
            };
            _qsoList.Add(rec);
            try { QsoLogStore.Save(QsoLogPath, _qsoList); } catch (Exception ex) { SatControl.Log.Error("[qso] 保存通联日志失败", ex); }
            _qsoPage = _qsoList.Count - 1;
            RenderCurrent();
            _txtCall.Focus();
        }

        private void DeleteQsoRow()
        {
            if (_qsoList.Count == 0) { ShowDarkMessage("提示", "日志为空，无可删除记录。"); return; }
            if (!ShowDarkConfirm("删除通联记录", "确定删除当前这条通联记录吗？此操作不可撤销。")) return;
            _qsoList.RemoveAt(_qsoPage);
            try { QsoLogStore.Save(QsoLogPath, _qsoList); } catch { }
            RenderCurrent();
        }

        private void PrevQso()
        {
            WriteBackCurrent();
            if (_qsoPage > 0) { _qsoPage--; RenderCurrent(); }
        }

        private void NextQso()
        {
            WriteBackCurrent();
            if (_qsoPage < _qsoList.Count - 1) { _qsoPage++; RenderCurrent(); }
        }

        private void ExportQsoCsv()
        {
            WriteBackCurrent();
            if (_qsoList.Count == 0) { MessageBox.Show("日志为空，无可导出记录。"); return; }
            using var dlg = new SaveFileDialog
            {
                Filter = "CSV 表格 (*.csv)|*.csv",
                FileName = "qso-log-" + DateTime.UtcNow.ToString("yyyyMMdd") + ".csv",
                Title = "导出通联日志 CSV"
            };
            if (dlg.ShowDialog() != DialogResult.OK) return;
            try { QsoLogStore.Save(dlg.FileName, _qsoList); MessageBox.Show("已导出：" + dlg.FileName); }
            catch (Exception ex) { MessageBox.Show("导出失败：" + ex.Message); }
        }

        private void ExportQsoAdif()
        {
            WriteBackCurrent();
            if (_qsoList.Count == 0) { MessageBox.Show("日志为空，无可导出记录。"); return; }
            using var dlg = new SaveFileDialog
            {
                Filter = "ADIF 日志 (*.adi)|*.adi",
                FileName = "qso-log-" + DateTime.UtcNow.ToString("yyyyMMdd") + ".adi",
                Title = "导出通联日志 ADIF"
            };
            if (dlg.ShowDialog() != DialogResult.OK) return;
            try { QsoLogStore.ExportAdif(dlg.FileName, _qsoList, _callSign, QsoLogStore.ToGrid(_qthLat, _qthLon)); MessageBox.Show("已导出（含 BAND / PROP_MODE=SAT / 本台网格）：" + dlg.FileName); }
            catch (Exception ex) { MessageBox.Show("导出失败：" + ex.Message); }
        }

        // ---------- 3D 追星视图（OpenGL 站心 ENU，替换旧 2D 极坐标） ----------
        private void InitSkyMap()
        {
            _pnlSky = this.pnlSky;
            try
            {
                // 移除设计器中的旧 2D 面板，挂载 3D 视图（Fill 填充分组内归位标签条以外的区域）
                grpSky.Controls.Remove(_pnlSky);
                _pnlSky.Dispose();
                _sky3D = new Sky3DView { Dock = DockStyle.None, BackColor = Color.FromArgb(16, 32, 52) };
                grpSky.Controls.Add(_sky3D);

                // 角度标注：与 GL 控件平级的 Label（GLControl 内部子控件会被其渲染表面压住，须挂在分组层）
                // 数量由 3D 视图锚点动态补齐
                _sky3D.LabelsAnchorChanged += UpdateSkyLabels;
            }
            catch
            {
                // GL 上下文不可用时回退旧 2D 面板
                _pnlSky.Paint += PnlSky_Paint;
            }
        }

        // 按 3D 视图反投影的锚点更新平级角度标签位置/可见性（标签数量随锚点动态补齐）
        private void UpdateSkyLabels()
        {
            if (_sky3D == null) return;
            var anchors = _sky3D.GetLabelAnchors();
            while (_skyLabels.Count < anchors.Count)
            {
                var lbl = new PassthroughLabel
                {
                    AutoSize = true,
                    Visible = false,
                    ForeColor = Color.FromArgb(255, 235, 120),
                    BackColor = Color.FromArgb(16, 32, 52),
                    Font = new Font("Microsoft YaHei", 12f, FontStyle.Bold, GraphicsUnit.Pixel)
                };
                grpSky.Controls.Add(lbl);
                lbl.BringToFront();
                _skyLabels.Add(lbl);
            }
            for (int i = 0; i < _skyLabels.Count; i++)
            {
                var lbl = _skyLabels[i];
                if (i >= anchors.Count) { lbl.Visible = false; continue; }
                var a = anchors[i];
                lbl.Text = a.Text;
                lbl.Visible = a.Visible;
                if (a.Visible)
                {
                    // 锚点在 3D 控件客户区坐标，标签挂在分组框层，需加上 3D 控件在分组框内的偏移
                    int ox = _sky3D.Bounds.X, oy = _sky3D.Bounds.Y;
                    int lx = (int)(a.X + ox - lbl.Width / 2);
                    int ly = (int)(a.Y + oy - lbl.Height / 2);
                    lx = Math.Max(2, Math.Min(lx, grpSky.ClientSize.Width - lbl.Width - 2));
                    ly = Math.Max(2, Math.Min(ly, grpSky.ClientSize.Height - lbl.Height - 2));
                    lbl.Location = new Point(lx, ly);
                }
            }
        }

        // ---------- 仿 FT-991A 电台屏幕（中栏下部，参数随动；S表/ALC/频谱为空刻度装饰） ----------
        private void InitRigScreen()
        {
            _grpRigScreen = new RoundedGroupBox { Text = "电台屏幕", TabStop = false, TabIndex = 0 };
            _pnlRigScreen = new Panel { BackColor = Color.FromArgb(34, 38, 44) };
            EnableDoubleBuffer(_pnlRigScreen);
            _pnlRigScreen.Paint += PnlRigScreen_Paint;
            _grpRigScreen.Controls.Add(_pnlRigScreen);

            // 自造底部模式快捷排（LSB/USB/FM/CW/DIG/SPL/VFO）：原机正面无此排，按实物图不显示；
            // 模式 / Split / VFO 操作仍由面板自绘软键 MODE / SPLIT / A·B 等入口承担，方法与 CAT 链路保留。
            foreach (var m in new[] { "LSB", "USB", "FM", "CW", "DIG" })
            {
                var b = new Button
                {
                    Text = m,
                    Name = "btnRigMode" + m,
                    FlatStyle = FlatStyle.Flat,
                    Font = new Font("Consolas", 8.5F, FontStyle.Bold),
                    Visible = false
                };
                b.Click += (s, e) => RigControlMode(m);
                _grpRigScreen.Controls.Add(b);
                _rigModeButtons.Add(b);
            }
            _btnRigSplit = new Button { Text = "SPL", Name = "btnRigSplit", FlatStyle = FlatStyle.Flat, Font = new Font("Consolas", 8.5F, FontStyle.Bold), Visible = false };
            _btnRigSplit.Click += (s, e) => RigControlSplit();
            _btnRigVfo = new Button { Text = "VFO", Name = "btnRigVfo", FlatStyle = FlatStyle.Flat, Font = new Font("Consolas", 8.5F, FontStyle.Bold), Visible = false };
            _btnRigVfo.Click += (s, e) => RigControlVfo();
            _grpRigScreen.Controls.Add(_btnRigSplit);
            _grpRigScreen.Controls.Add(_btnRigVfo);

            // 屏幕底部软键（上行功能名 / 下行副读数）；机身竖排键/旋钮为面板外观，纯屏复刻不再覆盖
            var panelBtns = new (string Text, string Tag)[]
            {
                ("HOME", "HOME"), ("SQL\n0", "SQL"), ("CH DIAL\n5 kHz", "CHDIAL"), ("SWEEP\nCont", "SWEEP"),
            };
            foreach (var (text, tag) in panelBtns)
            {
                var rb = new Button
                {
                    Text = text,
                    Tag = tag,
                    FlatStyle = FlatStyle.Flat,
                    Font = new Font("Consolas", 7F, FontStyle.Bold),
                    ForeColor = Color.FromArgb(232, 226, 180),
                    BackColor = Color.FromArgb(28, 31, 36),
                    Cursor = Cursors.Hand,
                    TextAlign = ContentAlignment.MiddleCenter
                };
                rb.FlatAppearance.BorderColor = Color.FromArgb(120, 128, 138);
                rb.FlatAppearance.BorderSize = 1;
                rb.Click += (s, e) => RigPanelButton(tag);
                _pnlRigScreen.Controls.Add(rb);
                _rigPanelButtons.Add(rb);
            }

            Controls.Add(_grpRigScreen);

            // 真机 CAT 不开放逐点频谱/瀑布数据，屏上按真机显示空网格 + 游标，不再跑本地虚拟频谱动画
            _rigAnim = new Timer { Interval = 100 };
        }

        // ---------- 显式响应式布局：顶部状态条 + 两行四卡 + 底部三栏（电台参数 / 991A 面板 / 云台参数） ----------
        private static void Place(System.Windows.Forms.Control c, int x, int y, int w, int h)
        {
            if (c != null) c.SetBounds(x, y, w, h);
        }

        /// <summary>把卡片内输入框右缘统一对齐到卡片右边距；可选把整宽按钮铺到标签左边距。</summary>
        private void AlignCardInputs(RoundedGroupBox g, int inputX, System.Windows.Forms.Control[] inputs, System.Windows.Forms.Control fullBtn = null, int rightPad = 26)
        {
            if (g == null) return;
            double sx = DeviceDpi / 96.0;
            int right = g.Width - (int)(rightPad * sx);
            int ix = (int)(inputX * sx);
            foreach (var c in inputs)
            {
                if (c == null) continue;
                c.Width = Math.Max(40, right - ix);
            }
            if (fullBtn != null)
            {
                int bx = (int)(12 * sx);
                fullBtn.SetBounds(bx, fullBtn.Top, right - bx, fullBtn.Height);
            }
        }

        private void ApplyLayout()
        {
            if (IsDisposed || ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
            if (!_uiReady || grpSat == null) return;

            double dpi = DeviceDpi / 96.0;
            double sX = dpi, sY = dpi;
            int W = ClientSize.Width, H = ClientSize.Height;
            int padX = (int)(12 * sX), padY = (int)(12 * sY);
            int colGap = (int)(10 * sX), vGap = (int)(10 * sY);
            int topH = (int)(34 * sY), botH = (int)(34 * sY);

            // 顶 / 底通栏条
            _topBar?.SetBounds(0, 0, W, topH);
            _bottomBar?.SetBounds(0, H - botH, W, botH);
            LayoutTopBar(topH, W, sX, sY);
            LayoutBottomBar(botH, W, sX, sY);

            int contentX = padX, contentW = W - 2 * padX;
            int contentY = topH + padY;
            int availH = H - topH - botH - 2 * padY;
            int colW = (contentW - 3 * colGap) / 4;
            int row1H = (int)(availH * 0.30);
            int row2H = (int)(availH * 0.30);
            int rigRowH = availH - row1H - row2H - 2 * vGap;

            // 第一行四卡：站点 / 设备连接 / 运动控制 / 实时读数
            var row1 = new System.Windows.Forms.Control[] { grpSat, grpConn, grpCtrl, grpConfig };
            for (int i = 0; i < row1.Length; i++)
                Place(row1[i], contentX + i * (colW + colGap), contentY, colW, row1H);
            LayoutCtrlCard();

            // 实时读数卡底部状态行（SGP4 解算/距离/径向速度）：单行高度，回传角度并入同行
            if (lblStatus != null)
            {
                lblStatus.SetBounds((int)(14 * sX), (int)(135 * sY),
                    grpConfig.Width - (int)(28 * sX), (int)(20 * sY));
                lblStatus.TextAlign = ContentAlignment.TopLeft;
            }
            // 视频状态消息行（原视频卡底部状态条迁入），紧接 SGP4 行下方一行
            if (lblVideoNote == null)
            {
                lblVideoNote = new Label
                {
                    AutoSize = false,
                    TextAlign = ContentAlignment.TopLeft,
                    ForeColor = _skin != null ? _skin.SubText : Color.FromArgb(159, 179, 200),
                    Font = new Font("Microsoft YaHei", 8.25F),
                    Name = "lblVideoNote"
                };
                grpConfig.Controls.Add(lblVideoNote);
            }
            lblVideoNote.SetBounds((int)(14 * sX), (int)(161 * sY),
                grpConfig.Width - (int)(28 * sX), (int)(28 * sY));

            // 第二行四卡：过境预报 / 3D 天图 / SSTV / 视频监控
            int y2 = contentY + row1H + vGap;
            var row2 = new System.Windows.Forms.Control[] { grpPass, grpSky, grpSstv, grpVideo };
            for (int i = 0; i < row2.Length; i++)
                Place(row2[i], contentX + i * (colW + colGap), y2, colW, row2H);

            // 3D 视图显式铺满卡片标题槽以下区域（GLControl 的 Dock 布局不可靠，解除 Dock 后手动定位）
            if (_sky3D != null)
            {
                var pad = grpSky.Padding;
                _sky3D.SetBounds(pad.Left, pad.Top,
                    grpSky.Width - pad.Left - pad.Right, grpSky.Height - pad.Top - pad.Bottom);
            }

            // 预报多列表格：铺满卡片标题槽以下区域，行高按当前过境条数均分填满
            if (_dgPass != null && grpPass != null)
            {
                _dgPass.SetBounds((int)(8 * sX), (int)(28 * sY), grpPass.Width - (int)(16 * sX),
                    grpPass.Height - (int)(28 * sY) - (int)(6 * sY));
                int passRows = Math.Max(1, _dgPass.Rows.Count);
                int availRow = _dgPass.Height - _dgPass.ColumnHeadersHeight;
                int rowH = Math.Max(22, availRow / passRows);
                _dgPass.RowTemplate.Height = rowH;
                foreach (System.Windows.Forms.DataGridViewRow pr in _dgPass.Rows)
                    pr.Height = rowH;
            }
            if (_lblTleAge != null && grpPass != null)
            {
                int w = Math.Min((int)(230 * sX), grpPass.Width - (int)(130 * sX));
                _lblTleAge.SetBounds(grpPass.Width - w - (int)(10 * sX), (int)(2 * sY), w, (int)(24 * sY));
                _lblTleAge.Font = new Font("Microsoft YaHei", 8.5F);
            }

            // 第三行四栏（与上两行卡片等宽）：电台参数 / 991A 面板 / 待定功能预留 / 云台参数
            int y3 = y2 + row2H + vGap;
            int rigMw = colW;
            int xRig = contentX;
            int xScreen = contentX + colW + colGap;
            int xResv = xScreen + colW + colGap;
            int xSerial = xResv + colW + colGap;
            Place(grpRig, xRig, y3, colW, rigRowH);
            Place(_grpRigScreen, xScreen, y3, colW, rigRowH);
            Place(grpReserved, xResv, y3, colW, rigRowH);
            Place(grpSerial, xSerial, y3, colW, rigRowH);

            // 两张模型卡内 3D 视图显式铺满标题槽以下区域（GLControl Dock 不可靠，手动定位）
            if (_rocket3D != null)
            {
                var rp = grpRig.Padding;
                _rocket3D.SetBounds(rp.Left, rp.Top, grpRig.Width - rp.Left - rp.Right, grpRig.Height - rp.Top - rp.Bottom);
            }
            if (_station3D != null)
            {
                var sp = grpSerial.Padding;
                _station3D.SetBounds(sp.Left, sp.Top, grpSerial.Width - sp.Left - sp.Right, grpSerial.Height - sp.Top - sp.Bottom);
            }

            // 电台屏内部：自绘面板占满第三行中栏（底部自造模式排已隐藏，不再预留按钮行）
            int rigPadY = (int)(28 * sY);
            if (_pnlRigScreen != null)
                _pnlRigScreen.SetBounds((int)(8 * sX), rigPadY, rigMw - (int)(16 * sX),
                    rigRowH - rigPadY - (int)(6 * sY));
            LayoutRigPanelButtons();
            var rigBtns = _rigModeButtons.Concat(new[] { _btnRigSplit, _btnRigVfo }).Where(b => b != null && b.Visible).ToArray();
            if (rigBtns.Length > 0)
            {
                int btnGap = (int)(8 * sX), btnRowH = (int)(30 * sY);
                int rowW = rigMw - (int)(16 * sX);
                int bw = (rowW - btnGap * (rigBtns.Length - 1)) / rigBtns.Length;
                int bx = (int)(8 * sX);
                int by = rigPadY + (_pnlRigScreen?.Height ?? 0) + (int)(6 * sY);
                foreach (var b in rigBtns) { b.SetBounds(bx, by, bw, btnRowH); bx += bw + btnGap; }
            }

            // SSTV 卡：上部解码图区，中部实时电平条，底部「开始接收 / 停止」按钮
            if (_sstvImage != null && grpSstv != null)
            {
                int sstvPadX = (int)(6 * sX);
                int sstvTop = (int)(20 * sY);
                int sstvPadY = (int)(4 * sY);
                int btnRowH = (int)(26 * sY);
                int levelH = (int)(16 * sY);
                int levelGap = (int)(4 * sY);
                int btnGap = (int)(8 * sX);
                int sstvInnerW = grpSstv.Width - 2 * sstvPadX;
                int imgH = grpSstv.Height - sstvTop - levelH - levelGap - btnRowH - sstvPadY;
                _sstvImage.SetBounds(sstvPadX, sstvTop, sstvInnerW, imgH);
                int levelY = sstvTop + imgH + levelGap;
                _sstvLevel.SetBounds(sstvPadX, levelY, sstvInnerW, levelH);
                // 底部三等分按钮：接收 / 发射 / 设置（卡片外框与高度不变）
                int sstvThirdW = (sstvInnerW - btnGap * 2) / 3;
                int btnY = grpSstv.Height - btnRowH - sstvPadY;
                _btnSstvRx.SetBounds(sstvPadX, btnY, sstvThirdW, btnRowH);
                _btnSstvTx.SetBounds(sstvPadX + sstvThirdW + btnGap, btnY, sstvThirdW, btnRowH);
                _btnSstvSettings.SetBounds(sstvPadX + (sstvThirdW + btnGap) * 2, btnY, sstvInnerW - (sstvThirdW + btnGap) * 2, btnRowH);
            }

            // ---- 视频组内部：只留视频画面，占满整卡（连接 / 设置入口收进设备连接卡） ----
            if (grpVideo == null) return;
            // 画面在卡片内最大化：左右/底部只留极窄内边距，顶部留出卡片标题高度
            int innerW = colW - (int)(8 * sX);
            int vTop = (int)(24 * sY);

            // 图六：来源 / 地址 / 用户名 / 密码 / 时间戳 / 实时流 收进「设置」二级菜单，主界面隐藏
            foreach (System.Windows.Forms.Control c in new System.Windows.Forms.Control[]
            {
                lblVideoSrc, cmbVideoSrc, _lblVideoUrl, txtVideoUrl,
                lblVideoUser, txtVideoUser, lblVideoPwd, txtVideoPwd,
                chkVideoStamp, chkVideoStream
            })
                if (c != null) c.Visible = false;

            // 画面占满卡片底部以上的剩余高度（连接 / 设置按钮已移至设备连接卡）
            int vBottom = grpVideo.Height - (int)(4 * sY);
            int picH = Math.Max((int)(90 * sY), vBottom - vTop);
            pnlVideo.SetBounds((int)(4 * sX), vTop, innerW, picH);
            // 画面子控件填满容器；等比缩放居中，不变形、不留顶部偏移
            pbVideo.Dock = DockStyle.Fill;
            pbVideo.SizeMode = PictureBoxSizeMode.Zoom;

            // 站点卡内输入框右缘对齐卡片右边距；电台/云台控件已收进二级弹窗，宽度由弹窗布局定
            AlignCardInputs(grpSat, 100, new System.Windows.Forms.Control[] { numLat, numLon, numAlt, cmbSat, txtDown, txtUp, cmbCtcss });

            // 卫星行：名称框 + 选星按钮按卡片可用宽度分配，按钮右缘与上下行输入框对齐
            if (lblSatName != null && btnPickSat != null)
            {
                int satRight = grpSat.Width - (int)(26 * sX);
                int satIx = (int)(100 * sX);
                int satGap = (int)(6 * sX);
                int satBtnW = (int)(92 * sX);
                int satNameW = Math.Max(60, satRight - satIx - satGap - satBtnW);
                lblSatName.SetBounds(satIx, lblSatName.Top, satNameW, lblSatName.Height);
                btnPickSat.SetBounds(satIx + satNameW + satGap, btnPickSat.Top, satBtnW, btnPickSat.Height);
            }

            // 自动回位：置于运动控制卡、「上」按钮上方并水平居中（方框+文字作为整体）
            if (chkAutoRth != null && grpCtrl != null)
            {
                if (chkAutoRth.Parent != grpCtrl) grpCtrl.Controls.Add(chkAutoRth);
                chkAutoRth.AutoSize = true;
                chkAutoRth.TextAlign = ContentAlignment.MiddleLeft;
                grpCtrl.Resize += (s, e) => CenterAutoRth(btnUp);
            }

            // 图四：测速标定按钮在运动控制卡内水平居中
            foreach (System.Windows.Forms.Control c in grpCtrl.Controls)
                if (c.Tag is string s && s == "calib")
                    c.SetBounds((grpCtrl.Width - c.Width) / 2, c.Top, c.Width, c.Height);

            ApplyUrlDisplay();
        }

        /// <summary>把「过境结束自动回位」复选框在运动控制卡内水平居中，垂直贴在「上」按钮上方。</summary>
        private void CenterAutoRth(System.Windows.Forms.Control upAnchor)
        {
            if (grpCtrl == null || chkAutoRth == null) return;
            chkAutoRth.AutoSize = true;
            chkAutoRth.PerformLayout();
            // 方框+文字整体居中；方框挂在左侧会把文字重心推偏右，左移半个方框间距让文字视觉中心回到中线
            int w = chkAutoRth.PreferredSize.Width;
            int boxPad = 22;
            chkAutoRth.TextAlign = ContentAlignment.MiddleLeft;
            int centerX = upAnchor != null ? upAnchor.Left + upAnchor.Width / 2
                                            : grpCtrl.ClientSize.Width / 2;
            int x = centerX - w / 2 - boxPad / 2;
            int y = upAnchor != null ? upAnchor.Top - chkAutoRth.Height - 6
                                     : grpCtrl.ClientSize.Height - chkAutoRth.Height - 10;
            chkAutoRth.Location = new Point(x, y);
        }

        /// <summary>顶部状态条内部布局：状态圆点标签左排，时间/目标右排。</summary>
        private void LayoutTopBar(int topH, int W, double sX, double sY)
        {
            if (_topBar == null) return;
            int lx = (int)(12 * sX);
            int lw = (int)(96 * sX);
            int ly = (topH - (int)(22 * sY)) / 2;
            var labels = new[] { lblTopRadio, lblTopGimbal, lblTopVideo, lblTopPass };
            foreach (var lb in labels)
            {
                if (lb == null) continue;
                lb.SetBounds(lx, ly, lw, (int)(22 * sY));
                lx += lw + (int)(10 * sX);
            }
            if (lblTopClock != null)
            {
                lblTopClock.SetBounds(W - (int)(320 * sX), 0, (int)(308 * sX), topH);
            }
        }

        /// <summary>底部电台控制条内部布局：标题 + VFO-A/B + 模式绿块 + 右侧频谱小柱。</summary>
        private void LayoutBottomBar(int botH, int W, double sX, double sY)
        {
            if (_bottomBar == null) return;
            int ly = (botH - (int)(22 * sY)) / 2;
            lblBotTitle?.SetBounds((int)(12 * sX), ly, (int)(110 * sX), (int)(22 * sY));
            lblBotA?.SetBounds((int)(126 * sX), ly, (int)(150 * sX), (int)(22 * sY));
            lblBotB?.SetBounds((int)(286 * sX), ly, (int)(150 * sX), (int)(22 * sY));
            lblBotMode?.SetBounds((int)(446 * sX), ly, (int)(100 * sX), (int)(22 * sY));
            _botSpec?.SetBounds(W - (int)(100 * sX), ly, (int)(90 * sX), (int)(22 * sY));
        }

        /// <summary>底部条右侧装饰频谱小柱：绿/黄/红渐变高度。</summary>
        private void BotSpec_Paint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            var r = _botSpec.ClientRectangle;
            g.Clear(Color.FromArgb(22, 34, 48));
            double[] hh = { 0.35, 0.55, 0.80, 0.45, 0.65, 0.90, 0.50 };
            Color[] cc =
            {
                Color.FromArgb(90, 200, 120), Color.FromArgb(120, 210, 120), Color.FromArgb(220, 210, 80),
                Color.FromArgb(120, 210, 120), Color.FromArgb(220, 210, 80), Color.FromArgb(230, 120, 90),
                Color.FromArgb(90, 200, 120)
            };
            int n = hh.Length;
            int bw = Math.Max(3, r.Width / (n * 2));
            for (int i = 0; i < n; i++)
            {
                int bh = (int)(r.Height * hh[i]);
                int x = i * (bw * 2);
                int y = r.Height - bh;
                using var br = new SolidBrush(cc[i]);
                g.FillRectangle(br, x, y, bw, bh);
            }
        }

        /// <summary>把电台正面可点按按钮按自绘面板的五区比例坐标摆放（坐标链与 PnlRigScreen_Paint 一致）。</summary>
        /// <summary>运动控制卡：顶行三按钮均分居中，十字方向键在卡片水平垂直居中，标定底部居中。</summary>
        private void LayoutCtrlCard()
        {
            if (grpCtrl == null) return;
            double sx = DeviceDpi / 96.0, sy = DeviceDpi / 96.0;
            int W = grpCtrl.Width, H = grpCtrl.Height;
            if (W <= 0 || H <= 0) return;
            int padX = (int)(12 * sx), gap = (int)(10 * sx);
            int titleH = (int)(28 * sy);   // 卡片标题栏占位，顶行按钮须置于其下
            int topY = titleH, topH = (int)(30 * sy);

            // 顶行：自动转向 / 停止 / 归位，三按钮均分整宽并水平居中
            int bw = (W - 2 * padX - 2 * gap) / 3;
            int bx = padX;
            btnAuto.SetBounds(bx, topY, bw, topH);
            bx += bw + gap;
            btnStop.SetBounds(bx, topY, bw, topH);
            bx += bw + gap;
            btnHome.SetBounds(bx, topY, bw, topH);

            // 十字：以卡片水平中心为轴，垂直居中于顶行以下、标定以上的区域；四按钮围绕中心留缝，互不压住
            int cw = (int)(60 * sx), ch = (int)(28 * sy);
            int cx = W / 2;
            int calH = (int)(26 * sy);
            int bodyTop = topY + topH + (int)(16 * sy);
            int bodyBot = H - padX - calH - (int)(10 * sy);
            int midY = bodyTop + (bodyBot - bodyTop) / 2;
            int vGap = (int)(ch * 0.62F);   // 上下键与中间行的纵向间隙
            int hGap = (int)(cw * 0.22F);   // 左右键与中心圆点的横向间隙
            btnUp.SetBounds(cx - cw / 2, midY - ch - vGap, cw, ch);
            btnDown.SetBounds(cx - cw / 2, midY + vGap, cw, ch);
            btnLeft.SetBounds(cx - cw - hGap, midY - ch / 2, cw, ch);
            btnRight.SetBounds(cx + hGap, midY - ch / 2, cw, ch);
            CenterAutoRth(btnUp);
            if (_ctrlCenterDot != null)
                _ctrlCenterDot.SetBounds(cx - 12, midY - 12, 24, 24);

            // 测速标定：底部居中
            int calW = (int)(110 * sx);
            foreach (System.Windows.Forms.Control c in grpCtrl.Controls)
                if (c.Tag is string s && s == "calib")
                    c.SetBounds((W - calW) / 2, H - padX - calH, calW, calH);
        }

        private void LayoutRigPanelButtons()
        {
            if (_pnlRigScreen == null || _rigPanelButtons.Count == 0) return;
            int w = _pnlRigScreen.ClientSize.Width, h = _pnlRigScreen.ClientSize.Height;
            if (w <= 0 || h <= 0) return;
            float pad = h * 0.035F;
            var softTags = new[] { "HOME", "SQL", "CHDIAL", "SWEEP" };
            float keyH = h * 0.115F;
            float keyY = h - keyH - pad;
            float gap = h * 0.02F;
            float keyW = (w - pad * 2 - gap * 3) / 4F;
            foreach (var b in _rigPanelButtons)
            {
                var tag = (string)b.Tag;
                int i = Array.IndexOf(softTags, tag);
                if (i < 0) { b.Visible = false; continue; }
                b.Visible = true;
                b.SetBounds((int)(pad + i * (keyW + gap)), (int)keyY, (int)keyW, (int)keyH);
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ApplyLayout();
        }

        /// <summary>为控件启用双缓冲（Panel/PictureBox 未公开 DoubleBuffered，经反射设置 SetStyle）。</summary>
        private static void EnableDoubleBuffer(System.Windows.Forms.Control c)
        {
            if (c == null) return;
            const System.Windows.Forms.ControlStyles style =
                System.Windows.Forms.ControlStyles.DoubleBuffer |
                System.Windows.Forms.ControlStyles.AllPaintingInWmPaint |
                System.Windows.Forms.ControlStyles.UserPaint;
            typeof(System.Windows.Forms.Control).GetMethod("SetStyle", BindingFlags.NonPublic | BindingFlags.Instance)
                ?.Invoke(c, new object[] { style, true });
        }

        // ---------- 视频监控 ----------
        private void InitVideo()
        {
            EnableDoubleBuffer(pnlVideo);
            EnableDoubleBuffer(pbVideo);
            EnableDoubleBuffer(picSstv);
            _video = new VideoMonitor(pnlVideo, pbVideo);
            if (_lblVideoUrl == null)
            {
                _lblVideoUrl = new Label
                {
                    Text = "地址",
                    AutoSize = true,
                    ForeColor = Color.FromArgb(159, 179, 200),
                    Font = new Font("Microsoft YaHei", 9F),
                    TextAlign = ContentAlignment.MiddleLeft
                };
                grpVideo.Controls.Add(_lblVideoUrl);
            }
            _video.ShowStamp = false; // 默认不叠加时间戳
            _video.OnStatus += msg =>
            {
                if (lblVideoNote == null || lblVideoNote.IsDisposed) return;
                lblVideoNote.BeginInvoke((Action)(() => lblVideoNote.Text = msg));
            };

            cmbVideoSrc.DrawItem += CmbVideoSrc_DrawItem;
            // 来源只剩 RTSP 球机：本地 VFW 摄像头 / HTTP 快照 / MJPEG 三条来源已随 ffmpeg 一并移除
            cmbVideoSrc.Items.Add("RTSP 球机 (H.264)");

            var vini = Path.Combine(Application.StartupPath, "peizhi.ini");
            if (File.Exists(vini))
            {
                txtVideoUrl.Text = GetIniString(vini, "视频", "地址", "");
                txtVideoUser.Text = GetIniString(vini, "视频", "用户", "");
                txtVideoPwd.Text = Secret.Decode(GetIniString(vini, "视频", "密码", ""));
                _videoAutoConnect = GetIniString(vini, "视频", "自动连接", "否") == "是";
                cmbVideoSrc.SelectedIndex = 0;
            }
            else
            {
                txtVideoUrl.Text = "";
                txtVideoUser.Text = "";
                txtVideoPwd.Text = "";
                _videoAutoConnect = false;
                cmbVideoSrc.SelectedIndex = 0;
            }

            _urlRaw = txtVideoUrl.Text.Trim();
            txtVideoUrl.Enter += (s, e) => { if (!string.IsNullOrEmpty(_urlRaw)) txtVideoUrl.Text = _urlRaw; };
            txtVideoUrl.Leave += (s, e) => { _urlRaw = txtVideoUrl.Text.Trim(); ApplyUrlDisplay(); };

            chkVideoStamp.CheckedChanged += (s, e) =>
            {
                if (_video != null) _video.ShowStamp = chkVideoStamp.Checked;
            };

            // 默认断开：启动时不自动取流，需要时由设备连接卡「连接」手动连接
            // 例外：「视频设置」里勾了「启动时自动连接视频」才在窗体显示后自动连一次
            if (_videoAutoConnect)
            {
                var tAuto = new System.Windows.Forms.Timer { Interval = 1500 };
                tAuto.Tick += async (s, e) =>
                {
                    tAuto.Stop();
                    tAuto.Dispose();
                    try
                    {
                        if (!this.Visible) return;
                        if (string.IsNullOrWhiteSpace(_urlRaw)) return;
                        if (_video == null || _video.Connected) return;
                        Log.Info("[video] 按设置自动连接");
                        await ToggleVideoAsync();
                    }
                    catch (Exception ex) { Log.Error("[video] 自动连接失败", ex); }
                };
                tAuto.Start();
            }
        }

        private Task ToggleVideoAsync()
        {
            if (_video.Connected)
            {
                _video.Disconnect();
                RefreshStateButtons();
                return Task.CompletedTask;
            }

            SaveVideoConfig();
            _video.ConnectRtsp(_urlRaw, txtVideoUser.Text.Trim(), txtVideoPwd.Text);
            RefreshStateButtons();
            return Task.CompletedTask;
        }

        private void SaveVideoConfig()
        {
            try
            {
                var ini = Path.Combine(Application.StartupPath, "peizhi.ini");
                var lines = File.Exists(ini) ? File.ReadAllLines(ini).ToList() : new List<string>();
                // 去掉旧的 [视频] 分节
                var keep = new List<string>();
                bool inVideo = false;
                foreach (var raw in lines)
                {
                    var t = raw.Trim();
                    if (t == "[视频]") { inVideo = true; continue; }
                    if (t.StartsWith("[") && t.EndsWith("]")) inVideo = false;
                    if (!inVideo) keep.Add(raw);
                }
                keep.Add("[视频]");
                keep.Add("地址=" + _urlRaw);
                keep.Add("用户=" + txtVideoUser.Text.Trim());
                keep.Add("密码=" + Secret.Encode(txtVideoPwd.Text));
                keep.Add("自动连接=" + (_videoAutoConnect ? "是" : "否"));
                File.WriteAllLines(ini, keep);
            }
            catch (Exception ex) { SatControl.Log.Error("[cfg] 保存视频设置失败", ex); }
        }

        /// <summary>视频设置二级菜单：地址 / 用户名 / 密码 / 时间戳 在此录入，确定后写回配置（解码链路为自研，无外部程序）。</summary>
        private void OpenVideoSettings()
        {
            if (_vidDlg != null && !_vidDlg.IsDisposed) { _vidDlg.Show(); _vidDlg.Activate(); return; }
            double d = DeviceDpi / 96.0;
            var dlg = new Form
            {
                Text = "视频设置",
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                MaximizeBox = false,
                MinimizeBox = false,
                AutoScaleMode = AutoScaleMode.None,
                Width = (int)(380 * d),
                Height = (int)(264 * d),
                BackColor = _skin != null ? _skin.CardBg : Color.FromArgb(32, 40, 52)
            };
            var panel = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding((int)(14 * d), (int)(12 * d), (int)(14 * d), (int)(12 * d)),
                BackColor = dlg.BackColor
            };
            dlg.Controls.Add(panel);

            void P(System.Windows.Forms.Control c, int x, int y, int w = 0, int h = 0)
            {
                if (c == null) return;
                c.Parent?.Controls.Remove(c);
                panel.Controls.Add(c);
                c.Location = new Point((int)(x * d), (int)(y * d));
                if (w > 0) c.Width = (int)(w * d);
                if (h > 0) c.Height = (int)(h * d);
                c.Visible = true;
            }

            P(lblVideoSrc, 10, 14); P(cmbVideoSrc, 90, 11, 250, 24);
            P(_lblVideoUrl, 10, 48); P(txtVideoUrl, 90, 45, 250, 24);
            P(lblVideoUser, 10, 82); P(txtVideoUser, 90, 79, 110, 24);
            P(lblVideoPwd, 210, 82); P(txtVideoPwd, 250, 79, 90, 24);
            P(chkVideoStamp, 10, 116);

            // 启动时自动连接（默认关，写回 peizhi.ini [视频] 自动连接）
            var chkAuto = new CheckBox
            {
                Text = "启动时自动连接",
                AutoSize = true,
                Checked = _videoAutoConnect,
                ForeColor = _skin != null ? _skin.Text : Color.FromArgb(230, 236, 244)
            };
            P(chkAuto, 168, 117);
            chkAuto.CheckedChanged += (s, e) => _videoAutoConnect = chkAuto.Checked;

            var btnShot = new Button
            {
                Text = "立即抓拍",
                Location = new Point((int)(10 * d), (int)(152 * d)),
                Size = new Size((int)(90 * d), (int)(26 * d))
            };
            btnShot.Click += (s, e) =>
            {
                try
                {
                    var name = DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".jpg";
                    var path = Path.Combine(VideoMonitor.ShotsDir(), name);
                    bool ok = _video != null && _video.Snapshot(path);
                    Log.Info("[video] 抓拍 " + (ok ? "成功 " : "失败（无画面）") + path);
                    if (lblVideoNote != null && !lblVideoNote.IsDisposed)
                        lblVideoNote.Text = ok ? "已抓拍保存：video\\shots\\" + name : "当前无画面，抓拍失败";
                }
                catch (Exception ex) { Log.Error("[video] 抓拍异常", ex); }
            };
            panel.Controls.Add(btnShot);

            var btnOk = new Button { Text = "确定", Location = new Point((int)(150 * d), (int)(152 * d)), Size = new Size((int)(80 * d), (int)(26 * d)) };
            var btnCancel = new Button { Text = "取消", Location = new Point((int)(240 * d), (int)(152 * d)), Size = new Size((int)(80 * d), (int)(26 * d)) };
            btnOk.Click += (s, e) => { SaveVideoConfig(); dlg.Hide(); };
            btnCancel.Click += (s, e) => { dlg.Hide(); };
            panel.Controls.Add(btnOk);
            panel.Controls.Add(btnCancel);
            panel.BackColor = dlg.BackColor;
            ApplyDialogTheme(dlg, _skin ?? Themes.DarkSkin());
            dlg.FormClosing += (s, e) => { e.Cancel = true; dlg.Hide(); };
            _vidDlg = dlg;
            CenterDialog(dlg);
            dlg.Show(this);
        }

        // ---------- SSTV 配置（peizhi.ini [SSTV]） ----------
        private void LoadSstvConfig()
        {
            try
            {
                var ini = Path.Combine(Application.StartupPath, "peizhi.ini");
                if (!File.Exists(ini)) return;
                _sstvDevice = GetIniString(ini, "SSTV", "设备", _sstvDevice);
                _sstvMode = GetIniString(ini, "SSTV", "模式", _sstvMode);
                _sstvMinComplete = (int)GetIniDouble(ini, "SSTV", "完整度", _sstvMinComplete);
                _sstvCleanCopy = GetIniString(ini, "SSTV", "降噪副本", "否") == "是";
                _sstvAutoLevel = GetIniString(ini, "SSTV", "自动增益", "是") == "是";
                _txOutName = GetIniString(ini, "SSTV", "发射设备", _txOutName);
                // 记录里带型号前缀：两台电台的声卡同名，换机后不能沿用上一台的设备名
                if (!string.IsNullOrEmpty(_txOutName) && _txOutName.Contains("|"))
                {
                    var parts = _txOutName.Split(new[] { '|' }, 2);
                    bool sameRig = string.Equals(parts[0] ?? "", _rigModel ?? "", StringComparison.OrdinalIgnoreCase);
                    _txOutName = sameRig ? (parts.Length > 1 ? parts[1] : "") : "";
                }
                _txModeName = GetIniString(ini, "SSTV", "发射模式", _txModeName);
                _txLevel = (int)GetIniDouble(ini, "SSTV", "发射电平", _txLevel);
                // 发射方式：默认直频；有记录时按上次选择（"异频" 才关掉直频）
                _txSimplex = GetIniString(ini, "SSTV", "发射方式", "直频") != "异频";
            }
            catch { }
        }

        private void SaveSstvConfig()
        {
            try
            {
                var ini = Path.Combine(Application.StartupPath, "peizhi.ini");
                var lines = File.Exists(ini) ? File.ReadAllLines(ini).ToList() : new List<string>();
                var keep = new List<string>();
                bool inSstv = false;
                foreach (var raw in lines)
                {
                    var t = raw.Trim();
                    if (t == "[SSTV]") { inSstv = true; continue; }
                    if (t.StartsWith("[") && t.EndsWith("]")) inSstv = false;
                    if (!inSstv) keep.Add(raw);
                }
                keep.Add("[SSTV]");
                keep.Add("设备=" + _sstvDevice);
                keep.Add("模式=" + _sstvMode);
                keep.Add("完整度=" + _sstvMinComplete);
                keep.Add("降噪副本=" + (_sstvCleanCopy ? "是" : "否"));
                keep.Add("自动增益=" + (_sstvAutoLevel ? "是" : "否"));
                keep.Add("发射设备=" + (_rigModel ?? "") + "|" + _txOutName);
                keep.Add("发射模式=" + _txModeName);
                keep.Add("发射电平=" + _txLevel);
                keep.Add("发射方式=" + (_txSimplex ? "直频" : "异频"));
                File.WriteAllLines(ini, keep);
            }
            catch (Exception ex) { SatControl.Log.Error("[cfg] 保存 SSTV 设置失败", ex); }
        }

        /// <summary>内建解码器支持的 SSTV 模式短名列表（自动识别 + 全模式）。</summary>
        private List<string> SstvModeList()
        {
            var list = new List<string> { SstvModes.AutoName };
            foreach (var m in SstvModes.All) list.Add(m.Name);
            return list;
        }

        /// <summary>SSTV 设置二级菜单：音频设备 / 接收模式 / 完整度 / 降噪副本。rx-gain 仅对离线录音有效，实时监听不暴露。</summary>
        private void OpenSstvSettings()
        {
            double d = DeviceDpi / 96.0;
            var skin = _skin ?? Themes.DarkSkin();
            var dlg = new Form
            {
                Text = "SSTV 设置",
                StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                Width = (int)(440 * d),
                Height = (int)(300 * d),
                BackColor = skin.CardBg
            };
            var panel = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding((int)(14 * d), (int)(14 * d), (int)(14 * d), (int)(14 * d)),
                BackColor = dlg.BackColor
            };
            dlg.Controls.Add(panel);

            var lblFont = new Font("Microsoft YaHei UI", 9F);
            var lblDev = new Label { Text = "音频设备", Left = (int)(16 * d), Width = (int)(130 * d), Height = (int)(24 * d), AutoSize = false, ForeColor = skin.Text, TextAlign = ContentAlignment.MiddleLeft, Font = lblFont };
            var cboDev = new ComboBox { Left = (int)(152 * d), Width = (int)(266 * d), DropDownStyle = ComboBoxStyle.DropDown };
            foreach (var dn in SstvNativeHost.InputDeviceNames()) if (!cboDev.Items.Contains(dn)) cboDev.Items.Add(dn);
            foreach (var dn in SstvLevelMeter.ListInputDevices()) if (!cboDev.Items.Contains(dn)) cboDev.Items.Add(dn);
            if (!cboDev.Items.Contains(_sstvDevice)) cboDev.Items.Add(_sstvDevice);
            cboDev.Text = _sstvDevice;

            var lblMode = new Label { Text = "接收模式", Left = (int)(16 * d), Width = (int)(130 * d), Height = (int)(24 * d), AutoSize = false, ForeColor = skin.Text, TextAlign = ContentAlignment.MiddleLeft, Font = lblFont };
            var cboMode = new ComboBox { Left = (int)(152 * d), Width = (int)(266 * d), DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (var m in SstvModeList()) cboMode.Items.Add(m);
            if (string.IsNullOrWhiteSpace(_sstvMode)) cboMode.SelectedIndex = 0;
            else
            {
                int mi = cboMode.Items.IndexOf(_sstvMode);
                cboMode.SelectedIndex = mi >= 0 ? mi : 0;
            }

            var lblComp = new Label { Text = "完整度 %", Left = (int)(16 * d), Width = (int)(130 * d), Height = (int)(24 * d), AutoSize = false, ForeColor = skin.Text, TextAlign = ContentAlignment.MiddleLeft, Font = lblFont };
            var numComp = new NumericUpDown
            {
                Left = (int)(152 * d),
                Width = (int)(90 * d),
                Minimum = 0,
                Maximum = 100,
                Value = Math.Min(100, Math.Max(0, _sstvMinComplete))
            };

            var chkClean = new CheckBox
            {
                Text = "降噪副本（每帧另存 _clean.png）",
                Left = (int)(108 * d),
                AutoSize = true,
                ForeColor = skin.Text,
                Checked = _sstvCleanCopy
            };

            var chkGain = new CheckBox
            {
                Text = "自动增益（自动色阶）",
                Left = (int)(108 * d),
                AutoSize = true,
                ForeColor = skin.Text,
                Checked = _sstvAutoLevel
            };

            int y = 18;
            lblDev.Top = (int)(y * d); cboDev.Top = (int)(y * d); y += 38;
            lblMode.Top = (int)(y * d); cboMode.Top = (int)(y * d); y += 38;
            lblComp.Top = (int)(y * d); numComp.Top = (int)(y * d); y += 38;
            chkClean.Top = (int)(y * d); y += 30;
            chkGain.Top = (int)(y * d); y += 40;

            var btnOk = new Button { Text = "确定", DialogResult = DialogResult.OK, Location = new Point((int)(150 * d), (int)(y * d)), Size = new Size((int)(80 * d), (int)(26 * d)) };
            var btnCancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Location = new Point((int)(240 * d), (int)(y * d)), Size = new Size((int)(80 * d), (int)(26 * d)) };

            panel.Controls.AddRange(new System.Windows.Forms.Control[] { lblDev, cboDev, lblMode, cboMode, lblComp, numComp, chkClean, chkGain, btnOk, btnCancel });
            dlg.AcceptButton = btnOk;
            dlg.CancelButton = btnCancel;
            ApplyDialogTheme(dlg, skin);
            // 主题遍历会把标签刷成 SubText 暗色；对话框标签统一用正文亮色（显式赋值，避免类型判断漏配）
            lblDev.ForeColor = skin.Text;
            lblMode.ForeColor = skin.Text;
            lblComp.ForeColor = skin.Text;

            if (dlg.ShowDialog(FindForm()) == DialogResult.OK)
            {
                _sstvDevice = cboDev.Text.Trim();
                _sstvMode = cboMode.SelectedIndex <= 0 ? "" : (cboMode.SelectedItem?.ToString() ?? "");
                _sstvMinComplete = (int)numComp.Value;
                _sstvCleanCopy = chkClean.Checked;
                _sstvAutoLevel = chkGain.Checked;
                SaveSstvConfig();
                // 同步到封装；未在监听时下次开始接收生效，监听中下次启停生效
                if (_sstvHost != null)
                {
                    _sstvHost.Device = _sstvDevice;
                    _sstvHost.Mode = _sstvMode;
                    _sstvHost.MinComplete = _sstvMinComplete;
                    _sstvHost.CleanCopy = _sstvCleanCopy;
                    _sstvHost.AutoLevel = _sstvAutoLevel;
                }
            }
        }

        private void SnapVideo()
        {
            using (var dlg = new SaveFileDialog())
            {
                dlg.Filter = "JPEG 图像|*.jpg|BMP 图像|*.bmp";
                dlg.FileName = "Video_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".jpg";
                if (dlg.ShowDialog() == DialogResult.OK)
                {
                    var ok = _video.Snapshot(dlg.FileName);
                    lblVideoNote.Text = ok ? "已拍照保存：" + dlg.FileName : "当前无画面可保存";
                }
            }
        }

        // ---------- SSTV 接收面板（工程内自研解码引擎，无外部进程） ----------
        // ---------- SSTV 发射窗（内建编码 + 声卡播放 + 电台 PTT） ----------
        private Form _txDlg;
        private Bitmap _txSrc;
        private string _txSrcPath;
        private string _txOutName = "";
        private int _txLevel = 60;
        private string _txModeName = "";
        /// <summary>SSTV 发射方式：true=直频（下行频率、关 SPLIT、无亚音）；false=异频（上行频率 + SPLIT + 发射亚音）。</summary>
        private bool _txSimplex = true;
        /// <summary>SSTV 发射期间冻结卫星频率随动（否则 1 秒周期的推频会把 SPLIT/频率又推回异频）。</summary>
        private volatile bool _sstvTxHold;
        /// <summary>发射前 VFO-B 的原频率，发射结束按它复原（Yaesu QS 会给 B 加 5kHz 偏移）。</summary>
        private double _sstvPrevBHz = double.NaN;
        private volatile bool _txCancel;
        /// <summary>发射线程正在跑（含放音与松键后的复原）；关窗口时据此拦截，避免半路退出把电台留在发射态。</summary>
        private volatile bool _sstvTxActive;

        /// <summary>发射 SSTV：把图片编成 Robot/Martin/Scottie/PD 音频，经 991A 的 USB 声卡送出，并用 CAT 键控 PTT。</summary>
        /// <summary>当前卫星/中继下行频率（Hz，含多普勒）；无频道返回 0。</summary>
        private double SstvTxBaseHz()
        {
            if (_cur == null) return 0;
            try
            {
                Doppler(_cur.DownMHz, _satVel, _satEl >= 0, out var rxHz, out _);
                if (rxHz > 0) return rxHz;
            }
            catch { }
            return _cur.DownMHz * 1e6;
        }

        /// <summary>当前卫星/中继上行频率（Hz，含多普勒）；无上行返回 0。</summary>
        private double SstvTxUpHz()
        {
            if (_cur == null || _cur.UpMHz <= 0) return 0;
            try
            {
                Doppler(_cur.UpMHz, _satVel, _satEl >= 0, out var txHz, out _);
                if (txHz > 0) return txHz;
            }
            catch { }
            return _cur.UpMHz * 1e6;
        }

        /// <summary>
        /// SSTV 发射前的频率/SPLIT 准备，按用户选的发射方式走：
        /// 直频 = 关 SPLIT（991A 用 FT2;）、VFO-A 写当前下行频率、关发射亚音；
        /// 异频 = VFO-A 下行、VFO-B 写上行频率、开 SPLIT（991A 用 QS;）、发射亚音取频道值。
        /// 返回恢复所需的原 SPLIT / 亚音状态。
        /// </summary>
        private (bool split, string ctcss) PrepareSstvTx(bool simplex)
        {
            bool split = _radio.ReadSplit() ?? _lastSplitOn;
            string ct = _lastCtcss ?? "";
            double rxHz = SstvTxBaseHz();
            // 冻结随动：发射期间周期线程原本会把「有上行 → 开 SPLIT + 写 B 上行」再推一遍，
            // 直频会被它覆盖成异频（Yaesu QS 还会把 B 改成 A+5kHz，也就是 437.805 那种值）。
            _sstvTxHold = true;
            _sstvPrevBHz = _radio.ReadFrequencyB() ?? double.NaN;   // 记下发射前的 B，收尾原样还回去
            if (simplex)
            {
                if (split) _radio.SetSplit(false);
                _lastSplitOn = false;
                if (rxHz > 0)
                {
                    // A、B 都写下行频率：无论电台当前键控落在哪个 VFO，发出去都是这个频率
                    _radio.SetFrequency(rxHz); _lastRigFreq = rxHz;
                    _radio.SetFrequencyB(rxHz); _lastRigTxFreq = rxHz;
                }
                _radio.SetCtcssEnc("");
                _lastCtcss = "";
                var fa = _radio.ReadFrequency();
                var fb = _radio.ReadFrequencyB();
                var sp = _radio.ReadSplit();
                TxLog($"直频准备：原SPLIT={split} A={(fa.HasValue ? (fa.Value / 1e6).ToString("0.000000") : "-")} B={(fb.HasValue ? (fb.Value / 1e6).ToString("0.000000") : "-")}MHz SPLIT回读={sp}（原亚音={ct}）");
            }
            else
            {
                // 顺序要紧：Yaesu 的 QS;（快速分裂）会把 VFO-B 设成 A+分裂偏移（常见 5kHz），
                // 所以必须「先开 SPLIT、再写 B」，否则上行频率会被 QS 覆盖。
                if (!split) _radio.SetSplit(true);
                _lastSplitOn = true;
                if (rxHz > 0) { _radio.SetFrequency(rxHz); _lastRigFreq = rxHz; }
                double upHz = SstvTxUpHz();
                if (upHz > 0) { _radio.SetFrequencyB(upHz); _lastRigTxFreq = upHz; }
                string tone = (_cur?.Ctcss ?? "").Trim();
                _radio.SetCtcssEnc(tone); _lastCtcss = tone;
                var fa = _radio.ReadFrequency();
                var fb = _radio.ReadFrequencyB();
                var sp = _radio.ReadSplit();
                TxLog($"异频准备：原SPLIT={split} A={(fa.HasValue ? (fa.Value / 1e6).ToString("0.000000") : "-")} B={(fb.HasValue ? (fb.Value / 1e6).ToString("0.000000") : "-")}MHz 亚音={(string.IsNullOrEmpty(tone) ? "无" : tone)} SPLIT回读={sp}");
            }
            return (split, ct);
        }

        /// <summary>发射结束后恢复 SPLIT / 发射亚音，并让随动逻辑下一轮重推频率与模式。</summary>
        private void RestoreAfterSstv((bool split, string ctcss) st)
        {
            try { if (st.split) { _radio.SetSplit(true); _lastSplitOn = true; } } catch { }
            try { _radio.SetCtcssEnc(st.ctcss ?? ""); _lastCtcss = st.ctcss ?? ""; } catch { }
            // QS 会给 VFO-B 加 5kHz 偏移，这里把 B 明确写回发射前的值；下次随动再按频道刷新
            try
            {
                if (_sstvPrevBHz > 0) { _radio.SetFrequencyB(_sstvPrevBHz); _lastRigTxFreq = _sstvPrevBHz; }
                else _lastRigTxFreq = double.NaN;
            }
            catch { _lastRigTxFreq = double.NaN; }
            _lastRigFreq = double.NaN; _lastRigMode = -1;
            _lastRigTxFreq = double.NaN; _lastRigTxMode = -1;
            _sstvTxHold = false;   // 解除随动冻结，下一周期按卫星频道重推 A/B 与 SPLIT
            TxLog($"恢复：SPLIT={(st.split ? "开" : "关")} 亚音={(string.IsNullOrEmpty(st.ctcss) ? "无" : st.ctcss)}");
        }

        /// <summary>发射期间/发射后回读电台真实状态（VFO-A / VFO-B / SPLIT / 模式），与预期对账并落日志。</summary>
        private void VerifySstvTx(string stage, bool simplex, double expectHz)
        {
            try
            {
                var fa = _radio.ReadFrequency();
                var fb = _radio.ReadFrequencyB();
                var sp = _radio.ReadSplit();
                string md = _radio.ReadMode();
                string aTxt = fa.HasValue ? (fa.Value / 1e6).ToString("0.000000") : "-";
                string bTxt = fb.HasValue ? (fb.Value / 1e6).ToString("0.000000") : "-";
                string verdict;
                if (simplex)
                {
                    verdict = (sp == false ? "直频·SPLIT 已关" : "异常：直频但 SPLIT 仍开");
                    if (expectHz > 0 && fa.HasValue && Math.Abs(fa.Value - expectHz) > 50) verdict += "，A 频不符";
                }
                else
                {
                    verdict = (sp == true ? "异频·SPLIT 已开" : "异常：异频但 SPLIT 未开");
                    if (expectHz > 0 && fb.HasValue && Math.Abs(fb.Value - expectHz) > 50) verdict += "，B 频不符";
                }
                string line = string.Format("{0} 回读：A={1} B={2}MHz SPLIT={3} 模式={4} → {5}", stage, aTxt, bTxt,
                    sp.HasValue ? (sp.Value ? "开" : "关") : "?", md, verdict);
                TxLog(line);
                Log.Info("[sstv-tx] " + line);
            }
            catch (Exception ex) { Log.Error("[sstv-tx] 回读异常", ex); }
        }

        private void OpenSstvTx()
        {
            if (_txDlg != null && !_txDlg.IsDisposed) { _txDlg.Activate(); return; }
            var skin = _skin ?? Themes.DarkSkin();
            double d = DeviceDpi / 96.0;

            var dlg = new Form
            {
                Text = "发射 SSTV",
                StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                ShowInTaskbar = false,
                ClientSize = new Size((int)(720 * d), (int)(512 * d)),
                BackColor = skin.FormBg,
                ForeColor = skin.Text,
                Font = new Font("Microsoft YaHei UI", 9F)
            };
            _txDlg = dlg;
            var panel = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding((int)(14 * d)),
                BackColor = dlg.BackColor
            };
            dlg.Controls.Add(panel);

            var lblFont = new Font("Microsoft YaHei UI", 9F);
            var preview = new PictureBox
            {
                Left = (int)(14 * d), Top = (int)(16 * d),
                Width = (int)(300 * d), Height = (int)(300 * d),
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = skin.InputBg,
                BorderStyle = BorderStyle.FixedSingle
            };

            var lblImg = new Label { Left = (int)(330 * d), Top = (int)(20 * d), Width = (int)(376 * d), Height = (int)(22 * d), AutoSize = false, ForeColor = skin.Text, Font = lblFont, Text = "图片：未选择" };
            var btnPick = new Button { Text = "选择图片…", Left = (int)(330 * d), Top = (int)(46 * d), Width = (int)(110 * d), Height = (int)(26 * d) };

            var lblMode = new Label { Text = "模式", Left = (int)(330 * d), Top = (int)(84 * d), Width = (int)(90 * d), Height = (int)(24 * d), AutoSize = false, ForeColor = skin.Text, Font = lblFont, TextAlign = ContentAlignment.MiddleLeft };
            var cboMode = new ComboBox { Left = (int)(420 * d), Top = (int)(84 * d), Width = (int)(286 * d), DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (var m in SstvModes.All) cboMode.Items.Add(m.Name);
            cboMode.SelectedIndex = 0;
            for (int i = 0; i < cboMode.Items.Count; i++)
                if (string.Equals(cboMode.Items[i]?.ToString(), _txModeName, StringComparison.OrdinalIgnoreCase)) { cboMode.SelectedIndex = i; break; }

            var lblOut = new Label { Text = "输出设备", Left = (int)(330 * d), Top = (int)(120 * d), Width = (int)(90 * d), Height = (int)(24 * d), AutoSize = false, ForeColor = skin.Text, Font = lblFont, TextAlign = ContentAlignment.MiddleLeft };
            var cboOut = new ComboBox { Left = (int)(420 * d), Top = (int)(120 * d), Width = (int)(286 * d), DropDownStyle = ComboBoxStyle.DropDownList };
            var outs = AudioOut.GetDeviceNames();
            foreach (var n in outs) cboOut.Items.Add(n);
            int want = -1;
            for (int i = 0; i < outs.Length; i++)
                if (!string.IsNullOrWhiteSpace(_txOutName) && outs[i].IndexOf(_txOutName, StringComparison.OrdinalIgnoreCase) >= 0) want = i;
            if (want < 0)
            {
                // 没记录过就按当前电台猜：两台机器的 USB 声卡在系统里都叫 USB Audio CODEC，
                // IC-705 常排在后加的实例（"2-" 那一组），FT-991A 是 "4-" 那一组。
                string preferIdx = _rigModel != null && _rigModel.ToUpperInvariant().Contains("IC-705") ? "2- USB Audio CODEC" : "4- USB Audio CODEC";
                for (int i = 0; i < outs.Length; i++)
                    if (outs[i].IndexOf(preferIdx, StringComparison.OrdinalIgnoreCase) >= 0) want = i;
                if (want < 0)
                    for (int i = 0; i < outs.Length; i++)
                        if (outs[i].IndexOf("USB Audio CODEC", StringComparison.OrdinalIgnoreCase) >= 0) want = i;
            }
            if (want >= 0 && want < cboOut.Items.Count) cboOut.SelectedIndex = want;
            else if (cboOut.Items.Count > 0) cboOut.SelectedIndex = 0;

            var lblWay = new Label { Text = "发射方式", Left = (int)(330 * d), Top = (int)(156 * d), Width = (int)(90 * d), Height = (int)(24 * d), AutoSize = false, ForeColor = skin.Text, Font = lblFont, TextAlign = ContentAlignment.MiddleLeft };
            var rbSimplex = new RadioButton { Text = "直频", Left = (int)(420 * d), Top = (int)(158 * d), Width = (int)(64 * d), Height = (int)(22 * d), AutoSize = false, ForeColor = skin.Text, Checked = _txSimplex };
            var rbSplit = new RadioButton { Text = "异频", Left = (int)(488 * d), Top = (int)(158 * d), Width = (int)(64 * d), Height = (int)(22 * d), AutoSize = false, ForeColor = skin.Text, Checked = !_txSimplex };
            var lblWayFreq = new Label { Left = (int)(556 * d), Top = (int)(156 * d), Width = (int)(150 * d), Height = (int)(24 * d), AutoSize = false, ForeColor = skin.SubText, Font = lblFont, TextAlign = ContentAlignment.MiddleRight, Text = "" };

            var lblLevel = new Label { Text = "电平 %", Left = (int)(330 * d), Top = (int)(192 * d), Width = (int)(90 * d), Height = (int)(24 * d), AutoSize = false, ForeColor = skin.Text, Font = lblFont, TextAlign = ContentAlignment.MiddleLeft };
            var tbLevel = new TrackBar { Left = (int)(420 * d), Top = (int)(188 * d), Width = (int)(286 * d), Minimum = 10, Maximum = 100, TickFrequency = 10, Value = Math.Max(10, Math.Min(100, _txLevel)), SmallChange = 5, LargeChange = 10 };

            var lblTime = new Label { Left = (int)(330 * d), Top = (int)(232 * d), Width = (int)(376 * d), Height = (int)(22 * d), AutoSize = false, ForeColor = skin.SubText, Font = lblFont, Text = "" };
            var track = new Panel { Left = (int)(330 * d), Top = (int)(262 * d), Width = (int)(376 * d), Height = (int)(8 * d), BackColor = skin.InputBg };
            var fill = new Panel { Left = 0, Top = 0, Width = 0, Height = (int)(8 * d), BackColor = skin.Accent };
            track.Controls.Add(fill);
            var lblState = new Label { Left = (int)(330 * d), Top = (int)(280 * d), Width = (int)(376 * d), Height = (int)(44 * d), AutoSize = false, ForeColor = skin.SubText, Font = lblFont, Text = "选好图片和设备后点“开始发射”" };

            var btnStart = new Button { Text = "开始发射", Left = (int)(330 * d), Top = (int)(336 * d), Width = (int)(150 * d), Height = (int)(34 * d) };
            var btnClose = new Button { Text = "关闭", Left = (int)(490 * d), Top = (int)(336 * d), Width = (int)(100 * d), Height = (int)(34 * d) };

            var lblHint = new Label
            {
                Left = (int)(330 * d), Top = (int)(380 * d), Width = (int)(376 * d), Height = (int)(112 * d), AutoSize = false,
                ForeColor = skin.SubText, Font = lblFont,
                Text = "发射方式可先选，点“开始发射”还会再确认一次具体频率：\r\n" +
                       "直频 = 用当前下行频率，关 SPLIT、关发射亚音；\r\n" +
                       "异频 = VFO-A 下行 + VFO-B 上行频率，开 SPLIT、带发射亚音。\r\n" +
                       "991A 需 MENU 077 FM PKT PORT = USB；IC-705 需 DATA MOD = USB、USB MOD Level≈50%。"
            };

            panel.Controls.AddRange(new System.Windows.Forms.Control[]
            { preview, lblImg, btnPick, lblMode, cboMode, lblOut, cboOut, lblWay, rbSimplex, rbSplit, lblWayFreq, lblLevel, tbLevel, lblTime, track, lblState, btnStart, btnClose, lblHint });
            ApplyDialogTheme(dlg, skin);
            lblImg.ForeColor = skin.Text; lblMode.ForeColor = skin.Text; lblOut.ForeColor = skin.Text; lblLevel.ForeColor = skin.Text;
            lblWay.ForeColor = skin.Text; rbSimplex.ForeColor = skin.Text; rbSplit.ForeColor = skin.Text; lblWayFreq.ForeColor = skin.SubText;
            lblState.ForeColor = skin.SubText; lblTime.ForeColor = skin.SubText; lblHint.ForeColor = skin.SubText;

            // 没选过图就默认用最近收到的那张（发射刚收到的图是最常见的用法）
            if (_txSrc == null)
            {
                try
                {
                    var dir = Path.Combine(Application.StartupPath, "sstv", "incoming");
                    var newest = Directory.Exists(dir)
                        ? Directory.GetFiles(dir, "*.png").OrderByDescending(f => File.GetLastWriteTime(f)).FirstOrDefault()
                        : null;
                    if (newest != null)
                    {
                        using (var fs = new FileStream(newest, FileMode.Open, FileAccess.Read))
                        using (var tmp = Image.FromStream(fs)) _txSrc = new Bitmap(tmp);
                        _txSrcPath = newest;
                    }
                }
                catch { }
            }
            // 已选过图：带进来
            bool SetPreview()
            {
                preview.Image = _txSrc;
                var sstvm = SstvModes.ByName(cboMode.SelectedItem?.ToString() ?? "");
                lblImg.Text = "图片：" + (string.IsNullOrEmpty(_txSrcPath) ? "(内存图)" : Path.GetFileName(_txSrcPath));
                lblTime.Text = sstvm == null ? "" : $"整帧时长 {SstvEncoder.TotalSeconds(sstvm):0.0} 秒 · {sstvm.Width}×{sstvm.Height}";
                return true;
            }
            if (_txSrc != null) SetPreview();

            cboMode.SelectedIndexChanged += (s, e) =>
            {
                var m = SstvModes.ByName(cboMode.SelectedItem?.ToString() ?? "");
                if (m != null) lblTime.Text = $"整帧时长 {SstvEncoder.TotalSeconds(m):0.0} 秒 · {m.Width}×{m.Height}";
            };

            // 发射方式（直频 / 异频）：右侧直接标出将用哪个频率发射，跟着选择实时变
            void UpdateWayText()
            {
                double downHz = SstvTxBaseHz();
                double upHz = SstvTxUpHz();
                string tone = (_cur?.Ctcss ?? "").Trim();
                if (rbSimplex.Checked)
                {
                    lblWayFreq.Text = downHz > 0 ? $"{downHz / 1e6:0.000000} MHz" : "无下行频率";
                }
                else
                {
                    lblWayFreq.Text = upHz > 0
                        ? $"{upHz / 1e6:0.000000} MHz" + (string.IsNullOrEmpty(tone) ? "" : " · " + tone)
                        : "无上行频率";
                }
            }
            rbSimplex.CheckedChanged += (s, e) => { if (rbSimplex.Checked) { _txSimplex = true; UpdateWayText(); } };
            rbSplit.CheckedChanged += (s, e) => { if (rbSplit.Checked) { _txSimplex = false; UpdateWayText(); } };
            UpdateWayText();

            btnPick.Click += (s, e) =>
            {
                using (var ofd = new OpenFileDialog { Filter = "图片|*.jpg;*.jpeg;*.png;*.bmp;*.gif", Title = "选择要发射的图片" })
                {
                    if (Directory.Exists(Path.Combine(Application.StartupPath, "sstv", "incoming")))
                        ofd.InitialDirectory = Path.Combine(Application.StartupPath, "sstv", "incoming");
                    if (ofd.ShowDialog(dlg) != DialogResult.OK) return;
                    try
                    {
                        using (var fs = new FileStream(ofd.FileName, FileMode.Open, FileAccess.Read))
                        using (var tmp = Image.FromStream(fs))
                        {
                            _txSrc?.Dispose();
                            _txSrc = new Bitmap(tmp);
                        }
                        _txSrcPath = ofd.FileName;
                        SetPreview();
                        lblState.Text = "图片已就绪，点“开始发射”。";
                    }
                    catch (Exception ex) { ShowDarkMessage("打开图片失败", ex.Message); }
                }
            };

            btnClose.Click += (s, e) => { if (btnStart.Enabled) dlg.Close(); else { _txCancel = true; } };

            btnStart.Click += (s, e) =>
            {
                if (!btnStart.Enabled) { _txCancel = true; return; }
                if (_txSrc == null) { ShowDarkMessage("还没有图片", "先点“选择图片…”挑一张要发射的图。"); return; }
                if (_radio == null || !_radio.Connected) { ShowDarkMessage("电台未连接", "先在「设备连接」里连上电台（CAT），发射要靠它键控 PTT。"); return; }
                if (string.IsNullOrEmpty(_radio.ReadMode()))
                {
                    ShowDarkMessage("CAT 没通", "读不到电台模式：检查「电台设置」里的型号/端口/波特率（FT-991A：Yaesu、COM4、38400；IC-705：Icom、COM9、19200）。");
                    return;
                }
                if (cboOut.SelectedIndex < 0) { ShowDarkMessage("没有输出设备", "系统里没找到可用的播放设备。"); return; }

                // 发射方式确认：先在窗里选，点开始发射再摊开具体频率让你过一眼（防误发到中继/卫星上行）
                bool simplex = _txSimplex;
                double downHz0 = SstvTxBaseHz();
                double upHz0 = SstvTxUpHz();
                string tone0 = (_cur?.Ctcss ?? "").Trim();
                if (!simplex && upHz0 <= 0)
                {
                    ShowDarkMessage("当前频道没有上行频率", "选「异频」发射需要频道带上行频率。请先在卫星/中继里填好上行，或改选「直频」。");
                    return;
                }
                var mode0 = SstvModes.ByName(cboMode.SelectedItem?.ToString() ?? "") ?? SstvModes.All[0];
                var splitNow = _radio.ReadSplit();
                string freqTxt = simplex
                    ? $"{downHz0 / 1e6:0.000000} MHz（关 SPLIT、无发射亚音）"
                    : $"上行 {upHz0 / 1e6:0.000000} MHz（开 SPLIT、{(string.IsNullOrEmpty(tone0) ? "无发射亚音" : "发射亚音 " + tone0)}）";
                TxLog($"准备弹确认框 方式={(simplex ? "直频" : "异频")} 频率={freqTxt}");
                bool ok = ShowDarkConfirm("确认发射方式",
                    $"本次按【{(simplex ? "直频" : "异频")}】发射：\n{freqTxt}\n\n" +
                    $"模式 {mode0.Name}，整帧 {SstvEncoder.TotalSeconds(mode0):0.0} 秒，电平 {tbLevel.Value}%。\n" +
                    $"电台当前 SPLIT={(splitNow.HasValue ? (splitNow.Value ? "开（异频）" : "关（直频）") : "读不到")}，确认后先切频率再键控。\n\n开始发射？",
                    "确认发射", false);
                TxLog($"发射确认结果={ok}");
                if (!ok) { lblState.Text = "已取消发射。"; return; }

                var mode = mode0;
                int outIdx = cboOut.SelectedIndex;
                _txOutName = cboOut.SelectedItem?.ToString() ?? "";
                _txLevel = tbLevel.Value;
                _txModeName = cboMode.SelectedItem?.ToString() ?? "";
                SaveSstvConfig();
                double level = tbLevel.Value / 100.0;
                var src = _txSrc;

                _txCancel = false;
                _sstvTxActive = true;
                btnStart.Enabled = false;
                btnStart.Text = "发射中…";
                lblState.Text = "正在编码…";

                // 发射期间停掉接收，免得把自家发射的音频当成信号去解；结束后自动恢复
                bool wasListening = _sstvHost != null && _sstvHost.State == ListenState.Listening;
                try { if (wasListening) ToggleSstv(); } catch { }

                new System.Threading.Thread(() =>
                {
                    AudioOut ao = null;
                    string oldMode = null;
                    bool keyed = false;
                    (bool split, string ctcss) txState = (false, "");
                    bool prepared = false;
                    var sw = new System.Diagnostics.Stopwatch();
                    try
                    {
                        var pcm = SstvEncoder.Encode(SstvEncoder.Fit(src, mode.Width, mode.Height), mode, level);
                        double total = pcm.Length / (double)SstvEncoder.Fs;
                        double txHz = simplex ? SstvTxBaseHz() : SstvTxUpHz();
                        Ui(() => lblState.Text = $"编码完成 {total:0.0} 秒，正在切{(simplex ? "直频" : "异频上行")} {txHz / 1e6:0.000000} MHz…");

                        txState = PrepareSstvTx(simplex);
                        prepared = true;
                        oldMode = _radio.ReadMode();
                        bool fmOk = _radio.SetMode("DATA-FM");
                        System.Threading.Thread.Sleep(350);
                        TxLog($"原模式={oldMode} SetMode(DATA-FM)={fmOk} 现模式={_radio.ReadMode()}");

                        keyed = _radio.SetPtt(true);
                        TxLog($"PTT={keyed}");
                        if (!keyed)
                        {
                            Ui(() => { lblState.Text = "PTT 未确认：电台没有回确认应答（991A 为 TX1、705 为 CI-V FB），已放弃发射。"; btnStart.Enabled = true; btnStart.Text = "开始发射"; });
                            try { if (!string.IsNullOrEmpty(oldMode)) _radio.SetMode(oldMode); } catch { }
                            return;
                        }
                        Ui(() => lblState.Text = $"已键控，{(simplex ? "直频" : "异频上行")} {txHz / 1e6:0.000000} MHz 放音中…");
                        VerifySstvTx("键控后", simplex, txHz);

                        ao = new AudioOut();
                        if (!ao.Open(outIdx, SstvEncoder.Fs))
                        {
                            Ui(() => { lblState.Text = "打开播放设备失败，已放弃发射。"; btnStart.Enabled = true; btnStart.Text = "开始发射"; });
                            return;
                        }
                        ao.Play(pcm);
                        sw.Start();
                        int tick = 0;
                        while (!ao.Finished && !_txCancel && sw.Elapsed.TotalSeconds < total + 8)
                        {
                            // 进度按墙钟走：waveOutGetPosition 在部分声卡驱动上收队后会归零，读数不可靠
                            double el = sw.Elapsed.TotalSeconds;
                            double p = Math.Min(1.0, el / total);
                            Ui(() => { fill.Width = (int)(track.Width * p); lblState.Text = $"发射中 {p * 100:0}%  ({el:0.0}/{total:0.0} 秒)"; });
                            if (++tick % 8 == 0)
                            {
                                var po = _radio.ReadMeterValue(2);
                                var alc = _radio.ReadMeterValue(1);
                                TxLog($"t={el:0.0}s 模式={_radio.ReadMode()} PO={(po.HasValue ? po.Value.ToString("0.0") : "-")} ALC={(alc.HasValue ? alc.Value.ToString("0.0") : "-")} 设备={ao.DeviceName}");
                            }
                            System.Threading.Thread.Sleep(120);
                        }
                        Ui(() => { fill.Width = track.Width; lblState.Text = "放音结束，正在松开 PTT…"; });
                    }
                    catch (Exception ex)
                    {
                        Ui(() => lblState.Text = "发射异常：" + ex.Message);
                    }
                    finally
                    {
                        try { ao?.Stop(); } catch { }
                        try { ao?.Close(); } catch { }
                        if (keyed) { try { _radio.SetPtt(false); } catch { } }
                        if (prepared) VerifySstvTx("发射后", simplex, simplex ? SstvTxBaseHz() : SstvTxUpHz());
                        if (!string.IsNullOrEmpty(oldMode)) { try { _radio.SetMode(oldMode); } catch { } }
                        if (prepared) { try { RestoreAfterSstv(txState); } catch { } }
                        _sstvTxHold = false;   // 兜底解除冻结（没走 restore 也要恢复随动）
                        _sstvTxActive = false;
                        TxLog($"结束：松键={(keyed ? "已发" : "无需")} 现模式={_radio.ReadMode()}");
                        try { if (wasListening && _sstvHost != null && _sstvHost.State != ListenState.Listening) ToggleSstv(); } catch { }
                        Ui(() =>
                        {
                            btnStart.Enabled = true;
                            btnStart.Text = "开始发射";
                            fill.Width = 0;
                        });
                    }
                }) { IsBackground = true, Name = "SatControl-SstvTx" }.Start();
            };

            dlg.FormClosed += (s, e) => { _txCancel = true; _txDlg = null; preview.Image = null; };
            // 非模态窗用 Show() 打开时 StartPosition=CenterParent 不生效，这里手动按主窗居中，
            // 再夹到当前屏幕工作区内，避免贴到屏幕角落或跑出边界。
            var ownerForm = FindForm();
            if (ownerForm != null && ownerForm.WindowState != FormWindowState.Minimized)
            {
                dlg.StartPosition = FormStartPosition.Manual;
                int cx = ownerForm.Left + (ownerForm.Width - dlg.Width) / 2;
                int cy = ownerForm.Top + (ownerForm.Height - dlg.Height) / 2;
                var wa = Screen.FromControl(ownerForm).WorkingArea;
                cx = Math.Max(wa.Left, Math.Min(cx, wa.Right - dlg.Width));
                cy = Math.Max(wa.Top, Math.Min(cy, wa.Bottom - dlg.Height));
                dlg.Location = new Point(cx, cy);
            }
            else
            {
                dlg.StartPosition = FormStartPosition.CenterScreen;
            }
            dlg.Show(ownerForm);
        }

        /// <summary>发射过程诊断日志（每次一行，落在 sstv\incoming\tx-debug.log）。</summary>
        private void TxLog(string s)
        {
            try
            {
                var dir = Path.Combine(Application.StartupPath, "sstv", "incoming");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "tx-debug.log"),
                    DateTime.Now.ToString("HH:mm:ss.fff") + "  " + s + Environment.NewLine, System.Text.Encoding.UTF8);
            }
            catch { }
        }

        /// <summary>跨线程更新发射窗控件。</summary>
        private void Ui(Action a)
        {
            try
            {
                if (_txDlg == null || _txDlg.IsDisposed) return;
                if (_txDlg.InvokeRequired) _txDlg.BeginInvoke(a); else a();
            }
            catch { }
        }

        private void InitSstv()
        {
            var skin = _skin ?? Themes.DarkSkin();
            LoadSstvConfig();

            // 待机测试卡：未接收 / 停止 / 尚无图时显示
            try
            {
                var cardPath = Path.Combine(Application.StartupPath, "sstv_testcard.jpg");
                if (File.Exists(cardPath)) _sstvTestCard = new Bitmap(cardPath);
            }
            catch { _sstvTestCard = null; }

            _sstvImage = new PictureBox
            {
                BackColor = skin.Pad,
                SizeMode = PictureBoxSizeMode.Zoom,
                Dock = DockStyle.None,
                Margin = new Padding(0)
            };
            // 实时电平条：自绘，按近期 RMS 填色，峰值用细线标出，叠加电平数值与刻度
            _sstvLevel = new PictureBox
            {
                BackColor = skin.InputBg,
                Dock = DockStyle.None,
                Margin = new Padding(0)
            };
            _sstvLevel.Paint += SstvLevel_Paint;

            _btnSstvRx = new Button
            {
                Text = "开始接收",
                BackColor = skin.ButtonBg,
                ForeColor = skin.ButtonText,
                UseVisualStyleBackColor = false,
                Dock = DockStyle.None,
                FlatStyle = FlatStyle.Flat
            };
            _btnSstvSettings = new Button
            {
                Text = "设置",
                BackColor = skin.ButtonBg,
                ForeColor = skin.ButtonText,
                UseVisualStyleBackColor = false,
                Dock = DockStyle.None,
                FlatStyle = FlatStyle.Flat
            };
            _btnSstvTx = new Button
            {
                Text = "发射",
                BackColor = skin.ButtonBg,
                ForeColor = skin.ButtonText,
                UseVisualStyleBackColor = false,
                Dock = DockStyle.None,
                FlatStyle = FlatStyle.Flat
            };
            grpSstv.Controls.Add(_sstvImage);
            grpSstv.Controls.Add(_sstvLevel);
            grpSstv.Controls.Add(_btnSstvRx);
            grpSstv.Controls.Add(_btnSstvTx);
            grpSstv.Controls.Add(_btnSstvSettings);
            _btnSstvRx.Click += (s, e) => ToggleSstv();
            _btnSstvTx.Click += (s, e) => OpenSstvTx();
            _btnSstvSettings.Click += (s, e) => OpenSstvSettings();

            // 内建解码宿主：进程内采集 + 解调 + 解码，出图与诊断日志统一落在 sstv\incoming\
            string qdir = Path.Combine(Application.StartupPath, "sstv");
            string imgDir = Path.Combine(qdir, "incoming");
            _sstvHost = new SstvNativeHost(imgDir)
            {
                Device = _sstvDevice,
                Mode = _sstvMode,
                MinComplete = _sstvMinComplete,
                CleanCopy = _sstvCleanCopy,
                AutoLevel = _sstvAutoLevel
            };
            _sstvMeter = new SstvLevelMeter(_sstvDevice, imgDir);
            _sstvLogDir = imgDir;

            ShowSstvPlaceholder();

            _sstvTimer = new Timer { Interval = 300 };
            _sstvTimer.Tick += (s, e) => RefreshSstv();
            _sstvTimer.Start();
        }

        /// <summary>手动开始 / 停止 SSTV 内建监听（采集 + 解码）与电平采集。</summary>
        private void ToggleSstv()
        {
            if (_sstvHost == null) return;
            if (_sstvHost.State == ListenState.Listening)
            {
                _sstvHost.Stop();
                _sstvMeter.Stop();
            }
            else
            {
                // 强制前置：必须先连上电台，再开始 SSTV 接收（S 表电平/频率随动依赖 CAT 链路）
                if (_radio == null || !_radio.Connected)
                {
                    ShowDarkMessage("未连接电台", "请先连接电台，再开始 SSTV 接收");
                    return;
                }
                // 开始前把设置框里的最新配置同步给子进程封装
                _sstvHost.Device = _sstvDevice;
                _sstvHost.Mode = _sstvMode;
                _sstvHost.MinComplete = _sstvMinComplete;
                _sstvHost.CleanCopy = _sstvCleanCopy;
                _sstvHost.AutoLevel = _sstvAutoLevel;
                _sstvHost.Start();
                if (_sstvHost.State != ListenState.Listening)
                {
                    ShowDarkMessage("SSTV 启动失败", string.IsNullOrEmpty(_sstvHost.LastError) ? "无法打开录音设备" : _sstvHost.LastError);
                }
                // 电平与解调解码都在内建宿主里做（同一条采集），外部电平采集器不再启动
                _sstvMeter.Stop();
            }
            RefreshSstv();
        }

        /// <summary>降频回读电台 S 表（SM;，000–255），归一化到 0~1 缓存；未连/失败置 -1。约每 0.9s 一次，减少串口阻塞。</summary>
        private void PollSMeter()
        {
            if (_radio == null || !_radio.Connected) { _smeterLevel = -1f; _smeterTick = 0; return; }
            if (++_smeterTick % 3 != 0) return;
            try
            {
                var v = _radio.ReadSMeter();
                _smeterLevel = v.HasValue ? Math.Max(0f, Math.Min(1f, v.Value / 255f)) : -1f;
            }
            catch { _smeterLevel = -1f; }
        }

        /// <summary>降频回读真机面板状态：LOCK、CLAR、PO 功率表计、当前 TX VFO；未连/失败置空。约 2s 一次，避免串口阻塞 UI。</summary>
        private void PollRigStatus()
        {
            if (_radio == null || !_radio.Connected)
            {
                _scrLock = null; _scrClar = null; _scrPoLevel = null; _scrAlcLevel = null; _scrTxVfo = 0;
                _scrRxActive = null; _scrHiSWR = null; _scrSquelch = null;
                _scrTunerOn = null; _scrAttOn = null; _scrVoxOn = null; _scrPa = null;
                _scrPowerPct = null; _scrMicGain = null; _statusPollTick = 0; return;
            }
            if (++_statusPollTick % 2 != 0) return;
            try
            {
                _scrLock = _radio.ReadLock();
                _scrClar = _radio.ReadClarifier();
                _scrPoLevel = _radio.ReadMeterValue(5); // RM5 = PO
                _scrAlcLevel = _radio.ReadMeterValue(4); // RM4 = ALC
                var riA = _radio.ReadRi(5);
                var riB = _radio.ReadRi(6);
                _scrTxVfo = riB == 1 ? 6 : (riA == 1 ? 5 : 0);
                _scrRxActive = _radio.ReadRi(7) == 1;    // RI7 VFO-A RX
                var hiSwr = _radio.ReadRi(0);
                _scrHiSWR = hiSwr == 1;
                _scrSquelch = _radio.ReadSquelch();
                _scrTunerOn = _radio.ReadTuner();
                _scrAttOn = _radio.ReadAttenuator();
                _scrPa = _radio.ReadPreAmp();
                _scrVoxOn = _radio.ReadVox();
                _scrPowerPct = _radio.ReadPowerPercent();
                _scrMicGain = _radio.ReadMicGain();
            }
            catch { /* 回读异常保留上次缓存 */ }
            RefreshRigSoftButtons();
        }

        /// <summary>刷新屏幕底部软键副读数：功率 W / 麦增益 / 扫描态；优先真机回读，无回读回退内部值。</summary>
        private void RefreshRigSoftButtons()
        {
            if (_rigPanelButtons == null) return;
            int sql = _scrSquelch.HasValue ? (int)Math.Round(_scrSquelch.Value * 100) : 0;
            foreach (var b in _rigPanelButtons)
            {
                switch ((string)b.Tag)
                {
                    case "HOME": b.Text = "HOME"; break;
                    case "SQL": b.Text = "SQL\n" + sql; break;
                    case "CHDIAL": b.Text = "CH DIAL\n5 kHz"; break;
                    case "SWEEP": b.Text = _scanOn ? "SWEEP\nScan" : "SWEEP\nCont"; break;
                }
            }
        }

        /// <summary>贴回待机测试卡（未接收 / 停止 / 尚无图）。</summary>
        private void ShowSstvPlaceholder()
        {
            if (_sstvImage == null) return;
            _sstvImage.Image = _sstvTestCard;
        }

        /// <summary>定时刷新：按钮状态、最新解码图、电平条。</summary>
        private void RefreshSstv()
        {
            bool listening = _sstvHost != null && _sstvHost.State == ListenState.Listening;
            _btnSstvRx.Text = listening ? "停止" : "开始接收";

            PollSMeter();

            if (listening && _sstvHost != null)
            {
                // 优先后台 GUI 截屏裁剪的逐行帧；截屏失败再回退落盘完整帧
                var bmp = _sstvHost.GrabFrame();
                if (bmp == null) bmp = _sstvHost.TryGetLatestImage();
                if (bmp != null)
                {
                    // 只有帧真正更换（新的解码图/逐行新帧）才记脉冲；返回缓存帧不刷新，待机不持续抬电平
                    if (!ReferenceEquals(_sstvImage.Image, bmp))
                    {
                        _sstvImage.Image = bmp;
                        _sstvPulse = DateTime.Now;
                    }
                }
                else ShowSstvPlaceholder();
            }
            else ShowSstvPlaceholder();

            _sstvLevel?.Invalidate();
        }

        /// <summary>电平条自绘：RMS 填充，峰值细线；低电平灰、正常强调色、接近满幅红色提示削波。</summary>
        private void SstvLevel_Paint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            var r = _sstvLevel.ClientRectangle;
            var skin = _skin ?? Themes.DarkSkin();
            g.Clear(skin.InputBg);
            if (r.Height <= 0) return;
            // 内建宿主：电平直接来自同一条采集的真实 RMS/峰值，不再读外部程序电平槽
            bool listening = _sstvHost != null && _sstvHost.State == ListenState.Listening;
            bool rigConnected = _radio != null && _radio.Connected;
            float rms = _sstvHost != null ? _sstvHost.VuRms : 0f;
            float peak = _sstvHost != null ? _sstvHost.VuPeak : 0f;
            bool active = listening || (_sstvMeter != null && _sstvMeter.Active);

            // 电台 S 表：接收中且已连电台、读到 S 表时，电平优先取 S 表归一化值（0~1）
            bool sMeterOn = listening && _smeterLevel >= 0f;

            // 近 1.5s 内收到解码帧：电平抬一次脉冲，直观反映"在出图"
            bool pulsed = listening && (DateTime.Now - _sstvPulse).TotalSeconds < 1.5;
            bool meterDead = rms < 0.005f && peak < 0.02f;
            float shown = rms;
            if (sMeterOn)
            {
                shown = _smeterLevel;
                rms = _smeterLevel;
                peak = Math.Max(peak, _smeterLevel);
            }
            else
            {
                // 内建宿主读的是真实 RMS：没有信号就是 0，不再给假底值
                if (pulsed) { rms = Math.Max(rms, 0.5f); peak = Math.Max(peak, 0.6f); }
            }

            if (++_sstvUiDiag % 15 == 0 && _sstvLogDir != null)
            {
                try { File.AppendAllLines(Path.Combine(_sstvLogDir, "host-debug.log"),
                    new[] { DateTime.Now.ToString("HH:mm:ss.fff") + "  [ui] listen=" + listening + " smeter=" + sMeterOn + " sm=" + _smeterLevel.ToString("0.000") + " meterDead=" + meterDead + " pulse=" + pulsed + " rms=" + rms.ToString("0.000") + " peak=" + peak.ToString("0.000") }); } catch { }
            }

            // 刻度竖线（25 / 50 / 75%）
            using (var tickPen = new Pen(Color.FromArgb(70, 90, 110)))
            {
                foreach (var t in new[] { 0.25, 0.5, 0.75 })
                {
                    int tx = (int)(t * r.Width);
                    g.DrawLine(tickPen, tx, 0, tx, r.Height);
                }
            }

            if (!active)
            {
                // 未采集（未开始接收）：灰底待机提示
                using (var f = new Font("Microsoft YaHei UI", 7F))
                using (var br = new SolidBrush(skin.SubText))
                    g.DrawString("待机 · 未采集", f, br, 6, (r.Height - f.Height) / 2);
                return;
            }

            bool live = active && shown >= 0.05f;

            float w = (float)Math.Min(1.0, shown) * r.Width;
            Color bar = !live ? skin.SubText
                : (peak >= 0.9f ? Color.FromArgb(230, 110, 110) : skin.Accent);
            if (w > 1)
            {
                using (var br = new SolidBrush(bar))
                    g.FillRectangle(br, 0, 0, w, r.Height);
            }
            float px = (float)Math.Min(1.0, peak) * r.Width;
            if (px > 0)
                using (var pen = new Pen(Color.FromArgb(190, 225, 255), 1))
                    g.DrawLine(pen, px, 0, px, r.Height);

            // 电平数值：S 表优先；被压静音时显示"接收中"；有真实电平才给 RMS/百分比
            string label;
            if (sMeterOn) label = string.Format("S表 {0:0}%", shown * 100);
            else if (!rigConnected) label = "接收中 · 未连电台";
            else if (!live) label = "无信号";
            else
            {
                double db = shown > 1e-4 ? 20 * Math.Log10(shown) : -99.0;
                label = string.Format("RMS {0:0}%  {1:0} dB", shown * 100, db);
            }
            using (var f = new Font("Microsoft YaHei UI", 7F))
            using (var br = new SolidBrush(Color.White))
            {
                var sz = g.MeasureString(label, f);
                float lx = r.Width - sz.Width - 5;
                g.DrawString(label, f, br, Math.Max(2, lx), (r.Height - f.Height) / 2);
            }
        }

        // ---------- 天空图绘制 ----------
        private void PnlSky_Paint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            var r = _pnlSky.ClientRectangle;
            // 天空背景：顶部深靛蓝 → 地平线浅蓝，替代纯黑；下方叠一道暗褐地面带，符合观天视角
            using (var bg = new LinearGradientBrush(r, Color.FromArgb(16, 32, 52), Color.FromArgb(44, 76, 106), 90F))
                g.FillRectangle(bg, r);
            double cx = r.Width / 2.0, cy = r.Height / 2.0;
            double R = Math.Min(r.Width, r.Height) / 2.0 - 14;

            // 仰角环：外圈 0° 高亮，向内 30°、60°；方位线主方位高亮
            using (var ring = new Pen(Color.FromArgb(110, 150, 200)))
            using (var ring0 = new Pen(Color.FromArgb(190, 225, 255)))
            using (var spoke = new Pen(Color.FromArgb(70, 100, 140)))
            using (var spokeCard = new Pen(Color.FromArgb(150, 190, 230)))
            using (var font = new Font("Consolas", 8F))
            {
                foreach (var el in new[] { 0, 30, 60 })
                {
                    double rr = R * (1 - el / 90.0);
                    g.DrawEllipse(el == 0 ? ring0 : ring, (float)(cx - rr), (float)(cy - rr), (float)(2 * rr), (float)(2 * rr));
                }
                for (int az = 0; az < 360; az += 30)
                {
                    double a = az * Math.PI / 180.0;
                    var pen = az % 90 == 0 ? spokeCard : spoke;
                    g.DrawLine(pen, (float)cx, (float)cy,
                        (float)(cx + R * Math.Sin(a)), (float)(cy - R * Math.Cos(a)));
                }
                g.DrawString("N", font, Brushes.White, (float)cx - 6, 4);
                g.DrawString("S", font, Brushes.White, (float)cx - 6, r.Height - 16);
                g.DrawString("E", font, Brushes.White, r.Width - 16, (float)cy - 6);
                g.DrawString("W", font, Brushes.White, 4, (float)cy - 6);
            }

            // 历史轨迹（黄）
            if (_skyTrack.Count > 1)
            {
                var pts = _skyTrack.Select(t => SkyPoint(t.Az, t.El, r)).ToArray();
                g.DrawLines(Pens.Yellow, pts);
            }

            // 当前卫星（卫星贴图 + 名称标注）
            if (_cur != null)
            {
                var p = SkyPoint(_satAz, _satEl, r);
                DrawSatellite(g, p);
                // 贴图旁跟随标注当前卫星名字
                using (var nf = new Font("Microsoft YaHei", 9F, FontStyle.Bold))
                {
                    var name = _cur.Name ?? "";
                    var size = g.MeasureString(name, nf);
                    float nx = p.X + 26, ny = p.Y - 14;
                    using (var nb = new SolidBrush(Color.FromArgb(120, 0, 0, 0)))
                        g.FillRectangle(nb, nx - 3, ny - 2, size.Width + 6, size.Height + 2);
                    g.DrawString(name, nf, Brushes.Yellow, nx, ny);
                }
                using (var f = new Font("Consolas", 9F))
                    g.DrawString(string.Format("AZ {0:F0}°  EL {1:F0}°", _satAz, _satEl),
                        f, Brushes.White, (float)cx + 10, (float)cy + 10);
            }

            // 归位点：外圈白环 + 高亮青色心，便于在深色天图上辨识；角度文字放到图外标签
            var home = SkyPoint(_homeAz, _homeEl, r);
            using (var homeRing = new Pen(Color.White, 2F))
            using (var homeFill = new SolidBrush(Color.FromArgb(0, 255, 255)))
            {
                g.DrawEllipse(homeRing, home.X - 10, home.Y - 10, 20, 20);
                g.FillEllipse(homeFill, home.X - 5, home.Y - 5, 10, 10);
            }

            // 当前天线指向：立体八木跟随实时方位/仰角移动
            var antAzCur = double.IsNaN(_fbAz) ? _antAz : _fbAz;
            var antElCur = double.IsNaN(_fbEl) ? _antEl : _fbEl;
            var ant = SkyPoint(antAzCur, antElCur, r);
            DrawYagi3D(g, cx, cy, ant, R, Color.LimeGreen);

            // 左上角：当前天线指向（参照参考图的方位角/仰角标注）
            using (var af = new Font("Microsoft YaHei", 10F, FontStyle.Bold))
            {
                g.DrawString("天线方位角: " + antAzCur.ToString("F0"), af, Brushes.White, 10, 10);
                g.DrawString("仰  角: " + antElCur.ToString("F0"), af, Brushes.White, 10, 36);
            }
        }

        // ---------- 仿 FT-991A 电台屏幕自绘 ----------
        private void PnlRigScreen_Paint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            var r = _pnlRigScreen.ClientRectangle;
            using (var baseBrush = new SolidBrush(Color.FromArgb(14, 16, 20)))
                g.FillRectangle(baseBrush, r);
            if (r.Width <= 0 || r.Height <= 0) return;
            try
            {
                int w = r.Width, h = r.Height;
                float pad = h * 0.03F;
                float gap = h * 0.014F;
                float x0 = pad, x1 = w - pad, bw = w - pad * 2;

                var cream = Color.FromArgb(238, 240, 245);
                var gold = Color.FromArgb(214, 200, 150);
                var blue = Color.FromArgb(96, 150, 255);
                var green = Color.FromArgb(120, 220, 120);
                var gray = Color.FromArgb(150, 160, 170);
                var dark = Color.FromArgb(26, 29, 34);
                var red = Color.FromArgb(220, 70, 70);

                using var creamBrush = new SolidBrush(cream);
                using var goldBrush = new SolidBrush(gold);
                using var blueBrush = new SolidBrush(blue);
                using var greenBrush = new SolidBrush(green);
                using var grayBrush = new SolidBrush(gray);
                using var darkBrush = new SolidBrush(dark);
                using var redBrush = new SolidBrush(red);
                using var creamPen = new Pen(cream, Math.Max(1F, h * 0.007F));
                using var goldPen = new Pen(gold, Math.Max(1F, h * 0.007F));
                using var grayPen = new Pen(gray, 1F);

                string modeRx = _scrModeRx;
                string modeTx = _scrModeTx;

                float bigSz = h * 0.115F;
                float labSz = h * 0.046F;
                float smSz = h * 0.036F;
                float xsSz = h * 0.030F;
                using var fBig = new Font("Consolas", bigSz, FontStyle.Bold, GraphicsUnit.Pixel);
                using var fLab = new Font("Consolas", labSz, FontStyle.Bold, GraphicsUnit.Pixel);
                using var fSm = new Font("Consolas", smSz, FontStyle.Regular, GraphicsUnit.Pixel);
                using var fSmB = new Font("Consolas", smSz, FontStyle.Bold, GraphicsUnit.Pixel);
                using var fXs = new Font("Consolas", xsSz, FontStyle.Regular, GraphicsUnit.Pixel);
                using var fXsB = new Font("Consolas", xsSz, FontStyle.Bold, GraphicsUnit.Pixel);

                // ---- ① VFO-A 区：深黑底 + 底部亮蓝横带 + CH-D 金标 ----
                float aH = h * 0.30F;
                using (var aGrad = new System.Drawing.Drawing2D.LinearGradientBrush(
                    new RectangleF(x0, pad, bw, aH), Color.FromArgb(24, 26, 32), Color.FromArgb(12, 13, 17),
                    System.Drawing.Drawing2D.LinearGradientMode.Vertical))
                    g.FillRectangle(aGrad, x0, pad, bw, aH);

                g.DrawString("VFO-A", fLab, creamBrush, x0 + h * 0.02F, pad + h * 0.02F);

                // 模式框（描边）
                float modeBoxW = h * 0.16F, modeBoxH = h * 0.085F;
                float boxY = pad + aH * 0.22F;
                g.DrawRectangle(creamPen, x0 + h * 0.02F, boxY, modeBoxW, modeBoxH);
                var mSize = g.MeasureString(modeRx, fSmB);
                g.DrawString(modeRx, fSmB, creamBrush, x0 + h * 0.02F + (modeBoxW - mSize.Width) / 2,
                    boxY + (modeBoxH - mSize.Height) / 2);

                // 大频率（米白，5 位小数）
                string rxTxt = _scrRxHz > 0 ? (_scrRxHz / 1e6).ToString("F5") : "0.00000";
                float freqX = x0 + h * 0.02F + modeBoxW + h * 0.03F;
                g.DrawString(rxTxt, fBig, creamBrush, freqX, pad + aH * 0.10F);

                // 亮蓝横带 + CH-D 金标
                float bandY = pad + aH * 0.78F, bandH = h * 0.07F;
                using (var bandBrush = new SolidBrush(Color.FromArgb(38, 86, 210)))
                    g.FillRectangle(bandBrush, x0, bandY, bw, bandH);
                g.DrawString("CH-D", fLab, goldBrush, x0 + h * 0.02F, bandY + (bandH - fLab.GetHeight()) / 2);

                // ---- ② VFO-B 行：左 SPLIT/TX 亚音，中 VFO-B 标签 + 模式框，右侧大频率（同 VFO-A 字号）----
                float rowBH = h * 0.16F;
                float rowBY = pad + aH + gap;
                float leftColX = x0 + h * 0.02F;
                if (_scrHasTx) g.DrawString("SPLIT", fSmB, blueBrush, leftColX, rowBY);
                if (_scrCtcssOn) g.DrawString("TX", fSmB, blueBrush, leftColX, rowBY + h * 0.055F);

                string txTxt = _scrHasTx && _scrTxHz > 0 ? (_scrTxHz / 1e6).ToString("F5") : "— — —";
                var txBrush = _scrHasTx ? creamBrush : grayBrush;

                // 大频率（与 VFO-A 同档 fBig，垂直居中于行）
                var bigSize = g.MeasureString(txTxt, fBig);
                float freqBX = x1 - h * 0.02F - bigSize.Width;
                float freqBY = rowBY + (rowBH - fBig.GetHeight()) / 2;
                g.DrawString(txTxt, fBig, txBrush, freqBX, freqBY);

                // 模式小框（频率左侧），标签在框上方居中
                float bBoxW = h * 0.16F, bBoxH = h * 0.085F;
                float bBoxX = freqBX - h * 0.03F - bBoxW;
                float bBoxY = rowBY + fLab.GetHeight() + h * 0.006F;
                g.DrawRectangle(creamPen, bBoxX, bBoxY, bBoxW, bBoxH);
                var tmSize = g.MeasureString(modeTx, fSmB);
                g.DrawString(modeTx, fSmB, creamBrush, bBoxX + (bBoxW - tmSize.Width) / 2,
                    bBoxY + (bBoxH - tmSize.Height) / 2);
                var bLabSize = g.MeasureString("VFO-B", fLab);
                g.DrawString("VFO-B", fLab, creamBrush, bBoxX + (bBoxW - bLabSize.Width) / 2, rowBY);

                float y = rowBY + rowBH + gap;


                // ---- ④ S-meter + ALC 表计（金框，右上绿 R 指示）----
                float meterH = h * 0.185F;
                float meterTop = y;
                g.DrawRectangle(goldPen, x0, meterTop, bw, meterH);
                float sX0 = x0 + h * 0.095F, sX1 = x1 - h * 0.02F, sW = sX1 - sX0;

                // S 行
                float sRowTop = meterTop + h * 0.028F;
                g.DrawString("S", fSmB, creamBrush, x0 + h * 0.02F, sRowTop);
                float slotTop = sRowTop + h * 0.028F, slotH = h * 0.030F;
                g.FillRectangle(darkBrush, sX0, slotTop, sW, slotH);
                if (_smeterLevel >= 0f)
                {
                    float lvl = Math.Max(0f, Math.Min(1f, _smeterLevel));
                    using var slotBrush = new SolidBrush(blue);
                    g.FillRectangle(slotBrush, sX0, slotTop, sW * lvl, slotH);
                }
                g.DrawRectangle(grayPen, sX0, slotTop, sW, slotH);
                for (int i = 1; i < 24; i++)
                {
                    float txx = sX0 + sW * i / 24F;
                    g.DrawLine(grayPen, txx, slotTop + slotH * 0.35F, txx, slotTop + slotH);
                }
                string[] sTicks = { "1", "3", "5", "7", "9", "+20", "+40", "+60dB" };
                for (int i = 0; i < sTicks.Length; i++)
                {
                    float tx = sX0 + sW * i / (sTicks.Length - 1);
                    var tSize = g.MeasureString(sTicks[i], fXs);
                    var tBrush = i < 5 ? creamBrush : blueBrush;
                    if (i == sTicks.Length - 1)
                        g.DrawString(sTicks[i], fXs, tBrush, sX1 - tSize.Width, sRowTop - h * 0.004F);
                    else
                        g.DrawString(sTicks[i], fXs, tBrush, tx - tSize.Width / 2, sRowTop - h * 0.004F);
                }

                // ALC 行
                float alcRowTop = meterTop + h * 0.105F;
                g.DrawString("ALC", fSmB, blueBrush, x0 + h * 0.02F, alcRowTop);
                float alcH = h * 0.030F;
                g.FillRectangle(darkBrush, sX0, alcRowTop, sW, alcH);
                if (_scrAlcLevel.HasValue)
                {
                    float alc = Math.Max(0f, Math.Min(1f, _scrAlcLevel.Value));
                    using var alcBrush = new SolidBrush(blue);
                    g.FillRectangle(alcBrush, sX0, alcRowTop, sW * alc, alcH);
                }
                g.DrawRectangle(grayPen, sX0, alcRowTop, sW, alcH);
                y += meterH + gap;

                // ---- ⑤ 频谱窗（金框：黑底网格 + 游标 + 红 <<；CAT 不开放逐点幅度，不叠虚拟峰/瀑布）----
                float btnH = h * 0.115F, btnY = h - btnH - pad;
                float specH = btnY - gap - y;
                if (specH > h * 0.05F)
                {
                    float spX = x0, spW = bw;
                    float specTop = y, specBot = specTop + specH;
                    g.FillRectangle(darkBrush, spX, specTop, spW, specH);
                    g.DrawRectangle(goldPen, spX, specTop, spW, specH);

                    // 左侧红 << 接收箭头
                    g.DrawString("<<", fSmB, redBrush, spX + h * 0.02F, specTop + h * 0.02F);

                    using var gridPen = new Pen(Color.FromArgb(70, 84, 100), 1F);
                    for (int k = 1; k <= 3; k++)
                    {
                        float gx = spX + spW * k / 4F;
                        g.DrawLine(gridPen, gx, specTop, gx, specBot);
                    }
                    for (int k = 1; k <= 2; k++)
                    {
                        float gy = specTop + specH * k / 3F;
                        g.DrawLine(gridPen, spX, gy, spX + spW, gy);
                    }

                    // 游标：TX 红线 + T 标；其余（RX/待机）绿线 + R 标，线顶小方块标字母
                    float midX = spX + spW / 2;
                    bool tx = _scrTxVfo != 0;
                    var curCol = tx ? red : green;
                    using (var curPen = new Pen(curCol, Math.Max(1F, h * 0.006F)))
                        g.DrawLine(curPen, midX, specTop, midX, specBot);
                    float tagBox = fXs.GetHeight() + h * 0.012F;
                    var tagRect = new RectangleF(midX - tagBox / 2F, specTop + h * 0.004F, tagBox, tagBox);
                    using (var tagBrush = new SolidBrush(curCol))
                        g.FillRectangle(tagBrush, tagRect);
                    string tagLab = tx ? "T" : "R";
                    var tagSize = g.MeasureString(tagLab, fXs);
                    g.DrawString(tagLab, fXs, creamBrush,
                        tagRect.X + (tagRect.Width - tagSize.Width) / 2F,
                        tagRect.Y + (tagRect.Height - tagSize.Height) / 2F);
                    g.DrawString("-50k", fXs, grayBrush, spX + h * 0.02F, specBot - fXs.GetHeight() - h * 0.02F);
                    g.DrawString("+50k", fXs, grayBrush, spX + spW - h * 0.10F, specBot - fXs.GetHeight() - h * 0.02F);
                }
            }
            catch (Exception ex)
            {
                try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "SatControl.log"),
                    DateTime.Now.ToString("HH:mm:ss.fff") + "  电台屏 Paint 异常: " + ex + Environment.NewLine); } catch { }
            }
        }

        /// <summary>绘制屏上功能图标标签：启用按红/蓝，未启用灰。</summary>
        private static void DrawIconLabel(Graphics g, string lab, bool on, bool red, Font f,
            SolidBrush redBrush, SolidBrush blueBrush, SolidBrush grayBrush, float x, float y)
        {
            var b = on ? (red ? redBrush : blueBrush) : grayBrush;
            g.DrawString(lab, f, b, x, y);
        }

        /// <summary>绘制金属旋钮：径向渐变外深内亮，外圈描边 + 中心指示线。</summary>
        private static void DrawMetalKnob(Graphics g, float cx, float cy, float r,
            Color outer, Color center, Color hi, Pen ringPen)
        {
            r = Math.Max(r, 1F);
            var rect = new RectangleF(cx - r, cy - r, r * 2, r * 2);
            var corners = new[]
            {
                new PointF(cx - r, cy - r), new PointF(cx + r, cy - r),
                new PointF(cx + r, cy + r), new PointF(cx - r, cy + r)
            };
            using var pg = new System.Drawing.Drawing2D.PathGradientBrush(corners);
            pg.CenterColor = center;
            pg.SurroundColors = new[] { outer };
            g.FillEllipse(pg, rect);
            g.DrawEllipse(ringPen, rect);
            g.DrawLine(ringPen, cx, cy - r * 0.72F, cx, cy - r * 0.30F);
        }

        /// <summary>
        /// 在天空图上绘制立体八木天线（Yagi）：阴影层 + 主体层营造厚度，
        /// 主梁带高光，根部反射器 / 中部有源振子 / 前端两支导向器按长度递减。
        /// </summary>
        private static void DrawYagi3D(Graphics g, double cx, double cy, PointF tip, double R, Color color)
        {
            double dx = tip.X - cx, dy = tip.Y - cy;
            double L = Math.Sqrt(dx * dx + dy * dy);
            if (L < 6) L = 6;
            double ux = dx / L, uy = dy / L;   // 射向（沿杆）
            double px = -uy, py = ux;          // 垂直方向（振子方向）

            // 振子表：杆上位置 t，半振子长（R 比例）
            double[,] parts =
            {
                { 0.12, 0.16 },  // 反射器（最长）
                { 0.45, 0.14 },  // 有源振子
                { 0.72, 0.12 },  // 导向器 1
                { 0.90, 0.10 },  // 导向器 2（最短）
            };

            void Pass(double ox, double oy, Pen boomPen, Pen elemPen, Brush mount)
            {
                g.FillEllipse(mount, (float)(cx + ox - 5), (float)(cy + oy - 5), 10, 10);
                g.DrawLine(boomPen, (float)(cx + ox), (float)(cy + oy), (float)(tip.X + ox), (float)(tip.Y + oy));
                for (int i = 0; i < parts.GetLength(0); i++)
                {
                    double t = parts[i, 0], half = parts[i, 1] * R;
                    double bx = cx + ux * L * t + ox, by = cy + uy * L * t + oy;
                    g.DrawLine(elemPen,
                        (float)(bx - px * half), (float)(by - py * half),
                        (float)(bx + px * half), (float)(by + py * half));
                }
                g.FillEllipse(mount, (float)(tip.X + ox - 3), (float)(tip.Y + oy - 3), 6, 6);
            }

            // 阴影层（偏移 +2,+3，深灰）
            using (var shBoom = new Pen(Color.FromArgb(90, 90, 90), 3F))
            using (var shElem = new Pen(Color.FromArgb(80, 80, 80), 2F))
            using (var shMount = new SolidBrush(Color.FromArgb(90, 90, 90)))
                Pass(2, 3, shBoom, shElem, shMount);

            // 主体层 + 主梁高光
            using (var boom = new Pen(color, 3F))
            using (var elem = new Pen(Color.FromArgb(180, 255, 180), 2F))
            using (var mount = new SolidBrush(color))
            using (var boomHi = new Pen(Color.FromArgb(220, 255, 220), 1F))
            {
                Pass(0, 0, boom, elem, mount);
                g.DrawLine(boomHi, (float)cx, (float)(cy - 1.5), (float)tip.X, (float)(tip.Y - 1.5));
            }
        }

        /// <summary>在天空图上绘制模拟卫星贴图：舱体 + 左右太阳能板 + 天线，以 p 为中心。</summary>
        private static void DrawSatellite(Graphics g, PointF p)
        {
            float cx = p.X, cy = p.Y;
            // 左右太阳能板
            using (var panel = new SolidBrush(Color.FromArgb(40, 90, 170)))
            {
                g.FillRectangle(panel, cx - 22, cy - 4, 15, 8);
                g.FillRectangle(panel, cx + 7, cy - 4, 15, 8);
            }
            // 板栅格中线
            using (var grid = new Pen(Color.FromArgb(150, 190, 230)))
            {
                g.DrawLine(grid, cx - 22, cy, cx - 7, cy);
                g.DrawLine(grid, cx + 7, cy, cx + 22, cy);
            }
            // 舱体
            using (var body = new SolidBrush(Color.FromArgb(210, 215, 220)))
            using (var bodyPen = new Pen(Color.White, 1.2F))
            {
                g.FillRectangle(body, cx - 7, cy - 7, 14, 14);
                g.DrawRectangle(bodyPen, cx - 7, cy - 7, 14, 14);
            }
            // 顶部天线
            using (var ant = new Pen(Color.White, 1.2F))
                g.DrawLine(ant, cx, cy - 7, cx, cy - 13);
        }

        private static PointF SkyPoint(double az, double el, Rectangle r)
        {
            double cx = r.Width / 2.0, cy = r.Height / 2.0;
            double R = Math.Min(r.Width, r.Height) / 2.0 - 14;
            double clamped = Math.Max(0, Math.Min(90, el));
            double rr = R * (1 - clamped / 90.0);
            double a = az * Math.PI / 180.0;
            return new PointF((float)(cx + rr * Math.Sin(a)), (float)(cy - rr * Math.Cos(a)));
        }

        // ---------- 配置读取（peizhi.ini，分节解析） ----------
        private void LoadConfig()
        {
            var ini = Path.Combine(Application.StartupPath, "peizhi.ini");
            if (!File.Exists(ini)) return;

            _offsetAngle = GetIniDouble(ini, "天线参数", "云台纠偏角度", 0);
            _minEl = GetIniDouble(ini, "最小仰角参数", "最小仰角", 0);
            _maxEl = GetIniDouble(ini, "最大仰角参数", "最大仰角", 90);

            _qthLat = GetIniDouble(ini, "观测站", "纬度", 0);
            _qthLon = GetIniDouble(ini, "观测站", "经度", 0);
            _qthAltM = GetIniDouble(ini, "观测站", "海拔米", 800);

            _pelcoAddr = (byte)GetIniDouble(ini, "云台", "地址", 1);
            _panSpeed = (int)GetIniDouble(ini, "云台", "水平速度", 32);
            _tiltSpeed = (int)GetIniDouble(ini, "云台", "垂直速度", 32);
            _homePreset = (byte)GetIniDouble(ini, "云台", "归位预置位", 1);
            _homeAz = GetIniDouble(ini, "云台", "归位方位", 0);
            _homeEl = GetIniDouble(ini, "云台", "归位仰角", 0);
            _autoRth = GetIniString(ini, "云台", "结束自动归位", "否") == "是";
            _omegaPan = GetIniDouble(ini, "云台", "水平角速度", 9.34);
            _omegaTilt = GetIniDouble(ini, "云台", "垂直角速度", 1.55);
            // s/°（秒每度）：新配置直接存；旧配置由角速度反算缺省值
            _perDegPan = GetIniDouble(ini, "云台", "水平s度", 1.0 / _omegaPan);
            _perDegTilt = GetIniDouble(ini, "云台", "垂直s度", 1.0 / _omegaTilt);
            _omegaPan = PerDegToOmega(_perDegPan);
            _omegaTilt = PerDegToOmega(_perDegTilt);
            _panOmegaTable = ParseOmegaTable(GetIniString(ini, "云台", "水平档位转速", ""));
            _tiltOmegaTable = ParseOmegaTable(GetIniString(ini, "云台", "垂直档位转速", ""));
            // 保证满速基准档在表内，未测档由查表函数线性兜底
            _panOmegaTable[32] = _omegaPan;
            _tiltOmegaTable[32] = _omegaTilt;
            _spanPan = GetIniDouble(ini, "云台", "水平行程角度", 355.0);
            _spanTilt = GetIniDouble(ini, "云台", "垂直行程角度", 90.0);
            _limAzB = GetIniDouble(ini, "云台", "限位B方位", 319.0);
            _leadSec = Math.Max(0, Math.Min(2.0, GetIniDouble(ini, "云台", "提前量秒数", 0.3)));

            _rigModel = GetIniString(ini, "电台", "型号", "");
            _rigIndex = (int)GetIniDouble(ini, "电台", "Rig编号", 1);
            _radioPort = GetIniString(ini, "电台", "端口", "COM4");
            _radioBaud = (int)GetIniDouble(ini, "电台", "波特率", 38400);
            _radioProto = DetectRadioProtocol(GetIniString(ini, "电台", "协议", ""), _rigModel);
            _callSign = GetIniString(ini, "台站", "呼号", "BH8QYZ");

            // 界面固定深色，不再读取 / 保存主题
            _themeKey = Themes.Dark;

            LoadFreqOverrides(ini);
            LoadRelays(ini);

            _serialPort = GetIniString(ini, "串口", "端口", "");
            _serialBaud = (int)GetIniDouble(ini, "串口", "波特率", 9600);

            // 配置加载后回填串口/波特率下拉
            if (!string.IsNullOrEmpty(_serialPort) && cmbPort.Items.Contains(_serialPort))
                cmbPort.SelectedItem = _serialPort;
            foreach (var item in cmbBaud.Items)
                if (Convert.ToInt32(item) == _serialBaud) { cmbBaud.SelectedItem = item; break; }
        }

        /// <summary>把当前云台/归位字段回填到主界面内嵌控件。</summary>
        private void SyncGimbalUiFromFields()
        {
            _loadingGimbal = true;
            try
            {
                numGAddr.Value = Clamp(numGAddr, _pelcoAddr);
                numPanSpeed.Value = Clamp(numPanSpeed, _perDegPan);
                numTiltSpeed.Value = Clamp(numTiltSpeed, _perDegTilt);
                numOffset.Value = Clamp(numOffset, _offsetAngle);
                numHomePreset.Value = Clamp(numHomePreset, _homePreset);
                numHomeAz.Value = Clamp(numHomeAz, _homeAz);
                numHomeEl.Value = Clamp(numHomeEl, _homeEl);
                chkAutoRth.Checked = _autoRth;
                RefreshOmegaLabels();
            }
            finally { _loadingGimbal = false; }
        }

        private static decimal Clamp(NumericUpDown nud, double v)
        {
            var d = (decimal)v;
            if (d < nud.Minimum) d = nud.Minimum;
            if (d > nud.Maximum) d = nud.Maximum;
            return d;
        }

        /// <summary>长文本按字符数截断并加省略号，超出 max 时返回前 max-1 字 + …。</summary>
        private static string Ellipsize(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return s;
            return s.Length <= max ? s : s.Substring(0, max - 1).TrimEnd() + "…";
        }

        /// <summary>按像素宽度截断并加省略号（可编辑框失焦显示用）。</summary>
        private static string Ellipsize(string text, int avail, Font font)
        {
            if (string.IsNullOrEmpty(text)) return text;
            if (avail <= 0 || TextRenderer.MeasureText(text, font).Width <= avail) return text;
            const string ell = "…";
            int lo = 0, hi = text.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (TextRenderer.MeasureText(text.Substring(0, mid) + ell, font).Width <= avail) lo = mid;
                else hi = mid - 1;
            }
            return lo > 0 ? text.Substring(0, lo) + ell : ell;
        }

        /// <summary>视频地址：失焦时按框宽截断加省略号，完整值保存在 _urlRaw。</summary>
        private void ApplyUrlDisplay()
        {
            if (txtVideoUrl == null) return;
            int avail = Math.Max(20, txtVideoUrl.Width - 12);
            txtVideoUrl.Text = Ellipsize(_urlRaw, avail, txtVideoUrl.Font);
        }

        /// <summary>视频来源下拉自绘：超长按框宽截断加省略号。</summary>
        private void CmbVideoSrc_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            e.DrawBackground();
            string text = cmbVideoSrc.Items[e.Index]?.ToString() ?? "";
            int pad = 6;
            int avail = Math.Max(20, e.Bounds.Width - pad * 2);
            text = Ellipsize(text, avail, cmbVideoSrc.Font);
            TextRenderer.DrawText(e.Graphics, text, cmbVideoSrc.Font,
                new Point(e.Bounds.X + pad, e.Bounds.Y), e.ForeColor, TextFormatFlags.Left);
            e.DrawFocusRectangle();
        }

        /// <summary>从内嵌控件读取云台/归位参数写回字段并保存配置。</summary>
        private void ApplyGimbalUiToFields()
        {
            if (_loadingGimbal) return;
            _pelcoAddr = (byte)numGAddr.Value;
            // 速度框填 s/°（秒每度）；反算角速度供开环积分，Pelco 档位内部保留
            _perDegPan = (double)numPanSpeed.Value;
            _perDegTilt = (double)numTiltSpeed.Value;
            _omegaPan = PerDegToOmega(_perDegPan);
            _omegaTilt = PerDegToOmega(_perDegTilt);
            _offsetAngle = (double)numOffset.Value;
            _homePreset = (byte)numHomePreset.Value;
            _homeAz = (double)numHomeAz.Value;
            _homeEl = (double)numHomeEl.Value;
            _autoRth = chkAutoRth.Checked;
            SaveConfig();
        }

        /// <summary>框后仅保留单位 s/°，数值由速度框直接填写。</summary>
        private void RefreshOmegaLabels()
        {
            if (lblPanOmega != null) lblPanOmega.Text = "s/°";
            if (lblTiltOmega != null) lblTiltOmega.Text = "s/°";
        }

        /// <summary>s/°（秒每度）→ 角速度 °/s；钳位上限，避免除零/过快。</summary>
        private static double PerDegToOmega(double perDeg)
        {
            if (perDeg <= 0.001) return 30.0;
            return Math.Min(30.0, 1.0 / perDeg);
        }

        /// <summary>解析 ini 里的 "档:°/s,档:°/s" 档位转速表。</summary>
        private static SortedDictionary<int, double> ParseOmegaTable(string s)
        {
            var t = new SortedDictionary<int, double>();
            if (string.IsNullOrWhiteSpace(s)) return t;
            foreach (var part in s.Split(','))
            {
                var kv = part.Split(':');
                if (kv.Length == 2 && int.TryParse(kv[0].Trim(), out int lv) &&
                    double.TryParse(kv[1].Trim(), out double om) && om > 0.01)
                    t[lv] = om;
            }
            return t;
        }

        private static string OmegaTableToString(SortedDictionary<int, double> t)
        {
            return string.Join(",", t.OrderBy(k => k.Key).Select(k => k.Key + ":" + k.Value.ToString("F2")));
        }

        /// <summary>按速度字节查该档实测角速度；本机实测转速与档位无关（恒速），未测档直接回退满速。</summary>
        private static double TableOmega(SortedDictionary<int, double> table, byte spd, double fullOmega)
        {
            if (table != null && table.TryGetValue(spd, out var v) && v > 0.01) return v;
            return fullOmega;
        }

        private double OmegaPan(byte spd) => TableOmega(_panOmegaTable, spd, _omegaPan);
        private double OmegaTilt(byte spd) => TableOmega(_tiltOmegaTable, spd, _omegaTilt);

        /// <summary>把坐标 / 仰角限幅 / 电台字段回填到主界面内嵌控件。</summary>
        private void SyncQthUiFromFields()
        {
            _loadingQth = true;
            try
            {
                numLat.Value = Clamp(numLat, _qthLat);
                numLon.Value = Clamp(numLon, _qthLon);
                numAlt.Value = Clamp(numAlt, _qthAltM);
                numMinEl.Value = Clamp(numMinEl, _minEl);
                numMaxEl.Value = Clamp(numMaxEl, _maxEl);
                txtRigModel.Text = _rigModel;
                if (cmbRigIndex.Items.Contains(_radioPort))
                {
                    if (cmbRigIndex.SelectedItem?.ToString() != _radioPort)
                        cmbRigIndex.SelectedItem = _radioPort;
                }
                foreach (var item in cmbRadioBaud.Items)
                    if (Convert.ToInt32(item) == _radioBaud) { cmbRadioBaud.SelectedItem = item; break; }
            }
            finally { _loadingQth = false; }
        }

        /// <summary>从内嵌控件读取坐标 / 仰角限幅写回字段，更新观测站并重算预报、保存。</summary>
        private void ApplyQthUiToFields()
        {
            if (_loadingQth) return;
            _qthLat = (double)numLat.Value;
            _qthLon = (double)numLon.Value;
            _qthAltM = (double)numAlt.Value;
            _minEl = (double)numMinEl.Value;
            _maxEl = (double)numMaxEl.Value;

            _tracker?.UpdateSite(_qthLat, _qthLon, _qthAltM);
            SaveConfig();
            PredictPasses();
        }

        /// <summary>从内嵌控件读取电台型号 / Rig 编号写回字段并保存。</summary>
        private void ApplyRigUiToFields()
        {
            if (_loadingQth) return;
            string prevModel = _rigModel;
            _rigModel = txtRigModel.Text.Trim();
            _radioProto = DetectRadioProtocol("", _rigModel);

            // 型号一改就把端口/波特率带到该机常用值（存在该端口才切），免得"改了型号却连不上"
            if (!string.Equals(prevModel, _rigModel, StringComparison.OrdinalIgnoreCase))
            {
                string wantPort = null; int wantBaud = 0;
                var m = _rigModel.ToUpperInvariant();
                if (m.Contains("IC-705") || m.Contains("IC705")) { wantPort = "COM9"; wantBaud = 19200; }
                else if (m.Contains("FT-991") || m.Contains("FT991")) { wantPort = "COM4"; wantBaud = 38400; }
                if (wantPort != null && cmbRigIndex.Items.Contains(wantPort))
                {
                    cmbRigIndex.SelectedItem = wantPort;
                    _radioPort = wantPort;
                }
                if (wantBaud > 0)
                {
                    foreach (var it in cmbRadioBaud.Items)
                        if (Convert.ToInt32(it) == wantBaud) { cmbRadioBaud.SelectedItem = it; _radioBaud = wantBaud; break; }
                }
            }

            _radioPort = cmbRigIndex.SelectedItem?.ToString() ?? _radioPort;
            if (cmbRadioBaud.SelectedItem != null)
                _radioBaud = Convert.ToInt32(cmbRadioBaud.SelectedItem);
            SaveConfig();
        }

        private void RefreshPortList()
        {
            var sel = cmbPort.SelectedItem?.ToString();
            cmbPort.Items.Clear();
            foreach (var p in SerialPort.GetPortNames())
                cmbPort.Items.Add(p);

            if (!string.IsNullOrEmpty(_serialPort) && cmbPort.Items.Contains(_serialPort))
                cmbPort.SelectedItem = _serialPort;
            else if (cmbPort.Items.Count > 0)
                cmbPort.SelectedIndex = 0;

            foreach (var item in cmbBaud.Items)
                if (Convert.ToInt32(item) == _serialBaud) { cmbBaud.SelectedItem = item; break; }
        }

        /// <summary>填充电台 CAT 端口下拉（与云台串口分开）。</summary>
        private void RefreshRadioPortList()
        {
            cmbRigIndex.Items.Clear();
            foreach (var p in SerialPort.GetPortNames()) cmbRigIndex.Items.Add(p);
            if (!string.IsNullOrEmpty(_radioPort) && cmbRigIndex.Items.Contains(_radioPort))
                cmbRigIndex.SelectedItem = _radioPort;
            else if (cmbRigIndex.Items.Count > 0)
                cmbRigIndex.SelectedIndex = 0;
        }

        // ---------- 配置保存 ----------
        private void SaveConfig()
        {
            try
            {
                var ini = Path.Combine(Application.StartupPath, "peizhi.ini");
                var lines = File.Exists(ini) ? File.ReadAllLines(ini).ToList() : new List<string>();

                var sections = new Dictionary<string, string[]>
                {
                    ["天线参数"] = new[] { "云台纠偏角度=" + _offsetAngle },
                    ["最小仰角参数"] = new[] { "最小仰角=" + _minEl },
                    ["最大仰角参数"] = new[] { "最大仰角=" + _maxEl },
                    ["观测站"] = new[] { "纬度=" + _qthLat, "经度=" + _qthLon, "海拔米=" + _qthAltM },
                    ["云台"] = new[]
                    {
                        "地址=" + _pelcoAddr,
                        "水平速度=" + _panSpeed,
                        "垂直速度=" + _tiltSpeed,
                        "水平s度=" + _perDegPan.ToString("F2"),
                        "垂直s度=" + _perDegTilt.ToString("F2"),
                        "归位预置位=" + _homePreset,
                        "归位方位=" + _homeAz.ToString("F1"),
                        "归位仰角=" + _homeEl.ToString("F1"),
                        "结束自动归位=" + (_autoRth ? "是" : "否"),
                        "水平角速度=" + _omegaPan.ToString("F2"),
                        "垂直角速度=" + _omegaTilt.ToString("F2"),
                        "水平行程角度=" + _spanPan.ToString("F0"),
                        "垂直行程角度=" + _spanTilt.ToString("F0"),
                        "限位B方位=" + _limAzB.ToString("F0"),
                        "提前量秒数=" + _leadSec.ToString("F2"),
                        "水平档位转速=" + OmegaTableToString(_panOmegaTable),
                        "垂直档位转速=" + OmegaTableToString(_tiltOmegaTable),
                    },
                    ["电台"] = new[]
                    {
                        "型号=" + _rigModel,
                        "Rig编号=" + _rigIndex,
                        "端口=" + _radioPort,
                        "波特率=" + _radioBaud,
                        "协议=" + (_radioProto == RadioProtocol.IcomCiv ? "Icom" : "Yaesu")
                    },
                    ["台站"] = new[] { "呼号=" + _callSign },
                    ["串口"] = new[] { "端口=" + (cmbPort.SelectedItem ?? ""), "波特率=" + (cmbBaud.SelectedItem ?? "9600") },
                    ["频率覆盖"] = Array.Empty<string>(),
                    ["中继"] = _relays.Select(r => r.Key + "=" + r.Name + "|" + r.Dir + "|" + r.DownMode + "|" +
                        r.DownMHz.ToString("F3", CultureInfo.InvariantCulture) + "|" +
                        r.UpMHz.ToString("F3", CultureInfo.InvariantCulture) + "|" + r.Ctcss + "|" + r.RxCtcss).ToArray(),
                };

                var keep = new List<string>();
                var inTarget = false;
                foreach (var raw in lines)
                {
                    var t = raw.Trim();
                    if (t.StartsWith("[") && t.EndsWith("]"))
                    {
                        var sec = t.Substring(1, t.Length - 2).Trim();
                        inTarget = sections.ContainsKey(sec);
                    }
                    if (!inTarget) keep.Add(raw);
                }

                foreach (var kv in sections)
                {
                    keep.Add("[" + kv.Key + "]");
                    if (kv.Key == "频率覆盖")
                    {
                        foreach (var f in _freqOverrides)
                            keep.Add(f.Key + "=" + f.Value.Down.ToString("F3") + "|" + f.Value.Up.ToString("F3") + "|" + (f.Value.Ctcss ?? ""));
                    }
                    else
                    {
                        keep.AddRange(kv.Value);
                    }
                    keep.Add("");
                }
                File.WriteAllLines(ini, keep);
            }
            catch (Exception ex) { SatControl.Log.Error("[cfg] 保存主配置失败", ex); }
        }

        // ---------- 星历（TLE）在线更新 ----------
        private const string CelestrakAmateurUrl = "https://celestrak.org/NORAD/elements/gp.php?GROUP=amateur&FORMAT=tle";
        private const string CelestrakCatnrUrlFmt = "https://celestrak.org/NORAD/elements/gp.php?CATNR={0}&FORMAT=tle";
        // 备用/补录源：覆盖 Celestrak 暂未编目的业余卫星（如静安梦想星 JAMX01）
        private const string AutoTleUrl = "https://raw.githubusercontent.com/BI4PYM/AutoTLE/refs/heads/master/AutoTLE.txt";

        private async Task UpdateTleAsync()
        {
            if (btnTle.Enabled == false) return;
            btnTle.Enabled = false;
            lblStatus.Text = "正在从 Celestrak 拉取星历…";
            try
            {
                using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("SatControl/0.0 (amateur radio tracker)");

                    // 1) 主源：Celestrak amateur 组
                    string text = null;
                    Exception lastErr = null;
                    for (int attempt = 0; attempt < 2 && text == null; attempt++)
                    {
                        try
                        {
                            var got = await http.GetStringAsync(CelestrakAmateurUrl);
                            if (LooksLikeTle(got)) text = got;
                            else lastErr = new Exception("Celestrak 返回内容不是有效 TLE（可能被限流，请稍后重试）");
                        }
                        catch (Exception ex) { lastErr = ex; }
                        if (text == null) await Task.Delay(1200);
                    }
                    if (text == null) throw lastErr ?? new Exception("无法从 Celestrak 获取星历");

                    int matched = MergeTle(text, out var missing);
                    if (matched == 0) throw new Exception("在线星历与本地卫星表无交集，已放弃写入");

                    // 2) Celestrak amateur 组未收录的本地条目：按 NORAD 编号逐星补拉
                    //    补录源（AutoTLE）用的是 70000 段占位编号，真实星历查不到，直接排除
                    var realMissing = missing.Where(id => !IsPlaceholderNoradId(id)).ToList();
                    int fixedCount = 0;
                    var failedIds = new List<string>();
                    if (realMissing.Count > 0)
                    {
                        lblStatus.Text = "正在逐星补拉 " + realMissing.Count + " 颗星历…";
                        foreach (var id in realMissing)
                        {
                            try
                            {
                                var one = await http.GetStringAsync(string.Format(CelestrakCatnrUrlFmt, id));
                                if (LooksLikeTle(one) && MergeTle(one, out _) > 0) fixedCount++;
                                else failedIds.Add(id);
                            }
                            catch { failedIds.Add(id); }
                            await Task.Delay(350);   // 控制请求节奏，避免触发 Celestrak 限流
                        }
                    }

                    // 3) 补录源：本地卫星表里有、但上面两个来源都没有的星（如 JAMX01 静安梦想星）
                    int added = 0;
                    try
                    {
                        var auto = await http.GetStringAsync(AutoTleUrl);
                        if (LooksLikeTle(auto)) added = MergeNewFrom(auto);
                    }
                    catch { /* 补录源不可用不影响主更新 */ }

                    var tlePath = Path.Combine(Application.StartupPath, "tle.txt");
                    _tracker?.LoadTleFile(tlePath);
                    PredictPasses();
                    UpdateStatus();

                    var msg = "星历更新完成：TLE " + _tracker.TleCount + " 条";
                    if (realMissing.Count > 0) msg += "（主源匹配 " + matched + "，逐星补拉 " + fixedCount + "/" + realMissing.Count;
                    if (added > 0) msg += (realMissing.Count > 0 ? "，" : "（") + "补录 " + added;
                    if (realMissing.Count > 0 || added > 0) msg += "）";
                    if (failedIds.Count > 0) msg += "，无数据 " + failedIds.Count + " 条";
                    lblStatus.Text = msg;

                    if (failedIds.Count > 0)
                    {
                        var list = string.Join("、", failedIds.Take(20));
                        ShowDarkMessage("更新星历",
                            "以下卫星在 Celestrak 无星历数据（已保留原根数）：\r\n" + list +
                            (failedIds.Count > 20 ? "\r\n…共 " + failedIds.Count + " 颗" : ""));
                    }
                }
            }
            catch (Exception ex)
            {
                lblStatus.Text = "星历更新失败：" + ex.Message;
                ShowDarkMessage("更新星历", "星历更新失败：" + ex.Message);
            }
            finally
            {
                btnTle.Enabled = true;
            }
        }

        /// <summary>补录源的占位编号（70000 段，非真实 NORAD 编号），不能用 CATNR 去查。</summary>
        private static bool IsPlaceholderNoradId(string id)
        {
            if (string.IsNullOrEmpty(id)) return true;
            foreach (var ch in id) if (!char.IsDigit(ch)) return false;   // Alpha-5 编码按真实编号处理
            int n;
            return int.TryParse(id, out n) && n >= 70000;
        }

        /// <summary>粗略校验下载内容是否为一组可用 TLE（必须同时出现第 1 行与第 2 行）。</summary>
        private static bool LooksLikeTle(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return false;
            bool l1 = false, l2 = false;
            foreach (var raw in s.Split('\n'))
            {
                var t = raw.Trim();
                if (t.StartsWith("1 ")) l1 = true;
                else if (t.StartsWith("2 ")) l2 = true;
                if (l1 && l2) return true;
            }
            return false;
        }

        /// <summary>
        /// 取 TLE 第 1 行的 NORAD 编号：常规 5 位、Alpha-5（字母编码）以及 2026 年后出现的
        /// 6 位数字编号都要兼容，否则 `Substring(2,5)` 会把新编号截断导致匹配不上。
        /// </summary>
        private static string TleIdOf(string line1)
        {
            if (string.IsNullOrEmpty(line1) || line1.Length < 7) return "";
            var s5 = line1.Substring(2, 5).Trim();
            if (s5.Length == 5 && char.IsDigit(s5[0]) && char.IsDigit(s5[4])
                && line1.Length > 7 && char.IsDigit(line1[7]))
                return line1.Substring(2, 6).Trim();
            return s5;
        }

        /// <summary>把下载文本解析成 NORAD 编号 → (第1行, 第2行)。</summary>
        private static Dictionary<string, (string L1, string L2)> ParseTleBlocks(string downloaded)
        {
            var byId = new Dictionary<string, (string L1, string L2)>(StringComparer.OrdinalIgnoreCase);
            string dL1 = null;
            foreach (var raw in (downloaded ?? "").Split('\n'))
            {
                var t = raw.Trim();
                if (t.Length == 0) continue;
                if (t.StartsWith("1 ")) dL1 = t;
                else if (t.StartsWith("2 ") && dL1 != null)
                {
                    var id = TleIdOf(dL1);
                    if (id.Length > 0) byId[id] = (dL1, t);
                    dL1 = null;
                }
            }
            return byId;
        }

        private static List<(string Name, string L1, string L2)> ReadLocalTleBlocks(string path)
        {
            var blocks = new List<(string Name, string L1, string L2)>();
            string name = null, l1 = null;
            foreach (var raw in File.Exists(path) ? File.ReadAllLines(path) : Array.Empty<string>())
            {
                var t = raw.Trim();
                if (t.Length == 0 || t.StartsWith(";") || t.StartsWith("#")) continue;
                if (t.StartsWith("1 ")) l1 = t;
                else if (t.StartsWith("2 ") && l1 != null)
                {
                    blocks.Add((name, l1, t));
                    l1 = null;
                }
                else name = t;
            }
            return blocks;
        }

        private static void WriteLocalTleBlocks(string path, IEnumerable<(string Name, string L1, string L2)> blocks)
        {
            var outLines = new List<string> { "; TLE 两行根数（已在线合并更新）", "; 卫星名与 satfreq.ini 显示名一致", "" };
            foreach (var b in blocks)
            {
                outLines.Add(b.Name);
                outLines.Add(b.L1);
                outLines.Add(b.L2);
                outLines.Add("");
            }
            File.WriteAllLines(path, outLines);
        }

        /// <summary>按 NORAD 编号把在线 TLE 合并进本地 tle.txt，保留本地显示名与未匹配条目。</summary>
        /// <param name="missing">本地有、本次下载里没有的编号，供逐星补拉。</param>
        /// <returns>本次实际更新的条目数。</returns>
        private int MergeTle(string downloaded, out List<string> missing)
        {
            missing = new List<string>();
            var byId = ParseTleBlocks(downloaded);
            var path = Path.Combine(Application.StartupPath, "tle.txt");
            var blocks = ReadLocalTleBlocks(path);

            var outBlocks = new List<(string Name, string L1, string L2)>();
            int matched = 0;
            foreach (var b in blocks)
            {
                var id = TleIdOf(b.L1);
                if (byId.TryGetValue(id, out var upd))
                {
                    outBlocks.Add((b.Name, upd.L1, upd.L2));
                    matched++;
                }
                else
                {
                    if (id.Length > 0) missing.Add(id);
                    outBlocks.Add(b);
                }
            }
            WriteLocalTleBlocks(path, outBlocks);
            return matched;
        }

        /// <summary>
        /// 把来源里「本地没有、但卫星表里存在」的条目补进 tle.txt（用于 Celestrak 尚未编目的星，
        /// 例如静安梦想星 JAMX01）。名称按卫星表显示名写入，保证 SGP4 能按名字对上。
        /// </summary>
        /// <returns>本次补齐的条目数。</returns>
        private int MergeNewFrom(string downloaded)
        {
            var source = new List<(string SrcName, string L1, string L2, string Id)>();
            string sName = null, sL1 = null;
            foreach (var raw in (downloaded ?? "").Split('\n'))
            {
                var t = raw.Trim();
                if (t.Length == 0) continue;
                if (t.StartsWith("1 ")) { sL1 = t; continue; }
                if (t.StartsWith("2 ") && sL1 != null)
                {
                    source.Add((sName, sL1, t, TleIdOf(sL1)));
                    sL1 = null;
                    continue;
                }
                sName = t;
            }

            var path = Path.Combine(Application.StartupPath, "tle.txt");
            var blocks = ReadLocalTleBlocks(path);
            var haveIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var haveNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var b in blocks)
            {
                var id = TleIdOf(b.L1);
                if (id.Length > 0) haveIds.Add(id);
                if (!string.IsNullOrWhiteSpace(b.Name)) haveNames.Add(b.Name.Trim());
            }

            var add = new List<(string Name, string L1, string L2)>();
            foreach (var s in source)
            {
                if (s.Id.Length == 0 || haveIds.Contains(s.Id)) continue;
                var localName = ResolveLocalName(s.SrcName);
                if (localName == null || haveNames.Contains(localName)) continue;
                add.Add((localName, s.L1, s.L2));
                haveIds.Add(s.Id);
                haveNames.Add(localName);
            }

            if (add.Count == 0) return 0;
            var outBlocks = new List<(string Name, string L1, string L2)>(blocks);
            outBlocks.AddRange(add);
            WriteLocalTleBlocks(path, outBlocks);
            return add.Count;
        }

        /// <summary>把来源卫星名对到卫星表显示名；仅唯一命中时返回，避免张冠李戴。</summary>
        private string ResolveLocalName(string srcName)
        {
            var norm = NormSatName(srcName);
            if (norm.Length < 3 || _sats == null || _sats.Count == 0) return null;

            string hit = null;
            int hits = 0;
            foreach (var s in _sats)
            {
                if (s == null) continue;
                var n = NormSatName(s.Name);
                if (n.Length == 0) continue;
                bool ok = n == norm
                          || NormSatName(s.Key) == norm
                          || n.StartsWith(norm, StringComparison.Ordinal)
                          || n.Contains(norm)
                          || NormSatName(s.Note).Contains(norm);
                if (ok) { hits++; hit = s.Name; if (hits > 1) return null; }
            }
            return hits == 1 ? hit : null;
        }

        private static string NormSatName(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return new string(s.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        }

        // ---------- 电台设置 / 云台设置：设备连接卡二级弹窗（复用原参数控件实例，关闭仅隐藏以保留控件） ----------
        private void OpenRigSettings()
        {
            if (_rigDlg != null && !_rigDlg.IsDisposed) { _rigDlg.Show(); _rigDlg.Activate(); return; }
            double d = DeviceDpi / 96.0;
            var dlg = new Form
            {
                Text = "电台设置",
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                MaximizeBox = false, MinimizeBox = false,
                AutoScaleMode = AutoScaleMode.None,
                Font = new Font("Microsoft YaHei UI", 9F)
            };
            dlg.Width = (int)(380 * d);
            dlg.Height = (int)(248 * d);

            void P(System.Windows.Forms.Control c, int x, int y, int w = 0, int h = 0)
            {
                if (c == null) return;
                c.Parent?.Controls.Remove(c);
                dlg.Controls.Add(c);
                c.Location = new Point((int)(x * d), (int)(y * d));
                if (w > 0) c.Width = (int)(w * d);
                if (h > 0) c.Height = (int)(h * d);
                c.Visible = true;
            }

            P(lblRigModel, 12, 33); P(txtRigModel, 96, 30, 226, 24);
            P(lblRigIndex, 12, 61); P(cmbRigIndex, 96, 58, 226, 24);
            P(lblRadioBaud, 12, 89); P(cmbRadioBaud, 96, 86, 226, 24);
            P(lblRigRx, 12, 117); P(txtRigRx, 96, 114, 226, 24);
            P(lblRigTx, 12, 145); P(txtRigTx, 96, 142, 226, 24);

            ApplyDialogTheme(dlg, _skin ?? Themes.DarkSkin());
            dlg.FormClosing += (s, e) => { e.Cancel = true; dlg.Hide(); };
            _rigDlg = dlg;
            CenterDialog(dlg);
            dlg.Show(this);
        }

        private void OpenGimbalSettings()
        {
            if (_gimDlg != null && !_gimDlg.IsDisposed) { _gimDlg.Show(); _gimDlg.Activate(); return; }
            double d = DeviceDpi / 96.0;
            var dlg = new Form
            {
                Text = "云台设置",
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                MaximizeBox = false, MinimizeBox = false,
                AutoScaleMode = AutoScaleMode.None,
                Font = new Font("Microsoft YaHei UI", 9F)
            };
            dlg.Width = (int)(380 * d);
            dlg.Height = (int)(348 * d);

            void P(System.Windows.Forms.Control c, int x, int y, int w = 0, int h = 0)
            {
                if (c == null) return;
                c.Parent?.Controls.Remove(c);
                dlg.Controls.Add(c);
                c.Location = new Point((int)(x * d), (int)(y * d));
                if (w > 0) c.Width = (int)(w * d);
                if (h > 0) c.Height = (int)(h * d);
                c.Visible = true;
            }

            P(lblPort, 12, 33); P(cmbPort, 96, 30, 226, 24);
            P(lblBaud, 12, 61); P(cmbBaud, 96, 58, 226, 24);
            P(lblGAddr, 12, 89); P(numGAddr, 96, 86, 226, 24);
            P(lblOffset, 12, 117); P(numOffset, 96, 114, 226, 24);
            P(lblHomePreset, 12, 145); P(numHomePreset, 96, 142, 226, 24);
            P(lblHomeAz, 12, 173); P(numHomeAz, 96, 170, 100, 24);
            P(lblHomeEl, 12, 201); P(numHomeEl, 96, 198, 62, 24);
            P(lblPan, 12, 229); P(numPanSpeed, 96, 226, 150, 24); P(lblPanOmega, 252, 229);
            P(lblTilt, 12, 257); P(numTiltSpeed, 96, 254, 150, 24); P(lblTiltOmega, 252, 257);

            ApplyDialogTheme(dlg, _skin ?? Themes.DarkSkin());
            dlg.FormClosing += (s, e) => { e.Cancel = true; dlg.Hide(); };
            _gimDlg = dlg;
            CenterDialog(dlg);
            dlg.Show(this);
        }

        // ---------- 测速标定：点动到限位自动计时，行程角度 ÷ 耗时 = 角速度 ----------
        private void OpenCalibration()
        {
            if (!EnsurePort()) { MessageBox.Show("请先在左侧「云台串口」组打开云台串口，再点测速标定", "未打开串口", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

            var dlg = new Form
            {
                Text = "云台测速标定",
                FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
                MaximizeBox = false, MinimizeBox = false, TopMost = true,
                Font = new Font("Microsoft YaHei UI", 9F)
            };
            // 运行时 new 的对话框不参与主窗 AutoScale，这里按 DPI 系数手动缩放间距与尺寸，避免高缩放下标签/输入框拥挤
            double d = DeviceDpi / 96.0;
            int m = (int)(16 * d);
            int inputX = (int)(132 * d);
            int inputW = (int)(200 * d);
            int rowH = (int)(46 * d);
            dlg.Width = (int)(470 * d);
            dlg.Height = (int)((472 + rowH / d) * d);

            int y = m;
            var lblAxis = new Label { Text = "轴", Left = m, Top = y + 4, AutoSize = true, TextAlign = ContentAlignment.MiddleLeft };
            var cmbAxis = new ComboBox { Left = inputX, Top = y, Width = inputW, DropDownStyle = ComboBoxStyle.DropDownList };
            cmbAxis.Items.AddRange(new object[] { "方位（水平）", "俯仰（垂直）" }); cmbAxis.SelectedIndex = 0; y += rowH;

            var lblDir = new Label { Text = "方向", Left = m, Top = y + 4, AutoSize = true, TextAlign = ContentAlignment.MiddleLeft };
            var cmbDir = new ComboBox { Left = inputX, Top = y, Width = inputW, DropDownStyle = ComboBoxStyle.DropDownList };
            cmbDir.Items.AddRange(new object[] { "右转", "左转" }); cmbDir.SelectedIndex = 0; y += rowH;

            var lblLevel = new Label { Text = "档位", Left = m, Top = y + 4, AutoSize = true, TextAlign = ContentAlignment.MiddleLeft };
            var cmbLevel = new ComboBox { Left = inputX, Top = y, Width = inputW, DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (var lv in CalibLevels) cmbLevel.Items.Add(lv);
            cmbLevel.SelectedItem = 32; y += rowH;

            var lblSpan = new Label { Text = "行程°", Left = m, Top = y + 4, AutoSize = true, TextAlign = ContentAlignment.MiddleLeft };
            var numSpan = new NumericUpDown { Left = inputX, Top = y, Width = inputW, Minimum = 1, Maximum = 360, DecimalPlaces = 0 };
            numSpan.Value = (decimal)_spanPan; y += rowH;

            var lblHint = new Label { Left = m, Top = y, Width = dlg.Width - 2 * m, Height = (int)(112 * d), AutoSize = false, Text = "步骤：① 云台先转到起始限位；② 选档位后点「开始计时」转动；③ 到另一端限位点「停止并计算」。\n每个档位各跑一趟限位计时，结果记入该档转速表；方位默认 355°，俯仰默认 90°。" };
            y += (int)(118 * d);

            var lblResult = new Label { Left = m, Top = y, Width = dlg.Width - 2 * m, Height = (int)(24 * d), AutoSize = false, Text = "未标定" }; y += (int)(38 * d);

            var btnGo = new Button { Text = "开始计时", Left = m, Top = y, Width = (int)(185 * d), Height = (int)(34 * d) };
            var btnClose = new Button { Text = "关闭", Left = inputX, Top = y, Width = inputW, Height = (int)(34 * d), DialogResult = DialogResult.Cancel };

            cmbAxis.SelectedIndexChanged += (s, e) =>
            {
                bool pan = cmbAxis.SelectedIndex == 0;
                cmbDir.Items.Clear();
                if (pan) { cmbDir.Items.AddRange(new object[] { "右转", "左转" }); numSpan.Value = (decimal)_spanPan; }
                else { cmbDir.Items.AddRange(new object[] { "上转", "下转" }); numSpan.Value = (decimal)_spanTilt; }
                cmbDir.SelectedIndex = 0;
            };

            bool IsPan() => cmbAxis.SelectedIndex == 0;

            byte DirFor()
            {
                bool pan = IsPan();
                bool fwd = cmbDir.SelectedIndex == 0;
                if (pan) return fwd ? PelcoD.PanRight : PelcoD.PanLeft;
                return fwd ? PelcoD.TiltUp : PelcoD.TiltDown;
            }

            btnGo.Click += (s, e) =>
            {
                bool pan = IsPan();
                byte level = (byte)Convert.ToInt32(cmbLevel.SelectedItem);
                byte speed = level;
                if (!_calibRunning)
                {
                    _calibDir = DirFor();
                    _calibSpeed = speed;
                    _calibStart = DateTime.UtcNow;
                    _calibRunning = true;
                    WriteBytesPelco(PelcoD.Move(_pelcoAddr, _calibDir, _calibSpeed));
                    // 这台云台需持续重复运动帧才保持转动，与手动方向盘一致：150ms 重复发同一方向帧
                    if (_calibTimer == null)
                    {
                        _calibTimer = new System.Windows.Forms.Timer { Interval = 150 };
                        _calibTimer.Tick += (ts, te) =>
                        {
                            if (_calibRunning) WriteBytesPelco(PelcoD.Move(_pelcoAddr, _calibDir, _calibSpeed));
                        };
                    }
                    _calibTimer.Start();
                    btnGo.Text = "停止并计算";
                    lblResult.Text = "计时中…";
                }
                else
                {
                    _calibRunning = false;
                    try { _calibTimer?.Stop(); } catch { }
                    SendStop();
                    double el = (DateTime.UtcNow - _calibStart).TotalSeconds;
                    double span = (double)numSpan.Value;
                    string axisName = pan ? "方位" : "俯仰";
                    string dirText = cmbDir.SelectedItem?.ToString() ?? "";
                    // 有效性门槛：行程不足 1s 视为误触/未转到位，不覆盖上一组标定，保证以最后一组有效测量为准
                    if (el < 1.0)
                    {
                        lblResult.Text = $"{axisName} 档{level}{dirText} {el:F2}s 行程不足，本次未采用（保留上一组标定）";
                        LogGimbal($"标定 {axisName} 档{level}{dirText} 耗时 {el:F2}s 不足，未覆盖标定");
                        btnGo.Text = "重新开始";
                        return;
                    }
                    double omega = span / el;                          // 角速度(°/s)
                    double perDeg = el / span;                         // s/°（秒每度）
                    // 物理合理性门槛：转速超出该轴合理区间视为未转到位/行程填错，拒绝覆盖，避免把基准写成异常值
                    double lo = pan ? 1.0 : 0.2, hi = pan ? 20.0 : 4.0;
                    if (omega < lo || omega > hi)
                    {
                        lblResult.Text = $"{axisName} 档{level} 算出 {omega:F2}°/s 超出合理区间[{lo}~{hi}]，未采用（疑似未转到位/行程填错）";
                        LogGimbal($"标定 {axisName} 档{level} omega {omega:F2}°/s 越界，未采用");
                        btnGo.Text = "重新开始";
                        return;
                    }
                    // 结果记入对应档位转速表；仅满速档(32)覆盖满速基准，其余档位只入表不改动基准
                    var table = pan ? _panOmegaTable : _tiltOmegaTable;
                    table[level] = omega;
                    if (level == 32)
                    {
                        if (pan) { _omegaPan = omega; _perDegPan = perDeg; _spanPan = span; }
                        else { _omegaTilt = omega; _perDegTilt = perDeg; _spanTilt = span; }
                    }
                    SaveConfig();
                    SyncGimbalUiFromFields();
                    lblResult.Text = $"{axisName} 档{level}{dirText} {el:F2}s / {span}° → {omega:F2} °/s，已入档位转速表";
                    LogGimbal($"标定 {axisName} 档{level}{dirText} 耗时 {el:F2}s 转角 {span}° → {omega:F2}°/s 入表");
                    btnGo.Text = "重新开始";
                }
            };

            dlg.FormClosing += (s, e) => { if (_calibRunning) { try { _calibTimer?.Stop(); } catch { } SendStop(); _calibRunning = false; } };
            dlg.Controls.AddRange(new System.Windows.Forms.Control[] { lblAxis, cmbAxis, lblDir, cmbDir, lblLevel, cmbLevel, lblSpan, numSpan, lblHint, lblResult, btnGo, btnClose });
            ApplyDialogTheme(dlg, _skin ?? Themes.DarkSkin());
            dlg.Activate();
            dlg.ShowDialog(this);
            RefreshOmegaLabels();
        }

        // ---------- 追星结束归位 ----------
        private void StartRth(bool manual)        {
            if (!EnsurePort())
            {
                if (manual) MessageBox.Show("未打开串口，无法归位");
                return;
            }
            // 随动回位：保留当前推算指向作为起点，由随动环沿可动弧双向转回 324°（不穿盲区）；不调用预置位跳位
            _fbAz = double.NaN; _fbEl = double.NaN;
            _lastTrackTime = DateTime.MinValue;
            _rthActive = true;
            _wasTracking = false;
            lblStatus.Text = manual ? "云台归位中 → " + _homeAz.ToString("F0") + "°" : "过境结束，自动归位…";
        }

        // ---------- 频率手动覆盖 ----------
        private void LoadFreqOverrides(string ini)
        {
            _freqOverrides.Clear();
            if (!File.Exists(ini)) return;
            string sec = null;
            foreach (var raw in File.ReadAllLines(ini))
            {
                var t = raw.Trim();
                if (t.Length == 0 || t.StartsWith(";") || t.StartsWith("#")) continue;
                if (t.StartsWith("[") && t.EndsWith("]")) { sec = t.Substring(1, t.Length - 2).Trim(); continue; }
                if (sec != "频率覆盖" || !t.Contains("=")) continue;
                var k = t.Substring(0, t.IndexOf('=')).Trim();
                var v = t.Substring(t.IndexOf('=') + 1).Trim();
                var p = v.Split('|');
                if (p.Length >= 2 && double.TryParse(p[0], out var d) && double.TryParse(p[1], out var u))
                    _freqOverrides[k] = (d, u, p.Length >= 3 ? p[2] : "");
            }
        }

        /// <summary>读取自定义中继（peizhi.ini [中继] 段）：键=名称|方向|模式|下行|上行|发射亚音|接收亚音。</summary>
        private void LoadRelays(string ini)
        {
            _relays.Clear();
            if (!File.Exists(ini)) return;
            string sec = null;
            foreach (var raw in File.ReadAllLines(ini))
            {
                var t = raw.Trim();
                if (t.Length == 0 || t.StartsWith(";") || t.StartsWith("#")) continue;
                if (t.StartsWith("[") && t.EndsWith("]")) { sec = t.Substring(1, t.Length - 2).Trim(); continue; }
                if (sec != "中继" || !t.Contains("=")) continue;
                var k = t.Substring(0, t.IndexOf('=')).Trim();
                var v = t.Substring(t.IndexOf('=') + 1).Trim();
                var p = v.Split('|');
                if (p.Length < 2) continue;
                var r = new SatelliteEntry
                {
                    Key = k,
                    Name = p[0].Trim(),
                    Dir = p.Length > 1 ? p[1].Trim() : "",
                    DownMode = p.Length > 2 ? p[2].Trim() : "FM",
                    UpMode = p.Length > 2 ? p[2].Trim() : "FM",
                    DownMHz = p.Length > 3 && double.TryParse(p[3].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0,
                    UpMHz = p.Length > 4 && double.TryParse(p[4].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var u) ? u : 0,
                    Ctcss = p.Length > 5 ? p[5].Trim() : "",
                    RxCtcss = p.Length > 6 ? p[6].Trim() : "",
                    Transponder = "FM",
                    Note = "自定义中继",
                    IsRelay = true
                };
                _relays.Add(r);
            }
        }

        private void OnManualFreqChanged(bool down)
        {
            if (_freqEditLock || _cur == null) return;
            var box = down ? txtDown : txtUp;
            if (!double.TryParse(box.Text.Trim(), out var mhz) || mhz < 0) return;

            if (down) _cur.DownMHz = mhz; else _cur.UpMHz = mhz;
            var keepCtcss = _freqOverrides.TryGetValue(_cur.Key, out var old) ? old.Ctcss : (_cur.Ctcss ?? "");
            _freqOverrides[_cur.Key] = (_cur.DownMHz, _cur.UpMHz, keepCtcss);

            // 手动改频率：复位 CAT 频率/模式/亚音推送缓存，使下次推送强制重写；Split 缓存保留避免误 toggle
            _lastRigFreq = double.NaN;
            _lastRigMode = -1;
            _lastRigTxFreq = double.NaN;
            _lastRigTxMode = -1;
            _lastCtcss = "";
            _lastRxCtcss = "";

            // 输入过程中只刷新派生显示（频差/电台屏），不回写输入框文本，
            // 避免重写文本框打断正在输入的光标、造成字符错位/乱序。
            lblDiff.Text = _cur.UpMHz > 0
                ? string.Format("频差 {0:F3} MHz", _cur.UpMHz - _cur.DownMHz)
                : "仅下行";
            RefreshRigDisplay();

            // 已连接电台：按新频率立即推一次，不必等下一个轮询周期
            PushManualFreqToRadio();
        }

        /// <summary>把当前手动填写的频率立即推给已连接电台（基准频率为 0 时不写空频率）。</summary>
        private void PushManualFreqToRadio()
        {
            if (_radio == null || !_radio.Connected || _cur == null) return;
            bool hasTx = _cur.UpMHz > 0;
            Doppler(_cur.DownMHz, _satVel, _satEl >= 0, out var rxHz, out _);
            double txHz = 0;
            if (hasTx) Doppler(_cur.UpMHz, _satVel, _satEl >= 0, out txHz, out _);
            PushRigToRadio(rxHz, txHz, hasTx);
        }

        /// <summary>频率框失焦：把合法值归一化为 F3 格式；非法输入则还原为已保存值，并落盘配置。</summary>
        private void OnFreqBoxLeave(object sender, EventArgs e)
        {
            if (_cur == null) return;
            NormalizeFreqBox(txtDown, ref _cur.DownMHz);
            NormalizeFreqBox(txtUp, ref _cur.UpMHz);
            SaveConfig();
            // 归一化后值可能变化，复位推送缓存并把新频率推给电台
            _lastRigFreq = double.NaN;
            _lastRigMode = -1;
            _lastRigTxFreq = double.NaN;
            _lastRigTxMode = -1;
            _lastCtcss = "";
            _lastRxCtcss = "";
            RefreshRigDisplay();
            PushManualFreqToRadio();
        }

        private void NormalizeFreqBox(TextBox box, ref double val)
        {
            if (double.TryParse(box.Text.Trim(), out var mhz) && mhz >= 0)
            {
                val = mhz;
                box.Text = val.ToString("F3");
            }
            else
            {
                box.Text = val > 0 ? val.ToString("F3") : "0.000";
            }
        }

        private static double GetIniDouble(string file, string sec, string key, double def)
        {
            if (double.TryParse(GetIniString(file, sec, key, def.ToString()), out var d)) return d;
            return def;
        }

        private static string GetIniString(string file, string sec, string key, string def)
        {
            string currentSection = null;
            foreach (var raw in File.ReadAllLines(file))
            {
                var t = raw.Trim();
                if (t.Length == 0 || t.StartsWith(";") || t.StartsWith("#")) continue;

                if (t.StartsWith("[") && t.EndsWith("]"))
                {
                    currentSection = t.Substring(1, t.Length - 2).Trim();
                    continue;
                }
                if (currentSection != sec) continue;
                if (!t.StartsWith(key + "=")) continue;

                return t.Substring(key.Length + 1).Trim();
            }
            return def;
        }

        // ---------- 卫星参数表（satfreq.ini） ----------
        private void LoadSatFreq()
        {
            var ini = Path.Combine(Application.StartupPath, "satfreq.ini");
            if (!File.Exists(ini))
            {
                MessageBox.Show("缺少 satfreq.ini");
                return;
            }

            _sats.Clear();
            cmbSat.Items.Clear();

            // 发射亚音下拉（仅填充一次）
            if (cmbCtcss.Items.Count == 0)
            {
                cmbCtcss.Items.Add("关闭");
                foreach (var f in CtcssFrequencies) cmbCtcss.Items.Add(f);
            }
            var byKey = new Dictionary<string, SatelliteEntry>(StringComparer.OrdinalIgnoreCase);

            foreach (var raw in File.ReadAllLines(ini))
            {
                var t = raw.Trim();
                if (t.StartsWith(";") || t.StartsWith("#") || t.StartsWith("[") || !t.Contains("=")) continue;

                var key = t.Substring(0, t.IndexOf('=')).Trim();
                var val = t.Substring(t.IndexOf('=') + 1).Trim();

                // 附加频道行：主键#1=标签|下行|上行|...
                var hash = key.IndexOf('#');
                if (hash > 0)
                {
                    var baseKey = key.Substring(0, hash).Trim();
                    if (byKey.TryGetValue(baseKey, out var baseEntry))
                    {
                        var ch = SatelliteEntry.ParseChannel(val);
                        if (ch != null) baseEntry.AltChannels.Add(ch);
                    }
                    continue;
                }

                var entry = SatelliteEntry.Parse(key, val);
                if (entry != null)
                {
                    if (_freqOverrides.TryGetValue(key, out var ov))
                    {
                        entry.DownMHz = ov.Down;
                        entry.UpMHz = ov.Up;
                        entry.Ctcss = ov.Ctcss ?? "";
                    }
                    _sats.Add(entry);
                    byKey[key] = entry;
                    cmbSat.Items.Add(entry);
                }
            }

            // 自定义中继由 _relays 承载（peizhi.ini [中继] 段），不并入卫星表 cmbSat。

            // 刷新 TLE 与过境预报
            _tracker?.LoadTleFile(Path.Combine(Application.StartupPath, "tle.txt"));

            if (cmbSat.Items.Count > 0)
            {
                // 默认选中 ISS-REP（跨段中继）；找不到时回退第一项
                // 默认选中 ISS-REP（跨段中继）；找不到时回退第一项
                int def = 0;
                for (int i = 0; i < cmbSat.Items.Count; i++)
                {
                    if (cmbSat.Items[i] is SatelliteEntry se &&
                        string.Equals(se.Key, "ISSREP", StringComparison.OrdinalIgnoreCase))
                    { def = i; break; }
                }
                cmbSat.SelectedIndex = def;
            }
            else PredictPasses();
            UpdateStatus();
        }

        private void CmbSat_SelectedIndexChanged(object sender, EventArgs e)
        {
            var baseEntry = cmbSat.SelectedItem as SatelliteEntry;
            if (baseEntry == null) return;
            ApplyBaseEntry(baseEntry, null);
        }

        /// <summary>克隆主条目为工作副本并应用指定频道，刷新频道下拉/界面/预报/状态。</summary>
        private void ApplyBaseEntry(SatelliteEntry baseEntry, SatChannel channel)
        {
            // 切换卫星：清空上一颗星残留的历史轨迹，图上只保留当前星轨迹
            _skyTrack.Clear();
            _sky3D?.SetHistory(null);
            _sky3D?.SetPassTrack(null);

            // 克隆一份作为工作条目，频道切换只改工作副本，不污染参数表
            _cur = new SatelliteEntry
            {
                Key = baseEntry.Key,
                Name = baseEntry.Name,
                DownMHz = baseEntry.DownMHz,
                UpMHz = baseEntry.UpMHz,
                DownMode = baseEntry.DownMode,
                UpMode = baseEntry.UpMode,
                Transponder = baseEntry.Transponder,
                Inverting = baseEntry.Inverting,
                Note = baseEntry.Note,
                Ctcss = baseEntry.Ctcss,
                RxCtcss = baseEntry.RxCtcss,
                Dir = baseEntry.Dir,
                AltChannels = baseEntry.AltChannels
            };
            if (channel != null) _cur.ApplyChannel(channel);

            _suppressTransp = true;
            cmbTransp.Items.Clear();
            foreach (var ch in _cur.AllChannels()) cmbTransp.Items.Add(ch);
            int idx = 0;
            if (channel != null) idx = Math.Max(0, _cur.AllChannels().IndexOf(channel));
            cmbTransp.SelectedIndex = idx;
            _suppressTransp = false;

            ApplyChannelToUi();
            PredictPasses();
            UpdateStatus();
            RefreshSatName();
        }

        /// <summary>打开分组选星面板（二级弹窗），确认后回填工作副本。</summary>
        private void OpenSatPicker()
        {
            try
            {
                if (_pickerDlg != null && !_pickerDlg.IsDisposed)
                {
                    if (!_pickerDlg.Visible) _pickerDlg.ShowDialog(this);
                    return;
                }
                var entries = SatListModel.Build(_sats, _relays);
                _pickerDlg = new SatellitePickerForm(entries, _relays, _cur, _skin ?? Themes.DarkSkin());
                _pickerDlg.RelaysChanged += SaveConfig;
                _pickerDlg.Picked += ApplyPicked;
                _pickerDlg.ShowDialog(this);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.ToString(), "选星面板打开失败");
            }
        }

        private void ApplyPicked(SatListEntry sel)
        {
            var baseEntry = _sats.FirstOrDefault(x => string.Equals(x.Key, sel.Key, StringComparison.OrdinalIgnoreCase))
                         ?? _relays.FirstOrDefault(x => string.Equals(x.Key, sel.Key, StringComparison.OrdinalIgnoreCase));
            if (baseEntry == null) return;
            ApplyBaseEntry(baseEntry, sel.Channel);
        }

        private void RefreshSatName()
        {
            if (lblSatName != null) lblSatName.Text = _cur != null && !string.IsNullOrEmpty(_cur.Name) ? _cur.Name : "未选择";
        }

        private void EnsureSatPickerControls()
        {
            var skin = _skin ?? Themes.DarkSkin();
            if (lblSatName == null)
            {
                lblSatName = new System.Windows.Forms.TextBox
                {
                    Name = "txtSatName",
                    ReadOnly = true, BackColor = skin.InputBg, ForeColor = skin.InputText,
                    BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle,
                    TextAlign = HorizontalAlignment.Left, AutoSize = false, Cursor = Cursors.Default,
                    Text = "未选择"
                };
                grpSat.Controls.Add(lblSatName);
            }
            if (btnPickSat == null)
            {
                btnPickSat = new Button
                {
                    Name = "btnPickSat",
                    Text = "选星", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(56, 130, 220),
                    ForeColor = Color.White, UseVisualStyleBackColor = false, Height = 19,
                    Padding = new Padding(0, 0, 0, 0), Margin = new Padding(0),
                    Font = new Font("Microsoft YaHei UI", 9F)
                };
                btnPickSat.FlatAppearance.BorderColor = skin.CardBorder;
                btnPickSat.Click += (s, e) => OpenSatPicker();
                grpSat.Controls.Add(btnPickSat);
            }
            RefreshSatName();
        }

        private void CmbTransp_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_suppressTransp || _cur == null) return;
            var ch = cmbTransp.SelectedItem as SatChannel;
            if (ch == null) return;
            _cur.ApplyChannel(ch);
            ApplyChannelToUi();
            UpdateStatus();
        }

        private void CmbCtcss_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_suppressTransp || _cur == null) return;
            var sel = cmbCtcss.SelectedItem as string;
            _cur.Ctcss = string.IsNullOrEmpty(sel) || sel == "关闭" ? "" : sel;
            _lastCtcss = "";
            _lastRxCtcss = ""; // 触发下次推送把亚音变化写入电台
            // 亚音随频率覆盖一并持久化到配置
            _freqOverrides[_cur.Key] = (_cur.DownMHz, _cur.UpMHz, _cur.Ctcss ?? "");
            SaveConfig();
            _suppressTransp = true;
            lblNote.Text = _cur.Note +
                (string.IsNullOrEmpty(_cur.Ctcss) ? "" : $"　发射亚音 CTCSS {_cur.Ctcss} Hz");
            _suppressTransp = false;
        }

        /// <summary>把当前选中频道的频率/模式/备注刷新到卫星参数界面。</summary>
        private void ApplyChannelToUi()
        {
            if (_cur == null) return;
            _freqEditLock = true;
            txtDown.Text = _cur.DownMHz.ToString("F3");
            bool isCustom = _cur.IsRelay;
            txtUp.Text = _cur.UpMHz > 0 ? _cur.UpMHz.ToString("F3") : (isCustom ? "0.000" : "—（仅下行）");
            lblMode.Text = string.Format("{0}/{1}{2}",
                _cur.DownMode, _cur.UpMode, _cur.Inverting ? " · 倒相" : "");
            lblDiff.Text = _cur.UpMHz > 0
                ? string.Format("频差 {0:F3} MHz", _cur.UpMHz - _cur.DownMHz)
                : "仅下行";
            lblNote.Text = _cur.Note +
                (string.IsNullOrEmpty(_cur.Ctcss) ? "" : $"　发射亚音 CTCSS {_cur.Ctcss} Hz");
            _suppressTransp = true;
            cmbCtcss.SelectedItem = string.IsNullOrEmpty(_cur.Ctcss) ? "关闭" : _cur.Ctcss;
            _suppressTransp = false;
            _freqEditLock = false;

            // 切换卫星/频道：复位 CAT 写频率/模式/亚音缓存，使电台立即跟随；Split 状态缓存保留避免误 toggle
            _lastRigFreq = double.NaN;
            _lastRigMode = -1;
            _lastRigTxFreq = double.NaN;
            _lastRigTxMode = -1;
            _lastCtcss = "";
            _lastRxCtcss = "";
            RefreshRigDisplay();

            // 已连接电台时切换后立即把频率推给电台，不必等下一个轮询周期（地平线下按基准频率）
            if (_radio != null && _radio.Connected)
            {
                bool hasTx = _cur.UpMHz > 0;
                Doppler(_cur.DownMHz, _satVel, _satEl >= 0, out var rxHz, out _);
                double txHz = 0;
                if (hasTx) Doppler(_cur.UpMHz, _satVel, _satEl >= 0, out txHz, out _);
                PushRigToRadio(rxHz, txHz, hasTx);
            }
        }

        /// <summary>
        /// 计算某转发器频率的多普勒修正。仅当卫星在地平线以上（仰角 ≥ 0）才施加频移；
        /// 低于地平线时 fd=0，按基准频率显示与下发，避免地线下电台频率乱飘。
        /// </summary>
        private void Doppler(double baseMHz, double rangeRateMps, bool above, out double correctedHz, out double fdHz)
        {
            fdHz = above ? baseMHz * 1e6 * (-rangeRateMps / LightSpeed) : 0.0;
            correctedHz = baseMHz * 1e6 + fdHz;
        }

        /// <summary>回填电台 RX/TX 频率显示（地平线上含多普勒修正，地平线下按基准频率）。</summary>
        private void RefreshRigDisplay()
        {
            if (_cur == null) return;
            bool above = _satEl >= 0;

            Doppler(_cur.DownMHz, _satVel, above, out var rxHz, out _fdDownHz);
            txtRigRx.Text = (rxHz / 1e6).ToString("F4");

            double txHz = 0;
            if (_cur.UpMHz > 0)
            {
                Doppler(_cur.UpMHz, _satVel, above, out txHz, out _fdUpHz);
                txtRigTx.Text = (txHz / 1e6).ToString("F4");
            }
            else
            {
                txtRigTx.Text = "—（仅下行）";
            }

            PushScreenCache(rxHz, txHz, _cur.UpMHz > 0, true);
            UpdateDopplerLabel();
        }

        /// <summary>刷新电台屏随动缓存并触发重绘。已连接电台时频率/模式跟随电台实际回传；forceMode=true 立即回读模式（切星/连接后）。</summary>
        private void PushScreenCache(double rxHz, double txHz, bool hasTx, bool forceMode = false)
        {
            bool online = _radio != null && _radio.Connected;
            if (online)
            {
                // 复刻屏读数跟随电台实际频率；按 5 帧降频回读，失败保留软件推算值
                _freqPollTick++;
                bool poll = forceMode || _freqPollTick % 5 == 0;
                if (poll)
                {
                    var rxF = _radio.ReadFrequency();
                    if (rxF.HasValue)
                    {
                        // 跨段错位帧防护：发射窗口串口忙，03 可能串到 B 槽帧；回读值与当前下行推算值
                        // 相差过大（>60MHz，跨段卫星 A/B 差几百 MHz）时判为错位帧，沿用软件推算值，避免复刻屏 A 行短暂跳到 B。
                        if (double.IsNaN(rxHz) || Math.Abs(rxF.Value - rxHz) < 60e6)
                            rxHz = rxF.Value;
                    }
                    // VFO-B 为软件主动推送，不在周期轮询里回读：CI-V 读写 B 必须先切到 B 再切回 A，
                    // 周期回读会让真机屏幕在 A/B 间反复跳；B 侧读数沿用推送值。
                }
            }
            _scrRxHz = rxHz;
            _scrTxHz = txHz;
            _scrHasTx = hasTx;
            _scrCtcssOn = !string.IsNullOrEmpty((_cur?.Ctcss ?? "").Trim());
            RefreshScreenModes(forceMode);
            RefreshRigAudioBmp();
            _pnlRigScreen?.Invalidate();
        }

        /// <summary>电台屏频谱/瀑布由本地模拟源驱动；外部 RX-SSTV 本体在二级窗，不再回传位图。</summary>
        private void RefreshRigAudioBmp()
        {
        }

        private const int SimW = 256, SimSpecH = 16, SimWaterH = 24;

        /// <summary>生成本地模拟动态频谱与瀑布（待机无声卡信号时演示用；真机接声卡后可切回引擎位图）。</summary>
        private void UpdateSimAudioBmp()
        {
            // 两个峰位随机游走，幅度每帧抖动
            _simPeak1 += (_simRng.NextDouble() - 0.5) * 0.035;
            _simPeak2 += (_simRng.NextDouble() - 0.5) * 0.035;
            _simPeak1 = Math.Clamp(_simPeak1, 0.06, 0.94);
            _simPeak2 = Math.Clamp(_simPeak2, 0.06, 0.94);
            double a1 = 0.55 + _simRng.NextDouble() * 0.4;
            double a2 = 0.35 + _simRng.NextDouble() * 0.35;

            var energy = new double[SimW];
            for (int x = 0; x < SimW; x++)
            {
                double u = (double)x / SimW;
                double g1 = a1 * Math.Exp(-Math.Pow((u - _simPeak1) / 0.055, 2));
                double g2 = a2 * Math.Exp(-Math.Pow((u - _simPeak2) / 0.075, 2));
                double noise = 0.08 + _simRng.NextDouble() * 0.12;
                energy[x] = Math.Clamp(g1 + g2 + noise, 0, 1);
            }

            // 瀑布缓冲整体下移一行，顶部推入本帧能量行
            if (_simWater == null)
            {
                _simWater = new Bitmap(SimW, SimWaterH);
                using (var g0 = Graphics.FromImage(_simWater))
                    g0.Clear(Color.FromArgb(0, 0, 48));
            }
            using (var gw = Graphics.FromImage(_simWater))
            {
                gw.DrawImage(_simWater, 0, 1, SimW, SimWaterH - 1);
            }
            for (int x = 0; x < SimW; x++)
                _simWater.SetPixel(x, 0, WaterColor(energy[x]));

            // 频谱：本帧柱峰
            _simSpec?.Dispose();
            _simSpec = new Bitmap(SimW, SimSpecH);
            using (var gs = Graphics.FromImage(_simSpec))
            {
                gs.Clear(Color.FromArgb(30, 48, 96));
                using var lowBrush = new SolidBrush(Color.FromArgb(150, 190, 240));
                using var hiBrush = new SolidBrush(Color.FromArgb(235, 240, 250));
                for (int x = 0; x < SimW; x++)
                {
                    int top = SimSpecH - (int)(energy[x] * (SimSpecH - 2)) - 1;
                    gs.FillRectangle(energy[x] > 0.7 ? hiBrush : lowBrush, x, top, 1, SimSpecH - top);
                }
            }
        }

        private static Color WaterColor(double e)
        {
            if (e < 0.18) return Color.FromArgb(0, 0, 48);
            if (e < 0.38) return Color.FromArgb(0, 70, 210);
            if (e < 0.60) return Color.FromArgb(0, 190, 120);
            if (e < 0.80) return Color.FromArgb(230, 215, 60);
            return Color.FromArgb(230, 80, 60);
        }

        /// <summary>
        /// 刷新屏上模式：已连接电台则回读 MAIN/B 实际模式，失败或未连接回退卫星预设；
        /// B 模式回读经 SV 交换，按 5 秒降频以减少 MAIN 来回切换。
        /// </summary>
        private void RefreshScreenModes(bool force = false)
        {
            if (_cur == null) { _scrModeRx = ""; _scrModeTx = ""; return; }
            bool online = _radio != null && _radio.Connected;
            if (!online)
            {
                _scrModeRx = _cur.DownMode ?? "";
                _scrModeTx = _cur.UpMode ?? "";
                return;
            }
            _modePollTick++;
            if (!force && _modePollTick % 5 != 0) return; // 保留上一次回读结果
            try
            {
                var mr = _radio.ReadMode();
                _scrModeRx = !string.IsNullOrEmpty(mr) ? mr : (_cur.DownMode ?? "");
                // B 侧模式由软件推送，不周期切 VFO 回读（避免真机 A/B 闪烁）；沿用频道上行模式预设
                _scrModeTx = _cur.UpMode ?? "";
            }
            catch { /* 回读异常保留预设/上次结果 */ }
        }

        /// <summary>在卫星参数页实时刷新多普勒频移（Hz）读数。</summary>
        private void UpdateDopplerLabel()
        {
            if (_cur == null || lblDoppler == null) return;
            if (_satEl < 0)
            {
                lblDoppler.Text = "多普勒 0 Hz（地平线下）";
                return;
            }
            var sign = _fdDownHz >= 0 ? "+" : "";
            lblDoppler.Text = string.Format("多普勒 {0}{1:F0} Hz", sign, _fdDownHz);
        }

        // ---------- 过境预报 ----------
        private void PredictPasses()
        {
            _dgPass.Rows.Clear();
            if (_cur == null || _tracker == null) return;

            var passes = _tracker.PredictPasses(_cur.Name, DateTime.UtcNow, _minEl, 48);
            _passesCache = passes;
            if (_selPassIdx >= passes.Count) { _selPassIdx = -1; _selPassText = ""; }
            if (passes.Count == 0)
            {
                _selPassIdx = -1;
                _selPassText = "";
                _dgPass.Rows.Add("—", "—", "—", "—",
                    _tracker.HasTle(_cur.Name) ? "无过境" : "无 TLE");
            }
            else
            {
                foreach (var p in passes)
                {
                    _dgPass.Rows.Add(
                        p.RiseUtc.ToLocalTime().ToString("HH:mm"),
                        p.RiseAz.ToString("F1") + "°",
                        p.MaxEl.ToString("F1") + "°",
                        p.SetUtc.ToLocalTime().ToString("HH:mm"),
                        p.DurationMin.ToString("F1") + "分");
                }
                // 首行（最近过境）绿色高亮条
                if (_dgPass.Rows.Count > 0)
                    _dgPass.Rows[0].DefaultCellStyle.BackColor = Color.FromArgb(46, 110, 72);
            }

            // 3D 视图：本次过境完整轨迹弧
            _sky3D?.SetPassTrack(_tracker.PredictPassTrack(_cur.Name, DateTime.UtcNow, _minEl, 48));
        }

        // ---------- 串口（PELCO-D 云台） ----------
        private void OpenSerial()
        {
            if (_portOpen)
            {
                CloseSerial();
                return;
            }

            RefreshPortList();
            if (cmbPort.SelectedItem == null)
            {
                MessageBox.Show("请先选择串口");
                return;
            }
            if (cmbBaud.SelectedItem == null)
            {
                MessageBox.Show("请先选择波特率");
                return;
            }

            try
            {
                _serialPort = cmbPort.SelectedItem.ToString();
                _serialBaud = int.Parse(cmbBaud.SelectedItem.ToString());
                var ports = string.Join(",", SerialPort.GetPortNames());
                LogGimbal("打开串口 " + _serialPort + " @" + _serialBaud + " 8N1 地址=" + _pelcoAddr + " 系统端口:[" + ports + "]");
                // 先释放可能残留的旧端口对象，避免占用
                try { _serial?.Dispose(); } catch { }
                // PELCO-D 标准帧格式：8 数据位、无校验、1 停止位
                _serial = new SerialPort(_serialPort, _serialBaud, Parity.None, 8, StopBits.One)
                {
                    Handshake = Handshake.None,
                    ReadTimeout = 300,
                    WriteTimeout = 300,
                    DtrEnable = true,
                    RtsEnable = true
                };
                _serial.ErrorReceived += (s, e) =>
                    ReportSerial("串口错误事件：" + e.EventType);
                _serial.Open();
                _portOpen = true;
                // 以已知归位方位/仰角作为开环推算起点（本机无可靠回传）
                _fbAz = double.NaN; _fbEl = double.NaN;
                _antAz = Norm360(_homeAz); _antEl = _homeEl;
                _lastTrackTime = DateTime.MinValue;
                btnOpen.Text = "关闭串口";
                SetActive(btnOpen, true);
                SaveConfig();
                lblStatus.Text = "串口 " + _serialPort + " @ " + _serialBaud + " 已打开（地址 " + _pelcoAddr + "）";
            }
            catch (Exception ex)
            {
                _portOpen = false;
                SetActive(btnOpen, false);
                LogGimbal("串口打开失败：" + ex.Message);
                lblStatus.Text = "串口打开失败：" + ex.Message;
            }
            RefreshStateButtons();
        }

        private void CloseSerial()
        {
            LogGimbal("关闭串口");
            StopManualHold();
            try { if (_serial != null && _serial.IsOpen) _serial.Close(); } catch (Exception ex) { SatControl.Log.Warn("[gimbal] 关闭串口异常：" + ex.Message); }
            try { _serial?.Dispose(); } catch (Exception ex) { SatControl.Log.Warn("[gimbal] 释放串口异常：" + ex.Message); }
            _serial = null;
            _portOpen = false;
            _tgtValid = false;
            try { _calibTimer?.Stop(); } catch { }
            _calibRunning = false;
            btnOpen.Text = "打开串口";
            SetActive(btnOpen, false);
            RefreshStateButtons();
        }

        private bool EnsurePort()
        {
            if (_portOpen && _serial != null && _serial.IsOpen) return true;
            return false;
        }

        private void WriteBytesPelco(byte[] data)
        {
            if (!EnsurePort())
            {
                LogGimbal("指令未发送：串口未就绪 帧=" + PelcoHex(data));
                return;
            }
            try
            {
                _serial.Write(data, 0, data.Length);
                _serial.BaseStream.Flush();
                LogGimbal("发送 " + PelcoHex(data));
            }
            catch (Exception ex)
            {
                // 自动随动中高频发送，异常只记录到状态栏，不弹窗打断
                ReportSerial("串口发送失败：" + ex.Message);
                LogGimbal("发送异常：" + ex.Message + " 帧=" + PelcoHex(data));
                try { _serial?.Close(); } catch { }
                _portOpen = false;
                btnOpen.Text = "打开串口";
                SetActive(btnOpen, false);
            }
        }

        private void ReportSerial(string msg)
        {
            if (lblStatus == null || lblStatus.IsDisposed) return;
            try { lblStatus.BeginInvoke((Action)(() => lblStatus.Text = msg)); } catch { }
        }

        /// <summary>云台指令诊断日志（写入 %TEMP%\SatControl_gimbal.log），用于核对指令是否真的发出。</summary>
        private static void LogGimbal(string msg)
        {
            try
            {
                var p = Path.Combine(Path.GetTempPath(), "SatControl_gimbal.log");
                File.AppendAllText(p, DateTime.Now.ToString("HH:mm:ss.fff") + "  " + msg + Environment.NewLine);
            }
            catch { }
        }

        private static string PelcoHex(byte[] d) => d == null ? "" : BitConverter.ToString(d).Replace("-", " ");

        /// <summary>电台 CAT 诊断日志（写入 %TEMP%\SatControl_radio.log），核对 A/B 侧写入决策。</summary>
        private static void LogRadio(string msg)
        {
            try
            {
                var p = Path.Combine(Path.GetTempPath(), "SatControl_radio.log");
                File.AppendAllText(p, DateTime.Now.ToString("HH:mm:ss.fff") + "  " + msg + Environment.NewLine);
            }
            catch { }
        }

        private static string PelcoDirText(byte panDir, byte tiltDir)
        {
            byte d = (byte)(panDir | tiltDir);
            string s = "";
            if ((d & PelcoD.PanLeft) != 0) s += "左";
            if ((d & PelcoD.PanRight) != 0) s += "右";
            if ((d & PelcoD.TiltUp) != 0) s += "上";
            if ((d & PelcoD.TiltDown) != 0) s += "下";
            return s.Length == 0 ? "停" : s;
        }

        private void ManualMove(byte pelcoDir)
        {
            LogGimbal("手动点动 方向=" + PelcoDirText(0, pelcoDir) + " 速度=32");
            WriteBytesPelco(PelcoD.Move(_pelcoAddr, pelcoDir));
        }

        /// <summary>方向盘按住：启动持续转动，定时器每 150ms 重复发同一方向帧。</summary>
        private void StartManualHold(byte dir)
        {
            if (!EnsurePort()) { ManualMove(dir); return; }
            _manualDir = dir;
            _manualHolding = true;
            WriteBytesPelco(PelcoD.Move(_pelcoAddr, dir));
            if (_manualHoldTimer == null)
            {
                _manualHoldTimer = new System.Windows.Forms.Timer { Interval = 150 };
                _manualHoldTimer.Tick += (s, e) =>
                {
                    if (_manualHolding) WriteBytesPelco(PelcoD.Move(_pelcoAddr, _manualDir));
                };
            }
            _manualHoldTimer.Start();
        }

        /// <summary>松手/移出：停止持续转动并补发停止帧。</summary>
        private void StopManualHold()
        {
            if (!_manualHolding) return;
            _manualHolding = false;
            try { _manualHoldTimer?.Stop(); } catch { }
            if (EnsurePort()) SendStop();
        }

        private void SendStop()
        {
            WriteBytesPelco(PelcoD.Stop(_pelcoAddr));
        }

        /// <summary>
        /// PELCO-D 随动：优先采用云台位置回传（闭环），无回传时回退到开环推算指向。
        /// 水平在双限位可动弧内双向选向、避开盲区；盲区目标停最近限位。返回 true 表示已进入死区（到达目标）。
        /// </summary>
        private bool PelcoTrack(double targetAz, double targetEl)
        {
            const double deadAz = 3.0, deadEl = 2.0;
            bool serialOpen = EnsurePort();

            // 未接云台串口：界面指向直接跟随目标（模拟过境演示用）。
            if (!serialOpen)
            {
                _antAz = Norm360(targetAz);
                _antEl = Math.Max(0, Math.Min(90, targetEl));
                _tgtAz = targetAz; _tgtEl = targetEl; _tgtValid = true;
                return true;
            }

            // 闭环回传有效用回传值，否则用开环估算值（方位统一到 [0,360)）
            double actualAz = double.IsNaN(_fbAz) ? _antAz : Norm360(_fbAz);
            double actualEl = double.IsNaN(_fbEl) ? _antEl : _fbEl;
            double tgt = Norm360(targetAz);
            var elErr = targetEl - actualEl;

            byte panDir = 0, tiltDir = 0;
            if (elErr > deadEl) tiltDir = PelcoD.TiltUp;
            else if (elErr < -deadEl) tiltDir = PelcoD.TiltDown;

            // 水平目标：若落在盲区，改以最近限位边界作为目标（靠到限位停住，不往里顶）
            double horizTgt = tgt;
            if (InBlind(tgt))
            {
                BlindLimits(out var lo, out var hi);
                horizTgt = Math.Abs(actualAz - lo) <= Math.Abs(actualAz - hi) ? lo : hi;
            }

            double cw = Norm360(horizTgt - actualAz);           // 顺时针需转角度 [0,360)
            double panDist = Math.Min(cw, 360.0 - cw);          // 最短水平角差

            if (panDist <= deadAz)
            {
                panDir = 0;
            }
            else
            {
                // 双向选向：优先选不穿过盲区的路径，同侧短路径优先
                bool cwOk = !CwCrossesBlind(actualAz, horizTgt);   // 顺时针路径不穿盲区
                bool ccwOk = !CwCrossesBlind(horizTgt, actualAz); // 逆时针路径不穿盲区
                if (cwOk && (!ccwOk || cw <= 360.0 - cw)) panDir = PelcoD.PanRight;
                else if (ccwOk) panDir = PelcoD.PanLeft;
                else panDir = 0;
            }

            if (panDir == 0 && tiltDir == 0)
            {
                SendStop();
                _lastTrackTime = DateTime.MinValue;
                // 连续两拍都在死区才判定到达，过滤开环单拍抖动导致的提前停转
                if (++_arriveHold >= 2) { _arriveHold = 0; return true; }
                return false;
            }
            _arriveHold = 0;

            // 比例变速：按到目标的最短角差取档，接近目标降到最低速度，避免过冲抖动
            byte panSpd = SpeedForError(panDist, _panSpeed);
            byte tiltSpd = SpeedForError(Math.Abs(elErr), _tiltSpeed);
            LogGimbal(string.Format("随动 目标AZ {0:F1} EL {1:F1} | 实际AZ {2:F1} EL {3:F1} | 顺转 {4:F1}° ΔEL {5:F1} | 方向 {6} 速度 p{7} t{8}",
                targetAz, targetEl, actualAz, actualEl, cw, elErr, PelcoDirText(panDir, tiltDir), panSpd, tiltSpd));
            WriteBytesPelco(PelcoD.MoveCombine(_pelcoAddr, panDir, tiltDir, panSpd, tiltSpd));

            // 开环时间积分：按当前档位查表取实测角速度，低档非线性不再线性折算
            double dt = LastTrackDeltaSeconds();
            double dAz = 0, dEl = 0, op = 0, ot = 0;
            if (double.IsNaN(_fbAz))
            {
                op = OmegaPan(panSpd);
                if (panDir == PelcoD.PanRight) dAz = op * dt;
                else if (panDir == PelcoD.PanLeft) dAz = -op * dt;
                _antAz = Norm360(_antAz + dAz);
                // 限位钳制：开环推算若漂进盲区，拉回最近限位边界，避免越过机械限位
                if (InBlind(_antAz))
                {
                    BlindLimits(out var blo, out var bhi);
                    _antAz = Math.Abs(_antAz - blo) <= Math.Abs(_antAz - bhi) ? blo : bhi;
                }
            }
            if (double.IsNaN(_fbEl))
            {
                ot = OmegaTilt(tiltSpd);
                if (tiltDir == PelcoD.TiltUp) dEl = ot * dt;
                else if (tiltDir == PelcoD.TiltDown) dEl = -ot * dt;
                _antEl = Math.Max(0, Math.Min(90, _antEl + dEl));
            }
            _tgtAz = targetAz; _tgtEl = targetEl; _tgtValid = true;
            return false;
        }

        /// <summary>把角度误差映射为 Pelco-D 速度字节：最低 8 段，误差 40° 以上满速。</summary>
        private static byte SpeedForError(double err, int maxLevel)
        {
            const int minLevel = 8;
            if (maxLevel <= minLevel) return (byte)Math.Max(1, maxLevel);
            double ratio = err / 40.0;
            if (ratio > 1) ratio = 1;
            ratio = Math.Pow(ratio, 0.7);   // 低速段保留推力，高速段平缓，减少逼近目标时的全速过冲
            int sp = (int)Math.Round(minLevel + ratio * (maxLevel - minLevel));
            return (byte)Math.Max(minLevel, Math.Min(maxLevel, sp));
        }

        /// <summary>距上次随动的秒数（限幅，避免停顿后一次积分过大）。</summary>
        private double LastTrackDeltaSeconds()
        {
            var now = DateTime.UtcNow;
            double dt = _lastTrackTime == DateTime.MinValue ? 0.25 : (now - _lastTrackTime).TotalSeconds;
            _lastTrackTime = now;
            // 连续追踪按真实间隔积分；极端卡顿拍封顶 0.5s，避免单拍推算过猛
            if (dt > 0.5) dt = 0.5;
            if (dt <= 0) dt = 0.01;
            return dt;
        }

        /// <summary>云台快速随动环：按主循环给出的目标方位/仰角驱动。</summary>
        private void GimbalTimer_Tick(object sender, EventArgs e)
        {
            // 测速标定期间随动环完全让位：不插停止帧、不驱动，避免打断标定转动
            if (_calibRunning) return;
            if (!_tgtValid)
            {
                // 手动按住转动期间不被随动环补发停止帧打断
                if (EnsurePort() && !_manualHolding) SendStop();
                return;
            }
            // 双向避盲区随动；到达判定由 PelcoTrack 内部连续确认
            _gimbalArrived = PelcoTrack(_tgtAz, _tgtEl);
        }

        /// <summary>向云台查询并解析当前方位/仰角回传（闭环位置反馈）。</summary>
        private void PollPelcoPosition()
        {
            if (!EnsurePort()) return;
            try
            {
                _serial.Write(PelcoD.QueryPan(_pelcoAddr), 0, 7);
                _serial.Write(PelcoD.QueryTilt(_pelcoAddr), 0, 7);
                System.Threading.Thread.Sleep(60);
                int avail = _serial.BytesToRead;
                if (avail <= 0)
                {
                    // 节流：每 10 次查询记一次无回传，避免日志爆量
                    if (++_noFbPoll % 10 == 0) LogGimbal("位置查询 无回传字节");
                    return;
                }
                var buf = new byte[avail];
                _serial.Read(buf, 0, avail);
                LogGimbal("位置查询 接收 " + avail + " 字节: " + PelcoHex(buf));

                // 扫描缓冲区里所有 0xFF 起始帧；逐帧校验和通过即解析（避免偏移漏帧）
                bool parsed = false;
                for (int i = 0; i <= buf.Length - 7; i++)
                {
                    if (buf[i] != PelcoD.Synch) continue;
                    byte sum = 0;
                    for (int k = i + 1; k <= i + 5; k++) sum += buf[k];
                    if (sum != buf[i + 6]) continue;
                    byte cmd = buf[i + 3];
                    int value = buf[i + 4] * 256 + buf[i + 5];
                    if (cmd == PelcoD.CmdQueryPan) { _fbAz = Norm360(PelcoD.PanToDeg(value)); parsed = true; }
                    else if (cmd == PelcoD.CmdQueryTilt) { _fbEl = PelcoD.TiltToDeg(value); parsed = true; }
                }
                if (!parsed) LogGimbal("位置回传 未解析到有效帧");
            }
            catch (Exception ex)
            {
                ReportSerial("位置回传读取失败：" + ex.Message);
            }
        }

        /// <summary>方位角归一到 [0,360)。</summary>
        private static double Norm360(double az)
        {
            var a = az % 360.0;
            if (a < 0) a += 360.0;
            return a;
        }

        /// <summary>最短方位角差：正=目标在顺时针(Right)方向，负=逆时针(Left)，范围 (-180,180]。</summary>
        private static double AzError(double targetAz, double actualAz)
        {
            double e = Norm360(targetAz) - Norm360(actualAz);
            if (e > 180) e -= 360;
            if (e < -180) e += 360;
            return e;
        }

        /// <summary>水平两限位方位（归一排序）：限位A=归位方位，限位B=ini 配置；两限位之间的小弧为盲区。</summary>
        private void BlindLimits(out double lo, out double hi)
        {
            double a = Norm360(_homeAz), b = Norm360(_limAzB);
            lo = Math.Min(a, b); hi = Math.Max(a, b);
        }

        /// <summary>是否落在两限位之间的盲区开区间内。</summary>
        private bool InBlind(double az)
        {
            BlindLimits(out var lo, out var hi);
            double x = Norm360(az);
            return x > lo && x < hi;
        }

        /// <summary>顺时针 a→t 的路径是否穿过盲区（以盲区中点判定）。</summary>
        private bool CwCrossesBlind(double a, double t)
        {
            BlindLimits(out var lo, out var hi);
            double mid = (lo + hi) / 2.0;
            double cw = Norm360(t - a);
            double cwMid = Norm360(mid - a);
            return cw > 0.01 && cwMid <= cw;
        }

        // ---------- 内置电台 CAT 直控（后台打开串口，避免卡住界面） ----------
        private void ConnectRadio()
        {
            // 已连接时点击即断开，按钮文案由 RefreshStateButtons 同步
            if (_radio != null && _radio.Connected) { DropRadio(null); return; }
            if (_radioBusy) { MessageBox.Show("电台正在连接中，请稍候…"); return; }
            DropRadio(null);
            _radioBusy = true;
            _radioStatus = "正在连接电台…";
            UpdateRadioStatus();

            string port = _radioPort; int baud = _radioBaud;
            Task.Run(() =>
            {
                var cat = new RadioCat();
                bool ok = cat.Connect(port, baud, _radioProto);
                string status;
                if (!ok)
                {
                    status = "电台连接失败：" + cat.LastError;
                }
                else
                {
                    // 回读一次频率，判断电台是否真正应答（区别于串口被占用/波特率不符）
                    double? hz = cat.ReadFrequency();
                    if (hz.HasValue)
                    {
                        status = $"电台已连接 {port}@{baud}";
                    }
                    else
                    {
                        // 串口能开但电台不应答：不能当成"已连"，否则后面 PTT/发射全是空动作
                        ok = false;
                        status = $"电台未应答 {port}@{baud}（FT-991A 用 COM4/38400/Yaesu；IC-705 用 COM9/19200/Icom）";
                    }
                }

                _ = BeginInvoke((Action)(() =>
                {
                    if (ok) _radio = cat; else cat.Dispose();
                    _radioStatus = status;
                    _radioBusy = false;
                    UpdateRadioStatus();
                    // 连接成功后立即把当前频道推给电台，不必等下个轮询周期
                    if (_radio != null && _cur != null)
                    {
                        _lastRigFreq = double.NaN;
                        _lastRigMode = -1;
                        _lastRigTxFreq = double.NaN;
                        _lastRigTxMode = -1;
                        _lastSplitOn = false;
                        _lastCtcss = "";
            _lastRxCtcss = "";
                        bool hasTx = _cur.UpMHz > 0;
                        Doppler(_cur.DownMHz, _satVel, _satEl >= 0, out var rxHz, out _);
                        double txHz = 0;
                        if (hasTx) Doppler(_cur.UpMHz, _satVel, _satEl >= 0, out txHz, out _);
                        PushRigToRadio(rxHz, txHz, hasTx);
                        PushScreenCache(rxHz, txHz, hasTx, true);
                    }
                    RefreshStateButtons();
                }));
            });
        }

        private void RefreshRadioStatus()
        {
            if (_radio == null) return;
            try
            {
                _radioStatus = _radio.Connected
                    ? $"电台已连接 {_radio.Port}@{_radio.Baud}"
                    : "电台已断开";
            }
            catch (Exception ex)
            {
                DropRadio("电台状态读取失败：" + ex.Message);
            }
        }

        /// <summary>断开电台，回到未连接状态，允许重新连接。</summary>
        private void DropRadio(string reason)
        {
            try { _radio?.Disconnect(); _radio = null; } catch { }
            _lastRigFreq = double.NaN;
            _lastRigMode = -1;
            _lastRigTxFreq = double.NaN;
            _lastRigTxMode = -1;
            _lastSplitOn = false;
            _lastCtcss = "";
            _lastRxCtcss = "";
            _radioStatus = string.IsNullOrEmpty(reason) ? "未连接" : reason;
            RefreshScreenModes(true);
            _pnlRigScreen?.Invalidate();
            UpdateRadioStatus();
            SafeInvoke(() => RefreshStateButtons());
        }

        private void SafeInvoke(Action action)
        {
            if (IsDisposed) return;
            if (InvokeRequired) BeginInvoke(action); else action();
        }

        /// <summary>状态型按钮高亮：激活时蓝底白字，未激活恢复默认。</summary>
        private static void SetActive(Button btn, bool active)
        {
            if (btn == null) return;
            btn.FlatStyle = FlatStyle.Flat;
            var skin = _skin;
            if (active)
            {
                btn.BackColor = skin != null ? skin.Accent : Color.FromArgb(37, 99, 235);
                btn.ForeColor = Color.White;
                btn.FlatAppearance.BorderColor = skin != null ? skin.CardBorder : SystemColors.ControlDark;
            }
            else
            {
                btn.BackColor = skin != null ? skin.ButtonBg : SystemColors.Control;
                btn.ForeColor = skin != null ? skin.ButtonText : SystemColors.ControlText;
                btn.FlatAppearance.BorderColor = skin != null ? skin.CardBorder : SystemColors.ControlDark;
            }
        }

        private void UpdateRadioStatus()
        {
            if (lblStatus == null || lblStatus.IsDisposed) return;
            var fb = double.IsNaN(_fbAz)
                ? ""
                : string.Format("回传 AZ {0:F0}°/EL {1:F0}°", _fbAz, _fbEl);
            // 电台连接状态仅用于按钮高亮；云台/视频状态不在本卡显示
            bool rigOn = _radio != null && _radio.Connected;
            // 单行显示：回传角度并入 SGP4 同行，不再预留第二行空行
            var tail = "";
            if (!string.IsNullOrEmpty(_newerVersion)) tail += "　新版 " + _newerVersion;
            lblStatus.Text = _lastOrbitStatus + (string.IsNullOrEmpty(fb) ? "" : "  " + fb) + tail;
            UpdateTleAgeLabel();
            if (btnBind != null) SetActive(btnBind, rigOn);
        }

        /// <summary>
        /// 把当前频道推给电台：VFO-A 收下行频率/模式，VFO-B 发上行频率/模式；
        /// 有上行自动进 Split，仅下行退出 Split；按频道亚音写发射 CTCSS。
        /// 仅在频率/模式/分裂/亚音变化时写串口，避免每周期重复指令。
        /// </summary>
        private void PushRigToRadio(double rxHz, double txHz, bool hasTx)
        {
            if (_radio == null || !_radio.Connected || _cur == null) return;
            if (_sstvTxHold) return;   // SSTV 发射占用电台期间不做随动推频，避免把直频推回异频
            try
            {
                // Split 开关：按缓存状态只在进/出变化时发一次（Yaesu 侧 QS 只开、FT2 只关，不是 toggle）
                if (hasTx != _lastSplitOn)
                {
                    _radio.SetSplit(hasTx);
                    _lastSplitOn = hasTx;
                }

                // VFO-A（接收）频率 + 模式；基准频率为 0（未填）不写空频率
                if (rxHz > 0 && (double.IsNaN(_lastRigFreq) || Math.Abs(_lastRigFreq - rxHz) > 1))
                {
                    _radio.SetFrequency(rxHz);
                    _lastRigFreq = rxHz;
                }
                var code = RadioCatModeCode(_cur.DownMode);
                if (code != null && _lastRigMode != code.Value)
                {
                    _radio.SetMode(_cur.DownMode);
                    _lastRigMode = code.Value;
                }

                // VFO-B（发射）频率 + 模式，仅在有上行转发器且上行频率有效时
                // CI-V 下命令 25 直接写未选中 VFO、不切当前显示 VFO，不会让真机屏幕 A/B 闪；
                // 阈值取 10Hz：兼顾发射频率准确度与串口写入频次。
                if (hasTx && txHz > 0)
                {
                    double dfB = double.IsNaN(_lastRigTxFreq) ? double.NaN : Math.Abs(_lastRigTxFreq - txHz);
                    if (double.IsNaN(_lastRigTxFreq) || Math.Abs(_lastRigTxFreq - txHz) > 10)
                    {
                        LogRadio($"写 B 频率 txHz={txHz:F1} 上次={_lastRigTxFreq:F1} Δ={dfB:F1}Hz");
                        _radio.SetFrequencyB(txHz);
                        _lastRigTxFreq = txHz;
                    }
                    var tcode = RadioCatModeCode(_cur.UpMode);
                    if (tcode != null && _lastRigTxMode != tcode.Value)
                    {
                        LogRadio($"写 B 模式 {_cur.UpMode} code={tcode.Value}");
                        _radio.SetModeB(_cur.UpMode);
                        _lastRigTxMode = tcode.Value;
                    }
                }

                // 发射亚音：频道表带亚音才开；空串即关闭
                string ct = (_cur.Ctcss ?? "").Trim();
                if (ct != _lastCtcss)
                {
                    _radio.SetCtcssEnc(ct);
                    _lastCtcss = ct;
                }

                // 接收解亚音（中继下行解码）：仅中继条目可能带；空串即关闭
                string rct = (_cur.RxCtcss ?? "").Trim();
                if (rct != _lastRxCtcss)
                {
                    _radio.SetCtcssDec(rct);
                    _lastRxCtcss = rct;
                }
            }
            catch (Exception ex)
            {
                DropRadio("电台 CAT 写入异常：" + ex.Message);
            }
        }

        /// <summary>判定电台协议：ini 显式指定优先；否则按型号文本识别 Icom(IC-705) / Yaesu。</summary>
        private static RadioProtocol DetectRadioProtocol(string iniProto, string model)
        {
            var p = (iniProto ?? "").Trim();
            if (p.Equals("Icom", StringComparison.OrdinalIgnoreCase)
                || p.Equals("CI-V", StringComparison.OrdinalIgnoreCase)
                || p.Equals("ICOM", StringComparison.OrdinalIgnoreCase))
                return RadioProtocol.IcomCiv;
            if (p.Equals("Yaesu", StringComparison.OrdinalIgnoreCase)) return RadioProtocol.Yaesu;
            var m = (model ?? "").ToUpperInvariant();
            if (m.Contains("IC-705") || m.Contains("IC705") || m.Contains("ICOM") || m.Contains("IC-7"))
                return RadioProtocol.IcomCiv;
            return RadioProtocol.Yaesu;
        }

        private static int? RadioCatModeCode(string mode) => (mode ?? "").Trim().ToUpperInvariant() switch
        {
            "LSB" => 1, "USB" => 2, "CW" => 3, "FM" => 4, "AM" => 5, "DIG" => 9, _ => null
        };

        // ---- 电台屏虚拟操控快捷按钮（高可行 CAT 指令；未连接电台不动作） ----
        // 注意：自动随动开启时，下一轮周期会把卫星预设频率/模式写回电台，手动切换仅在当前周期内生效。
        private void RigControlMode(string mode)
        {
            if (_radio == null || !_radio.Connected) return;
            try { _radio.SetMode(mode); }
            catch (Exception ex) { DropRadio("电台模式切换失败：" + ex.Message); }
        }

        private void RigControlSplit()
        {
            if (_radio == null || !_radio.Connected) return;
            try
            {
                // 按真机回读的状态反转，避免缓存与实际不一致时切反
                bool cur = _radio.ReadSplit() ?? _lastSplitOn;
                bool target = !cur;
                _radio.SetSplit(target);
                _lastSplitOn = target;
            }
            catch (Exception ex) { DropRadio("Split 切换失败：" + ex.Message); }
        }

        private void RigControlVfo()
        {
            if (_radio == null || !_radio.Connected) return;
            try { _radio.ToggleVfo(); }
            catch (Exception ex) { DropRadio("VFO 切换失败：" + ex.Message); }
        }

        /// <summary>电台正面面板按键统一分发：已接通 CAT 的直接控台；其余先提示待真机联调。</summary>
        private void RigPanelButton(string tag)
        {
            if (_radio == null || !_radio.Connected) { DropRadio("请先连接电台再操作面板按键"); return; }
            try
            {
                switch (tag)
                {
                    case "AB": _radio.ToggleVfo(); break;              // A/B 交换 VFO（SV）
                    case "AEQB": _radio.CopyVfoAB(); break;           // A=B 复制 A→B
                    case "SPLIT": RigControlSplit(); break;
                    case "MODE": CycleMode(); break;                  // 模式循环 LSB→USB→CW→FM→AM→DIG
                    case "AM": _radio.StoreMemoryChannel(); break;     // A·M：当前 VFO-A 存入记忆频道（AM）
                    case "TUNE": _radio.StartTuning(); break;         // 天线调谐器自动调谐（AC002）
                    case "CLAR":
                        var clar = _radio.ToggleClarifier();
                        if (clar.HasValue) _clarOn = clar.Value;
                        break;
                    case "VM": _radio.VfoMemoryToggle(); break;        // VFO ⇄ 记忆频道（VM）
                    case "BAND": _radio.BandUp(); break;               // 波段向上步进（BU）
                    case "RCL": _radio.QmbRecall(); break;             // QMB 调取（QR）
                    case "TXW": _txwOn = !_txwOn; _radio.SetTxw(_txwOn); break;
                    case "CS": _cwSpotOn = !_cwSpotOn; _radio.SetCwSpot(_cwSpotOn); break;
                    case "HOME":
                        // CAT 没有面板 HOME 键的对等指令，这里做成实用语义：
                        // 把 VFO-A 拨回当前卫星/中继下行频率并关掉 SPLIT（即「回到本次接收频率」）
                        var homeHz = SstvTxBaseHz();
                        if (homeHz <= 0) { lblStatus.Text = "HOME：先选一颗卫星或中继"; break; }
                        _radio.SetSplit(false);
                        _lastSplitOn = false;
                        _radio.SetFrequency(homeHz);
                        lblStatus.Text = string.Format("HOME：VFO-A 已回到 {0:0.000000} MHz，SPLIT 关", homeHz / 1e6);
                        RefreshScreenModes(true);
                        _pnlRigScreen?.Invalidate();
                        break;
                    case "SQL": break;                                    // 静噪档位循环，待 CAT 写入
                    case "CHDIAL": break;                                 // 调谐步进循环，待 CAT 写入
                    case "SWEEP":
                        _scanOn = !_scanOn;
                        _radio.SetScan(_scanOn ? 1 : 0);
                        break;
                    case "FMENU":
                    case "MENU":
                        DropRadio("菜单/功能键 CAT 无对等指令，需真机面板操作");
                        break;
                    default: DropRadio(tag + " 功能需真机联调 CAT 指令"); break;
                }
            }
            catch (Exception ex) { DropRadio("面板操作失败：" + ex.Message); }
        }

        /// <summary>按循环表在当前接收模式后切一档。</summary>
        private void CycleMode()
        {
            var cycle = new[] { "LSB", "USB", "CW", "FM", "AM", "DIG" };
            int idx = Array.IndexOf(cycle, (_scrModeRx ?? "").ToUpperInvariant());
            idx = (idx + 1) % cycle.Length;
            _radio.SetMode(cycle[idx]);
        }

        // ---------- 轨道数据（内置 SGP4） ----------
        private string RefreshOrbit(DateTime utc)
        {
            if (_cur == null) return "未选卫星";

            var res = _tracker.Track(_cur.Name, utc);
            if (!res.Valid) return "无 " + _cur.Name + " 的有效 TLE";

            _satAz = res.Azimuth;
            _satEl = res.Elevation;
            _satRange = res.RangeKm;
            _satVel = res.RangeRateMps;
            return string.Format("SGP4 解算 距离 {0:F1} km 径向速度 {1:F0} m/s", _satRange, _satVel);
        }

        // ---------- 定时刷新 ----------
        private void Timer1_Tick(object sender, EventArgs e)
        {
            try
            {
                TickWork();
            }
            catch (Exception ex)
            {
                try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "SatControl.log"),
                    DateTime.Now.ToString("HH:mm:ss.fff") + "  Tick 异常: " + ex + Environment.NewLine); } catch { }
                if (lblStatus != null && !lblStatus.IsDisposed)
                    lblStatus.Text = "跟踪异常：" + ex.Message;
            }
        }

        private void TickWork()
        {
            // 模拟过境使用虚拟时间；正常跟踪使用本机 UTC
            DateTime nowUtc;
            if (_sim)
            {
                nowUtc = _simUtc;
                _simUtc = _simUtc.AddSeconds(2);
            }
            else
            {
                nowUtc = DateTime.UtcNow;
            }

            var status = RefreshOrbit(nowUtc);
            _lastOrbitStatus = status;

            txtAz.Text = _satAz.ToString("F1");
            txtEl.Text = _satEl.ToString("F1");

            // 天空图轨迹：仅在轨道解算有效且仰角在地平线上方时记录
            if (!status.StartsWith("无") && _satEl >= _minEl)
            {
                _skyTrack.Add((_satAz, _satEl));
                if (_skyTrack.Count > 150) _skyTrack.RemoveAt(0);
            }

            // 推送 3D 视图：卫星位置、天线指向、归位方向、已飞历史
            if (_sky3D != null)
            {
                _sky3D.SetSatellite(_satAz, _satEl);
                _sky3D.SetAntenna(_antAz, _antEl);
                _sky3D.SetHome(_homeAz, _homeEl);
                _sky3D.SetHistory(_skyTrack);
            }
            else
            {
                _pnlSky?.Invalidate();
            }

            if (_cur != null)
            {
                // 多普勒：仅卫星在地平线以上（仰角 ≥ 0）才施加频移；低于地平按基准频率，电台频率不再乱飘
                bool above = _satEl >= 0;
                Doppler(_cur.DownMHz, _satVel, above, out var rxHz, out _fdDownHz);
                txtRigRx.Text = (rxHz / 1e6).ToString("F4");

                bool hasTx = _cur.UpMHz > 0;
                double txHz = 0;
                if (hasTx)
                {
                    Doppler(_cur.UpMHz, _satVel, above, out txHz, out _fdUpHz);
                    txtRigTx.Text = (txHz / 1e6).ToString("F4");
                }
                else
                {
                    txtRigTx.Text = "—（仅下行）";
                }

                UpdateDopplerLabel();

                PushScreenCache(rxHz, txHz, hasTx);
                PushRigToRadio(rxHz, txHz, hasTx);
            }

            // 主轮询周期回读电台 S 表与面板状态，自绘屏在未开 SSTV 时也跟随真机
            PollSMeter();
            PollRigStatus();

            if (_rthActive)
            {
                // 归位随动：到达预置位/归位角度后停止；实际转动由快速随动环执行
                _tgtAz = _homeAz; _tgtEl = _homeEl; _tgtValid = true;
                if (_gimbalArrived)
                {
                    _rthActive = false;
                    _wasTracking = false;
                    lblStatus.Text = "已归位：AZ " + _homeAz.ToString("F0") + "° / EL " + _homeEl.ToString("F0") + "°";
                }
            }
            else if (_auto || _sim)
            {
                // 自动跟踪与模拟过境都让云台按实时方位/仰角随动（303Q 云台，PELCO-D）
                if (_satEl >= _minEl && _satEl <= _maxEl)
                {
                    _wasTracking = true;
                    double tgtAz = _satAz, tgtEl = _satEl;
                    // 前馈提前量：取 leadSec 后的 SGP4 位置作为云台目标，补偿开环跟随滞后；
                    // 当前 _satAz/_satEl 仍只用于显示、多普勒与轨迹，不受影响。
                    if (_leadSec > 0.001 && _cur != null)
                    {
                        var lead = _tracker.Track(_cur.Name, nowUtc.AddSeconds(_leadSec));
                        if (lead.Valid)
                        {
                            tgtAz = lead.Azimuth;
                            tgtEl = Math.Max(0, Math.Min(90, lead.Elevation));
                        }
                    }
                    var az = tgtAz - _offsetAngle;
                    if (az < 0) az += 360;
                    _tgtAz = az; _tgtEl = tgtEl; _tgtValid = true;
                }
                else
                {
                    _tgtValid = false;
                    SendStop();
                    // 曾跟踪、过境落下后按设置自动归位
                    if (_wasTracking && _autoRth) StartRth(false);
                }
            }

            // 闭环位置回传轮询（串口打开时）
            if (_portOpen) PollPelcoPosition();

            // 模拟过境到达 LOS 自动结束
            if (_sim && _simUtc >= _simSetUtc) StopSim();

            RefreshRadioStatus();
            UpdateRadioStatus();

            RefreshTopBar();
        }

        private void StartAuto()
        {
            if (!_portOpen)
            {
                MessageBox.Show("未打开串口");
                return;
            }
            _auto = true;
            SetActive(btnAuto, true);
            timer1.Start();
        }

        private void StopAuto()
        {
            _auto = false;
            _tgtValid = false;
            SetActive(btnAuto, false);
            SendStop();
            timer1.Stop();
        }

        /// <summary>开始/结束模拟过境：沿下一过境虚拟时间推进，验证多普勒频率与指向随动。</summary>
        private void ToggleSim()
        {
            if (_sim) { StopSim(); return; }

            if (_cur == null || _tracker == null) { MessageBox.Show("尚未加载卫星与 TLE"); return; }
            var passes = _tracker.PredictPasses(_cur.Name, DateTime.UtcNow, _minEl, 48);
            if (passes.Count == 0)
            {
                MessageBox.Show("未来 24 小时无可用过境，无法模拟");
                return;
            }

            // 每次模拟重新开始：清掉上一轮残留的历史轨迹，避免图上叠旧弧线（预报弧保留）
            _skyTrack.Clear();
            _sky3D?.SetHistory(null);

            // 每次模拟按用户选中的那次过境（未选则用最近一次）
            PassEntry first = (_selPassIdx >= 0 && _selPassIdx < passes.Count) ? passes[_selPassIdx] : passes[0];
            _simUtc = first.RiseUtc.AddSeconds(-10);
            _simSetUtc = first.SetUtc;
            _sim = true;
            btnSim.Text = "停止模拟";
            timer1.Start();
            lblSstvStatus.Text = (_selPassIdx >= 0 ? "模拟第 " + (_selPassIdx + 1) + " 次过境" : "模拟过境中") + "：方位/仰角与多普勒频率随轨道推进…";
        }

        private void StopSim()
        {
            _sim = false;
            btnSim.Text = "模拟过境";
            lblSstvStatus.Text = "模拟过境结束";
            // 模拟过境结束后不再走跟踪分支；若曾跟踪且开了自动归位，按真机落下同样触发归位
            if (_wasTracking && _autoRth) StartRth(false);
        }

        private void UpdateStatus()
        {
            if (lblStatus == null) return;
            if (_tracker == null) { lblStatus.Text = "初始化中"; return; }

            var text = string.Format("TLE 数量：{0}", _tracker.TleCount);
            int age = _tracker.OldestTleDays;
            if (age >= 0)
            {
                text += string.Format("　最老星历 {0} 天", age);
                if (age > 7) text += "（建议点「更新星历」拉新根数）";
            }
            if (!string.IsNullOrEmpty(_newerVersion)) text += "　GitHub 已有新版本 " + _newerVersion;
            lblStatus.Text = text;
        }

        /// <summary>GitHub 上比本机新的版本号（空表示已是最新或没查到）。</summary>
        private string _newerVersion = "";

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // 发射中直接退出会把电台留在发射态：先问一句，取消就留在程序里继续收尾
            if (_sstvTxActive || (_radio != null && _radio.PttOn))
            {
                if (!ShowDarkConfirm("正在发射",
                        "当前正在 SSTV 发射（电台处于发射状态）。退出会立刻停止发射并松开 PTT。要继续退出吗？",
                        "退出", true))
                {
                    e.Cancel = true;
                    return;
                }
                _txCancel = true;
                try { _radio?.SetPtt(false); } catch { }
            }
            // 关闭不被拦截：二级弹窗与业务逻辑都不应阻止主窗退出
            e.Cancel = false;
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            // 逐项独立回收：单步异常不阻断后续清理，避免串口/子进程/定时器残留导致进程悬挂
            void Safe(System.Action action)
            {
                try { action(); } catch { }
            }

            Safe(() => timer1?.Stop());
            Safe(() => SaveConfig());
            Safe(() => CloseSerial());
            Safe(() => _gimbalTimer?.Stop());
            Safe(() => _manualHoldTimer?.Stop());
            Safe(() => _calibTimer?.Stop());
            Safe(() => _sstvTimer?.Stop());
            Safe(() => _sstvHost?.Stop());
            Safe(() => _sstvMeter?.Dispose());
            Safe(() => _rigAnim?.Stop());
            Safe(() => _simSpec?.Dispose());
            Safe(() => _simWater?.Dispose());
            Safe(() => _radio?.Dispose());
            Safe(() => _video?.Dispose());

            base.OnFormClosed(e);

            // 兜底：确保消息循环退出，杜绝点关闭后进程残留
            Safe(() => Application.Exit());
        }
    }
}



