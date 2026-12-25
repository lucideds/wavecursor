using System;
using System.IO;
using System.Runtime.InteropServices;
using Xunit;

namespace WaveCursor.Tests
{
    /// <summary>Cursors are only loaded here, never set as the system pointer.</summary>
    public class PointerWatchTests
    {
        [DllImport("user32.dll")] static extern IntPtr CreateIconFromResourceEx(byte[] data, uint length, bool icon, uint version, int w, int h, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadImageW(IntPtr instance, string name, uint type, int w, int h, uint flags);
        [DllImport("user32.dll")] static extern bool DestroyCursor(IntPtr cursor);

        static byte[] Blob(int size, int hue = 0, double x = 0)
        {
            CursorShape shape = CursorShape.Default();
            shape.Size = size;
            shape.Hue = hue;
            shape.X = x;
            CursorPayload payload = shape.ToPayload();
            return CursorResource.Build(payload.Image, payload.X, payload.Y);
        }

        static ulong Print(byte[] blob)
        {
            int n = BitConverter.ToInt32(blob, 8);
            IntPtr cursor = CreateIconFromResourceEx(blob, (uint)blob.Length, false, 0x30000, n, n, 0);
            Assert.NotEqual(IntPtr.Zero, cursor);
            try
            {
                ulong? print = PointerPrint.Of(cursor);
                Assert.NotNull(print);
                return print.Value;
            }
            finally { DestroyCursor(cursor); }
        }

        [Fact]
        public void TheSameCursorLoadedAgainLooksTheSame()
        {
            foreach (int size in new[] { 16, 33, 64, 128 }) Assert.Equal(Print(Blob(size)), Print(Blob(size)));
        }

        [Fact]
        public void AnotherColourSizeOrClickPointLooksDifferent()
        {
            ulong print = Print(Blob(64));
            Assert.NotEqual(print, Print(Blob(64, hue: 90)));
            Assert.NotEqual(print, Print(Blob(48)));
            Assert.NotEqual(print, Print(Blob(64, x: 0.5)));
            Assert.NotEqual(print, Print(CursorResource.Shrunk(Blob(64), 95))); // a shrink step
        }

        /// <summary>A colour cycle must not look like a replaced pointer as its frames go by.</summary>
        [Fact]
        public void AnAnimatedCursorKeepsItsLook()
        {
            string file = Path.Combine(Path.GetTempPath(), "wavecursor-test-" + Guid.NewGuid().ToString("N") + ".ani");
            File.WriteAllBytes(file, new Motion(1000, 0, 32, 2).Animated(Blob(32)));
            IntPtr first = IntPtr.Zero, second = IntPtr.Zero;
            try
            {
                first = LoadImageW(IntPtr.Zero, file, 2, 0, 0, 0x10);
                second = LoadImageW(IntPtr.Zero, file, 2, 0, 0, 0x10);
                ulong? print = PointerPrint.Of(first);
                Assert.NotNull(print);
                Assert.Equal(print, PointerPrint.Of(second));
                System.Threading.Thread.Sleep(150);
                Assert.Equal(print, PointerPrint.Of(first));
            }
            finally
            {
                if (first != IntPtr.Zero) DestroyCursor(first);
                if (second != IntPtr.Zero) DestroyCursor(second);
                File.Delete(file);
            }
        }

        [Fact]
        public void AnUnreadablePointerIsUnknown()
        {
            Assert.Null(PointerPrint.Of(IntPtr.Zero));
            Assert.NotNull(PointerPrint.Of(CursorSession.CurrentArrow()));
        }

        [Fact]
        public void RepairsStopOnlyWhenTheyComeTooFast()
        {
            var fight = new RepairLimit();
            for (int i = 0; i < RepairLimit.Tries; i++) Assert.True(fight.Allow(i * 1000));
            Assert.False(fight.Allow(RepairLimit.Tries * 1000));
            var rare = new RepairLimit();
            for (int i = 0; i < 100; i++) Assert.True(rare.Allow(i * RepairLimit.Within / RepairLimit.Tries));
        }
    }
}
