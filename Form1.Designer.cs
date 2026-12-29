namespace SatControl
{
    partial class Form1
    {
        private System.ComponentModel.IContainer components = null;

        // 顶部标语（卫星参数上方空白区）
        private System.Windows.Forms.Label lblMotto;

        // 卫星参数
        private RoundedGroupBox grpSat;
        private System.Windows.Forms.Label lblSat;
        private System.Windows.Forms.ComboBox cmbSat;
        private System.Windows.Forms.Label lblTransp;
        private System.Windows.Forms.ComboBox cmbTransp;
        private System.Windows.Forms.Label lblDown;
        private System.Windows.Forms.TextBox txtDown;
        private System.Windows.Forms.Label lblUp;
        private System.Windows.Forms.TextBox txtUp;
        private System.Windows.Forms.Label lblMode;
        private System.Windows.Forms.Label lblDiff;
        private System.Windows.Forms.Label lblNote;
        private System.Windows.Forms.Label lblDoppler;
        private System.Windows.Forms.Label lblCtcss;
        private System.Windows.Forms.ComboBox cmbCtcss;

        // 电台频率 / 方位仰角
        private RoundedGroupBox grpRig;
        private System.Windows.Forms.Label lblRigRx;
        private System.Windows.Forms.TextBox txtRigRx;
        private System.Windows.Forms.Label lblRigTx;
        private System.Windows.Forms.TextBox txtRigTx;
        private System.Windows.Forms.Label lblAz;
        private System.Windows.Forms.TextBox txtAz;
        private System.Windows.Forms.Label lblEl;
        private System.Windows.Forms.TextBox txtEl;

        // 串口
        private RoundedGroupBox grpSerial;
        private System.Windows.Forms.Label lblPort;
        private System.Windows.Forms.ComboBox cmbPort;
        private System.Windows.Forms.Label lblBaud;
        private System.Windows.Forms.ComboBox cmbBaud;
        private System.Windows.Forms.Button btnOpen;

        // 云台参数（内嵌主界面）
        private RoundedGroupBox grpGimbal;
        private System.Windows.Forms.Label lblGAddr;
        private System.Windows.Forms.NumericUpDown numGAddr;
        private System.Windows.Forms.Label lblPan;
        private System.Windows.Forms.NumericUpDown numPanSpeed;
        private System.Windows.Forms.Label lblPanOmega;
        private System.Windows.Forms.Label lblTilt;
        private System.Windows.Forms.NumericUpDown numTiltSpeed;
        private System.Windows.Forms.Label lblTiltOmega;
        private System.Windows.Forms.Label lblOffset;
        private System.Windows.Forms.NumericUpDown numOffset;
        private System.Windows.Forms.Label lblHomePreset;
        private System.Windows.Forms.NumericUpDown numHomePreset;
        private System.Windows.Forms.Label lblHomeAz;
        private System.Windows.Forms.NumericUpDown numHomeAz;
        private System.Windows.Forms.Label lblHomeEl;
        private System.Windows.Forms.NumericUpDown numHomeEl;
        private System.Windows.Forms.CheckBox chkAutoRth;

        // 坐标 / 电台（内嵌主界面）
        private RoundedGroupBox grpQth;
        private System.Windows.Forms.Label lblLat;
        private System.Windows.Forms.NumericUpDown numLat;
        private System.Windows.Forms.Label lblLon;
        private System.Windows.Forms.NumericUpDown numLon;
        private System.Windows.Forms.Label lblAlt;
        private System.Windows.Forms.NumericUpDown numAlt;
        private System.Windows.Forms.Label lblMinEl;
        private System.Windows.Forms.NumericUpDown numMinEl;
        private System.Windows.Forms.Label lblMaxEl;
        private System.Windows.Forms.NumericUpDown numMaxEl;
        private System.Windows.Forms.Label lblRigModel;
        private System.Windows.Forms.TextBox txtRigModel;
        private System.Windows.Forms.Label lblRigIndex;
        private System.Windows.Forms.ComboBox cmbRigIndex;
        private System.Windows.Forms.Label lblRadioBaud;
        private System.Windows.Forms.ComboBox cmbRadioBaud;

        // 控制区
        private RoundedGroupBox grpCtrl;
        private System.Windows.Forms.Button btnLoad;
        private System.Windows.Forms.Button btnBind;
        private System.Windows.Forms.Button btnAuto;
        private System.Windows.Forms.Button btnStop;
        private System.Windows.Forms.Button btnUp;
        private System.Windows.Forms.Button btnDown;
        private System.Windows.Forms.Button btnLeft;
        private System.Windows.Forms.Button btnRight;
        private System.Windows.Forms.Button btnSim;
        private System.Windows.Forms.Button btnTle;
        private System.Windows.Forms.Button btnHome;

        // 过境预报
        private RoundedGroupBox grpPass;
        private System.Windows.Forms.Label lblPass;
        private System.Windows.Forms.ListBox lstPass;

        // 状态
        private RoundedGroupBox grpConfig;
        private System.Windows.Forms.Label lblStatus;

        // 天空图（方位/仰角 · 过境轨迹）
        private RoundedGroupBox grpSky;
        private System.Windows.Forms.Panel pnlSky;
        private System.Windows.Forms.Label lblHomePos;

        // SSTV 接收面板（内置解码）
        private RoundedGroupBox grpSstv;
        private System.Windows.Forms.PictureBox picSstv;
        private System.Windows.Forms.Label lblSignal;
        private System.Windows.Forms.Panel pnlScope;
        private RoundedGroupBox grpRx;
        private System.Windows.Forms.ComboBox cmbSstvMode;
        private System.Windows.Forms.Button btnSstvListen;
        private System.Windows.Forms.Button btnSstvResync;
        private System.Windows.Forms.Button btnSstvSlant;
        private System.Windows.Forms.CheckBox chkAfc;
        private System.Windows.Forms.CheckBox chkLms;
        private System.Windows.Forms.CheckBox chkBpf;
        private System.Windows.Forms.Label lblAudioIn;
        private System.Windows.Forms.ComboBox cmbAudioIn;
        private System.Windows.Forms.Label lblSstvStatus;
        private System.Windows.Forms.Button btnSstvSave;

        // 视频监控
        private RoundedGroupBox grpVideo;
        private System.Windows.Forms.Panel pnlVideo;
        private System.Windows.Forms.PictureBox pbVideo;
        private System.Windows.Forms.Label lblVideoSrc;
        private System.Windows.Forms.ComboBox cmbVideoSrc;
        private System.Windows.Forms.TextBox txtVideoUrl;
        private System.Windows.Forms.Label lblVideoUser;
        private System.Windows.Forms.TextBox txtVideoUser;
        private System.Windows.Forms.Label lblVideoPwd;
        private System.Windows.Forms.TextBox txtVideoPwd;
        private System.Windows.Forms.Button btnVideoConnect;
        private System.Windows.Forms.Button btnVideoSnap;
        private System.Windows.Forms.CheckBox chkVideoStamp;
        private System.Windows.Forms.CheckBox chkVideoStream;
        private System.Windows.Forms.Label lblVideoStatus;

        private System.Windows.Forms.Timer timer1;

        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            this.components = new System.ComponentModel.Container();

            this.lblMotto = new System.Windows.Forms.Label();
            this.grpSat = new RoundedGroupBox();
            this.lblSat = new System.Windows.Forms.Label();
            this.cmbSat = new System.Windows.Forms.ComboBox();
            this.lblTransp = new System.Windows.Forms.Label();
            this.cmbTransp = new System.Windows.Forms.ComboBox();
            this.lblDown = new System.Windows.Forms.Label();
            this.txtDown = new System.Windows.Forms.TextBox();
            this.lblUp = new System.Windows.Forms.Label();
            this.txtUp = new System.Windows.Forms.TextBox();
            this.lblMode = new System.Windows.Forms.Label();
            this.lblDiff = new System.Windows.Forms.Label();
            this.lblNote = new System.Windows.Forms.Label();
            this.lblDoppler = new System.Windows.Forms.Label();
            this.lblCtcss = new System.Windows.Forms.Label();
            this.cmbCtcss = new System.Windows.Forms.ComboBox();

            this.grpRig = new RoundedGroupBox();
            this.lblRigRx = new System.Windows.Forms.Label();
            this.txtRigRx = new System.Windows.Forms.TextBox();
            this.lblRigTx = new System.Windows.Forms.Label();
            this.txtRigTx = new System.Windows.Forms.TextBox();
            this.lblAz = new System.Windows.Forms.Label();
            this.txtAz = new System.Windows.Forms.TextBox();
            this.lblEl = new System.Windows.Forms.Label();
            this.txtEl = new System.Windows.Forms.TextBox();
            this.btnSim = new System.Windows.Forms.Button();

            this.grpSerial = new RoundedGroupBox();
            this.lblPort = new System.Windows.Forms.Label();
            this.cmbPort = new System.Windows.Forms.ComboBox();
            this.lblBaud = new System.Windows.Forms.Label();
            this.cmbBaud = new System.Windows.Forms.ComboBox();
            this.btnOpen = new System.Windows.Forms.Button();

            this.grpGimbal = new RoundedGroupBox();
            this.lblGAddr = new System.Windows.Forms.Label();
            this.numGAddr = new System.Windows.Forms.NumericUpDown();
            this.lblPan = new System.Windows.Forms.Label();
            this.numPanSpeed = new System.Windows.Forms.NumericUpDown();
            this.lblPanOmega = new System.Windows.Forms.Label();
            this.lblTilt = new System.Windows.Forms.Label();
            this.numTiltSpeed = new System.Windows.Forms.NumericUpDown();
            this.lblTiltOmega = new System.Windows.Forms.Label();
            this.lblOffset = new System.Windows.Forms.Label();
            this.numOffset = new System.Windows.Forms.NumericUpDown();
            this.lblHomePreset = new System.Windows.Forms.Label();
            this.numHomePreset = new System.Windows.Forms.NumericUpDown();
            this.lblHomeAz = new System.Windows.Forms.Label();
            this.numHomeAz = new System.Windows.Forms.NumericUpDown();
            this.lblHomeEl = new System.Windows.Forms.Label();
            this.numHomeEl = new System.Windows.Forms.NumericUpDown();
            this.chkAutoRth = new System.Windows.Forms.CheckBox();

            this.grpQth = new RoundedGroupBox();
            this.lblLat = new System.Windows.Forms.Label();
            this.numLat = new System.Windows.Forms.NumericUpDown();
            this.lblLon = new System.Windows.Forms.Label();
            this.numLon = new System.Windows.Forms.NumericUpDown();
            this.lblAlt = new System.Windows.Forms.Label();
            this.numAlt = new System.Windows.Forms.NumericUpDown();
            this.lblMinEl = new System.Windows.Forms.Label();
            this.numMinEl = new System.Windows.Forms.NumericUpDown();
            this.lblMaxEl = new System.Windows.Forms.Label();
            this.numMaxEl = new System.Windows.Forms.NumericUpDown();
            this.lblRigModel = new System.Windows.Forms.Label();
            this.txtRigModel = new System.Windows.Forms.TextBox();
            this.lblRigIndex = new System.Windows.Forms.Label();
            this.cmbRigIndex = new System.Windows.Forms.ComboBox();
            this.lblRadioBaud = new System.Windows.Forms.Label();
            this.cmbRadioBaud = new System.Windows.Forms.ComboBox();

            this.grpCtrl = new RoundedGroupBox();
            this.btnLoad = new System.Windows.Forms.Button();
            this.btnBind = new System.Windows.Forms.Button();
            this.btnAuto = new System.Windows.Forms.Button();
            this.btnStop = new System.Windows.Forms.Button();
            this.btnUp = new System.Windows.Forms.Button();
            this.btnLeft = new System.Windows.Forms.Button();
            this.btnRight = new System.Windows.Forms.Button();
            this.btnDown = new System.Windows.Forms.Button();
            this.btnTle = new System.Windows.Forms.Button();
            this.btnHome = new System.Windows.Forms.Button();

            this.grpPass = new RoundedGroupBox();
            this.lblPass = new System.Windows.Forms.Label();
            this.lstPass = new System.Windows.Forms.ListBox();

            this.grpConfig = new RoundedGroupBox();
            this.lblStatus = new System.Windows.Forms.Label();

            this.grpSky = new RoundedGroupBox();
            this.pnlSky = new System.Windows.Forms.Panel();
            this.lblHomePos = new System.Windows.Forms.Label();

            this.grpSstv = new RoundedGroupBox();
            this.picSstv = new System.Windows.Forms.PictureBox();
            this.lblSignal = new System.Windows.Forms.Label();
            this.pnlScope = new System.Windows.Forms.Panel();
            this.grpRx = new RoundedGroupBox();
            this.cmbSstvMode = new System.Windows.Forms.ComboBox();
            this.btnSstvListen = new System.Windows.Forms.Button();
            this.btnSstvResync = new System.Windows.Forms.Button();
            this.btnSstvSlant = new System.Windows.Forms.Button();
            this.chkAfc = new System.Windows.Forms.CheckBox();
            this.chkLms = new System.Windows.Forms.CheckBox();
            this.chkBpf = new System.Windows.Forms.CheckBox();
            this.lblAudioIn = new System.Windows.Forms.Label();
            this.cmbAudioIn = new System.Windows.Forms.ComboBox();
            this.lblSstvStatus = new System.Windows.Forms.Label();
            this.btnSstvSave = new System.Windows.Forms.Button();

            this.grpVideo = new RoundedGroupBox();
            this.pnlVideo = new System.Windows.Forms.Panel();
            this.pbVideo = new System.Windows.Forms.PictureBox();
            this.lblVideoSrc = new System.Windows.Forms.Label();
            this.cmbVideoSrc = new System.Windows.Forms.ComboBox();
            this.txtVideoUrl = new System.Windows.Forms.TextBox();
            this.lblVideoUser = new System.Windows.Forms.Label();
            this.txtVideoUser = new System.Windows.Forms.TextBox();
            this.lblVideoPwd = new System.Windows.Forms.Label();
            this.txtVideoPwd = new System.Windows.Forms.TextBox();
            this.btnVideoConnect = new System.Windows.Forms.Button();
            this.btnVideoSnap = new System.Windows.Forms.Button();
            this.chkVideoStamp = new System.Windows.Forms.CheckBox();
            this.chkVideoStream = new System.Windows.Forms.CheckBox();
            this.lblVideoStatus = new System.Windows.Forms.Label();

            this.timer1 = new System.Windows.Forms.Timer(this.components);

            this.grpSat.SuspendLayout();
            this.grpRig.SuspendLayout();
            this.grpSerial.SuspendLayout();
            this.grpGimbal.SuspendLayout();
            this.grpQth.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.numLat)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.numLon)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.numAlt)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.numMinEl)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.numMaxEl)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.numGAddr)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.numPanSpeed)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.numTiltSpeed)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.numOffset)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.numHomePreset)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.numHomeAz)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.numHomeEl)).BeginInit();
            this.grpCtrl.SuspendLayout();
            this.grpPass.SuspendLayout();
            this.grpConfig.SuspendLayout();
            this.grpSstv.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.picSstv)).BeginInit();
            this.grpRx.SuspendLayout();
            this.grpVideo.SuspendLayout();
            this.SuspendLayout();

            // ---------- lblMotto（卫星参数上方标语） ----------
            this.lblMotto.AutoSize = false;
            this.lblMotto.Location = new System.Drawing.Point(12, 14);
            this.lblMotto.Size = new System.Drawing.Size(350, 20);
            this.lblMotto.Font = new System.Drawing.Font("Microsoft YaHei", 9F, System.Drawing.FontStyle.Bold);
            this.lblMotto.ForeColor = System.Drawing.Color.FromArgb(60, 90, 130);
            this.lblMotto.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            this.lblMotto.Name = "lblMotto";
            this.lblMotto.Text = "体谅 · 忠诚 · 进取 · 友爱 · 适度 · 爱国";

            // ---------- grpSat ----------
            this.grpSat.Controls.Add(this.lblSat);
            this.grpSat.Controls.Add(this.cmbSat);
            this.grpSat.Controls.Add(this.lblTransp);
            this.grpSat.Controls.Add(this.cmbTransp);
            this.grpSat.Controls.Add(this.lblDown);
            this.grpSat.Controls.Add(this.txtDown);
            this.grpSat.Controls.Add(this.lblUp);
            this.grpSat.Controls.Add(this.txtUp);
            this.grpSat.Controls.Add(this.lblMode);
            this.grpSat.Controls.Add(this.lblDiff);
            this.grpSat.Controls.Add(this.lblNote);
            this.grpSat.Controls.Add(this.lblDoppler);
            this.grpSat.Controls.Add(this.lblCtcss);
            this.grpSat.Controls.Add(this.cmbCtcss);
            this.grpSat.Controls.Add(this.btnLoad);
            this.grpSat.Controls.Add(this.btnTle);
            this.grpSat.Location = new System.Drawing.Point(12, 48);
            this.grpSat.Name = "grpSat";
            this.grpSat.Size = new System.Drawing.Size(350, 212);
            this.grpSat.TabIndex = 0;
            this.grpSat.TabStop = false;
            this.grpSat.Text = "站点与卫星";

            this.lblSat.AutoSize = true;
            this.lblSat.Location = new System.Drawing.Point(15, 30);
            this.lblSat.Name = "lblSat";
            this.lblSat.Size = new System.Drawing.Size(80, 17);
            this.lblSat.Text = "卫星/转发器";

            this.cmbSat.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cmbSat.FormattingEnabled = true;
            this.cmbSat.Location = new System.Drawing.Point(105, 27);
            this.cmbSat.Name = "cmbSat";
            this.cmbSat.Size = new System.Drawing.Size(200, 25);
            this.cmbSat.TabIndex = 0;

            this.lblTransp.AutoSize = true;
            this.lblTransp.Location = new System.Drawing.Point(15, 55);
            this.lblTransp.Name = "lblTransp";
            this.lblTransp.Size = new System.Drawing.Size(75, 17);
            this.lblTransp.Text = "转发器/频道";

            this.cmbTransp.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cmbTransp.FormattingEnabled = true;
            this.cmbTransp.Location = new System.Drawing.Point(100, 52);
            this.cmbTransp.Name = "cmbTransp";
            this.cmbTransp.Size = new System.Drawing.Size(235, 25);
            this.cmbTransp.TabIndex = 1;

            this.lblDown.AutoSize = true;
            this.lblDown.Location = new System.Drawing.Point(15, 83);
            this.lblDown.Name = "lblDown";
            this.lblDown.Size = new System.Drawing.Size(70, 17);
            this.lblDown.Text = "下行";

            this.txtDown.Location = new System.Drawing.Point(105, 80);
            this.txtDown.Name = "txtDown";
            this.txtDown.ReadOnly = false;
            this.txtDown.Size = new System.Drawing.Size(110, 23);
            this.txtDown.TabIndex = 2;

            this.lblUp.AutoSize = true;
            this.lblUp.Location = new System.Drawing.Point(205, 83);
            this.lblUp.Name = "lblUp";
            this.lblUp.Size = new System.Drawing.Size(70, 17);
            this.lblUp.Text = "上行频率";

            this.txtUp.Location = new System.Drawing.Point(278, 80);
            this.txtUp.Name = "txtUp";
            this.txtUp.ReadOnly = false;
            this.txtUp.Size = new System.Drawing.Size(72, 23);
            this.txtUp.TabIndex = 3;

            this.lblMode.AutoSize = false;
            this.lblMode.Location = new System.Drawing.Point(15, 108);
            this.lblMode.Name = "lblMode";
            this.lblMode.Size = new System.Drawing.Size(150, 20);
            this.lblMode.Text = "模式 --";

            this.lblDiff.AutoSize = true;
            this.lblDiff.Location = new System.Drawing.Point(180, 108);
            this.lblDiff.Name = "lblDiff";
            this.lblDiff.Size = new System.Drawing.Size(60, 17);
            this.lblDiff.Text = "频差 --";

            this.lblNote.AutoSize = false;
            this.lblNote.Location = new System.Drawing.Point(15, 150);
            this.lblNote.Name = "lblNote";
            this.lblNote.Size = new System.Drawing.Size(155, 18);
            this.lblNote.Text = "";
            this.lblNote.TextAlign = System.Drawing.ContentAlignment.TopLeft;

            this.lblDoppler.AutoSize = false;
            this.lblDoppler.Location = new System.Drawing.Point(178, 150);
            this.lblDoppler.Name = "lblDoppler";
            this.lblDoppler.Size = new System.Drawing.Size(160, 18);
            this.lblDoppler.Text = "多普勒 --";
            this.lblDoppler.ForeColor = System.Drawing.Color.FromArgb(37, 99, 235);
            this.lblDoppler.TextAlign = System.Drawing.ContentAlignment.TopLeft;

            this.lblCtcss.AutoSize = true;
            this.lblCtcss.Location = new System.Drawing.Point(15, 131);
            this.lblCtcss.Name = "lblCtcss";
            this.lblCtcss.Size = new System.Drawing.Size(70, 17);
            this.lblCtcss.Text = "发射亚音";

            this.cmbCtcss.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cmbCtcss.FormattingEnabled = true;
            this.cmbCtcss.Location = new System.Drawing.Point(75, 128);
            this.cmbCtcss.Name = "cmbCtcss";
            this.cmbCtcss.Size = new System.Drawing.Size(110, 25);
            this.cmbCtcss.TabIndex = 4;

            this.btnLoad.Location = new System.Drawing.Point(15, 174);
            this.btnLoad.Name = "btnLoad";
            this.btnLoad.Size = new System.Drawing.Size(160, 26);
            this.btnLoad.TabIndex = 9;
            this.btnLoad.Text = "加载参数";
            this.btnLoad.UseVisualStyleBackColor = true;

            this.btnTle.Location = new System.Drawing.Point(185, 174);
            this.btnTle.Name = "btnTle";
            this.btnTle.Size = new System.Drawing.Size(150, 26);
            this.btnTle.TabIndex = 10;
            this.btnTle.Text = "更新星历";
            this.btnTle.UseVisualStyleBackColor = true;

            // ---------- grpRig ----------
            this.grpRig.Controls.Add(this.lblRigRx);
            this.grpRig.Controls.Add(this.txtRigRx);
            this.grpRig.Controls.Add(this.lblRigTx);
            this.grpRig.Controls.Add(this.txtRigTx);
            this.grpRig.Controls.Add(this.lblAz);
            this.grpRig.Controls.Add(this.txtAz);
            this.grpRig.Controls.Add(this.lblEl);
            this.grpRig.Controls.Add(this.txtEl);
            this.grpRig.Controls.Add(this.btnSim);
            this.grpRig.Location = new System.Drawing.Point(12, 240);
            this.grpRig.Name = "grpRig";
            this.grpRig.Size = new System.Drawing.Size(350, 112);
            this.grpRig.TabIndex = 1;
            this.grpRig.TabStop = false;
            this.grpRig.Text = "电台";

            this.lblRigRx.AutoSize = true;
            this.lblRigRx.Location = new System.Drawing.Point(15, 28);
            this.lblRigRx.Name = "lblRigRx";
            this.lblRigRx.Size = new System.Drawing.Size(70, 17);
            this.lblRigRx.Text = "接收频率";

            this.txtRigRx.Location = new System.Drawing.Point(100, 25);
            this.txtRigRx.Name = "txtRigRx";
            this.txtRigRx.ReadOnly = true;
            this.txtRigRx.Size = new System.Drawing.Size(95, 23);
            this.txtRigRx.TabIndex = 0;

            this.lblRigTx.AutoSize = true;
            this.lblRigTx.Location = new System.Drawing.Point(205, 28);
            this.lblRigTx.Name = "lblRigTx";
            this.lblRigTx.Size = new System.Drawing.Size(70, 17);
            this.lblRigTx.Text = "发射频率";

            this.txtRigTx.Location = new System.Drawing.Point(265, 25);
            this.txtRigTx.Name = "txtRigTx";
            this.txtRigTx.ReadOnly = true;
            this.txtRigTx.Size = new System.Drawing.Size(75, 23);
            this.txtRigTx.TabIndex = 1;

            this.lblAz.AutoSize = true;
            this.lblAz.Location = new System.Drawing.Point(15, 58);
            this.lblAz.Name = "lblAz";
            this.lblAz.Size = new System.Drawing.Size(55, 17);
            this.lblAz.Text = "方位 °";

            this.txtAz.Location = new System.Drawing.Point(100, 55);
            this.txtAz.Name = "txtAz";
            this.txtAz.ReadOnly = true;
            this.txtAz.Size = new System.Drawing.Size(90, 23);
            this.txtAz.TabIndex = 2;

            this.lblEl.AutoSize = true;
            this.lblEl.Location = new System.Drawing.Point(205, 58);
            this.lblEl.Name = "lblEl";
            this.lblEl.Size = new System.Drawing.Size(55, 17);
            this.lblEl.Text = "仰角 °";

            this.txtEl.Location = new System.Drawing.Point(265, 55);
            this.txtEl.Name = "txtEl";
            this.txtEl.ReadOnly = true;
            this.txtEl.Size = new System.Drawing.Size(75, 23);
            this.txtEl.TabIndex = 3;

            this.btnBind.Location = new System.Drawing.Point(15, 80);
            this.btnBind.Name = "btnBind";
            this.btnBind.Size = new System.Drawing.Size(150, 24);
            this.btnBind.TabIndex = 8;
            this.btnBind.Text = "绑定";
            this.btnBind.UseVisualStyleBackColor = true;

            this.btnSim.Location = new System.Drawing.Point(185, 80);
            this.btnSim.Name = "btnSim";
            this.btnSim.Size = new System.Drawing.Size(150, 24);
            this.btnSim.TabIndex = 9;
            this.btnSim.Text = "模拟过境";
            this.btnSim.UseVisualStyleBackColor = true;

            // ---------- grpSerial ----------
            this.grpSerial.Controls.Add(this.lblPort);
            this.grpSerial.Controls.Add(this.cmbPort);
            this.grpSerial.Controls.Add(this.lblBaud);
            this.grpSerial.Controls.Add(this.cmbBaud);
            this.grpSerial.Location = new System.Drawing.Point(12, 498);
            this.grpSerial.Name = "grpSerial";
            this.grpSerial.Size = new System.Drawing.Size(350, 74);
            this.grpSerial.TabIndex = 2;
            this.grpSerial.TabStop = false;
            this.grpSerial.Text = "云台（参数 / 通信）";

            this.lblPort.AutoSize = true;
            this.lblPort.Location = new System.Drawing.Point(15, 28);
            this.lblPort.Name = "lblPort";
            this.lblPort.Size = new System.Drawing.Size(40, 17);
            this.lblPort.Text = "串口";

            this.cmbPort.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cmbPort.FormattingEnabled = true;
            this.cmbPort.Location = new System.Drawing.Point(65, 25);
            this.cmbPort.Name = "cmbPort";
            this.cmbPort.Size = new System.Drawing.Size(85, 25);
            this.cmbPort.TabIndex = 0;

            this.lblBaud.AutoSize = true;
            this.lblBaud.Location = new System.Drawing.Point(160, 28);
            this.lblBaud.Name = "lblBaud";
            this.lblBaud.Size = new System.Drawing.Size(55, 17);
            this.lblBaud.Text = "波特率";

            this.cmbBaud.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cmbBaud.FormattingEnabled = true;
            this.cmbBaud.Location = new System.Drawing.Point(215, 25);
            this.cmbBaud.Name = "cmbBaud";
            this.cmbBaud.Size = new System.Drawing.Size(70, 25);
            this.cmbBaud.TabIndex = 1;

            this.btnOpen.Location = new System.Drawing.Point(15, 48);
            this.btnOpen.Name = "btnOpen";
            this.btnOpen.Size = new System.Drawing.Size(320, 24);
            this.btnOpen.TabIndex = 2;
            this.btnOpen.Text = "打开串口";
            this.btnOpen.UseVisualStyleBackColor = true;

            // ---------- grpGimbal（云台参数内嵌） ----------
            this.grpGimbal.Controls.Add(this.lblGAddr);
            this.grpGimbal.Controls.Add(this.numGAddr);
            this.grpGimbal.Controls.Add(this.lblPan);
            this.grpGimbal.Controls.Add(this.numPanSpeed);
            this.grpGimbal.Controls.Add(this.lblPanOmega);
            this.grpGimbal.Controls.Add(this.lblTilt);
            this.grpGimbal.Controls.Add(this.numTiltSpeed);
            this.grpGimbal.Controls.Add(this.lblTiltOmega);
            this.grpGimbal.Controls.Add(this.lblOffset);
            this.grpGimbal.Controls.Add(this.numOffset);
            this.grpGimbal.Controls.Add(this.lblHomePreset);
            this.grpGimbal.Controls.Add(this.numHomePreset);
            this.grpGimbal.Controls.Add(this.lblHomeAz);
            this.grpGimbal.Controls.Add(this.numHomeAz);
            this.grpGimbal.Controls.Add(this.lblHomeEl);
            this.grpGimbal.Controls.Add(this.numHomeEl);
            this.grpGimbal.Controls.Add(this.chkAutoRth);
            this.grpGimbal.Location = new System.Drawing.Point(12, 580);
            this.grpGimbal.Name = "grpGimbal";
            this.grpGimbal.Size = new System.Drawing.Size(350, 140);
            this.grpGimbal.TabIndex = 3;
            this.grpGimbal.TabStop = false;
            this.grpGimbal.Text = "云台参数 / 归位";

            this.lblGAddr.AutoSize = true;
            this.lblGAddr.Location = new System.Drawing.Point(12, 27);
            this.lblGAddr.Name = "lblGAddr";
            this.lblGAddr.Size = new System.Drawing.Size(40, 17);
            this.lblGAddr.Text = "云台地址";

            this.numGAddr.Location = new System.Drawing.Point(72, 24);
            this.numGAddr.Name = "numGAddr";
            this.numGAddr.Minimum = 1;
            this.numGAddr.Maximum = 255;
            this.numGAddr.Size = new System.Drawing.Size(62, 23);
            this.numGAddr.TabIndex = 0;

            this.lblPan.AutoSize = true;
            this.lblPan.Location = new System.Drawing.Point(180, 27);
            this.lblPan.Name = "lblPan";
            this.lblPan.Size = new System.Drawing.Size(55, 17);
            this.lblPan.Text = "水平转速";

            this.numPanSpeed.Location = new System.Drawing.Point(238, 24);
            this.numPanSpeed.Name = "numPanSpeed";
            this.numPanSpeed.DecimalPlaces = 2;
            this.numPanSpeed.Increment = 0.01M;
            this.numPanSpeed.Minimum = 0.01M;
            this.numPanSpeed.Maximum = 60M;
            this.numPanSpeed.Size = new System.Drawing.Size(56, 23);
            this.numPanSpeed.TabIndex = 1;

            this.lblPanOmega.AutoSize = true;
            this.lblPanOmega.Location = new System.Drawing.Point(298, 27);
            this.lblPanOmega.Name = "lblPanOmega";
            this.lblPanOmega.Size = new System.Drawing.Size(40, 17);
            this.lblPanOmega.TabIndex = 8;
            this.lblPanOmega.Text = "s/°";

            this.lblTilt.AutoSize = true;
            this.lblTilt.Location = new System.Drawing.Point(12, 55);
            this.lblTilt.Name = "lblTilt";
            this.lblTilt.Size = new System.Drawing.Size(55, 17);
            this.lblTilt.Text = "俯仰转速";

            this.numTiltSpeed.Location = new System.Drawing.Point(72, 52);
            this.numTiltSpeed.Name = "numTiltSpeed";
            this.numTiltSpeed.DecimalPlaces = 2;
            this.numTiltSpeed.Increment = 0.01M;
            this.numTiltSpeed.Minimum = 0.01M;
            this.numTiltSpeed.Maximum = 60M;
            this.numTiltSpeed.Size = new System.Drawing.Size(56, 23);
            this.numTiltSpeed.TabIndex = 2;

            this.lblTiltOmega.AutoSize = true;
            this.lblTiltOmega.Location = new System.Drawing.Point(134, 55);
            this.lblTiltOmega.Name = "lblTiltOmega";
            this.lblTiltOmega.Size = new System.Drawing.Size(40, 17);
            this.lblTiltOmega.TabIndex = 9;
            this.lblTiltOmega.Text = "s/°";

            this.lblOffset.AutoSize = true;
            this.lblOffset.Location = new System.Drawing.Point(205, 55);
            this.lblOffset.Name = "lblOffset";
            this.lblOffset.Size = new System.Drawing.Size(55, 17);
            this.lblOffset.Text = "方位偏移";

            this.numOffset.Location = new System.Drawing.Point(262, 52);
            this.numOffset.Name = "numOffset";
            this.numOffset.Minimum = -180;
            this.numOffset.Maximum = 180;
            this.numOffset.Size = new System.Drawing.Size(62, 23);
            this.numOffset.TabIndex = 3;

            this.lblHomePreset.AutoSize = true;
            this.lblHomePreset.Location = new System.Drawing.Point(12, 83);
            this.lblHomePreset.Name = "lblHomePreset";
            this.lblHomePreset.Size = new System.Drawing.Size(55, 17);
            this.lblHomePreset.Text = "归位预设";

            this.numHomePreset.Location = new System.Drawing.Point(72, 80);
            this.numHomePreset.Name = "numHomePreset";
            this.numHomePreset.Minimum = 1;
            this.numHomePreset.Maximum = 99;
            this.numHomePreset.Size = new System.Drawing.Size(62, 23);
            this.numHomePreset.TabIndex = 4;

            this.lblHomeAz.AutoSize = true;
            this.lblHomeAz.Location = new System.Drawing.Point(205, 83);
            this.lblHomeAz.Name = "lblHomeAz";
            this.lblHomeAz.Size = new System.Drawing.Size(55, 17);
            this.lblHomeAz.Text = "归位方位";

            this.numHomeAz.Location = new System.Drawing.Point(262, 80);
            this.numHomeAz.Name = "numHomeAz";
            this.numHomeAz.Minimum = 0;
            this.numHomeAz.Maximum = 360;
            this.numHomeAz.Size = new System.Drawing.Size(62, 23);
            this.numHomeAz.TabIndex = 5;

            this.lblHomeEl.AutoSize = true;
            this.lblHomeEl.Location = new System.Drawing.Point(12, 111);
            this.lblHomeEl.Name = "lblHomeEl";
            this.lblHomeEl.Size = new System.Drawing.Size(55, 17);
            this.lblHomeEl.Text = "归位仰角";

            this.numHomeEl.Location = new System.Drawing.Point(72, 108);
            this.numHomeEl.Name = "numHomeEl";
            this.numHomeEl.Minimum = 0;
            this.numHomeEl.Maximum = 90;
            this.numHomeEl.Size = new System.Drawing.Size(62, 23);
            this.numHomeEl.TabIndex = 6;

            this.chkAutoRth.AutoSize = true;
            this.chkAutoRth.Location = new System.Drawing.Point(205, 110);
            this.chkAutoRth.Name = "chkAutoRth";
            this.chkAutoRth.Size = new System.Drawing.Size(120, 21);
            this.chkAutoRth.TabIndex = 7;
            this.chkAutoRth.Text = "过境结束自动回位";
            this.chkAutoRth.UseVisualStyleBackColor = true;

            // ---------- grpQth（坐标 / 电台，内嵌主界面） ----------
            this.grpQth.Controls.Add(this.lblLat);
            this.grpQth.Controls.Add(this.numLat);
            this.grpQth.Controls.Add(this.lblLon);
            this.grpQth.Controls.Add(this.numLon);
            this.grpQth.Controls.Add(this.lblAlt);
            this.grpQth.Controls.Add(this.numAlt);
            this.grpQth.Controls.Add(this.lblMinEl);
            this.grpQth.Controls.Add(this.numMinEl);
            this.grpQth.Controls.Add(this.lblMaxEl);
            this.grpQth.Controls.Add(this.numMaxEl);
            this.grpQth.Controls.Add(this.lblRigModel);
            this.grpQth.Controls.Add(this.txtRigModel);
            this.grpQth.Controls.Add(this.lblRigIndex);
            this.grpQth.Controls.Add(this.cmbRigIndex);
            this.grpQth.Controls.Add(this.lblRadioBaud);
            this.grpQth.Controls.Add(this.cmbRadioBaud);
            this.grpQth.Location = new System.Drawing.Point(12, 358);
            this.grpQth.Name = "grpQth";
            this.grpQth.Size = new System.Drawing.Size(350, 134);
            this.grpQth.TabIndex = 3;
            this.grpQth.TabStop = false;
            this.grpQth.Text = "坐标 / 电台";

            this.lblLat.AutoSize = true;
            this.lblLat.Location = new System.Drawing.Point(12, 25);
            this.lblLat.Name = "lblLat";
            this.lblLat.Size = new System.Drawing.Size(55, 17);
            this.lblLat.Text = "纬度";

            this.numLat.Location = new System.Drawing.Point(70, 22);
            this.numLat.Name = "numLat";
            this.numLat.Minimum = -90;
            this.numLat.Maximum = 90;
            this.numLat.DecimalPlaces = 4;
            this.numLat.Size = new System.Drawing.Size(64, 23);
            this.numLat.TabIndex = 0;

            this.lblLon.AutoSize = true;
            this.lblLon.Location = new System.Drawing.Point(180, 25);
            this.lblLon.Name = "lblLon";
            this.lblLon.Size = new System.Drawing.Size(55, 17);
            this.lblLon.Text = "经度";

            this.numLon.Location = new System.Drawing.Point(238, 22);
            this.numLon.Name = "numLon";
            this.numLon.Minimum = -180;
            this.numLon.Maximum = 180;
            this.numLon.DecimalPlaces = 4;
            this.numLon.Size = new System.Drawing.Size(64, 23);
            this.numLon.TabIndex = 1;

            this.lblAlt.AutoSize = true;
            this.lblAlt.Location = new System.Drawing.Point(12, 53);
            this.lblAlt.Name = "lblAlt";
            this.lblAlt.Size = new System.Drawing.Size(55, 17);
            this.lblAlt.Text = "海拔";

            this.numAlt.Location = new System.Drawing.Point(70, 50);
            this.numAlt.Name = "numAlt";
            this.numAlt.Minimum = 0;
            this.numAlt.Maximum = 9000;
            this.numAlt.Size = new System.Drawing.Size(56, 23);
            this.numAlt.TabIndex = 2;

            this.lblMinEl.AutoSize = true;
            this.lblMinEl.Location = new System.Drawing.Point(134, 53);
            this.lblMinEl.Name = "lblMinEl";
            this.lblMinEl.Size = new System.Drawing.Size(34, 17);
            this.lblMinEl.Text = "最小°";

            this.numMinEl.Location = new System.Drawing.Point(170, 50);
            this.numMinEl.Name = "numMinEl";
            this.numMinEl.Minimum = 0;
            this.numMinEl.Maximum = 90;
            this.numMinEl.Size = new System.Drawing.Size(62, 23);
            this.numMinEl.TabIndex = 3;

            this.lblMaxEl.AutoSize = true;
            this.lblMaxEl.Location = new System.Drawing.Point(240, 53);
            this.lblMaxEl.Name = "lblMaxEl";
            this.lblMaxEl.Size = new System.Drawing.Size(34, 17);
            this.lblMaxEl.Text = "最大°";

            this.numMaxEl.Location = new System.Drawing.Point(276, 50);
            this.numMaxEl.Name = "numMaxEl";
            this.numMaxEl.Minimum = 0;
            this.numMaxEl.Maximum = 90;
            this.numMaxEl.Size = new System.Drawing.Size(72, 23);
            this.numMaxEl.TabIndex = 4;

            this.lblRigModel.AutoSize = true;
            this.lblRigModel.Location = new System.Drawing.Point(12, 80);
            this.lblRigModel.Name = "lblRigModel";
            this.lblRigModel.Size = new System.Drawing.Size(55, 17);
            this.lblRigModel.Text = "电台型号";

            this.txtRigModel.Location = new System.Drawing.Point(70, 77);
            this.txtRigModel.Name = "txtRigModel";
            this.txtRigModel.Size = new System.Drawing.Size(118, 23);
            this.txtRigModel.TabIndex = 5;

            this.lblRigIndex.AutoSize = true;
            this.lblRigIndex.Location = new System.Drawing.Point(196, 80);
            this.lblRigIndex.Name = "lblRigIndex";
            this.lblRigIndex.Size = new System.Drawing.Size(55, 17);
            this.lblRigIndex.Text = "串口";

            this.cmbRigIndex.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cmbRigIndex.FormattingEnabled = true;
            this.cmbRigIndex.Location = new System.Drawing.Point(258, 77);
            this.cmbRigIndex.Name = "cmbRigIndex";
            this.cmbRigIndex.Size = new System.Drawing.Size(80, 25);
            this.cmbRigIndex.TabIndex = 6;

            this.lblRadioBaud.AutoSize = true;
            this.lblRadioBaud.Location = new System.Drawing.Point(12, 108);
            this.lblRadioBaud.Name = "lblRadioBaud";
            this.lblRadioBaud.Size = new System.Drawing.Size(60, 17);
            this.lblRadioBaud.Text = "通信波特率";

            this.cmbRadioBaud.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cmbRadioBaud.FormattingEnabled = true;
            this.cmbRadioBaud.Location = new System.Drawing.Point(100, 105);
            this.cmbRadioBaud.Name = "cmbRadioBaud";
            this.cmbRadioBaud.Size = new System.Drawing.Size(120, 25);
            this.cmbRadioBaud.TabIndex = 7;

            // ---------- grpCtrl（云台控制） ----------
            this.grpCtrl.Controls.Add(this.btnAuto);
            this.grpCtrl.Controls.Add(this.btnStop);
            this.grpCtrl.Controls.Add(this.btnUp);
            this.grpCtrl.Controls.Add(this.btnLeft);
            this.grpCtrl.Controls.Add(this.btnRight);
            this.grpCtrl.Controls.Add(this.btnDown);
            this.grpCtrl.Controls.Add(this.btnHome);
            this.grpCtrl.Location = new System.Drawing.Point(12, 728);
            this.grpCtrl.Name = "grpCtrl";
            this.grpCtrl.Size = new System.Drawing.Size(350, 126);
            this.grpCtrl.TabIndex = 4;
            this.grpCtrl.TabStop = false;
            this.grpCtrl.Text = "运动控制";

            this.btnAuto.Location = new System.Drawing.Point(15, 18);
            this.btnAuto.Name = "btnAuto";
            this.btnAuto.Size = new System.Drawing.Size(100, 28);
            this.btnAuto.TabIndex = 2;
            this.btnAuto.Text = "自动转向";
            this.btnAuto.UseVisualStyleBackColor = true;

            this.btnStop.Location = new System.Drawing.Point(120, 18);
            this.btnStop.Name = "btnStop";
            this.btnStop.Size = new System.Drawing.Size(100, 28);
            this.btnStop.TabIndex = 3;
            this.btnStop.Text = "停止";
            this.btnStop.UseVisualStyleBackColor = true;

            this.btnHome.Location = new System.Drawing.Point(225, 18);
            this.btnHome.Name = "btnHome";
            this.btnHome.Size = new System.Drawing.Size(110, 28);
            this.btnHome.TabIndex = 10;
            this.btnHome.Text = "手动归位";
            this.btnHome.UseVisualStyleBackColor = true;

            this.btnUp.Location = new System.Drawing.Point(150, 50);
            this.btnUp.Name = "btnUp";
            this.btnUp.Size = new System.Drawing.Size(60, 24);
            this.btnUp.TabIndex = 4;
            this.btnUp.Text = "上";
            this.btnUp.UseVisualStyleBackColor = true;

            this.btnLeft.Location = new System.Drawing.Point(90, 82);
            this.btnLeft.Name = "btnLeft";
            this.btnLeft.Size = new System.Drawing.Size(60, 24);
            this.btnLeft.TabIndex = 5;
            this.btnLeft.Text = "左";
            this.btnLeft.UseVisualStyleBackColor = true;

            this.btnRight.Location = new System.Drawing.Point(210, 82);
            this.btnRight.Name = "btnRight";
            this.btnRight.Size = new System.Drawing.Size(60, 24);
            this.btnRight.TabIndex = 6;
            this.btnRight.Text = "右";
            this.btnRight.UseVisualStyleBackColor = true;

            this.btnDown.Location = new System.Drawing.Point(150, 82);
            this.btnDown.Name = "btnDown";
            this.btnDown.Size = new System.Drawing.Size(60, 24);
            this.btnDown.TabIndex = 7;
            this.btnDown.Text = "下";
            this.btnDown.UseVisualStyleBackColor = true;

            // ---------- grpPass ----------
            this.grpPass.Controls.Add(this.lblPass);
            this.grpPass.Controls.Add(this.lstPass);
            this.grpPass.Location = new System.Drawing.Point(374, 12);
            this.grpPass.Name = "grpPass";
            this.grpPass.Size = new System.Drawing.Size(316, 150);
            this.grpPass.TabIndex = 5;
            this.grpPass.TabStop = false;
            this.grpPass.Text = "过境预报";

            this.lblPass.AutoSize = true;
            this.lblPass.Location = new System.Drawing.Point(10, 24);
            this.lblPass.Name = "lblPass";
            this.lblPass.Size = new System.Drawing.Size(120, 17);
            this.lblPass.Text = "";

            this.lstPass.FormattingEnabled = true;
            this.lstPass.ItemHeight = 17;
            this.lstPass.Location = new System.Drawing.Point(10, 44);
            this.lstPass.Name = "lstPass";
            this.lstPass.Size = new System.Drawing.Size(296, 96);
            this.lstPass.TabIndex = 0;

            // ---------- grpConfig ----------
            this.grpConfig.Controls.Add(this.lblStatus);
            this.grpConfig.Location = new System.Drawing.Point(12, 848);
            this.grpConfig.Name = "grpConfig";
            this.grpConfig.Size = new System.Drawing.Size(350, 58);
            this.grpConfig.TabIndex = 6;
            this.grpConfig.TabStop = false;
            this.grpConfig.Text = "实时读数";

            this.lblStatus.AutoSize = false;
            this.lblStatus.Location = new System.Drawing.Point(15, 30);
            this.lblStatus.Name = "lblStatus";
            this.lblStatus.Size = new System.Drawing.Size(322, 34);
            this.lblStatus.Font = new System.Drawing.Font("Microsoft YaHei", 8.25F);
            this.lblStatus.TextAlign = System.Drawing.ContentAlignment.TopLeft;
            this.lblStatus.Text = "状态 --";

            // ---------- grpSky（天空图） ----------
            this.grpSky.Controls.Add(this.pnlSky);
            this.grpSky.Location = new System.Drawing.Point(374, 168);
            this.grpSky.Name = "grpSky";
            this.grpSky.Size = new System.Drawing.Size(316, 634);
            this.grpSky.TabIndex = 7;
            this.grpSky.TabStop = false;
            this.grpSky.Text = "3D 追星视图（方位/仰角 · 过境轨迹）";

            this.pnlSky.Dock = System.Windows.Forms.DockStyle.Fill;
            this.pnlSky.BackColor = System.Drawing.Color.FromArgb(16, 32, 52);
            this.pnlSky.Name = "pnlSky";

            // ---------- grpSstv（内嵌 MMSSTV 引擎面板，右栏上部） ----------
            this.grpSstv.Location = new System.Drawing.Point(700, 12);
            this.grpSstv.Name = "grpSstv";
            this.grpSstv.Size = new System.Drawing.Size(396, 372);
            this.grpSstv.TabIndex = 8;
            this.grpSstv.TabStop = false;
            this.grpSstv.Text = "SSTV 接收和发射";

            this.picSstv.BackColor = System.Drawing.Color.FromArgb(32, 32, 32);
            this.picSstv.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.picSstv.Location = new System.Drawing.Point(12, 24);
            this.picSstv.Name = "picSstv";
            this.picSstv.Size = new System.Drawing.Size(376, 168);
            this.picSstv.SizeMode = System.Windows.Forms.PictureBoxSizeMode.Zoom;
            this.picSstv.TabIndex = 0;
            this.picSstv.TabStop = false;

            this.lblSignal.AutoSize = true;
            this.lblSignal.Location = new System.Drawing.Point(12, 196);
            this.lblSignal.Name = "lblSignal";
            this.lblSignal.Size = new System.Drawing.Size(45, 17);
            this.lblSignal.Text = "Signal";

            this.pnlScope.BackColor = System.Drawing.Color.Black;
            this.pnlScope.Location = new System.Drawing.Point(12, 214);
            this.pnlScope.Name = "pnlScope";
            this.pnlScope.Size = new System.Drawing.Size(376, 34);
            this.pnlScope.TabIndex = 1;

            this.grpRx.Controls.Add(this.cmbSstvMode);
            this.grpRx.Controls.Add(this.btnSstvListen);
            this.grpRx.Controls.Add(this.btnSstvResync);
            this.grpRx.Controls.Add(this.btnSstvSlant);
            this.grpRx.Controls.Add(this.chkAfc);
            this.grpRx.Controls.Add(this.chkLms);
            this.grpRx.Controls.Add(this.chkBpf);
            this.grpRx.Controls.Add(this.lblAudioIn);
            this.grpRx.Controls.Add(this.cmbAudioIn);
            this.grpRx.Location = new System.Drawing.Point(12, 256);
            this.grpRx.Name = "grpRx";
            this.grpRx.Size = new System.Drawing.Size(376, 66);
            this.grpRx.TabIndex = 2;
            this.grpRx.TabStop = false;
            this.grpRx.Text = "RX options";

            this.cmbSstvMode.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cmbSstvMode.FormattingEnabled = true;
            this.cmbSstvMode.Location = new System.Drawing.Point(12, 22);
            this.cmbSstvMode.Name = "cmbSstvMode";
            this.cmbSstvMode.Size = new System.Drawing.Size(110, 25);
            this.cmbSstvMode.TabIndex = 0;

            this.btnSstvListen.Location = new System.Drawing.Point(130, 20);
            this.btnSstvListen.Name = "btnSstvListen";
            this.btnSstvListen.Size = new System.Drawing.Size(90, 27);
            this.btnSstvListen.TabIndex = 1;
            this.btnSstvListen.Text = "Start";
            this.btnSstvListen.UseVisualStyleBackColor = true;

            this.btnSstvResync.Location = new System.Drawing.Point(228, 20);
            this.btnSstvResync.Name = "btnSstvResync";
            this.btnSstvResync.Size = new System.Drawing.Size(80, 27);
            this.btnSstvResync.TabIndex = 2;
            this.btnSstvResync.Text = "ReSync";
            this.btnSstvResync.UseVisualStyleBackColor = true;

            this.btnSstvSlant.Location = new System.Drawing.Point(316, 20);
            this.btnSstvSlant.Name = "btnSstvSlant";
            this.btnSstvSlant.Size = new System.Drawing.Size(56, 25);
            this.btnSstvSlant.TabIndex = 3;
            this.btnSstvSlant.Text = "Slant";
            this.btnSstvSlant.UseVisualStyleBackColor = true;

            this.chkAfc.AutoSize = true;
            this.chkAfc.Location = new System.Drawing.Point(12, 44);
            this.chkAfc.Name = "chkAfc";
            this.chkAfc.Size = new System.Drawing.Size(48, 21);
            this.chkAfc.TabIndex = 4;
            this.chkAfc.Text = "AFC";
            this.chkAfc.UseVisualStyleBackColor = true;

            this.chkLms.AutoSize = true;
            this.chkLms.Location = new System.Drawing.Point(66, 44);
            this.chkLms.Name = "chkLms";
            this.chkLms.Size = new System.Drawing.Size(48, 21);
            this.chkLms.TabIndex = 5;
            this.chkLms.Text = "LMS";
            this.chkLms.UseVisualStyleBackColor = true;

            this.chkBpf.AutoSize = true;
            this.chkBpf.Location = new System.Drawing.Point(120, 44);
            this.chkBpf.Name = "chkBpf";
            this.chkBpf.Size = new System.Drawing.Size(48, 21);
            this.chkBpf.TabIndex = 6;
            this.chkBpf.Text = "BPF";
            this.chkBpf.UseVisualStyleBackColor = true;

            this.lblAudioIn.AutoSize = true;
            this.lblAudioIn.Location = new System.Drawing.Point(184, 45);
            this.lblAudioIn.Name = "lblAudioIn";
            this.lblAudioIn.Size = new System.Drawing.Size(35, 17);
            this.lblAudioIn.Text = "音源";

            this.cmbAudioIn.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cmbAudioIn.FormattingEnabled = true;
            this.cmbAudioIn.Location = new System.Drawing.Point(222, 42);
            this.cmbAudioIn.Name = "cmbAudioIn";
            this.cmbAudioIn.Size = new System.Drawing.Size(142, 25);
            this.cmbAudioIn.TabIndex = 7;

            this.lblSstvStatus.AutoSize = false;
            this.lblSstvStatus.Location = new System.Drawing.Point(12, 322);
            this.lblSstvStatus.Name = "lblSstvStatus";
            this.lblSstvStatus.Size = new System.Drawing.Size(376, 14);
            this.lblSstvStatus.Text = "待机：选择模式后点击 Listening";

            this.btnSstvSave.Location = new System.Drawing.Point(12, 340);
            this.btnSstvSave.Name = "btnSstvSave";
            this.btnSstvSave.Size = new System.Drawing.Size(376, 24);
            this.btnSstvSave.TabIndex = 3;
            this.btnSstvSave.Text = "保存图像";
            this.btnSstvSave.UseVisualStyleBackColor = true;

            // ---------- grpVideo（视频监控，右栏下部） ----------
            this.pnlVideo.Controls.Add(this.pbVideo);
            this.grpVideo.Controls.Add(this.pnlVideo);
            this.grpVideo.Controls.Add(this.lblVideoSrc);
            this.grpVideo.Controls.Add(this.cmbVideoSrc);
            this.grpVideo.Controls.Add(this.txtVideoUrl);
            this.grpVideo.Controls.Add(this.lblVideoUser);
            this.grpVideo.Controls.Add(this.txtVideoUser);
            this.grpVideo.Controls.Add(this.lblVideoPwd);
            this.grpVideo.Controls.Add(this.txtVideoPwd);
            this.grpVideo.Controls.Add(this.btnVideoConnect);
            this.grpVideo.Controls.Add(this.btnVideoSnap);
            this.grpVideo.Controls.Add(this.chkVideoStamp);
            this.grpVideo.Controls.Add(this.chkVideoStream);
            this.grpVideo.Location = new System.Drawing.Point(700, 388);
            this.grpVideo.Name = "grpVideo";
            this.grpVideo.Size = new System.Drawing.Size(396, 400);
            this.grpVideo.TabIndex = 9;
            this.grpVideo.TabStop = false;
            this.grpVideo.Text = "视频监控";

            this.pnlVideo.BackColor = System.Drawing.Color.Black;
            this.pnlVideo.Location = new System.Drawing.Point(12, 24);
            this.pnlVideo.Name = "pnlVideo";
            this.pnlVideo.Size = new System.Drawing.Size(376, 200);
            this.pnlVideo.TabIndex = 0;

            this.pbVideo.Dock = System.Windows.Forms.DockStyle.Fill;
            this.pbVideo.Name = "pbVideo";
            this.pbVideo.Size = new System.Drawing.Size(376, 200);
            this.pbVideo.SizeMode = System.Windows.Forms.PictureBoxSizeMode.Zoom;
            this.pbVideo.TabIndex = 0;

            this.lblVideoSrc.AutoSize = true;
            this.lblVideoSrc.Location = new System.Drawing.Point(12, 232);
            this.lblVideoSrc.Name = "lblVideoSrc";
            this.lblVideoSrc.Size = new System.Drawing.Size(35, 17);
            this.lblVideoSrc.Text = "来源";

            this.cmbVideoSrc.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cmbVideoSrc.DrawMode = System.Windows.Forms.DrawMode.OwnerDrawFixed;
            this.cmbVideoSrc.FormattingEnabled = true;
            this.cmbVideoSrc.Location = new System.Drawing.Point(53, 229);
            this.cmbVideoSrc.Name = "cmbVideoSrc";
            this.cmbVideoSrc.Size = new System.Drawing.Size(100, 25);
            this.cmbVideoSrc.TabIndex = 1;

            this.txtVideoUrl.Location = new System.Drawing.Point(160, 229);
            this.txtVideoUrl.Name = "txtVideoUrl";
            this.txtVideoUrl.Size = new System.Drawing.Size(213, 23);
            this.txtVideoUrl.TabIndex = 2;
            this.txtVideoUrl.PlaceholderText = "IP:554/live/ch00_0";

            this.lblVideoUser.AutoSize = true;
            this.lblVideoUser.Location = new System.Drawing.Point(12, 262);
            this.lblVideoUser.Name = "lblVideoUser";
            this.lblVideoUser.Size = new System.Drawing.Size(35, 17);
            this.lblVideoUser.Text = "用户名";

            this.txtVideoUser.Location = new System.Drawing.Point(53, 259);
            this.txtVideoUser.Name = "txtVideoUser";
            this.txtVideoUser.Size = new System.Drawing.Size(118, 23);
            this.txtVideoUser.TabIndex = 3;

            this.lblVideoPwd.AutoSize = true;
            this.lblVideoPwd.Location = new System.Drawing.Point(183, 262);
            this.lblVideoPwd.Name = "lblVideoPwd";
            this.lblVideoPwd.Size = new System.Drawing.Size(35, 17);
            this.lblVideoPwd.Text = "密码";

            this.txtVideoPwd.Location = new System.Drawing.Point(224, 259);
            this.txtVideoPwd.Name = "txtVideoPwd";
            this.txtVideoPwd.Size = new System.Drawing.Size(149, 23);
            this.txtVideoPwd.TabIndex = 4;
            this.txtVideoPwd.PasswordChar = '•';

            this.btnVideoConnect.Location = new System.Drawing.Point(12, 292);
            this.btnVideoConnect.Name = "btnVideoConnect";
            this.btnVideoConnect.Size = new System.Drawing.Size(170, 26);
            this.btnVideoConnect.TabIndex = 5;
            this.btnVideoConnect.Text = "连接";
            this.btnVideoConnect.UseVisualStyleBackColor = true;

            this.btnVideoSnap.Location = new System.Drawing.Point(196, 292);
            this.btnVideoSnap.Name = "btnVideoSnap";
            this.btnVideoSnap.Size = new System.Drawing.Size(180, 26);
            this.btnVideoSnap.TabIndex = 6;
            this.btnVideoSnap.Text = "拍照";
            this.btnVideoSnap.UseVisualStyleBackColor = true;

            this.chkVideoStamp.AutoSize = true;
            this.chkVideoStamp.Checked = false;
            this.chkVideoStamp.Location = new System.Drawing.Point(12, 324);
            this.chkVideoStamp.Name = "chkVideoStamp";
            this.chkVideoStamp.Size = new System.Drawing.Size(90, 21);
            this.chkVideoStamp.TabIndex = 7;
            this.chkVideoStamp.Text = "叠加时间戳";
            this.chkVideoStamp.UseVisualStyleBackColor = true;

            this.chkVideoStream.AutoSize = true;
            this.chkVideoStream.Location = new System.Drawing.Point(170, 324);
            this.chkVideoStream.Name = "chkVideoStream";
            this.chkVideoStream.Size = new System.Drawing.Size(138, 21);
            this.chkVideoStream.TabIndex = 8;
            this.chkVideoStream.Text = "MJPEG 实时流";
            this.chkVideoStream.UseVisualStyleBackColor = true;

            this.lblVideoStatus.AutoSize = false;
            this.lblVideoStatus.Location = new System.Drawing.Point(12, 344);
            this.lblVideoStatus.Name = "lblVideoStatus";
            this.lblVideoStatus.Size = new System.Drawing.Size(376, 30);
            this.lblVideoStatus.Text = "待机：连接后自动取流";

            // ---------- Form1 ----------
            this.AutoScaleDimensions = new System.Drawing.SizeF(96F, 96F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Dpi;
            this.ClientSize = new System.Drawing.Size(1320, 900);
            this.MinimumSize = new System.Drawing.Size(1180, 800);
            this.Controls.Add(this.lblMotto);
            this.Controls.Add(this.grpSat);
            this.Controls.Add(this.grpRig);
            this.Controls.Add(this.grpQth);
            this.Controls.Add(this.grpSerial);
            this.Controls.Add(this.grpGimbal);
            this.Controls.Add(this.grpCtrl);
            this.Controls.Add(this.grpPass);
            this.Controls.Add(this.grpConfig);
            this.Controls.Add(this.grpSky);
            this.Controls.Add(this.grpSstv);
            this.Controls.Add(this.grpVideo);
            this.Name = "Form1";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
            this.Text = "BH8QYZ的业余卫星追踪软件";

            this.grpSat.ResumeLayout(false);
            this.grpSat.PerformLayout();
            this.grpRig.ResumeLayout(false);
            this.grpRig.PerformLayout();
            this.grpSerial.ResumeLayout(false);
            this.grpSerial.PerformLayout();
            this.grpGimbal.ResumeLayout(false);
            this.grpGimbal.PerformLayout();
            this.grpQth.ResumeLayout(false);
            this.grpQth.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.numLat)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.numLon)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.numAlt)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.numMinEl)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.numMaxEl)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.numGAddr)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.numPanSpeed)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.numTiltSpeed)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.numOffset)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.numHomePreset)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.numHomeAz)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.numHomeEl)).EndInit();
            this.grpCtrl.ResumeLayout(false);
            this.grpPass.ResumeLayout(false);
            this.grpPass.PerformLayout();
            this.grpConfig.ResumeLayout(false);
            this.grpConfig.PerformLayout();
            this.grpSky.ResumeLayout(false);
            this.grpSstv.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)(this.picSstv)).EndInit();
            this.grpRx.ResumeLayout(false);
            this.grpRx.PerformLayout();
            this.grpVideo.ResumeLayout(false);
            this.grpVideo.PerformLayout();
            this.ResumeLayout(false);
        }
    }
}
