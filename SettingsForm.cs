using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace SatControl
{
    /// <summary>设置对话框回填/回写的数据模型。</summary>
    public class SettingsData
    {
        public double QthLat = 0;
        public double QthLon = 0;
        public double QthAltM = 800;

        public byte PelcoAddr = 1;
        public int PanSpeed = 32;
        public int TiltSpeed = 32;
        public double OffsetAngle = -36;
        public double MinEl = 0;
        public double MaxEl = 90;
        public byte HomePreset = 1;
        public double HomeAz = 0;
        public double HomeEl = 0;
        public bool AutoRth = false;

        public string RigModel = "";
        public int RigIndex = 1;
    }

    /// <summary>
    /// 参数设置窗体：观测站坐标 / 云台天线 / 归位 / 电台。
    /// 纯代码布局，确认后由主窗把 Values 应用回运行状态并持久化。
    /// </summary>
    public class SettingsForm : Form
    {
        private readonly TextBox _txtLat = new TextBox();
        private readonly TextBox _txtLon = new TextBox();
        private readonly TextBox _txtAlt = new TextBox();

        private readonly TextBox _txtAddr = new TextBox();
        private readonly TextBox _txtPanSpd = new TextBox();
        private readonly TextBox _txtTiltSpd = new TextBox();
        private readonly TextBox _txtOffset = new TextBox();
        private readonly TextBox _txtMinEl = new TextBox();
        private readonly TextBox _txtMaxEl = new TextBox();
        private readonly TextBox _txtHomePreset = new TextBox();
        private readonly TextBox _txtHomeAz = new TextBox();
        private readonly TextBox _txtHomeEl = new TextBox();
        private readonly CheckBox _chkAutoRth = new CheckBox();

        private readonly TextBox _txtRigModel = new TextBox();
        private readonly NumericUpDown _numRigIndex = new NumericUpDown();

        public SettingsData Values { get; private set; }

        public SettingsForm(SettingsData src)
        {
            Values = src;
            Text = "参数设置";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            Width = 470;
            Height = 620;
            Font = new Font("Microsoft YaHei", 9F);

            int y = 12;
            var qth = Section("观测站坐标（QTH）", 3, ref y);
            Row(qth, 0, "纬度 °（北正）", _txtLat, Values.QthLat.ToString("F4"));
            Row(qth, 1, "经度 °（东正）", _txtLon, Values.QthLon.ToString("F4"));
            Row(qth, 2, "海拔 米", _txtAlt, Values.QthAltM.ToString("F0"));

            var gim = Section("云台 / 天线（PELCO-D）", 6, ref y);
            Row(gim, 0, "云台地址 1-255", _txtAddr, Values.PelcoAddr.ToString());
            Row(gim, 1, "水平速度 1-63", _txtPanSpd, Values.PanSpeed.ToString());
            Row(gim, 2, "垂直速度 1-63", _txtTiltSpd, Values.TiltSpeed.ToString());
            Row(gim, 3, "天线纠偏角度 °", _txtOffset, Values.OffsetAngle.ToString("F1"));
            Row(gim, 4, "最小仰角 °", _txtMinEl, Values.MinEl.ToString("F0"));
            Row(gim, 5, "最大仰角 °", _txtMaxEl, Values.MaxEl.ToString("F0"));

            var home = Section("追星结束归位", 4, ref y);
            Row(home, 0, "归位预置位号", _txtHomePreset, Values.HomePreset.ToString());
            Row(home, 1, "归位方位角 °", _txtHomeAz, Values.HomeAz.ToString("F1"));
            Row(home, 2, "归位仰角 °", _txtHomeEl, Values.HomeEl.ToString("F1"));
            _chkAutoRth.AutoSize = true;
            _chkAutoRth.Text = "过境结束后自动归位";
            _chkAutoRth.Checked = Values.AutoRth;
            _chkAutoRth.Location = new Point(16, 3 * 26 + 16);
            home.Controls.Add(_chkAutoRth);

            var rig = Section("电台（OmniRig CAT）", 2, ref y);
            Row(rig, 0, "电台型号/备注", _txtRigModel, Values.RigModel);
            _numRigIndex.Minimum = 1;
            _numRigIndex.Maximum = 2;
            _numRigIndex.Value = Math.Max(1, Math.Min(2, Values.RigIndex));
            Row(rig, 1, "OmniRig Rig 编号", _numRigIndex, Values.RigIndex.ToString());

            var btnOk = new Button { Text = "确定", DialogResult = DialogResult.OK, Width = 120, Height = 30 };
            var btnCancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Width = 120, Height = 30 };
            btnOk.Location = new Point(120, y + 6);
            btnCancel.Location = new Point(250, y + 6);
            btnOk.Click += (s, e) => { if (!ValidateInput()) { DialogResult = DialogResult.None; return; } ApplyValues(); };
            Controls.Add(btnOk);
            Controls.Add(btnCancel);
            AcceptButton = btnOk;
            CancelButton = btnCancel;
        }

        private GroupBox Section(string title, int rows, ref int y)
        {
            var h = 18 + rows * 26 + 8;
            var g = new GroupBox { Text = title, Location = new Point(12, y), Width = 430, Height = h, Font = Font };
            Controls.Add(g);
            y += h + 10;
            return g;
        }

        private static void Row(GroupBox g, int idx, string label, System.Windows.Forms.Control input, string val)
        {
            var lbl = new Label { Text = label, AutoSize = true, Location = new Point(14, idx * 26 + 18), Width = 130 };
            input.Location = new Point(150, idx * 26 + 15);
            input.Width = 250;
            if (input is TextBox t) t.Text = val;
            g.Controls.Add(lbl);
            g.Controls.Add(input);
        }

        private static double ParseD(TextBox t, double def) =>
            double.TryParse(t.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : def;
        private static int ParseI(TextBox t, int def) =>
            int.TryParse(t.Text.Trim(), out var d) ? d : def;

        private bool ValidateInput()
        {
            if (double.IsNaN(ParseD(_txtLat, double.NaN)) || Math.Abs(ParseD(_txtLat, 999)) > 90) { MessageBox.Show("纬度需在 -90 ~ 90 之间"); return false; }
            if (Math.Abs(ParseD(_txtLon, 999)) > 180) { MessageBox.Show("经度需在 -180 ~ 180 之间"); return false; }
            if (ParseI(_txtAddr, 0) < 1 || ParseI(_txtAddr, 255) > 255) { MessageBox.Show("云台地址需在 1-255"); return false; }
            return true;
        }

        private void ApplyValues()
        {
            Values.QthLat = ParseD(_txtLat, Values.QthLat);
            Values.QthLon = ParseD(_txtLon, Values.QthLon);
            Values.QthAltM = ParseD(_txtAlt, Values.QthAltM);
            Values.PelcoAddr = (byte)Math.Max(1, Math.Min(255, ParseI(_txtAddr, 1)));
            Values.PanSpeed = Math.Max(1, Math.Min(63, ParseI(_txtPanSpd, 32)));
            Values.TiltSpeed = Math.Max(1, Math.Min(63, ParseI(_txtTiltSpd, 32)));
            Values.OffsetAngle = ParseD(_txtOffset, Values.OffsetAngle);
            Values.MinEl = Math.Max(0, ParseD(_txtMinEl, 0));
            Values.MaxEl = Math.Min(90, ParseD(_txtMaxEl, 90));
            Values.HomePreset = (byte)Math.Max(1, Math.Min(255, ParseI(_txtHomePreset, 1)));
            Values.HomeAz = Normalize(ParseD(_txtHomeAz, 0));
            Values.HomeEl = Math.Max(0, Math.Min(90, ParseD(_txtHomeEl, 0)));
            Values.AutoRth = _chkAutoRth.Checked;
            Values.RigModel = _txtRigModel.Text.Trim();
            Values.RigIndex = (int)_numRigIndex.Value;
        }

        private static double Normalize(double az)
        {
            az %= 360;
            return az < 0 ? az + 360 : az;
        }
    }
}
