using System;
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
    /// The built-in cursor (a white core in a pink ring, with a soft glow), its trail and the app's icon, drawn as
    /// vectors so every size stays sharp. web/assets/cursor.svg is the same drawing for the settings page: change both.
    /// </summary>
    internal sealed class BuiltinArt : CursorArt
    {
        enum Kind { Cursor, Trail, Icon }
        readonly Kind kind;
        BuiltinArt(Kind kind) { this.kind = kind; }
        public static BuiltinArt Cursor() { return new BuiltinArt(Kind.Cursor); }
        /// <summary>The trail texture that goes with the cursor.</summary>
        public static BuiltinArt Trail() { return new BuiltinArt(Kind.Trail); }
        /// <summary>The ring and core alone, filling the square: a glow is lost at tray size. assets/app.ico is the same drawing.</summary>
        public static BuiltinArt Icon() { return new BuiltinArt(Kind.Icon); }

        const float Side = 128;
        static readonly Color Pink = Color.FromArgb(0xff, 0x6f, 0xa3), Glow = Color.FromArgb(0xff, 0x5c, 0x9a), Core = Color.FromArgb(0xff, 0xe3, 0xee);

        public override float Width { get { return Side; } }
        public override float Height { get { return Side; } }

        public override void Draw(Graphics g, RectangleF dest)
        {
            GraphicsState state = g.Save();
            try
            {
                g.TranslateTransform(dest.X, dest.Y);
                g.ScaleTransform(dest.Width / Side, dest.Height / Side);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                switch (kind)
                {
                    case Kind.Trail:
                        Disc(g, 64, new[] { 0f, .45f, .75f, 1f }, new[]
                            { Color.FromArgb(0xff, 0x8a, 0xb5), Pink, Color.FromArgb(115, Glow), Color.FromArgb(0, Glow) });
                        break;
                    case Kind.Icon:
                        Body(g, 62, 41);
                        break;
                    default:
                        Disc(g, 64, new[] { 0f, .68f, .84f, 1f }, new[]
                            { Color.FromArgb(191, Glow), Color.FromArgb(191, Glow), Color.FromArgb(61, Glow), Color.FromArgb(0, Glow) });
                        Body(g, 46, 31);
                        break;
                }
            }
            finally { g.Restore(state); }
        }

        static void Body(Graphics g, float ring, float core)
        {
            using (var brush = new SolidBrush(Pink)) g.FillEllipse(brush, 64 - ring, 64 - ring, 2 * ring, 2 * ring);
            Disc(g, core, new[] { 0f, .72f, 1f }, new[] { Color.White, Color.White, Core });
        }

        /// <summary>A centred disc coloured from the middle (0) to its edge (1), like an SVG radialGradient.</summary>
        static void Disc(Graphics g, float radius, float[] stops, Color[] colours)
        {
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(64 - radius, 64 - radius, 2 * radius, 2 * radius);
                // A path gradient runs from the edge (0) to the centre (1).
                var blend = new ColorBlend(stops.Length);
                for (int i = 0; i < stops.Length; i++)
                {
                    blend.Positions[i] = 1 - stops[stops.Length - 1 - i];
                    blend.Colors[i] = colours[stops.Length - 1 - i];
                }
                using (var brush = new PathGradientBrush(path) { CenterPoint = new PointF(64, 64), InterpolationColors = blend })
                    g.FillPath(brush, path);
            }
        }
    }

    /// <summary>Minimal SVG path reader: M/m, L/l, H/h, V/v and Z only, which is all the button icons use.</summary>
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
