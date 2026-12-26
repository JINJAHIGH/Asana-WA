using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Web.Script.Serialization;

// Font Awesome Free 6.7.2, © 2024 Fonticons, Inc. (CC BY 4.0).
// Both the local WebView and the WinForms controls use the same embedded artwork.
internal static class FontIcons
{
    internal static readonly string Json;
    static readonly Dictionary<string, Glyph> Glyphs;

    static FontIcons()
    {
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("fontawesome-icons.json"))
        using (var reader = new StreamReader(stream)) Json = reader.ReadToEnd();
        Glyphs = new JavaScriptSerializer().Deserialize<Dictionary<string, Glyph>>(Json);
    }

    sealed class Glyph
    {
        public int width { get; set; }
        public int height { get; set; }
        public string path { get; set; }
        GraphicsPath outline;

        // The UI thread only builds a path the first time a native control uses it.
        internal GraphicsPath Outline
        {
            get { return outline ?? (outline = ReadOutline(path)); }
        }
    }

    static PointF ReadPoint(string[] tokens, ref int index)
    {
        return new PointF(Single.Parse(tokens[index++], CultureInfo.InvariantCulture),
                          Single.Parse(tokens[index++], CultureInfo.InvariantCulture));
    }

    // The bundled paths are normalized to absolute M/L/C/Z. Never parse external SVGs.
    static GraphicsPath ReadOutline(string path)
    {
        var result = new GraphicsPath(FillMode.Winding);
        var tokens = path.Split(' ');
        var current = PointF.Empty;
        int i = 0;
        while (i < tokens.Length) {
            switch (tokens[i++]) {
                case "M":
                    result.StartFigure();
                    current = ReadPoint(tokens, ref i);
                    break;
                case "L":
                    var next = ReadPoint(tokens, ref i);
                    result.AddLine(current, next);
                    current = next;
                    break;
                case "C":
                    var control1 = ReadPoint(tokens, ref i);
                    var control2 = ReadPoint(tokens, ref i);
                    var end = ReadPoint(tokens, ref i);
                    result.AddBezier(current, control1, control2, end);
                    current = end;
                    break;
                case "Z":
                    result.CloseFigure();
                    break;
                default:
                    result.Dispose();
                    throw new InvalidDataException("Unexpected icon path command");
            }
        }
        return result;
    }

    internal static void Draw(Graphics g, string key, Rectangle bounds, Color color)
    {
        Glyph icon;
        if (key == null || bounds.Width <= 0 || bounds.Height <= 0 || !Glyphs.TryGetValue(key, out icon)) return;
        float scale = Math.Min((float)bounds.Width / icon.width, (float)bounds.Height / icon.height);
        var state = g.Save();
        try {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.TranslateTransform(bounds.X + (bounds.Width - scale * icon.width) / 2,
                                 bounds.Y + (bounds.Height - scale * icon.height) / 2);
            g.ScaleTransform(scale, scale);
            using (var brush = new SolidBrush(color)) g.FillPath(brush, icon.Outline);
        } finally { g.Restore(state); }
    }
}
