using System;
using System.Diagnostics;
using System.IO;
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
            if (bgra == null || n < 16 || n > 128 || bgra.Length != n * n * 4 ||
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

        /// <summary>JS Math.round semantics, so hotspots match osu!wave exactly.</summary>
        public static int Hotspot(int size, double fraction) { return (int)Math.Floor((size - 1) * fraction + 0.5); }

        static void Write16(byte[] d, int at, int v) { d[at] = (byte)v; d[at + 1] = (byte)(v >> 8); }
        static void Write32(byte[] d, int at, int v) { Write16(d, at, v); Write16(d, at + 2, v >> 16); }
    }

    /// <summary>Everything the helper needs, already rendered. Port of sessionInput().</summary>
    internal sealed class CursorPayload
    {
        public Pixels Image;      // size × size, straight alpha
        public int X, Y;          // pixel hotspot
        public Pixels Hand;       // 26 × 26 built-in target, or null to reuse the arrow
        public byte[] Tail;       // 64 × 64 premultiplied BGRA, or null for dots
        public bool Trail;
        public int TrailLength = CursorTrail.DefaultLife;  // ms
        public int TrailWidth = CursorTrail.DefaultWidth;  // % of osu!wave's width
        public bool AllPointers;  // also give the arrow image to every other pointer role
        public System.Drawing.Color DotColor = CursorRenderer.DotColor;  // colour of the plain-dot trail

        public string TuneLine { get { return TrailLength + " " + TrailWidth; } }

        public string Serialize() { return Serialize(Process.GetCurrentProcess().Id); }

        public string Serialize(int owner)
        {
            if (Image == null || Image.Size < 16 || Image.Size > 128) throw new ArgumentException("Invalid cursor settings");
            if (Hand != null && Hand.Size != 26) throw new ArgumentException("Invalid hand");
            if (Tail != null && Tail.Length != 64 * 64 * 4) throw new ArgumentException("Invalid tail");
            if (TrailLength < CursorTrail.MinLife || TrailLength > CursorTrail.MaxLife ||
                TrailWidth < CursorTrail.MinWidth || TrailWidth > CursorTrail.MaxWidth) throw new ArgumentException("Invalid trail");
            string arrow = Convert.ToBase64String(CursorResource.Build(Image, X, Y));
            string hand = Hand == null ? arrow : Convert.ToBase64String(CursorResource.Build(Hand, 13, 13));
            var text = new StringBuilder();
            text.Append(owner).Append('\n')
                .Append(arrow).Append('\n')
                .Append(hand).Append('\n')
                .Append(Tail == null ? "dot " + (DotColor.ToArgb() & 0xFFFFFF).ToString("x6") : Convert.ToBase64String(Tail)).Append('\n')
                .Append(Trail ? "trail" : "plain").Append('\n')
                .Append(TuneLine).Append('\n')
                .Append(AllPointers ? "all" : "two").Append('\n');
            return text.ToString();
        }
    }
}
