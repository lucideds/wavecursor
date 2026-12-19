using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace WaveCursor
{
    /// <summary>Square top-down BGRA pixels.</summary>
    internal sealed class Pixels
    {
        public readonly int Size;
        public readonly byte[] Bgra;
        public Pixels(int size, byte[] bgra)
        {
            if (bgra == null || bgra.Length != size * size * 4) throw new ArgumentException("Invalid bitmap");
            Size = size;
            Bgra = bgra;
        }
    }

    /// <summary>Port of render() in osu!wave src/cursor.js.</summary>
    internal static class CursorRenderer
    {
        /// <summary>
        /// Draws <paramref name="art"/> centred and scaled to fit an n×n transparent square, with an
        /// optional cursormiddle on top at <c>ratio × middleRatio</c>. Returns straight-alpha BGRA.
        /// Throws when fewer than 3 pixels are visible.
        /// </summary>
        public static Pixels Render(CursorArt art, int size, CursorArt middle = null, double middleRatio = 1)
        {
            using (Bitmap bitmap = Draw(art, size, middle, middleRatio, PixelFormat.Format32bppArgb))
            {
                Pixels pixels = Read(bitmap, PixelFormat.Format32bppArgb);
                RequireVisible(pixels);
                return pixels;
            }
        }

        /// <summary>
        /// Renders a trail texture at 64×64. The helper loads it into a Format32bppPArgb bitmap,
        /// so these bytes are premultiplied.
        /// </summary>
        public static byte[] RenderTail(CursorArt art, int hue = 0)
        {
            using (Bitmap bitmap = Draw(art, 64, null, 1, PixelFormat.Format32bppArgb))
            {
                Pixels straight = Read(bitmap, PixelFormat.Format32bppArgb);
                RequireVisible(straight);
                if (hue == 0) return Read(bitmap, PixelFormat.Format32bppPArgb).Bgra;
                using (Bitmap shifted = ToBitmap(ShiftHue(straight, hue)))
                    return Read(shifted, PixelFormat.Format32bppPArgb).Bgra;
            }
        }

        public const int MinHue = -180, MaxHue = 180;
        /// <summary>osu!wave's dot trail colour, #ff80ab.</summary>
        public static readonly Color DotColor = Color.FromArgb(255, 128, 171);

        /// <summary>
        /// Rotates the hue of straight-alpha pixels by <paramref name="degrees"/>, keeping saturation and
        /// lightness (HSL). Same maths as shiftHue() in web/editor.js, so the preview matches.
        /// </summary>
        public static Pixels ShiftHue(Pixels pixels, int degrees)
        {
            if (degrees % 360 == 0) return pixels;
            byte[] d = (byte[])pixels.Bgra.Clone();
            for (int i = 0; i < d.Length; i += 4)
            {
                if (d[i + 3] == 0) continue;
                byte r, g, b;
                Rotate(d[i + 2], d[i + 1], d[i], degrees, out r, out g, out b);
                d[i] = b; d[i + 1] = g; d[i + 2] = r;
            }
            return new Pixels(pixels.Size, d);
        }

        public static Color ShiftHue(Color color, int degrees)
        {
            byte r, g, b;
            Rotate(color.R, color.G, color.B, degrees, out r, out g, out b);
            return Color.FromArgb(color.A, r, g, b);
        }

        static void Rotate(byte red, byte green, byte blue, int degrees, out byte r, out byte g, out byte b)
        {
            double rf = red / 255.0, gf = green / 255.0, bf = blue / 255.0;
            double max = Math.Max(rf, Math.Max(gf, bf)), min = Math.Min(rf, Math.Min(gf, bf));
            double l = (max + min) / 2, c = max - min;
            if (c == 0) { r = red; g = green; b = blue; return; } // grey has no hue
            double h = max == rf ? (gf - bf) / c % 6 : max == gf ? (bf - rf) / c + 2 : (rf - gf) / c + 4;
            h = ((h * 60 + degrees) % 360 + 360) % 360;
            // HSL → RGB with the same chroma and lightness.
            double x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
            double r1, g1, b1;
            if (h < 60) { r1 = c; g1 = x; b1 = 0; }
            else if (h < 120) { r1 = x; g1 = c; b1 = 0; }
            else if (h < 180) { r1 = 0; g1 = c; b1 = x; }
            else if (h < 240) { r1 = 0; g1 = x; b1 = c; }
            else if (h < 300) { r1 = x; g1 = 0; b1 = c; }
            else { r1 = c; g1 = 0; b1 = x; }
            r = Byte(r1 + m); g = Byte(g1 + m); b = Byte(b1 + m);
        }

        static byte Byte(double v) { return (byte)Math.Max(0, Math.Min(255, Math.Round(v * 255))); }

        public static Bitmap Draw(CursorArt art, int size, CursorArt middle, double middleRatio, PixelFormat format)
        {
            var bitmap = new Bitmap(size, size, format);
            try
            {
                using (Graphics g = Graphics.FromImage(bitmap))
                {
                    g.Clear(Color.Transparent);
                    g.CompositingMode = CompositingMode.SourceOver;
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    double ratio = size / Math.Max(art.Width, art.Height);
                    Place(g, art, size, ratio);
                    if (middle != null) Place(g, middle, size, ratio * middleRatio);
                }
                return bitmap;
            }
            catch { bitmap.Dispose(); throw; }
        }

        static void Place(Graphics g, CursorArt art, int size, double scale)
        {
            float w = (float)(art.Width * scale), h = (float)(art.Height * scale);
            art.Draw(g, new RectangleF((size - w) / 2, (size - h) / 2, w, h));
        }

        public static Pixels Read(Bitmap bitmap, PixelFormat format)
        {
            int n = bitmap.Width;
            if (bitmap.Height != n) throw new ArgumentException("Not square");
            var data = new byte[n * n * 4];
            BitmapData bits = bitmap.LockBits(new Rectangle(0, 0, n, n), ImageLockMode.ReadOnly, format);
            try
            {
                for (int row = 0; row < n; row++)
                    Marshal.Copy(bits.Scan0 + row * bits.Stride, data, row * n * 4, n * 4);
            }
            finally { bitmap.UnlockBits(bits); }
            return new Pixels(n, data);
        }

        public static Bitmap ToBitmap(Pixels pixels)
        {
            int n = pixels.Size;
            var bitmap = new Bitmap(n, n, PixelFormat.Format32bppArgb);
            BitmapData bits = bitmap.LockBits(new Rectangle(0, 0, n, n), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int row = 0; row < n; row++)
                    Marshal.Copy(pixels.Bgra, row * n * 4, bits.Scan0 + row * bits.Stride, n * 4);
            }
            finally { bitmap.UnlockBits(bits); }
            return bitmap;
        }

        public static byte[] ToPng(Pixels pixels)
        {
            using (Bitmap bitmap = ToBitmap(pixels))
            using (var stream = new MemoryStream())
            {
                bitmap.Save(stream, ImageFormat.Png);
                return stream.ToArray();
            }
        }

        public static void RequireVisible(Pixels pixels)
        {
            int visible = 0;
            for (int i = 3; i < pixels.Bgra.Length; i += 4)
                if (pixels.Bgra[i] > 40 && ++visible >= 3) return;
            throw new InvalidDataException("Invisible cursor");
        }
    }
}
