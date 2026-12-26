using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

// Preserve WinForms keyboard navigation, accessibility, and submenu placement.
internal sealed class ModernMenu : ToolStripProfessionalRenderer
{
    static readonly Color Ink = Color.FromArgb(36, 37, 42);
    static readonly Color Accent = Color.FromArgb(189, 42, 62);
    static readonly Color Line = Color.FromArgb(226, 226, 231);
    static readonly Font LabelFont = new Font("Yu Gothic UI", 10F);
    static readonly Font Icons = new Font("Segoe MDL2 Assets", 10.5F);

    internal static void Apply(ToolStripDropDown menu)
    {
        if (SystemInformation.HighContrast) return;
        menu.Renderer = new ModernMenu { RoundedEdges = false };
        menu.BackColor = Color.White;
        menu.Font = LabelFont;
        menu.Padding = new Padding(2, 6, 2, 6);
        menu.ShowItemToolTips = false;
        foreach (ToolStripItem item in menu.Items) {
            var entry = item as ToolStripMenuItem;
            if (entry == null) continue;
            entry.Padding = new Padding(5, 6, 7, 6);
            if (entry.HasDropDownItems) Apply(entry.DropDown);
        }
        menu.SizeChanged += delegate {
            if (menu.Width < 16 || menu.Height < 16 || menu.IsDisposed) return;
            using (var shape = TabButton.Rounded(menu.ClientRectangle, 10 * menu.DeviceDpi / 96F))
                menu.Region = new Region(shape);
        };
    }

    static string Symbol(string label)
    {
        switch (label) {
            case "新しいタブ": return "\uE710";
            case "閲覧履歴": return "\uE81C";
            case "別ウィンドウに移動": return "\uE8A7";
            case "左へ移動": return "\uE72B";
            case "右へ移動": return "\uE72A";
            case "上へ移動": return "\uE74A";
            case "下へ移動": return "\uE74B";
            case "タブを整理": return "\uE71D";
            case "以降のタブを閉じる": return "\uE8AB";
            case "以外を閉じる": return "\uE8A9";
            case "重複を整理": return "\uE8C8";
            case "タブを閉じる":
            case "タブを閉じて常駐": return "\uE711";
            case "縦型タブ": return "\uE700";
            case "すべてのウィンドウを表示": return "\uE7C4";
            case "Windows通知を試験": return "\uE7F4";
            case "通知について": return "\uE946";
            case "設定…": return "\uE713";
            case "Asanaを表示": return "\uE80F";
            case "終了": return "\uE7E8";
            default: return null;
        }
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(Color.White); }
    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) { }
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        var bounds = e.ToolStrip.ClientRectangle;
        if (bounds.Width < 2 || bounds.Height < 2) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var shape = TabButton.Rounded(new RectangleF(0, 0, bounds.Width-1, bounds.Height-1), 10*e.Graphics.DpiX/96F))
        using (var pen = new Pen(Line)) e.Graphics.DrawPath(pen, shape);
    }
    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int margin = (int)(12 * e.Graphics.DpiX / 96F);
        using (var pen = new Pen(Line)) e.Graphics.DrawLine(pen, margin, e.Item.Height/2, e.Item.Width-margin, e.Item.Height/2);
    }
    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if ((!e.Item.Selected && !e.Item.Pressed) || !e.Item.Enabled) return;
        float scale = e.Graphics.DpiX / 96F;
        int width = Math.Min(e.Item.Width, e.ToolStrip.ClientSize.Width);
        var area = new RectangleF(4*scale, scale, Math.Max(1, width-8*scale), e.Item.Height-2*scale);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var shape = TabButton.Rounded(area, 7*scale))
        using (var brush = new SolidBrush(Color.FromArgb(245, 245, 248))) e.Graphics.FillPath(brush, shape);
    }
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = !e.Item.Enabled ? SystemColors.GrayText : e.Item.Text == "終了" ? Accent : Ink;
        // ToolStrip computes a baseline before applying the extra row padding.
        e.TextRectangle = new Rectangle(e.TextRectangle.Left, 0, e.TextRectangle.Width, e.Item.Height);
        e.TextFormat |= TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
        base.OnRenderItemText(e);
        var item = e.Item as ToolStripMenuItem;
        if (item == null || e.Text != item.Text) return;
        string glyph = item.Checked ? "\uE73E" : Symbol(item.Text);
        if (glyph == null) return;
        var rect = new Rectangle(3, 0, e.TextRectangle.Left - 3, item.Height);
        var color = !item.Enabled ? SystemColors.GrayText :
            item.Checked || item.Text == "終了" ? Accent : Color.FromArgb(89, 92, 102);
        TextRenderer.DrawText(e.Graphics, glyph, Icons, rect, color, TextFormatFlags.NoPadding |
            TextFormatFlags.NoPrefix | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }
    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        if (e.Direction != ArrowDirection.Right || e.Item == null) { base.OnRenderArrow(e); return; }
        float scale = e.Graphics.DpiX / 96F;
        float x = e.ArrowRectangle.Left, y = e.Item.Height/2F;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var pen = new Pen(e.Item.Enabled ? Ink : SystemColors.GrayText, 1.4F * scale)) {
            pen.StartCap = pen.EndCap = LineCap.Round;
            e.Graphics.DrawLines(pen, new PointF[] { new PointF(x, y-3*scale), new PointF(x+3*scale, y), new PointF(x, y+3*scale) });
        }
    }
}
