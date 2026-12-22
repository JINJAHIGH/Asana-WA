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
            TextRenderer.DrawText(g, Text, Font, new Rectangle((int)(12*scale), 0, Math.Max(1, Width-(int)(43*scale)), Height),
                ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            if (!Selected && Divider && !hover)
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
