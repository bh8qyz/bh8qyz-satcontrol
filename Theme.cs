using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SatControl
{
    /// <summary>一套界面主题配色。</summary>
    public sealed class ThemeSkin
    {
        public string Key;
        public string DisplayName;
        public Color FormBg;      // 窗体/滚动区底色
        public Color CardBg;       // 分组卡片底色
        public Color CardBorder;   // 卡片细边框
        public Color Text;         // 主文字
        public Color SubText;      // 标签/次要文字
        public Color Accent;       // 强调色（主按钮/关键数值）
        public Color InputBg;      // 输入框/下拉/数值框底色
        public Color InputText;    // 输入文字
        public Color ButtonBg;      // 普通按钮底色
        public Color ButtonText;   // 普通按钮文字
        public Color Pad;          // 画面留边色（与卡片同色）
    }

    /// <summary>内置三套主题：深色测控台 / 浅色现代 / 复古电台。</summary>
    public static class Themes
    {
        public const string Dark = "dark";
        public const string Light = "light";
        public const string Retro = "retro";

        public static ThemeSkin DarkSkin()
        {
            return new ThemeSkin
            {
                Key = Dark, DisplayName = "深色",
                FormBg = Color.FromArgb(14, 22, 32),
                CardBg = Color.FromArgb(22, 34, 48),
                CardBorder = Color.FromArgb(42, 58, 77),
                Text = Color.FromArgb(232, 241, 255),
                SubText = Color.FromArgb(159, 179, 200),
                Accent = Color.FromArgb(53, 224, 255),
                InputBg = Color.FromArgb(15, 27, 42),
                InputText = Color.FromArgb(232, 241, 255),
                ButtonBg = Color.FromArgb(31, 48, 70),
                ButtonText = Color.FromArgb(232, 241, 255),
                Pad = Color.FromArgb(22, 34, 48),
            };
        }

        public static ThemeSkin LightSkin()
        {
            return new ThemeSkin
            {
                Key = Light, DisplayName = "浅色",
                FormBg = Color.FromArgb(242, 244, 247),
                CardBg = Color.FromArgb(255, 255, 255),
                CardBorder = Color.FromArgb(226, 230, 236),
                Text = Color.FromArgb(31, 41, 55),
                SubText = Color.FromArgb(91, 100, 112),
                Accent = Color.FromArgb(37, 99, 235),
                InputBg = Color.FromArgb(255, 255, 255),
                InputText = Color.FromArgb(31, 41, 55),
                ButtonBg = Color.FromArgb(232, 236, 241),
                ButtonText = Color.FromArgb(31, 41, 55),
                Pad = Color.FromArgb(255, 255, 255),
            };
        }

        public static ThemeSkin RetroSkin()
        {
            return new ThemeSkin
            {
                Key = Retro, DisplayName = "复古",
                FormBg = Color.FromArgb(43, 43, 40),
                CardBg = Color.FromArgb(55, 53, 47),
                CardBorder = Color.FromArgb(90, 83, 68),
                Text = Color.FromArgb(232, 217, 160),
                SubText = Color.FromArgb(184, 171, 132),
                Accent = Color.FromArgb(255, 154, 60),
                InputBg = Color.FromArgb(38, 36, 31),
                InputText = Color.FromArgb(232, 217, 160),
                ButtonBg = Color.FromArgb(74, 68, 56),
                ButtonText = Color.FromArgb(232, 217, 160),
                Pad = Color.FromArgb(55, 53, 47),
            };
        }

        public static ThemeSkin Get(string key)
        {
            if (key == Light) return LightSkin();
            if (key == Retro) return RetroSkin();
            return DarkSkin();
        }
    }

    /// <summary>圆角分组卡片：自绘圆角背景 + 细边框，标题留在卡片顶部。</summary>
    public class RoundedGroupBox : GroupBox
    {
        public Color BorderColor { get; set; } = Color.FromArgb(42, 58, 77);
        public int CornerRadius { get; set; } = 10;
        private readonly Label _titleLabel;

        public RoundedGroupBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.FromArgb(22, 34, 48);
            ForeColor = Color.FromArgb(232, 241, 255);
            // 顶部预留标题槽：Dock=Fill 的子控件自动避让，绝对定位控件由布局代码从标题槽以下起始
            Padding = new Padding(14, 30, 14, 12);

            // 标题用置顶 Label 渲染：独立 z-order 在子控件之上，文字不被内嵌面板/控件背景遮挡，也不被自绘槽位裁切
            _titleLabel = new Label
            {
                AutoSize = false,
                BackColor = Color.Transparent,
                ForeColor = ForeColor,
                Font = new Font(Font, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(12, 0, 0, 0),
                Text = Text
            };
            Controls.Add(_titleLabel);
            _titleLabel.BringToFront();
        }

        public static GraphicsPath RoundedRect(Rectangle r, int rad)
        {
            int d = rad * 2;
            var path = new GraphicsPath();
            if (r.Width <= d || r.Height <= d)
            {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            if (_titleLabel != null) _titleLabel.Text = Text;
        }

        protected override void OnForeColorChanged(EventArgs e)
        {
            base.OnForeColorChanged(e);
            if (_titleLabel != null) _titleLabel.ForeColor = ForeColor;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_titleLabel != null)
            {
                double d = DeviceDpi / 96.0;
                int h = (int)(26 * d);
                _titleLabel.Bounds = new Rectangle(12, 2, Math.Max(10, Width - 24), h);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = ClientRectangle;
            if (rect.Width <= 0 || rect.Height <= 0) return;

            using (var path = RoundedRect(rect, CornerRadius))
            {
                using (var br = new SolidBrush(BackColor)) g.FillPath(br, path);
                using (var pen = new Pen(BorderColor, 1)) g.DrawPath(pen, path);
            }
        }
    }
}
