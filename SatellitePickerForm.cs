using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;

namespace SatControl
{
    /// <summary>
    /// 选星面板（二级弹窗）：分组可搜索列表 + 详情卡 + 自定义中继行内编辑。
    /// 纯代码布局，沿用软件深色主题；确认后由主窗读取 <see cref="Selected"/> 回填工作副本。
    /// </summary>
    public class SatellitePickerForm : Form
    {
        /// <summary>标准 CTCSS 频点（Hz），首项为空=关闭；与 Form1.CtcssFrequencies 一致。</summary>
        public static readonly string[] CtcssOptions =
        {
            "67.0", "71.9", "74.4", "77.0", "79.7", "82.5", "85.4", "88.5",
            "91.5", "94.8", "97.4", "100.0", "103.5", "107.2", "110.9", "114.8",
            "118.8", "123.0", "127.3", "131.8", "136.5", "141.3", "146.2", "151.4",
            "156.7", "162.2", "167.9", "173.8", "179.9", "186.2", "192.8", "203.5",
            "210.7", "218.1", "225.7", "233.6", "241.8", "250.3"
        };

        private static readonly string[] DirOptions = { "—", "V/U", "U/V", "V/V", "UHF", "VHF", "400M", "GEO" };
        private static readonly string[] ModeOptions = { "FM", "SSB", "CW", "DIG", "SSTV", "SSDV", "信标" };

        private readonly ThemeSkin _skin;
        private readonly List<SatListEntry> _entries;
        private readonly List<SatelliteEntry> _relays;
        private SatListEntry _sel;
        private readonly HashSet<SatGroup> _collapsed = new HashSet<SatGroup>();
        private int _y;

        private TextBox _txtSearch;
        private Label _lblCount;
        private Panel _pnlList;
        private Panel _pnlDetail;
        private ComboBox _cmbCh;
        private Label _lblChLabel;
        private Label _lblTx;
        private Label _lblName, _lblGroup, _lblDir, _lblMode, _lblDown, _lblUp, _lblCtcss, _lblRxCtcss;
        private Label _lblRxCtcssRow;
        private Label _lblRxCtcssKey;
        private Button _btnOk;
        private Button _btnCancel;
        private Panel _bar;

        /// <summary>面板确认后选中的条目；取消为 null。</summary>
        public SatListEntry Selected { get; private set; }

        /// <summary>中继列表被增删改后回调主窗持久化。</summary>
        public event Action RelaysChanged;
        /// <summary>非模态：确认选中后回调。</summary>
        public event Action<SatListEntry> Picked;

        public SatellitePickerForm(List<SatListEntry> entries, List<SatelliteEntry> relays,
            SatelliteEntry current, ThemeSkin skin)
        {
            _skin = skin ?? Themes.DarkSkin();
            _entries = entries ?? new List<SatListEntry>();
            _relays = relays ?? new List<SatelliteEntry>();

            // 非模态复用：标题栏关闭仅隐藏，不销毁
            FormClosing += (s, ev) => { if (Visible) { ev.Cancel = true; Hide(); } };

            // 卫星分组默认折叠；自定义中继条目较少，保持展开
            foreach (var g in SatListModel.GroupOrder)
                if (g != SatGroup.Relay) _collapsed.Add(g);

            BuildUi();
            SelectCurrent(current);
            Rebuild();
            RefreshDetail();
        }

        private void BuildUi()
        {
            var s = _skin;
            Text = "选择卫星 / 转发器";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false; MinimizeBox = false;
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Microsoft YaHei UI", 9F);
            ClientSize = new Size(1900, 720);
            BackColor = s.FormBg; ForeColor = s.Text;

            // 左栏（填充）
            var left = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 0, 10, 0), BackColor = s.FormBg };
            var tools = new Panel { Dock = DockStyle.Top, Height = 52, BackColor = s.FormBg };
            _txtSearch = new TextBox
            {
                Location = new Point(0, 12), Width = 280, BackColor = s.InputBg, ForeColor = s.InputText,
                BorderStyle = BorderStyle.FixedSingle,
                PlaceholderText = "搜索名称 / 频率 / 模式 / 标签"
            };
            _txtSearch.TextChanged += (e, a) => Rebuild();
            _lblCount = new Label { Location = new Point(292, 16), AutoSize = true, ForeColor = s.SubText };
            // 用 Panel+Label 仿按钮（绕开 Flat Button 文字色被主题覆盖的渲染问题）
            var pnlToggle = new Panel { Location = new Point(360, 8), Size = new Size(240, 36), BackColor = s.ButtonBg, Cursor = Cursors.Hand };
            var lblToggle = new Label
            {
                Text = "折叠/展开", Dock = DockStyle.Fill, ForeColor = Color.FromArgb(232, 241, 255),
                TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.Hand
            };
            pnlToggle.Controls.Add(lblToggle);
            EventHandler toggleClick = (e, a) => ToggleAll();
            pnlToggle.Click += toggleClick;
            lblToggle.Click += toggleClick;
            tools.Controls.Add(_txtSearch); tools.Controls.Add(_lblCount); tools.Controls.Add(pnlToggle);

