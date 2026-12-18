using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;

namespace WaveCursor
{
    /// <summary>Something that can be drawn into a rectangle: a decoded PNG or built-in vector art.</summary>
    internal abstract class CursorArt : IDisposable
    {
        public abstract float Width { get; }
        public abstract float Height { get; }
        public abstract void Draw(Graphics g, RectangleF dest);
        public virtual void Dispose() { }
    }

    internal sealed class BitmapArt : CursorArt
    {
        readonly Bitmap bitmap;
        public BitmapArt(Bitmap bitmap) { this.bitmap = bitmap; }
        public override float Width { get { return bitmap.Width; } }
        public override float Height { get { return bitmap.Height; } }
        public override void Draw(Graphics g, RectangleF dest)
        {
            using (var options = new ImageAttributes())
            {
                // Avoid the dark fringe GDI+ samples from outside the image at the edges.
                options.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(bitmap, new[] { dest.Location, new PointF(dest.Right, dest.Top), new PointF(dest.Left, dest.Bottom) },
                    new RectangleF(0, 0, bitmap.Width, bitmap.Height), GraphicsUnit.Pixel, options);
            }
        }
        public override void Dispose() { bitmap.Dispose(); }

        /// <summary>Decodes PNG bytes into a detached 32bpp ARGB bitmap (no stream kept open).</summary>
        public static BitmapArt FromPng(byte[] png)
        {
            using (var stream = new MemoryStream(png, false))
            using (var decoded = Image.FromStream(stream, false, true))
            {
                var copy = new Bitmap(decoded.Width, decoded.Height, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(copy))
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.DrawImage(decoded, 0, 0, decoded.Width, decoded.Height);
                }
                return new BitmapArt(copy);
            }
        }
    }

    /// <summary>
    /// The two built-in pointers from osu!wave (src/assets/cursor.svg and target.svg,
    /// Copyright (c) 2026 tohrumeow, MIT), drawn as vectors so every size stays sharp.
    /// </summary>
    internal sealed class BuiltinArt : CursorArt
    {
        readonly bool target;
        BuiltinArt(bool target) { this.target = target; }
        public static BuiltinArt Arrow() { return new BuiltinArt(false); }
        public static BuiltinArt Target() { return new BuiltinArt(true); }

        /// <summary>Default arrow hotspot, as fractions of the cursor size.</summary>
        public const double ArrowX = 2.0 / 28, ArrowY = 2.0 / 30;

        public override float Width { get { return target ? 26 : 28; } }
        public override float Height { get { return target ? 26 : 30; } }

        public override void Draw(Graphics g, RectangleF dest)
        {
            GraphicsState state = g.Save();
            try
            {
                g.TranslateTransform(dest.X, dest.Y);
                g.ScaleTransform(dest.Width / Width, dest.Height / Height);
                if (target) DrawTarget(g); else DrawArrow(g);
            }
            finally { g.Restore(state); }
        }

        static void DrawArrow(Graphics g)
        {
            // shape-rendering="crispEdges"
            g.SmoothingMode = SmoothingMode.None;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            Color outline = ColorTranslator.FromHtml("#18151a");
            using (GraphicsPath path = SvgPath.Parse("M2 2h4v2h2v2h2v2h2v2h2v2h2v2h2v2h-7v3h2v4h2v2h-5v-2h-2v-4H8v-2H6v2H4v2H2z"))
            using (var fill = new SolidBrush(outline))
            using (var pen = new Pen(outline, 2) { LineJoin = LineJoin.Miter })
            {
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }
            Fill(g, "#fff6f9", "M2 2h3v2h2v2h2v2h2v2h2v2h2v2h2v1h-7v4h2v4h2v1h-4v-2h-2v-4H8v-2H6v2H4v2H2z");
            Fill(g, "#29252a", "M4 6h2v2h2v2h2v2h2v2h2v1H9v2H7v-1H6v1H4z");
            Fill(g, "#ff75aa", "M5 10h2v2h2v2H5z");
        }

        static void Fill(Graphics g, string color, string d)
        {
            using (GraphicsPath path = SvgPath.Parse(d))
            using (var brush = new SolidBrush(ColorTranslator.FromHtml(color)))
                g.FillPath(brush, path);
        }

        static void DrawTarget(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using (var dark = new Pen(Color.FromArgb(204, 0x16, 0x0c, 0x17), 4))
                g.DrawEllipse(dark, 4, 4, 18, 18);
            using (var white = new Pen(Color.White, 2))
                g.DrawEllipse(white, 4, 4, 18, 18);
            using (var pink = new SolidBrush(ColorTranslator.FromHtml("#ff70a2")))
                g.FillEllipse(pink, 8.5f, 8.5f, 9, 9);
            using (var ring = new Pen(ColorTranslator.FromHtml("#291022"), 1.5f))
                g.DrawEllipse(ring, 8.5f, 8.5f, 9, 9);
        }
    }

    /// <summary>Minimal SVG path reader: M/m, L/l, H/h, V/v and Z only, which is all the built-in art uses.</summary>
    internal static class SvgPath
    {
        public static GraphicsPath Parse(string d)
        {
            var path = new GraphicsPath(FillMode.Winding);
            float x = 0, y = 0, startX = 0, startY = 0;
            char command = 'M';
            int i = 0;
            while (i < d.Length)
            {
                char c = d[i];
                if (char.IsWhiteSpace(c) || c == ',') { i++; continue; }
                if (char.IsLetter(c))
                {
                    command = c;
                    i++;
                    if (c == 'z' || c == 'Z')
                    {
                        if (x != startX || y != startY) path.AddLine(x, y, startX, startY);
                        path.CloseFigure();
                        x = startX; y = startY;
                    }
                    continue;
                }
                float a = Number(d, ref i);
                float px = x, py = y;
                switch (command)
                {
                    case 'M': x = a; y = Number(d, ref i); Move(path, x, y, ref startX, ref startY); command = 'L'; continue;
                    case 'm': x += a; y += Number(d, ref i); Move(path, x, y, ref startX, ref startY); command = 'l'; continue;
                    case 'L': x = a; y = Number(d, ref i); break;
                    case 'l': x += a; y += Number(d, ref i); break;
                    case 'H': x = a; break;
                    case 'h': x += a; break;
                    case 'V': y = a; break;
                    case 'v': y += a; break;
                    case 'Q':
                    case 'q':
                    {
                        float cx = a, cy = Number(d, ref i), ex = Number(d, ref i), ey = Number(d, ref i);
                        if (command == 'q') { cx += px; cy += py; ex += px; ey += py; }
                        // Quadratic → cubic: control points at 2/3 towards the quadratic control.
                        path.AddBezier(px, py, px + 2f / 3 * (cx - px), py + 2f / 3 * (cy - py),
                            ex + 2f / 3 * (cx - ex), ey + 2f / 3 * (cy - ey), ex, ey);
                        x = ex; y = ey;
                        continue;
                    }
                    default: throw new FormatException("Unsupported path command " + command);
                }
                path.AddLine(px, py, x, y);
            }
            return path;
        }

        static void Move(GraphicsPath path, float x, float y, ref float startX, ref float startY)
        {
            path.StartFigure();
            startX = x;
            startY = y;
        }

        static float Number(string d, ref int i)
        {
            while (i < d.Length && (char.IsWhiteSpace(d[i]) || d[i] == ',')) i++;
            int start = i;
            if (i < d.Length && (d[i] == '-' || d[i] == '+')) i++;
            while (i < d.Length && (char.IsDigit(d[i]) || d[i] == '.')) i++;
            return float.Parse(d.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture);
        }
    }
}
