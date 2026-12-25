using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;

namespace WaveCursor
{
    /// <summary>
    /// How an animated cursor moves: the colour cycle, spinning, or both, as the frames of one loop. With both on, the
    /// loop lasts as long as the slower one and the faster one is fitted into it a whole number of times.
    /// The preview plays the same frames (motionOf in web/editor.js), without the memory limit.
    /// </summary>
    internal sealed class Motion
    {
        const int CycleFrames = 24, SpinFrames = 120;
        /// <summary>The most pixels all frames of all pointers may have together: Windows keeps every one in memory.</summary>
        const long MaxPixels = 24L * 1024 * 1024;

        public readonly int Frames = 1, Jiffies = 1; // a jiffy is 1/60 s
        public readonly int HueTurns, SpinTurns;     // per loop

        /// <param name="cycle">ms for one trip round the colour wheel, or 0.</param>
        /// <param name="spin">ms for one clockwise turn, or 0.</param>
        /// <param name="size">The canvas size, and <paramref name="pointers"/> how many pointers get it.</param>
        public Motion(int cycle, int spin, int size, int pointers)
        {
            if (cycle == 0 && spin == 0) return;
            int loop = Math.Max(cycle, spin);
            HueTurns = cycle == 0 ? 0 : Round((double)loop / cycle);
            SpinTurns = spin == 0 ? 0 : Round((double)loop / spin);
            if (spin == 0)
            {
                Frames = CycleFrames;
                Jiffies = Math.Max(1, (int)Math.Round(loop * .06 / Frames));
                return;
            }
            // Small steps look smooth, but there is no use in more than 30 a second.
            long most = Math.Min(SpinFrames * Math.Min(2, SpinTurns), MaxPixels / ((long)size * size * Math.Max(1, pointers)));
            Jiffies = Math.Max(2, (int)Math.Ceiling(loop * .06 / Math.Max(CycleFrames, most)));
            Frames = Math.Max(2, Round(loop * .06 / Jiffies));
        }

        static int Round(double v) { return (int)Math.Floor(v + .5); }

        public bool Moves { get { return Frames > 1; } }
        public double FrameTime { get { return Jiffies * 1000.0 / 60; } }
        public double Angle(int frame) { return 360.0 * SpinTurns * frame / Frames % 360; }
        public int Hue(int frame) { return 360 * HueTurns * frame / Frames % 360; }

        /// <summary>One frame of <paramref name="blob"/>, at <paramref name="percent"/> % of its size.</summary>
        public byte[] Frame(byte[] blob, int percent, int frame)
        {
            double angle = Angle(frame);
            byte[] data = percent == 100 && angle == 0 ? (byte[])blob.Clone() : CursorResource.Posed(blob, percent, angle);
            int n = BitConverter.ToInt32(data, 8);
            if (Hue(frame) != 0) CursorRenderer.ShiftHue(data, 44, 4 * n * n, Hue(frame));
            return data;
        }

        /// <summary>The whole loop as a RIFF ACON (.ani) file.</summary>
        public byte[] Animated(byte[] blob, int percent = 100)
        {
            var frames = new List<byte[]>();
            for (int f = 0; f < Frames; f++) frames.Add(Frame(blob, percent, f));
            return Pack(frames, Jiffies);
        }

        /// <summary>Where the play order starts in a file from <see cref="Pack"/>: see <see cref="Order"/>.</summary>
        public const int OrderAt = 12 + 8 + 36 + 8;

        /// <summary>The play order that starts at frame <paramref name="first"/>. Written over the one in the file, it makes Windows start there.</summary>
        public byte[] Order(int first)
        {
            var order = new byte[4 * Frames];
            for (int i = 0; i < Frames; i++) BitConverter.GetBytes((first + i) % Frames).CopyTo(order, 4 * i);
            return order;
        }

        /// <summary>RT_CURSOR blobs of one size as an animated cursor file, each frame stored as a .cur.</summary>
        static byte[] Pack(List<byte[]> frames, int jiffies)
        {
            var icons = new MemoryStream();
            var w = new BinaryWriter(icons);
            foreach (byte[] blob in frames)
            {
                int n = BitConverter.ToInt32(blob, 8), dib = blob.Length - 4, cur = 6 + 16 + dib;
                w.Write(Encoding.ASCII.GetBytes("icon")); w.Write(cur);
                w.Write((short)0); w.Write((short)2); w.Write((short)1);                // ICONDIR: a cursor with one image
                w.Write((byte)n); w.Write((byte)n); w.Write((byte)0); w.Write((byte)0); // (256 is stored as 0)
                w.Write(BitConverter.ToUInt16(blob, 0)); w.Write(BitConverter.ToUInt16(blob, 2)); // hotspot
                w.Write(dib); w.Write(22);
                w.Write(blob, 4, dib);
                if ((cur & 1) != 0) w.Write((byte)0);
            }
            w.Flush();
            int count = frames.Count;
            byte[] list = icons.ToArray();
            var ani = new MemoryStream();
            var o = new BinaryWriter(ani);
            o.Write(Encoding.ASCII.GetBytes("RIFF")); o.Write(4 + 8 + 36 + 8 + 4 * count + 12 + list.Length);
            o.Write(Encoding.ASCII.GetBytes("ACON"));
            o.Write(Encoding.ASCII.GetBytes("anih")); o.Write(36);
            o.Write(36); o.Write(count); o.Write(count); o.Write(0); o.Write(0); o.Write(0); o.Write(0);
            o.Write(jiffies); o.Write(3);                                               // AF_ICON | AF_SEQUENCE
            o.Write(Encoding.ASCII.GetBytes("seq ")); o.Write(4 * count);
            for (int i = 0; i < count; i++) o.Write(i);
            o.Write(Encoding.ASCII.GetBytes("LIST")); o.Write(4 + list.Length);
            o.Write(Encoding.ASCII.GetBytes("fram"));
            o.Write(list);
            o.Flush();
            return ani.ToArray();
        }
    }
}
