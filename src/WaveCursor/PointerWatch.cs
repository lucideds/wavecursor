using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace WaveCursor
{
    /// <summary>
    /// What a pointer looks like, as a number. SetSystemCursor and a reloaded scheme can change what a shared handle
    /// draws without changing the handle, so comparing handles can't tell whether a pointer was replaced.
    /// </summary>
    internal static class PointerPrint
    {
        [StructLayout(LayoutKind.Sequential)]
        struct IconInfo { public bool icon; public int x, y; public IntPtr mask, colour; }
        [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr cursor, out IconInfo info);
        [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, byte[] pixels, byte[] header, uint usage);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr value);

        /// <summary>Hotspot, size and pixels (the first frame of an animated pointer), hashed. Null if they can't be read.</summary>
        public static ulong? Of(IntPtr cursor)
        {
            IconInfo info;
            if (cursor == IntPtr.Zero || !GetIconInfo(cursor, out info)) return null;
            IntPtr dc = CreateCompatibleDC(IntPtr.Zero);
            try
            {
                if (dc == IntPtr.Zero) return null;
                ulong hash = 14695981039346656037; // FNV-1a
                Add(ref hash, BitConverter.GetBytes(info.x));
                Add(ref hash, BitConverter.GetBytes(info.y));
                // A black and white pointer has only a mask.
                byte[] pixels = Read(dc, info.colour != IntPtr.Zero ? info.colour : info.mask, ref hash);
                if (pixels == null) return null;
                Add(ref hash, pixels);
                return hash;
            }
            finally
            {
                if (dc != IntPtr.Zero) DeleteDC(dc);
                if (info.mask != IntPtr.Zero) DeleteObject(info.mask);
                if (info.colour != IntPtr.Zero) DeleteObject(info.colour);
            }
        }

        static byte[] Read(IntPtr dc, IntPtr bitmap, ref ulong hash)
        {
            byte[] header = new byte[40 + 256 * 4]; // BITMAPINFOHEADER, with room for a colour table
            header[0] = 40;
            if (GetDIBits(dc, bitmap, 0, 0, null, header, 0) == 0) return null; // fills in the size
            int width = BitConverter.ToInt32(header, 4), height = Math.Abs(BitConverter.ToInt32(header, 8));
            if (width < 1 || height < 1 || width > 1024 || height > 2048) return null;
            // Always 32 bits a pixel, so a change of colour depth doesn't look like another pointer.
            var wanted = new byte[header.Length];
            wanted[0] = 40;
            BitConverter.GetBytes(width).CopyTo(wanted, 4);
            BitConverter.GetBytes(-height).CopyTo(wanted, 8);
            wanted[12] = 1;
            wanted[14] = 32;
            byte[] pixels = new byte[width * height * 4];
            if (GetDIBits(dc, bitmap, 0, (uint)height, pixels, wanted, 0) != height) return null;
            Add(ref hash, BitConverter.GetBytes(width));
            Add(ref hash, BitConverter.GetBytes(height));
            return pixels;
        }

        static void Add(ref ulong hash, byte[] data)
        {
            foreach (byte b in data) hash = unchecked((hash ^ b) * 1099511628211);
        }
    }

    /// <summary>
    /// How often pointers may be put back: one replaced now and then is always fixed, but an app that keeps setting
    /// its own wins after <see cref="Tries"/> times within <see cref="Within"/> ms.
    /// </summary>
    internal sealed class RepairLimit
    {
        public const int Tries = 5;
        public const double Within = 60000;
        readonly Queue<double> repairs = new Queue<double>();

        /// <summary>Counts a repair at <paramref name="now"/> (ms). False when it is one too many.</summary>
        public bool Allow(double now)
        {
            while (repairs.Count > 0 && now - repairs.Peek() >= Within) repairs.Dequeue();
            if (repairs.Count >= Tries) return false;
            repairs.Enqueue(now);
            return true;
        }
    }
}
