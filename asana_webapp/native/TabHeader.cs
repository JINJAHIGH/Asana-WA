using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

// Real buttons retain keyboard and accessibility support; only their painting is custom.
internal sealed class TabButton : Button
{
    internal bool Selected;
    internal bool Divider = true;
    internal bool CloseGlyph;
    internal bool Vertical;
    internal int CompactNumber;
    internal Action<MouseEventArgs> Release;
    bool hover;
    internal static readonly Color Band = Color.FromArgb(228, 228, 230);
    internal TabButton()
    {
        FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
        BackColor = Band; ForeColor = Color.FromArgb(88, 90, 94);
        Font = new Font("Yu Gothic UI", 9F);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        // Button releases mouse capture before raising MouseUp. Complete a drag first.
        if (Release != null) Release(e);
        base.OnMouseUp(e);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        float scale = g.DpiX / 96F;
        var rect = new RectangleF(0, 0, Width - 1, Height - 1);
        using (var path = Rounded(rect, 7 * scale))
        using (var brush = new SolidBrush(Selected ? Color.White : hover ? Color.FromArgb(238, 238, 240) : Band))
            g.FillPath(brush, path);
        if (CloseGlyph) {
            float cx = Width / 2F, cy = Height / 2F, d = 3 * scale;
            using (var pen = new Pen(ForeColor, 1.2F * scale)) {
                g.DrawLine(pen, cx-d, cy-d, cx+d, cy+d); g.DrawLine(pen, cx+d, cy-d, cx-d, cy+d);
            }
        } else {
            if (Vertical && Selected) {
                using (var pen = new Pen(Color.FromArgb(233, 63, 80), 3 * scale)) {
                    pen.StartCap = pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, 3 * scale, Height / 2F - 7 * scale, 3 * scale, Height / 2F + 7 * scale);
                }
            }
            bool compact = CompactNumber != 0;
            var area = compact ? ClientRectangle : new Rectangle((int)(12*scale), 0, Math.Max(1, Width-(int)(43*scale)), Height);
            TextRenderer.DrawText(g, compact ? CompactNumber.ToString() : Text, Font, area,
                Selected ? Color.FromArgb(28, 29, 35) : ForeColor, TextFormatFlags.VerticalCenter |
                (compact ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left) | TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            if (!Vertical && !Selected && Divider && !hover)
                using (var pen = new Pen(Color.FromArgb(201, 202, 205))) g.DrawLine(pen, Width-1, 8*scale, Width-1, Height-8*scale);
        }
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -3, -3));
    }
    internal static GraphicsPath Rounded(RectangleF r, float radius)
    {
        float d = Math.Min(radius*2, Math.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        path.AddArc(r.Left, r.Top, d, d, 180, 90); path.AddArc(r.Right-d, r.Top, d, d, 270, 90);
        path.AddArc(r.Right-d, r.Bottom-d, d, d, 0, 90); path.AddArc(r.Left, r.Bottom-d, d, d, 90, 90);
        path.CloseFigure(); return path;
    }
}

internal sealed class TabCommand : Button
{
    internal enum Symbol { Vertical, Horizontal, More, Collapse, Expand, New }
    internal Symbol Glyph;
    internal bool ShowLabel;
    bool hover;
    internal TabCommand(Symbol glyph)
    {
        Glyph = glyph;
        FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
        BackColor = TabButton.Band; ForeColor = Color.FromArgb(60, 63, 71);
        Font = new Font("Yu Gothic UI", 9.5F);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        float s = g.DpiX / 96F;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        if (hover && Enabled) {
            using (var path = TabButton.Rounded(new RectangleF(0, 0, Width-1, Height-1), 7*s))
            using (var fill = new SolidBrush(Color.FromArgb(245, 245, 247))) g.FillPath(fill, path);
        }
        var state = g.Save();
        g.TranslateTransform(ShowLabel ? 18*s : Width/2F, Height/2F);
        g.ScaleTransform(s, s);
        var color = Enabled ? ForeColor : SystemColors.GrayText;
        using (var pen = new Pen(color, 1.45F))
        using (var brush = new SolidBrush(color)) {
            pen.StartCap = pen.EndCap = LineCap.Round;
            if (Glyph == Symbol.New) {
                g.DrawLine(pen, -5, 0, 5, 0); g.DrawLine(pen, 0, -5, 0, 5);
            } else if (Glyph == Symbol.More) {
                for (int x = -5; x <= 5; x += 5) g.FillEllipse(brush, x-1.35F, -1.35F, 2.7F, 2.7F);
            } else if (Glyph == Symbol.Expand || Glyph == Symbol.Collapse) {
                if (Glyph == Symbol.Expand) g.ScaleTransform(-1, 1);
                g.DrawLine(pen, -6, -6, -6, 6);
                g.DrawLines(pen, new Point[] { new Point(4, -5), new Point(-1, 0), new Point(4, 5) });
            } else {
                using (var shape = TabButton.Rounded(new RectangleF(-7,-6,14,12), 2)) g.DrawPath(pen, shape);
                if (Glyph == Symbol.Vertical) g.DrawLine(pen, -2, -6, -2, 6);
                else g.DrawLine(pen, -7, -2, 7, -2);
            }
        }
        g.Restore(state);
        if (ShowLabel) TextRenderer.DrawText(g, AccessibleName, Font,
            new Rectangle((int)(34*s), 0, Math.Max(1, Width-(int)(40*s)), Height), color, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -3, -3));
    }
}
