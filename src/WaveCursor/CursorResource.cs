using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace WaveCursor
{
    /// <summary>Port of resource() in osu!wave src/system-cursor.cjs.</summary>
    internal static class CursorResource
    {
        /// <summary>
        /// Builds a Win32 RT_CURSOR blob: two hotspot words, a BITMAPINFOHEADER with doubled height,
        /// bottom-up BGRA rows, then a bottom-up AND mask with a bit set where alpha is 0.
        /// </summary>
        public static byte[] Build(byte[] bgra, int n, int x, int y)
        {
            if (n > 128) throw new ArgumentException("Invalid cursor");
            return Pack(bgra, n, x, y);
        }

        /// <summary><see cref="Build"/> for the helper's own larger canvases, up to <see cref="MaxCanvas"/>.</summary>
        static byte[] Pack(byte[] bgra, int n, int x, int y)
        {
            if (bgra == null || n < 16 || n > MaxCanvas || bgra.Length != n * n * 4 ||
                x < 0 || x >= n || y < 0 || y >= n) throw new ArgumentException("Invalid cursor");
            int stride = 4 * ((n + 31) / 32);
            var data = new byte[44 + bgra.Length + stride * n];
            Write16(data, 0, x);
            Write16(data, 2, y);
            Write32(data, 4, 40);
            Write32(data, 8, n);
            Write32(data, 12, 2 * n);
            Write16(data, 16, 1);
            Write16(data, 18, 32);
            int visible = 0;
            for (int i = 0; i < n; i++)
            {
                int start = 4 * n * (n - i - 1);
                Buffer.BlockCopy(bgra, start, data, 44 + 4 * n * i, 4 * n);
                for (int j = 0; j < n; j++)
                {
                    byte alpha = bgra[start + j * 4 + 3];
                    if (alpha == 0) data[44 + bgra.Length + i * stride + (j >> 3)] |= (byte)(128 >> (j % 8));
                    if (alpha > 40) visible++;
                }
            }
            if (visible < 3) throw new InvalidDataException("Empty cursor");
            return data;
        }

        public static byte[] Build(Pixels pixels, int x, int y) { return Build(pixels.Bgra, pixels.Size, x, y); }

        /// <summary>
        /// The same RT_CURSOR blob with its image scaled to <paramref name="percent"/> % around the hotspot, on a canvas
        /// of the same size, so the click point stays put. A blob that would come out empty is returned unchanged.
        /// </summary>
        public static byte[] Shrunk(byte[] blob, int percent) { return Posed(blob, percent, 0); }

        /// <summary>Windows takes pointers up to this size (its own largest is as big).</summary>
        public const int MaxCanvas = 256;

        /// <summary>
        /// The blob scaled to <paramref name="percent"/> % and turned clockwise by <paramref name="degrees"/>, both around
        /// the middle of its hotspot pixel. The canvas grows with an image over 100 %; turning keeps it, so a blob that
        /// spins needs <see cref="Room"/> first. One that would come out empty is returned unchanged.
        /// </summary>
        public static byte[] Posed(byte[] blob, int percent, double degrees)
        {
            int n = BitConverter.ToInt32(blob, 8), x = BitConverter.ToUInt16(blob, 0), y = BitConverter.ToUInt16(blob, 2);
            int size = n, hotX = x, hotY = y;
            float s = percent / 100f;
            if (percent > 100)
            {
                hotX = (int)Math.Ceiling((x + .5) * s - .5);
                hotY = (int)Math.Ceiling((y + .5) * s - .5);
                size = 1 + (int)Math.Max(hotX + Math.Ceiling((n - x - .5) * s - .5), hotY + Math.Ceiling((n - y - .5) * s - .5));
                if (size > MaxCanvas)
                {
                    int over = size - MaxCanvas;
                    size = MaxCanvas;
                    hotX = Math.Max(0, hotX - over / 2);
                    hotY = Math.Max(0, hotY - over / 2);
                }
            }
            var bgra = new byte[4 * size * size];
            using (var source = new Bitmap(n, n, PixelFormat.Format32bppArgb))
            using (var target = new Bitmap(size, size, PixelFormat.Format32bppArgb))
            {
                Copy(source, TopDown(blob), true);
                using (Graphics g = Graphics.FromImage(target))
                using (var options = new ImageAttributes())
                {
                    options.SetWrapMode(WrapMode.TileFlipXY); // no dark fringe from outside the image
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.TranslateTransform(hotX + .5f, hotY + .5f);
                    if (degrees != 0) g.RotateTransform((float)degrees);
                    g.ScaleTransform(s, s);
                    g.TranslateTransform(-(x + .5f), -(y + .5f));
                    g.DrawImage(source, new Rectangle(0, 0, n, n), 0, 0, n, n, GraphicsUnit.Pixel, options);
                }
                Copy(target, bgra, false);
            }
            try { return Pack(bgra, size, hotX, hotY); }
            catch (InvalidDataException) { return blob; }
        }

        /// <summary>
        /// The blob on a canvas with its hotspot in the middle and room for the image to turn around it without being cut
        /// off. (Only what is more than 127 px from the click point is.)
        /// </summary>
        public static byte[] Room(byte[] blob)
        {
            int n = BitConverter.ToInt32(blob, 8), x = BitConverter.ToUInt16(blob, 0), y = BitConverter.ToUInt16(blob, 2);
            byte[] from = TopDown(blob);
            double far = 0;
            for (int row = 0; row < n; row++)
                for (int col = 0; col < n; col++)
                    if (from[(row * n + col) * 4 + 3] != 0) far = Math.Max(far, Math.Sqrt((row - y) * (row - y) + (col - x) * (col - x)));
            int reach = Math.Max(8, Math.Min((MaxCanvas - 1) / 2, (int)Math.Ceiling(far + .5))), size = 2 * reach + 1;
            var bgra = new byte[4 * size * size];
            for (int row = 0; row < n; row++)
                for (int col = 0; col < n; col++)
                {
                    int toX = col - x + reach, toY = row - y + reach;
                    if (toX >= 0 && toX < size && toY >= 0 && toY < size)
                        Buffer.BlockCopy(from, (row * n + col) * 4, bgra, (toY * size + toX) * 4, 4);
                }
            return Pack(bgra, size, reach, reach);
        }

        /// <summary>A blob's colour rows, top row first.</summary>
        static byte[] TopDown(byte[] blob)
        {
            int n = BitConverter.ToInt32(blob, 8);
            var bgra = new byte[4 * n * n];
            for (int i = 0; i < n; i++) Buffer.BlockCopy(blob, 44 + 4 * n * i, bgra, 4 * n * (n - i - 1), 4 * n);
            return bgra;
        }

        static void Copy(Bitmap bitmap, byte[] bgra, bool into)
        {
            BitmapData bits = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), into ? ImageLockMode.WriteOnly : ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                if (into) Marshal.Copy(bgra, 0, bits.Scan0, bgra.Length);
                else Marshal.Copy(bits.Scan0, bgra, 0, bgra.Length);
            }
            finally { bitmap.UnlockBits(bits); }
        }

        /// <summary>JS Math.round semantics, so hotspots match osu!wave exactly.</summary>
        public static int Hotspot(int size, double fraction) { return (int)Math.Floor((size - 1) * fraction + 0.5); }

        static void Write16(byte[] d, int at, int v) { d[at] = (byte)v; d[at + 1] = (byte)(v >> 8); }
        static void Write32(byte[] d, int at, int v) { Write16(d, at, v); Write16(d, at + 2, v >> 16); }
    }

    /// <summary>Everything the helper needs, already rendered. Port of sessionInput().</summary>
    internal sealed class CursorPayload
    {
        public const string RolesTwo = "two", RolesMost = "most", RolesAll = "all";
        /// <summary>For <see cref="Cycle"/> and <see cref="Spin"/>.</summary>
        public const int MinCycle = 1000, MaxCycle = 20000;

        public Pixels Image;      // size × size, straight alpha
        public int X, Y;          // pixel hotspot
        public Pixels Hand;       // 26 × 26 built-in target, or null to reuse the arrow
        public byte[] Tail;       // 64 × 64 premultiplied BGRA, or null for dots
        public bool Trail;
        public TrailTune Tune = new TrailTune();
        /// <summary>two: arrow and link. most: every pointer but the text (I-beam) one. all: every pointer.</summary>
        public string Roles = RolesTwo;
        /// <summary>Milliseconds for one trip round the colour wheel (an animated cursor), or 0 for a still one.</summary>
        public int Cycle;
        /// <summary>Milliseconds for one clockwise turn around the click point, or 0 for a cursor that doesn't spin.</summary>
        public int Spin;

        public string Serialize() { return Serialize(Process.GetCurrentProcess().Id); }

        public string Serialize(int owner)
        {
            if (Image == null || Image.Size < 16 || Image.Size > 128) throw new ArgumentException("Invalid cursor settings");
            if (Hand != null && Hand.Size != 26) throw new ArgumentException("Invalid hand");
            if (Tail != null && Tail.Length != 64 * 64 * 4) throw new ArgumentException("Invalid tail");
            if (Tune == null || !Tune.IsValid()) throw new ArgumentException("Invalid trail");
            if (Roles != RolesTwo && Roles != RolesMost && Roles != RolesAll) throw new ArgumentException("Invalid roles");
            if (Cycle != 0 && (Cycle < MinCycle || Cycle > MaxCycle)) throw new ArgumentException("Invalid cycle");
            if (Spin != 0 && (Spin < MinCycle || Spin > MaxCycle)) throw new ArgumentException("Invalid spin");
            string arrow = Convert.ToBase64String(CursorResource.Build(Image, X, Y));
            string hand = Hand == null ? arrow : Convert.ToBase64String(CursorResource.Build(Hand, 13, 13));
            var text = new StringBuilder();
            text.Append(owner).Append('\n')
                .Append(arrow).Append('\n')
                .Append(hand).Append('\n')
                .Append(Tail == null ? "dot" : Convert.ToBase64String(Tail)).Append('\n')
                .Append(Trail ? "trail" : "plain").Append('\n')
                .Append(Tune).Append('\n')
                .Append(Roles).Append('\n')
                .Append(Cycle).Append('\n')
                .Append(Spin).Append('\n');
            return text.ToString();
        }
    }
}
