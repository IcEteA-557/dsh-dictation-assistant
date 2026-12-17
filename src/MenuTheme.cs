using System.Drawing;
using System.Windows.Forms;

namespace DshDictation
{
    /// <summary>
    /// The same dark palette as the settings dialog. The tray menu is a native
    /// WinForms control, so without this renderer it would fall back to a bright
    /// 96-DPI-looking white menu next to the dark DSH window.
    /// </summary>
    internal static class AssistantTheme
    {
        public static readonly Color Background = Color.FromArgb(24, 27, 34);
        public static readonly Color Border = Color.FromArgb(63, 72, 90);
        public static readonly Color Text = Color.FromArgb(235, 239, 246);
        public static readonly Color Accent = Color.FromArgb(125, 211, 252);
        public static readonly Color Hover = Color.FromArgb(37, 51, 72);
        public static readonly Color Pressed = Color.FromArgb(45, 64, 92);
        public static readonly Color Disabled = Color.FromArgb(112, 122, 140);
    }

    internal sealed class AssistantMenuColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return AssistantTheme.Background; } }
        public override Color MenuBorder { get { return AssistantTheme.Border; } }
        public override Color MenuItemBorder { get { return Color.FromArgb(69, 115, 174); } }
        public override Color MenuItemSelected { get { return AssistantTheme.Hover; } }
        public override Color MenuItemSelectedGradientBegin { get { return AssistantTheme.Hover; } }
        public override Color MenuItemSelectedGradientEnd { get { return AssistantTheme.Hover; } }
        public override Color MenuItemPressedGradientBegin { get { return AssistantTheme.Pressed; } }
        public override Color MenuItemPressedGradientMiddle { get { return AssistantTheme.Pressed; } }
        public override Color MenuItemPressedGradientEnd { get { return AssistantTheme.Pressed; } }
        public override Color ImageMarginGradientBegin { get { return AssistantTheme.Background; } }
        public override Color ImageMarginGradientMiddle { get { return AssistantTheme.Background; } }
        public override Color ImageMarginGradientEnd { get { return AssistantTheme.Background; } }
        public override Color SeparatorDark { get { return Color.FromArgb(55, 63, 78); } }
        public override Color SeparatorLight { get { return AssistantTheme.Background; } }
        public override Color CheckBackground { get { return Color.FromArgb(39, 79, 138); } }
        public override Color CheckSelectedBackground { get { return Color.FromArgb(48, 98, 166); } }
        public override Color CheckPressedBackground { get { return Color.FromArgb(56, 111, 184); } }
        public override Color ButtonSelectedHighlight { get { return AssistantTheme.Hover; } }
        public override Color ButtonSelectedGradientBegin { get { return AssistantTheme.Hover; } }
        public override Color ButtonSelectedGradientEnd { get { return AssistantTheme.Hover; } }
        public override Color ButtonPressedGradientBegin { get { return AssistantTheme.Pressed; } }
        public override Color ButtonPressedGradientMiddle { get { return AssistantTheme.Pressed; } }
        public override Color ButtonPressedGradientEnd { get { return AssistantTheme.Pressed; } }
        public override Color ButtonSelectedHighlightBorder { get { return Color.FromArgb(69, 115, 174); } }
    }

    internal sealed class AssistantMenuRenderer : ToolStripProfessionalRenderer
    {
        public AssistantMenuRenderer() : base(new AssistantMenuColorTable())
        {
            RoundedEdges = false;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            // Disabled entries need an explicit light-on-dark colour. Enabled
            // entries keep the ForeColor chosen for each item in BuildMenu().
            if (!e.Item.Enabled) e.TextColor = AssistantTheme.Disabled;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            // Draw a crisp accent tick; the stock dark glyph is hard to see on
            // a dark menu at 150% / 200% scaling.
            Graphics g = e.Graphics;
            Rectangle r = e.ImageRectangle;
            int size = System.Math.Max(16, r.Height - 4);
            Rectangle box = new Rectangle(
                r.X + (r.Width - size) / 2,
                r.Y + (r.Height - size) / 2,
                size, size);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (SolidBrush fill = new SolidBrush(Color.FromArgb(37, 99, 235)))
                g.FillRectangle(fill, box);
            using (Pen tick = new Pen(Color.White, System.Math.Max(1.8f, size / 7.5f)))
            {
                tick.StartCap = System.Drawing.Drawing2D.LineCap.Round;
                tick.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                tick.LineJoin = System.Drawing.Drawing2D.LineJoin.Round;
                Point p1 = new Point(box.Left + (int)(size * 0.22), box.Top + (int)(size * 0.52));
                Point p2 = new Point(box.Left + (int)(size * 0.42), box.Top + (int)(size * 0.72));
                Point p3 = new Point(box.Left + (int)(size * 0.80), box.Top + (int)(size * 0.30));
                g.DrawLines(tick, new Point[] { p1, p2, p3 });
            }
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.Default;
        }
    }
}
