using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Xunit;

namespace WaveCursor.Tests
{
    /// <summary>Spinning and growing: CursorRotate and CursorExpand.</summary>
    public class MotionTests
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadImageW(IntPtr instance, string name, uint type, int w, int h, uint flags);
        [DllImport("user32.dll")] static extern bool DestroyCursor(IntPtr cursor);
        [DllImport("user32.dll")] static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int w, int h, int step, IntPtr brush, int flags);

        /// <summary>A 32 px cursor clicked at its middle, with a red mark only above it.</summary>
        static byte[] Marked(int n = 32)
        {
            using (var art = BitmapArt.FromPng(TestImages.Png(n, n, Color.Red, new Rectangle(n / 2 - 2, 1, 5, 6))))
                return CursorResource.Build(CursorRenderer.Render(art, n), n / 2, n / 2);
        }

        static byte Alpha(byte[] blob, int fromHotX, int fromHotY)
        {
            int n = BitConverter.ToInt32(blob, 8), x = BitConverter.ToUInt16(blob, 0) + fromHotX, y = BitConverter.ToUInt16(blob, 2) + fromHotY;
            return blob[44 + 4 * (n * (n - 1 - y) + x) + 3];
        }

        [Fact]
        public void TurnsClockwiseAroundTheClickPoint()
        {
            byte[] blob = CursorResource.Room(Marked());
            Assert.Equal(255, Alpha(blob, 0, -12));
            byte[] quarter = CursorResource.Posed(blob, 100, 90);
            Assert.Equal(255, Alpha(quarter, 12, 0));  // the mark went from the top to the right
            Assert.Equal(0, Alpha(quarter, 0, -12));
            Assert.Equal(255, Alpha(CursorResource.Posed(blob, 100, 180), 0, 12));
        }

        [Fact]
        public void ACornerClickPointGetsRoomToTurn()
        {
            byte[] room = CursorResource.Room(CursorResource.Build(new Pixels(40, Solid(40)), 0, 0));
            int n = BitConverter.ToInt32(room, 8);
            Assert.InRange(n, 111, 117); // twice the diagonal
            Assert.Equal((n - 1) / 2, BitConverter.ToUInt16(room, 0));
            Assert.Equal(255, Alpha(room, 39, 39));
            Assert.Equal(255, Alpha(CursorResource.Posed(room, 100, 180), -36, -36)); // not cut off
            // The largest cursor stays within what Windows takes.
            byte[] largest = CursorResource.Room(CursorResource.Build(new Pixels(128, Solid(128)), 0, 0));
            Assert.Equal(255, BitConverter.ToInt32(largest, 8));
            Assert.Equal(CursorResource.MaxCanvas, BitConverter.ToInt32(CursorResource.Posed(largest, 150, 0), 8));
        }

        static byte[] Solid(int n)
        {
            var d = new byte[n * n * 4];
            for (int i = 0; i < d.Length; i++) d[i] = 255;
            return d;
        }

        [Fact]
        public void GrowingEnlargesTheCanvasAndKeepsTheClickPoint()
        {
            foreach (int hot in new[] { 0, 10, 63 })
            {
                byte[] big = CursorResource.Posed(CursorResource.Build(new Pixels(64, Solid(64)), hot, hot), 150, 0);
                Assert.InRange(BitConverter.ToInt32(big, 8), 96, 98);
                Assert.Equal(255, Alpha(big, 0, 0));
                int right = (int)((63 - hot) * 1.5), left = (int)(hot * 1.5);
                Assert.Equal(255, Alpha(big, right, right));
                Assert.Equal(255, Alpha(big, -left, -left));
            }
        }

        [Fact]
        public void LoopTimesAreExact()
        {
            foreach (int size in new[] { 41, 91, 255 })
                foreach (int pointers in new[] { 2, 16 })
                    for (int s = 1; s <= 20; s++)
                    {
                        var m = new Motion(0, s * 1000, size, pointers);
                        Assert.InRange(m.Frames * m.Jiffies / 60.0, s * .97, s * 1.03);
                        Assert.InRange(m.Jiffies, 2, 60);
                    }
            Assert.Equal(120, new Motion(0, 10000, 41, 2).Frames); // 3° at a time
            Assert.True(new Motion(0, 10000, 255, 16).Frames < 60);  // Windows keeps every frame of every pointer in memory
            Assert.False(new Motion(0, 0, 40, 2).Moves);
            var both = new Motion(3000, 10000, 41, 2);
            Assert.Equal(1, both.SpinTurns);
            Assert.Equal(3, both.HueTurns);
            Assert.Equal(24, new Motion(3000, 0, 41, 16).Frames);
        }

        /// <summary>What Windows itself makes of the file, and that a new play order starts it at another frame.</summary>
        [Fact]
        public void WindowsPlaysTheFramesFromTheChosenOne()
        {
            byte[] blob = CursorResource.Room(Marked());
            var motion = new Motion(0, 2000, BitConverter.ToInt32(blob, 8), 2);
            byte[] ani = motion.Animated(blob);
            string file = Path.Combine(Path.GetTempPath(), "wavecursor-test-" + Guid.NewGuid().ToString("N") + ".ani");
            try
            {
                File.WriteAllBytes(file, ani);
                Assert.Equal("top", MarkAt(file, blob, 0));
                Assert.Equal("right", MarkAt(file, blob, motion.Frames / 4));
                Assert.Equal("bottom", MarkAt(file, blob, motion.Frames / 2));
                motion.Order(motion.Frames / 4).CopyTo(ani, Motion.OrderAt);
                File.WriteAllBytes(file, ani);
                Assert.Equal("right", MarkAt(file, blob, 0));
                Assert.Equal("bottom", MarkAt(file, blob, motion.Frames / 4));
            }
            finally { File.Delete(file); }
        }

        static string MarkAt(string file, byte[] blob, int step)
        {
            int n = BitConverter.ToInt32(blob, 8), mid = (n - 1) / 2;
            IntPtr cursor = LoadImageW(IntPtr.Zero, file, 2, 0, 0, 0x10);
            Assert.NotEqual(IntPtr.Zero, cursor);
            try
            {
                using (var bitmap = new Bitmap(n, n, PixelFormat.Format32bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(bitmap))
                    {
                        g.Clear(Color.White);
                        IntPtr dc = g.GetHdc();
                        try { Assert.True(DrawIconEx(dc, 0, 0, cursor, n, n, step, IntPtr.Zero, 3)); }
                        finally { g.ReleaseHdc(dc); }
                    }
                    Func<int, int, bool> red = (x, y) => bitmap.GetPixel(mid + x, mid + y).G < 90;
                    return red(0, -12) ? "top" : red(12, 0) ? "right" : red(0, 12) ? "bottom" : red(-12, 0) ? "left" : "nowhere";
                }
            }
            finally { DestroyCursor(cursor); }
        }

        static SkinData Skin(string ini)
        {
            byte[] png = TestImages.Png(32, 32, Color.Red);
            using (var zip = ini == null ? TestImages.Zip(("cursor.png", png)) : TestImages.Zip(("cursor.png", png), ("skin.ini", Encoding.UTF8.GetBytes(ini))))
                return SkinCatalogue.ReadOsk(zip, "a.osk");
        }

        [Fact]
        public void SkinIniDecidesAndMissingMeansOnLikeInOsu()
        {
            SkinData off = Skin("[General]\r\nCursorRotate: 0\r\n cursorexpand :0\r\n"), on = Skin("CursorRotate: 1\nCursorExpand: 1"), silent = Skin("[General]\nName: x");
            Assert.False(off.Rotate || off.Expand);
            Assert.True(on.Rotate && on.Expand);
            Assert.True(silent.Rotate && silent.Expand);
            Assert.True(Skin(null).Rotate);

            CursorShape shape = CursorShape.FromSkin(on, CursorShape.Default());
            Assert.Equal(CursorShape.SkinSpin, shape.Spin);
            Assert.True(shape.Grow);
            Assert.Equal(130, shape.Tune().Shrink);
            Assert.Equal(10000, shape.ToPayload().Spin);
            shape = CursorShape.FromSkin(off, shape); // the next skin starts from its own setting
            Assert.Equal(0, shape.Spin);
            Assert.False(shape.Grow);
            shape.Shrink = true;
            shape = CursorShape.FromSkin(on, shape);
            Assert.True(shape.Shrink && !shape.Grow); // the user's own choice stays
        }

        [Fact]
        public void ASingleImageDoesNotMove()
        {
            string file = Path.Combine(Path.GetTempPath(), "wavecursor-test-" + Guid.NewGuid().ToString("N") + ".png");
            File.WriteAllBytes(file, TestImages.Png(32, 32, Color.Red));
            try
            {
                SkinData single = SkinCatalogue.Read(file);
                Assert.False(single.Rotate || single.Expand);
            }
            finally { File.Delete(file); }
        }

        [Fact]
        public void SpinningNeedsATrialAndGrowingIsLive()
        {
            CursorShape a = CursorShape.Default(), b = a.Clone();
            b.Grow = true; b.GrowSize = 150;
            Assert.True(a.SameShape(b));
            Assert.False(a.SameTrail(b));
            a.CopyTrailFrom(b);
            Assert.True(a.SameTrail(b));
            b.Spin = 10;
            Assert.False(a.SameShape(b));
            Assert.True(b.IsValid());
            b.Spin = 21;
            Assert.False(b.IsValid());
            b.Spin = 0; b.GrowSize = 100;
            Assert.False(b.IsValid());
            // Cursors from before 1.4.0 stay as they were.
            AppSettings old = AppSettings.Parse(Encoding.UTF8.GetBytes("{\"version\":1,\"applied\":{\"size\":64,\"x\":0,\"y\":0}}"));
            Assert.Equal(0, old.Applied.Spin);
            Assert.False(old.Applied.Grow);
            Assert.Equal(TrailTune.DefaultGrow, old.Applied.GrowSize);
        }
    }
}
