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

    /// <summary>How the cursor image is changed after drawing. Every field changes the pointer, so it needs a new trial.</summary>
    internal sealed class Look
    {
        public const int EdgeNone = 0, EdgeDark = 1, EdgeLight = 2, EdgeShadow = 3;
        public int Hue, Saturation, Brightness, Opacity = 100, Edge;
        public bool Mirror;

        public bool IsPlain
        {
            get { return Hue % 360 == 0 && Saturation == 0 && Brightness == 0 && Opacity >= 100 && Edge == EdgeNone && !Mirror; }
        }

        /// <summary>An outline or shadow needs room round the image: about 1/16 of the size.</summary>
        public int Pad(int size) { return Edge == EdgeNone ? 0 : Math.Max(1, (int)Math.Floor(size / 16.0 + .5)); }

        /// <summary>The pixel hotspot for a point given as a fraction of the original (unmirrored, unpadded) image.</summary>
        public int HotX(int size, double fraction) { int pad = Pad(size); return pad + CursorResource.Hotspot(size - 2 * pad, Mirror ? 1 - fraction : fraction); }
        public int HotY(int size, double fraction) { int pad = Pad(size); return pad + CursorResource.Hotspot(size - 2 * pad, fraction); }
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

        public const int MinHue = -180, MaxHue = 180;
        /// <summary>osu!wave's dot trail colour, #ff80ab.</summary>
        public static readonly Color DotColor = Color.FromArgb(255, 128, 171);

        /// <summary>
        /// Draws <paramref name="art"/> with the look applied: mirrored, recoloured, outlined or shadowed, faded.
        /// The same steps as look() in web/editor.js, so the preview matches Windows. Throws when nearly invisible.
        /// </summary>
        public static Pixels Render(CursorArt art, int size, Look look)
        {
            if (look == null || look.IsPlain) return Render(art, size);
            int pad = look.Pad(size), inner = size - 2 * pad;
            Pixels drawn = Render(art, inner);
            var d = new byte[size * size * 4];
            for (int y = 0; y < inner; y++)
                for (int x = 0; x < inner; x++)
                {
                    int from = (y * inner + (look.Mirror ? inner - 1 - x : x)) * 4, to = ((y + pad) * size + x + pad) * 4;
                    Buffer.BlockCopy(drawn.Bgra, from, d, to, 4);
                }
            Adjust(d, look.Hue, look.Saturation, look.Brightness);
            if (look.Edge != Look.EdgeNone) Edge(d, size, pad, look.Edge);
            if (look.Opacity < 100)
                for (int i = 3; i < d.Length; i += 4) d[i] = (byte)Math.Floor(d[i] * look.Opacity / 100.0 + .5);
            var pixels = new Pixels(size, d);
            RequireVisible(pixels);
            return pixels;
        }

        /// <summary>
        /// The colour a person would call the cursor's colour. With enough clearly coloured pixels (2 % of the visible
        /// ones), the average of the strongest 45° hue band; otherwise the average of its light or dark part, whichever
        /// covers more. Same steps as mainColour() in web/editor.js.
        /// </summary>
        public static Color MainColour(Pixels pixels)
        {
            byte[] d = pixels.Bgra;
            var bins = new double[24];
            double visible = 0, coloured = 0;
            for (int i = 0; i < d.Length; i += 4)
            {
                double a = d[i + 3] / 255.0;
                if (a < .16) continue;
                visible += a;
                double r = d[i + 2] / 255.0, g = d[i + 1] / 255.0, b = d[i] / 255.0;
                double max = Math.Max(r, Math.Max(g, b)), c = max - Math.Min(r, Math.Min(g, b));
                if (c < .25) continue;
                coloured += a;
                bins[HueBin(r, g, b, max, c)] += a * c;
            }
            if (visible == 0) return DotColor;
            double[] sum = new double[4];
            if (coloured >= visible * .02)
            {
                int best = 0;
                double bestScore = -1;
                for (int k = 0; k < 24; k++)
                {
                    double score = bins[(k + 23) % 24] + bins[k] + bins[(k + 1) % 24];
                    if (score > bestScore) { bestScore = score; best = k; }
                }
                for (int i = 0; i < d.Length; i += 4)
                {
                    double a = d[i + 3] / 255.0;
                    if (a < .16) continue;
                    double r = d[i + 2] / 255.0, g = d[i + 1] / 255.0, b = d[i] / 255.0;
                    double max = Math.Max(r, Math.Max(g, b)), c = max - Math.Min(r, Math.Min(g, b));
                    if (c < .25) continue;
                    int bin = HueBin(r, g, b, max, c), off = (bin - best + 24) % 24;
                    if (off > 1 && off < 23) continue;
                    double w = a * c;
                    sum[0] += r * w; sum[1] += g * w; sum[2] += b * w; sum[3] += w;
                }
            }
            else
            {
                double[] light = new double[4], dark = new double[4];
                for (int i = 0; i < d.Length; i += 4)
                {
                    double a = d[i + 3] / 255.0;
                    if (a < .16) continue;
                    double r = d[i + 2] / 255.0, g = d[i + 1] / 255.0, b = d[i] / 255.0;
                    double[] part = (Math.Max(r, Math.Max(g, b)) + Math.Min(r, Math.Min(g, b))) / 2 >= .5 ? light : dark;
                    part[0] += r * a; part[1] += g * a; part[2] += b * a; part[3] += a;
                }
                sum = light[3] >= dark[3] ? light : dark;
            }
            return Color.FromArgb(Byte(sum[0] / sum[3]), Byte(sum[1] / sum[3]), Byte(sum[2] / sum[3]));
        }

        static int HueBin(double r, double g, double b, double max, double c)
        {
            double h = max == r ? (g - b) / c % 6 : max == g ? (b - r) / c + 2 : (r - g) / c + 4;
            h = (h * 60 % 360 + 360) % 360;
            return Math.Min(23, (int)(h / 15));
        }

        /// <summary>
        /// Where the cursor's drawing is centred, as fractions for a hotspot (pixel = (size − 1) × fraction): the middle
        /// of its solid pixels (alpha ≥ 50 %), so a soft glow or shadow on one side doesn't pull it over. Skins often
        /// sit a little off the middle of their image. Same steps as visualCentre() in web/editor.js.
        /// </summary>
        public static PointF VisualCentre(Pixels pixels)
        {
            int n = pixels.Size;
            byte[] d = pixels.Bgra;
            for (int floor = 128; floor >= 1; floor = floor > 1 ? 1 : 0)
            {
                double sx = 0, sy = 0, total = 0;
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        int a = d[(y * n + x) * 4 + 3];
                        if (a < floor) continue;
                        sx += x * a; sy += y * a; total += a;
                    }
                if (total > 0) return new PointF((float)(sx / total / (n - 1)), (float)(sy / total / (n - 1)));
            }
            return new PointF(.5f, .5f);
        }

        /// <summary>Rotates the hue of straight-alpha pixels, keeping HSL saturation and lightness.</summary>
        public static Pixels ShiftHue(Pixels pixels, int degrees)
        {
            if (degrees % 360 == 0) return pixels;
            byte[] d = (byte[])pixels.Bgra.Clone();
            Adjust(d, degrees, 0, 0);
            return new Pixels(pixels.Size, d);
        }

        /// <summary>Rotates the hue of straight-alpha BGRA bytes in place, from <paramref name="offset"/> for <paramref name="count"/> bytes.</summary>
        public static void ShiftHue(byte[] bgra, int offset, int count, int degrees)
        {
            for (int i = offset; i < offset + count; i += 4)
                if (bgra[i + 3] != 0) Adjust(bgra, i, degrees, 0, 0);
        }

        public static Color ShiftHue(Color color, int degrees)
        {
            var d = new byte[] { color.B, color.G, color.R, 255 };
            Adjust(d, 0, degrees, 0, 0);
            return Color.FromArgb(color.A, d[2], d[1], d[0]);
        }

        /// <summary>Hue (degrees), saturation and brightness (−100…100 %) on straight-alpha BGRA, in place.</summary>
        static void Adjust(byte[] d, int hue, int saturation, int brightness)
        {
            if (hue % 360 == 0 && saturation == 0 && brightness == 0) return;
            for (int i = 0; i < d.Length; i += 4)
                if (d[i + 3] != 0) Adjust(d, i, hue, saturation, brightness);
        }

        static void Adjust(byte[] d, int i, int hue, int saturation, int brightness)
        {
            double r = d[i + 2] / 255.0, g = d[i + 1] / 255.0, b = d[i] / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            double l = (max + min) / 2, c = max - min, h = 0, s = 0;
            if (c > 0)
            {
                s = c / (1 - Math.Abs(2 * l - 1));
                h = max == r ? (g - b) / c % 6 : max == g ? (b - r) / c + 2 : (r - g) / c + 4;
                h = ((h * 60 + hue) % 360 + 360) % 360;
                s = Math.Min(1, Math.Max(0, s * (1 + saturation / 100.0)));
            }
            double k = brightness / 100.0;
            l = k > 0 ? l + (1 - l) * k : l * (1 + k);
            c = (1 - Math.Abs(2 * l - 1)) * s;
            double x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2, r1, g1, b1;
            if (h < 60) { r1 = c; g1 = x; b1 = 0; }
            else if (h < 120) { r1 = x; g1 = c; b1 = 0; }
            else if (h < 180) { r1 = 0; g1 = c; b1 = x; }
            else if (h < 240) { r1 = 0; g1 = x; b1 = c; }
            else if (h < 300) { r1 = x; g1 = 0; b1 = c; }
            else { r1 = c; g1 = 0; b1 = x; }
            d[i + 2] = Byte(r1 + m); d[i + 1] = Byte(g1 + m); d[i] = Byte(b1 + m);
        }

        static byte Byte(double v) { return (byte)Math.Max(0, Math.Min(255, Math.Floor(v * 255 + .5))); }

        /// <summary>Puts an outline (grown alpha) or a soft drop shadow under the image, inside its padding.</summary>
        static void Edge(byte[] d, int n, int pad, int edge)
        {
            var under = new double[n * n];
            if (edge == Look.EdgeShadow)
            {
                var moved = new double[n * n];
                for (int y = pad; y < n; y++)
                    for (int x = pad; x < n; x++) moved[y * n + x] = d[((y - pad) * n + x - pad) * 4 + 3] / 255.0;
                int r = Math.Max(1, pad / 2);
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        double sum = 0;
                        int count = 0;
                        for (int dy = -r; dy <= r; dy++)
                            for (int dx = -r; dx <= r; dx++)
                            {
                                int yy = y + dy, xx = x + dx;
                                if (yy >= 0 && yy < n && xx >= 0 && xx < n) sum += moved[yy * n + xx];
                                count++;
                            }
                        under[y * n + x] = sum / count * .55;
                    }
            }
            else
            {
                int reach = pad * pad + pad;
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        double best = 0;
                        for (int dy = -pad; dy <= pad && best < 1; dy++)
                            for (int dx = -pad; dx <= pad; dx++)
                            {
                                int yy = y + dy, xx = x + dx;
                                if (dx * dx + dy * dy > reach || yy < 0 || yy >= n || xx < 0 || xx >= n) continue;
                                best = Math.Max(best, d[(yy * n + xx) * 4 + 3] / 255.0);
                            }
                        under[y * n + x] = best;
                    }
            }
            byte shade = edge == Look.EdgeLight ? (byte)245 : edge == Look.EdgeDark ? (byte)18 : (byte)0;
            for (int p = 0, i = 0; p < under.Length; p++, i += 4)
            {
                double a = d[i + 3] / 255.0, u = under[p] * (1 - a), total = a + u;
                if (total <= 0) continue;
                for (int ch = 0; ch < 3; ch++) d[i + ch] = Byte((d[i + ch] / 255.0 * a + shade / 255.0 * u) / total);
                d[i + 3] = Byte(total);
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
