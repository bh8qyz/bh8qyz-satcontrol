using System.Drawing;
using System.Windows.Forms;

namespace SatControl.Control
{
    /// <summary>
    /// 3D 视图上的方位/仰角标注标签。禁用态放行鼠标到下层 3D 视图；自绘文字强制使用亮色，
    /// 避免系统对禁用标签做灰化导致文字看不清。
    /// </summary>
    public sealed class PassthroughLabel : Label
    {
        public PassthroughLabel()
        {
            Enabled = false;
            BackColor = Color.FromArgb(16, 32, 52);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (e == null) return;
            e.Graphics.Clear(BackColor);
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
        }
    }
}