            _pnlList = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = s.FormBg };
            _pnlList.HorizontalScroll.Enabled = false;
            _pnlList.HorizontalScroll.Visible = false;
            left.Controls.Add(_pnlList); left.Controls.Add(tools);
            left.Controls.SetChildIndex(_pnlList, 0);

            // 右栏详情（固定宽，约为原宽的 2/3）
            var right = new Panel { Dock = DockStyle.Right, Width = 480, Padding = new Padding(10, 0, 0, 0), BackColor = s.FormBg };
            _pnlDetail = new Panel { Dock = DockStyle.Fill, BackColor = s.CardBg, Padding = new Padding(16, 14, 16, 14) };

            _bar = new Panel { Dock = DockStyle.Bottom, Height = 66, BackColor = s.FormBg };
            _btnOk = new Button
            {
                Text = "选定", Size = new Size(120, 44), Location = new Point(0, 11),
                FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(56, 130, 220), ForeColor = Color.White,
                UseVisualStyleBackColor = false, Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleCenter, Padding = new Padding(0)
            };
            _btnOk.FlatAppearance.BorderColor = s.CardBorder;
            _btnOk.Click += (e, a) => Confirm();
            _btnCancel = new Button
            {
                Text = "取消", Size = new Size(120, 44), Location = new Point(0, 11),
                FlatStyle = FlatStyle.Flat, BackColor = s.ButtonBg, ForeColor = s.ButtonText,
                UseVisualStyleBackColor = false, TextAlign = ContentAlignment.MiddleCenter, Padding = new Padding(0)
            };
            _btnCancel.FlatAppearance.BorderColor = s.CardBorder;
            _btnCancel.Click += (e, a) => { Selected = null; Hide(); };
            _bar.Controls.Add(_btnOk); _bar.Controls.Add(_btnCancel);
            right.Controls.Add(_pnlDetail); right.Controls.Add(_bar);
            right.Controls.SetChildIndex(_pnlDetail, 0);

            Controls.Add(left); Controls.Add(right);
            Controls.SetChildIndex(left, 0);
            _bar.Resize += (e, a) => PositionBarButtons();
            Shown += (e, a) => { PositionBarButtons(); CenterToOwner(); Rebuild(); };

            BuildDetailRows();
        }

        private void PositionBarButtons()
        {
            if (_bar == null) return;
            _btnCancel.Left = _bar.Width - 130;
            _btnOk.Left = _btnCancel.Left - 130;
        }

        /// <summary>非模态弹窗在主窗客户区居中（CenterParent 兜底，避免落在屏幕左上角）。</summary>
        private void CenterToOwner()
        {
            var owner = Owner as Form;
            if (owner == null) return;
            var r = owner.RectangleToScreen(owner.ClientRectangle);
            Left = r.Left + (r.Width - Width) / 2;
            Top = r.Top + (r.Height - Height) / 2;
        }

        private void BuildDetailRows()
        {
            var s = _skin;
            int y = 14;
            void Row(out Label val, string key, int h = 34)
            {
                var k = new Label { Location = new Point(16, y), Size = new Size(120, h), ForeColor = s.SubText, TextAlign = ContentAlignment.MiddleLeft };
                val = new Label { Location = new Point(140, y), Size = new Size(220, h), ForeColor = s.Text, TextAlign = ContentAlignment.MiddleRight, AutoEllipsis = true };
                k.Text = key;
                _pnlDetail.Controls.Add(k); _pnlDetail.Controls.Add(val);
                y += h;
            }
            Row(out _lblName, "名称");
            Row(out _lblGroup, "所属分组");
            Row(out _lblDir, "频段方向");
            Row(out _lblMode, "模式");
            Row(out _lblDown, "下行 MHz");
            Row(out _lblUp, "上行 MHz");
            Row(out _lblCtcss, "发射亚音");
            // 接收亚音行（仅中继显示，需整体隐藏左侧标签）
            _lblRxCtcssKey = new Label { Location = new Point(16, y), Size = new Size(120, 34), ForeColor = s.SubText, Text = "接收亚音", TextAlign = ContentAlignment.MiddleLeft };
            _lblRxCtcssRow = new Label { Location = new Point(140, y), Size = new Size(220, 34), ForeColor = s.Text, TextAlign = ContentAlignment.MiddleRight, AutoEllipsis = true };
            _pnlDetail.Controls.Add(_lblRxCtcssKey); _pnlDetail.Controls.Add(_lblRxCtcssRow);
            y += 34;
            _lblRxCtcss = _lblRxCtcssRow;

            _lblChLabel = new Label { Location = new Point(16, y + 2), Size = new Size(420, 30), ForeColor = s.SubText, Text = "转发器 / 频道（二级下拉）" };
            _cmbCh = new ComboBox
            {
                Location = new Point(16, y + 76), Width = 400, Height = 40, DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat, BackColor = s.InputBg, ForeColor = s.InputText
            };
            _cmbCh.SelectedIndexChanged += (e, a) => OnChannelPick();
            _pnlDetail.Controls.Add(_lblChLabel); _pnlDetail.Controls.Add(_cmbCh);

            _lblTx = new Label { Location = new Point(16, y + 140), Size = new Size(420, 40), ForeColor = s.Text, TextAlign = ContentAlignment.MiddleLeft };
            _pnlDetail.Controls.Add(_lblTx);
        }

        private void SelectCurrent(SatelliteEntry current)
        {
            if (current == null) { _sel = _entries.FirstOrDefault(e => !e.IsRelay); return; }
            _sel = _entries.FirstOrDefault(e => e.Key == current.Key &&
                (e.Channel == null || IsSameChannel(e.Channel, current)));
            if (_sel == null) _sel = _entries.FirstOrDefault(e => e.Key == current.Key);
            if (_sel == null) _sel = _entries.FirstOrDefault(e => !e.IsRelay);
        }

        private static bool IsSameChannel(SatChannel ch, SatelliteEntry cur)
        {
            return Math.Abs(ch.DownMHz - cur.DownMHz) < 0.0005 && Math.Abs(ch.UpMHz - cur.UpMHz) < 0.0005;
        }

        // ---------- 列表重建 ----------
        private void Rebuild()
        {
            _pnlList.Controls.Clear();
            _y = 0;
            string q = (_txtSearch.Text ?? "").Trim().ToLowerInvariant();

            int total = 0;
            foreach (var g in SatListModel.GroupOrder)
            {
                var pool = _entries.Where(e => e.Group == g).ToList();
                if (!string.IsNullOrEmpty(q))
                    pool = pool.Where(e => Matches(e, q)).ToList();
                if (pool.Count == 0 && g != SatGroup.Relay) continue;

                bool collapsed = _collapsed.Contains(g);
                var head = BuildGroupHead(g, pool.Count, collapsed);
                head.Location = new Point(0, _y);
                _y += head.Height + 6;
                _pnlList.Controls.Add(head);

                if (!collapsed)
                {
                    if (g == SatGroup.Relay) BuildRelayBlock(pool);
                    else
                    {
                        foreach (var e in pool) { BuildSatRow(e); total++; }
                    }
                }
                total += pool.Count;
            }
            _lblCount.Text = "共 " + total + " 条";
            _pnlList.HorizontalScroll.Enabled = false;
            _pnlList.HorizontalScroll.Visible = false;
            _pnlList.HorizontalScroll.Value = 0;
            _pnlList.AutoScrollPosition = new Point(0, 0);
        }

        private static bool Matches(SatListEntry e, string q)
        {
            var hay = (e.Name + " " + e.Dir + " " + e.Mode + " " + string.Join(" ", e.Tags)).ToLowerInvariant();
            return hay.Contains(q);
        }

        private Panel BuildGroupHead(SatGroup g, int count, bool collapsed)
        {
            var s = _skin;
            var head = new Panel
            {
                Height = 56, Width = ListWidth(), BackColor = s.InputBg, Margin = new Padding(0, 6, 0, 0)
            };
            var arrow = new Label { Text = collapsed ? "▶" : "▼", Location = new Point(8, 0), Size = new Size(16, 56), ForeColor = s.SubText, TextAlign = ContentAlignment.MiddleCenter };
            var name = new Label { Text = SatListEntry.GroupLabel(g), Location = new Point(28, 0), Size = new Size(360, 56), ForeColor = s.Text, Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
            var num = new Label { Text = count.ToString(), Location = new Point(392, 0), Size = new Size(60, 56), ForeColor = s.SubText, TextAlign = ContentAlignment.MiddleLeft };
            head.Controls.Add(arrow); head.Controls.Add(name); head.Controls.Add(num);

            if (g == SatGroup.Relay)
            {
                // Panel+Label 仿按钮（Flat Button 文字色会被主题覆盖压暗，与折叠按钮同方案）
                var pnlAdd = new Panel
                {
                    Location = new Point(head.Width - 158, 10), Size = new Size(150, 36),
                    BackColor = s.ButtonBg, Cursor = Cursors.Hand, BorderStyle = BorderStyle.FixedSingle
                };
                var lblAdd = new Label
                {
                    Text = "＋ 新增中继", Dock = DockStyle.Fill, ForeColor = s.Accent,
                    TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.Hand
                };
                pnlAdd.Controls.Add(lblAdd);
                EventHandler addClick = (e, a) => AddRelay();
                pnlAdd.Click += addClick;
                lblAdd.Click += addClick;
                head.Controls.Add(pnlAdd);
                head.Click += (e, a) => ToggleGroup(g);
                foreach (System.Windows.Forms.Control c in head.Controls)
                {
                    if (ReferenceEquals(c, pnlAdd)) continue;
                    c.Click += (e, a) => ToggleGroup(g);
                }
                return head;
            }

            head.Click += (e, a) => ToggleGroup(g);
            foreach (System.Windows.Forms.Control c in head.Controls) c.Click += (e, a) => ToggleGroup(g);
            return head;
        }

        private void ToggleGroup(SatGroup g)
        {
            if (_collapsed.Contains(g)) _collapsed.Remove(g); else _collapsed.Add(g);
            Rebuild();
        }

        private void ToggleAll()
        {
            bool expand = _collapsed.Count > 0;
            _collapsed.Clear();
            if (!expand) foreach (var g in SatListModel.GroupOrder) _collapsed.Add(g);
            Rebuild();
        }

        // ---------- 卫星行 ----------
        private void BuildSatRow(SatListEntry e)
        {
            var s = _skin;
            var row = new Panel
            {
                Height = 56, Width = ListWidth(), Location = new Point(0, _y),
                BackColor = ReferenceEquals(e, _sel) ? HlColor(s) : s.FormBg,
                Margin = new Padding(0, 2, 0, 0), Tag = e
            };
            _y += row.Height + 2;
            bool multi = e.Channel != null;
            var name = new Label
            {
                Location = new Point(12, 0), Size = new Size(240, 56), ForeColor = s.Text,
                Text = (multi ? "〔频道〕 " : "") + e.Name, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true
            };
            var dir = new Label { Location = new Point(264, 0), Size = new Size(64, 56), ForeColor = s.SubText, Text = ShortDir(e.Dir), TextAlign = ContentAlignment.MiddleCenter };
            var mode = new Label { Location = new Point(336, 0), Size = new Size(80, 56), ForeColor = ModeColor(e.Mode), Text = e.Mode, TextAlign = ContentAlignment.MiddleCenter };
            var down = new Label { Location = new Point(422, 0), Size = new Size(120, 56), ForeColor = s.Text, Text = e.DownMHz.ToString("F3"), TextAlign = ContentAlignment.MiddleRight };
            var tags = new Label
            {
                Location = new Point(552, 0), Size = new Size(row.Width - 564, 56), ForeColor = s.SubText,
                Text = string.Join("  ", e.Tags), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true
            };
            row.Controls.Add(name); row.Controls.Add(dir); row.Controls.Add(mode); row.Controls.Add(down); row.Controls.Add(tags);

            row.Click += (ev, a) => SelectEntry(e);
            name.Click += (ev, a) => SelectEntry(e);
            row.DoubleClick += (ev, a) => { SelectEntry(e); Confirm(); };
            _pnlList.Controls.Add(row);
        }

        /// <summary>列表可视宽度（预留纵向滚动条余量，避免触发横向滚动条）。</summary>
        private int ListWidth() => Math.Max(0, _pnlList.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 2);

        private static Color HlColor(ThemeSkin s) => Color.FromArgb(16, 48, 74);

        private Color ModeColor(string m)
        {
            switch (m)
            {
                case "FM": return _skin.Accent;
                case "SSB": return Color.FromArgb(91, 227, 166);
                case "CW": return Color.FromArgb(199, 146, 255);
                case "DIG": return Color.FromArgb(255, 200, 87);
                case "SSTV": case "SSDV": return Color.FromArgb(127, 180, 255);
                default: return Color.FromArgb(138, 153, 172);
            }
        }

        // ---------- 中继块（行内编辑） ----------
        private void BuildRelayBlock(List<SatListEntry> pool)
        {
            var s = _skin;
            if (pool.Count == 0)
            {
                var empty = new Label { Location = new Point(12, _y + 8), Size = new Size(ListWidth() - 24, 40), ForeColor = s.SubText, Text = "暂无自定义中继，点右侧「＋ 新增中继」添加。", TextAlign = ContentAlignment.MiddleLeft };
                _y += 40;
                _pnlList.Controls.Add(empty);
                return;
            }
            // 表头
            var head = new Panel { Height = 50, Width = ListWidth(), Location = new Point(0, _y), BackColor = s.InputBg };
            _y += head.Height + 2;
            string[] heads = { "名称", "方向", "模式", "中继发(电台收)", "中继收(电台发)", "发射亚音", "接收亚音" };
            int[] hx = { 12, 226, 320, 436, 612, 788, 914 };
            int[] hw = { 210, 88, 110, 170, 170, 120, 120 };
            for (int i = 0; i < heads.Length; i++)
            {
                var h = new Label { Location = new Point(hx[i], 0), Size = new Size(hw[i], 50), ForeColor = s.SubText, Text = heads[i], TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Microsoft YaHei UI", 8F), AutoEllipsis = false };
                head.Controls.Add(h);
            }
            _pnlList.Controls.Add(head);

            foreach (var e in pool) BuildRelayRow(e);
        }

        private void BuildRelayRow(SatListEntry e)
        {
            var s = _skin;
            var row = new Panel
            {
                Height = 58, Width = ListWidth(), Location = new Point(0, _y),
                BackColor = ReferenceEquals(e, _sel) ? HlColor(s) : s.FormBg, Tag = e
            };
            _y += row.Height + 2;

            var txtName = new TextBox { Location = new Point(12, 17), Width = 210, BackColor = s.InputBg, ForeColor = s.InputText, Text = e.Name, BorderStyle = BorderStyle.FixedSingle };
            var cmbDir = new ComboBox { Location = new Point(226, 17), Width = 88, DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = s.InputBg, ForeColor = s.InputText };
            var cmbMode = new ComboBox { Location = new Point(320, 17), Width = 110, DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = s.InputBg, ForeColor = s.InputText };
            var txtDown = new TextBox { Location = new Point(436, 17), Width = 170, BackColor = s.InputBg, ForeColor = s.InputText, Text = F(e.DownMHz), BorderStyle = BorderStyle.FixedSingle };
            var txtUp = new TextBox { Location = new Point(612, 17), Width = 170, BackColor = s.InputBg, ForeColor = s.InputText, Text = F(e.UpMHz), BorderStyle = BorderStyle.FixedSingle };
            var cmbCt = new ComboBox { Location = new Point(788, 17), Width = 120, DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = s.InputBg, ForeColor = s.InputText };
            var cmbRx = new ComboBox { Location = new Point(914, 17), Width = 120, DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = s.InputBg, ForeColor = s.InputText };
            var btnDel = new Button { Location = new Point(1034, 12), Width = 44, Height = 34, Text = "🗑", Font = new Font("Microsoft YaHei UI", 12F), FlatStyle = FlatStyle.Flat, ForeColor = Color.FromArgb(255, 107, 107), BackColor = s.FormBg, UseVisualStyleBackColor = false, TextAlign = ContentAlignment.MiddleCenter, Padding = new Padding(0) };
            btnDel.FlatAppearance.BorderSize = 0;

            cmbDir.Items.AddRange(DirOptions);
            cmbMode.Items.AddRange(ModeOptions);
            FillCtcss(cmbCt, e.Ctcss);
            FillCtcss(cmbRx, e.RxCtcss);
            cmbDir.SelectedItem = e.Dir;
            cmbMode.SelectedItem = e.Mode;

            txtName.TextChanged += (ev, a) => { e.Name = txtName.Text; e.Base.Name = txtName.Text; RelayChanged(); };
            cmbDir.SelectedIndexChanged += (ev, a) => { e.Dir = cmbDir.SelectedItem?.ToString(); e.Base.Dir = e.Dir; RelayChanged(); };
            cmbMode.SelectedIndexChanged += (ev, a) => { e.Mode = cmbMode.SelectedItem?.ToString(); e.Base.DownMode = e.Mode; e.Base.UpMode = e.Mode; RelayChanged(); };
            txtDown.TextChanged += (ev, a) => { if (TryParseMhz(txtDown.Text, out var d)) { e.DownMHz = d; e.Base.DownMHz = d; RelayChanged(); } };
            txtUp.TextChanged += (ev, a) => { if (TryParseMhz(txtUp.Text, out var u)) { e.UpMHz = u; e.Base.UpMHz = u; RelayChanged(); } };
            cmbCt.SelectedIndexChanged += (ev, a) => { e.Ctcss = (cmbCt.SelectedItem?.ToString() == "—") ? "" : cmbCt.SelectedItem?.ToString(); e.Base.Ctcss = e.Ctcss; RelayChanged(); };
            cmbRx.SelectedIndexChanged += (ev, a) => { e.RxCtcss = (cmbRx.SelectedItem?.ToString() == "—") ? "" : cmbRx.SelectedItem?.ToString(); e.Base.RxCtcss = e.RxCtcss; RelayChanged(); };
            btnDel.Click += (ev, a) => DeleteRelay(e);

            row.Controls.AddRange(new System.Windows.Forms.Control[] { txtName, cmbDir, cmbMode, txtDown, txtUp, cmbCt, cmbRx, btnDel });
            row.Click += (ev, a) => SelectEntry(e);
            _pnlList.Controls.Add(row);
        }

        private void FillCtcss(ComboBox cb, string cur)
        {
            cb.Items.Clear();
            cb.Items.Add("—");
            foreach (var f in CtcssOptions) cb.Items.Add(f);
            cb.SelectedItem = string.IsNullOrEmpty(cur) ? "—" : cur;
        }

        private static string F(double mhz) => mhz > 0 ? mhz.ToString("F3") : "—";

        private static string ShortDir(string d)
        {
            if (string.IsNullOrWhiteSpace(d)) return d;
            return d.Replace("VHF", "V").Replace("UHF", "U").Replace("400M", "400").Replace("2.4G", "L").Replace("10G", "S");
        }

        private static bool TryParseMhz(string text, out double mhz)
        {
            mhz = 0;
            if (string.IsNullOrWhiteSpace(text) || text.Trim() == "—") return false;
            return double.TryParse(text.Trim(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out mhz);
        }

        private void AddRelay()
        {
            var r = new SatelliteEntry
            {
                Key = "__RELAY_" + Guid.NewGuid().ToString("N").Substring(0, 8),
                Name = "新中继 " + (_relays.Count + 1),
                Dir = "V/U",
                DownMode = "FM", UpMode = "FM",
                DownMHz = 0, UpMHz = 0,
                Transponder = "FM", Note = "自定义中继", IsRelay = true
            };
            _relays.Add(r);
            var e = new SatListEntry
            {
                Base = r, Key = r.Key, Name = r.Name, Dir = r.Dir, Mode = "FM",
                DownMHz = 0, UpMHz = 0, Ctcss = "", RxCtcss = "", Tx = true, IsRelay = true, Group = SatGroup.Relay
            };
            _entries.Add(e);
            _collapsed.Remove(SatGroup.Relay);
            Rebuild();
            SelectEntry(e);
            RelayChanged();
        }

        private void DeleteRelay(SatListEntry e)
        {
            if (!ShowDarkConfirm("删除中继", "删除该自定义中继？")) return;
            _relays.Remove(e.Base);
            _entries.Remove(e);
            if (ReferenceEquals(_sel, e)) _sel = null;
            Rebuild();
            RelayChanged();
        }

        /// <summary>深色主题双按钮确认框：点「删除」返回 true，点「取消」/关闭返回 false。</summary>
        private bool ShowDarkConfirm(string title, string text)
        {
            var s = _skin;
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
                BackColor = s.FormBg,
                ForeColor = s.Text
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
                ForeColor = s.Text,
                Font = new Font("Microsoft YaHei UI", 10F),
                TextAlign = ContentAlignment.MiddleLeft,
                Text = text
            };
            var content = new Panel { Dock = DockStyle.Fill, BackColor = s.FormBg };
            content.Controls.Add(lbl);
            content.Controls.Add(icon);

            var bar = new Panel { Dock = DockStyle.Bottom, Height = 64, BackColor = s.FormBg };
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
                Text = "删除",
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
            btnOk.BackColor = Color.FromArgb(180, 60, 60);
            btnOk.ForeColor = Color.White;
            btnOk.FlatAppearance.BorderColor = s.CardBorder;
            btnCancel.BackColor = s.ButtonBg;
            btnCancel.ForeColor = s.ButtonText;
            btnCancel.FlatAppearance.BorderColor = s.CardBorder;
            return dlg.ShowDialog(this) == DialogResult.OK;
        }

        private void RelayChanged() => RelaysChanged?.Invoke();

        // ---------- 选中 / 详情 ----------
        private void SelectEntry(SatListEntry e)
        {
            _sel = e;
            RefreshDetail();
            Rebuild();
        }

        private void RefreshDetail()
        {
            var e = _sel;
            if (e == null) { _btnOk.Enabled = false; return; }
            _btnOk.Enabled = true;
            _lblName.Text = e.Name;
            _lblGroup.Text = e.GroupShort;
            _lblDir.Text = e.Dir;
            _lblMode.Text = e.Mode;
            _lblDown.Text = e.DownMHz.ToString("F3");
            _lblUp.Text = e.UpMHz > 0 ? e.UpMHz.ToString("F3") : "—（仅下行）";
            _lblCtcss.Text = string.IsNullOrEmpty(e.Ctcss) ? "—" : e.Ctcss;
            _lblRxCtcss.Text = string.IsNullOrEmpty(e.RxCtcss) ? "—" : e.RxCtcss;
            _lblRxCtcssRow.Visible = e.IsRelay;
            _lblRxCtcssKey.Visible = e.IsRelay;

            // 二级频道下拉
            _cmbCh.Items.Clear();
            if (e.Channels != null && e.Channels.Count > 0)
            {
                foreach (var ch in e.Channels) _cmbCh.Items.Add(ch.Label);
                _cmbCh.SelectedItem = e.Channel?.Label ?? e.Channels[0].Label;
                _cmbCh.Visible = true; _lblChLabel.Visible = true;
            }
            else { _cmbCh.Visible = false; _lblChLabel.Visible = false; }

            if (e.IsRelay)
            {
                _lblTx.ForeColor = Color.FromArgb(91, 227, 166);
                _lblTx.Text = "地面中继：PTT 可用";
            }
            else if (e.Tx)
            {
                _lblTx.ForeColor = Color.FromArgb(91, 227, 166);
                _lblTx.Text = "双向通联星：PTT 可用";
            }
            else
            {
                _lblTx.ForeColor = Color.FromArgb(255, 107, 107);
                _lblTx.Text = "仅监听星，发射已锁定，防止误发";
            }
        }

        private void OnChannelPick()
        {
            if (_sel == null || _cmbCh.SelectedIndex < 0) return;
            var ch = _sel.Channels[_cmbCh.SelectedIndex];
            _sel.Channel = ch;
            _lblDown.Text = ch.DownMHz.ToString("F3");
            _lblUp.Text = ch.UpMHz > 0 ? ch.UpMHz.ToString("F3") : "—（仅下行）";
        }

        private void Confirm()
        {
            if (_sel == null) return;
            Selected = _sel;
            Picked?.Invoke(Selected);
            Hide();
        }
    }
}
