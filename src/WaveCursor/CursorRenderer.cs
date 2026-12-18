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
        public static byte[] RenderTail(CursorArt art)
        {
            using (Bitmap bitmap = Draw(art, 64, null, 1, PixelFormat.Format32bppArgb))
            {
                RequireVisible(Read(bitmap, PixelFormat.Format32bppArgb));
                return Read(bitmap, PixelFormat.Format32bppPArgb).Bgra;
            }
        }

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
