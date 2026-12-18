using System.Runtime.InteropServices;

namespace Analysis3D.Ui;

/// <summary>The dark theme of every viewer (the BLUR / Ferrari Studio look).</summary>
public static class Theme
{
    public static readonly Color Window = Color.FromArgb(24, 27, 33), Panel = Color.FromArgb(31, 35, 43), Surface = Color.FromArgb(39, 44, 54),
        Grid = Color.FromArgb(54, 61, 73), TextMain = Color.FromArgb(231, 235, 241), TextMuted = Color.FromArgb(165, 174, 188),
        Accent = Color.FromArgb(61, 202, 190), Selection = Color.FromArgb(37, 82, 91), Preview = Color.FromArgb(16, 19, 24),
        Disabled = Color.FromArgb(105, 112, 124);

    public static readonly Font UiFont = new("Segoe UI", 9.5f);

    public sealed class Colors : ProfessionalColorTable
    {
        public override Color ToolStripGradientBegin => Panel; public override Color ToolStripGradientMiddle => Panel; public override Color ToolStripGradientEnd => Panel;
        public override Color ToolStripBorder => Panel;
        public override Color MenuStripGradientBegin => Panel; public override Color MenuStripGradientEnd => Panel;
        public override Color ToolStripDropDownBackground => Surface;
        public override Color ImageMarginGradientBegin => Surface; public override Color ImageMarginGradientMiddle => Surface; public override Color ImageMarginGradientEnd => Surface;
        public override Color MenuBorder => Grid; public override Color MenuItemBorder => Selection;
        public override Color MenuItemSelected => Selection; public override Color MenuItemSelectedGradientBegin => Selection; public override Color MenuItemSelectedGradientEnd => Selection;
        public override Color MenuItemPressedGradientBegin => Surface; public override Color MenuItemPressedGradientMiddle => Surface; public override Color MenuItemPressedGradientEnd => Surface;
        public override Color ButtonSelectedHighlight => Selection; public override Color ButtonSelectedGradientBegin => Selection; public override Color ButtonSelectedGradientMiddle => Selection; public override Color ButtonSelectedGradientEnd => Selection;
        public override Color ButtonSelectedBorder => Accent;
        public override Color ButtonPressedGradientBegin => Accent; public override Color ButtonPressedGradientMiddle => Accent; public override Color ButtonPressedGradientEnd => Accent;
        public override Color ButtonCheckedGradientBegin => Selection; public override Color ButtonCheckedGradientMiddle => Selection; public override Color ButtonCheckedGradientEnd => Selection;
        public override Color ButtonCheckedHighlight => Selection; public override Color ButtonCheckedHighlightBorder => Accent;
        public override Color CheckBackground => Selection; public override Color CheckSelectedBackground => Accent; public override Color CheckPressedBackground => Accent;
        public override Color SeparatorDark => Grid; public override Color SeparatorLight => Grid;
        public override Color StatusStripGradientBegin => Surface; public override Color StatusStripGradientEnd => Surface;
    }

    /// <summary>Renderer for menus/toolbars: dark colours and light text (also for disabled and checked items).</summary>
    public sealed class StripRenderer : ToolStripProfessionalRenderer
    {
        public StripRenderer() : base(new Colors()) { RoundedEdges = false; }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = !e.Item.Enabled ? Disabled : e.Item is ToolStripButton { Checked: true } ? Accent : TextMain;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { e.ArrowColor = TextMain; base.OnRenderArrow(e); }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var r = new Rectangle(e.ImageRectangle.X - 1, e.ImageRectangle.Y - 1, e.ImageRectangle.Width + 2, e.ImageRectangle.Height + 2);
            using var b = new SolidBrush(Selection);
            e.Graphics.FillRectangle(b, r);
            using var p = new Pen(Accent, 2);
            e.Graphics.DrawLines(p, new[] { new Point(r.X + 4, r.Y + r.Height / 2), new Point(r.X + r.Width / 2 - 1, r.Bottom - 5), new Point(r.Right - 4, r.Y + 4) });
        }
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    static extern int SetWindowTheme(IntPtr hwnd, string? app, string? id);

    /// <summary>Dark scroll bars (Windows 10/11 "DarkMode_Explorer" theme) for lists and trees; harmless elsewhere.</summary>
    public static void DarkScrollBars(Control c, string theme = "DarkMode_Explorer")
    {
        void Apply() { try { SetWindowTheme(c.Handle, theme, null); } catch { } }
        if (c.IsHandleCreated) Apply(); else c.HandleCreated += (_, _) => Apply();
    }

    public static void Style(ToolStrip s)
    {
        s.Renderer = new StripRenderer();
        s.BackColor = Panel;
        s.ForeColor = TextMain;
    }

    /// <summary>Give a menu item (and its children) the theme colours.</summary>
    public static void StyleItems(ToolStripItemCollection items)
    {
        foreach (ToolStripItem i in items)
        {
            i.ForeColor = TextMain;
            if (i is ToolStripDropDownItem d) { d.DropDown.BackColor = Surface; StyleItems(d.DropDownItems); }
        }
    }
}
