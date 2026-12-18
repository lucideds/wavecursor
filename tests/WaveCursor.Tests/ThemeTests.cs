using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Windows.Forms;
using Xunit;

namespace WaveCursor.Tests
{
    public class ThemeTests
    {
        static int PinkPixels(Bitmap b)
        {
            int count = 0;
            for (int y = 0; y < b.Height; y++)
                for (int x = 0; x < b.Width; x++)
                {
                    Color c = b.GetPixel(x, y);
                    if (c.R > 120 && c.R > c.G + 40 && c.B > c.G + 10) count++;
                }
            return count;
        }

        static Bitmap Paint(TryArea area)
        {
            var bitmap = new Bitmap(area.Width, area.Height);
            area.DrawToBitmap(bitmap, new Rectangle(0, 0, area.Width, area.Height));
            return bitmap;
        }

        static void Move(TryArea area, int x, int y)
        {
            typeof(Control).GetMethod("OnMouseMove", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(area, new object[] { new MouseEventArgs(MouseButtons.None, 0, x, y, 0) });
        }

        [Fact]
        public void TrailPreviewDrawsDotsOnlyWhenOn()
        {
            using (var area = new TryArea { Width = 300, Height = 96, Text = "", CursorSize = 64 })
            {
                area.CreateControl();
                Paint(area).Dispose(); // warm-up, see TrailPreviewUsesTexture
                for (int i = 0; i < 20; i++) Move(area, 20 + i * 12, 48);
                using (Bitmap off = Paint(area)) Assert.Equal(0, PinkPixels(off));

                area.TrailOn = true;
                for (int i = 0; i < 20; i++) Move(area, 20 + i * 12, 48);
                using (Bitmap on = Paint(area)) Assert.True(PinkPixels(on) > 50);
            }
        }

        [Fact]
        public void TrailPreviewUsesTexture()
        {
            using (var area = new TryArea { Width = 300, Height = 96, Text = "", CursorSize = 64, TrailOn = true })
            using (var texture = new Bitmap(64, 64))
            {
                using (Graphics g = Graphics.FromImage(texture)) g.Clear(Color.Lime);
                area.Texture = (Bitmap)texture.Clone();
                area.CreateControl();
                // Warm up the first paint: the trail fades in 145 ms, which a cold first draw can exceed.
                Paint(area).Dispose();
                for (int i = 0; i < 20; i++) Move(area, 20 + i * 12, 48);
                using (Bitmap b = Paint(area))
                {
                    Color c = b.GetPixel(20 + 19 * 12, 48);
                    Assert.True(c.G > c.R + 40, "expected the green texture at the newest sample, got " + c);
                }
            }
        }

        [Fact]
        public void IconPathsWithCurvesParse()
        {
            using (GraphicsPath path = SvgPath.Parse("M2 6Q2 4 4 4H9L12 7H20Q22 7 22 9V18Q22 20 20 20H4Q2 20 2 18ZM3 10H21"))
            {
                RectangleF bounds = path.GetBounds();
                Assert.InRange(bounds.Left, 1.9f, 2.1f);
                Assert.InRange(bounds.Right, 21.9f, 22.1f);
                Assert.InRange(bounds.Bottom, 19.9f, 20.1f);
            }
        }
    }
}
