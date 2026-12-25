using System;
using System.Linq;
using System.Drawing;
using System.IO;
using Xunit;

namespace WaveCursor.Tests
{
    // Ported from osu!wave tests/test.cjs ("system cursor retains hotspot, bottom-up pixel alpha mask…").
    public class CursorResourceTests
    {
        [Fact]
        public void KeepsHotspotBottomUpPixelsAndAlphaMask()
        {
            var pixels = new byte[33 * 33 * 4];
            Assert.Throws<InvalidDataException>(() => CursorResource.Build(pixels, 33, 0, 0));
            for (int i = 0; i < 12; i++) pixels[i] = 255; // three opaque pixels on the top row
            byte[] data = CursorResource.Build(pixels, 33, 12, 24);
            Assert.Equal(12, BitConverter.ToUInt16(data, 0));
            Assert.Equal(24, BitConverter.ToUInt16(data, 2));
            Assert.Equal(66, BitConverter.ToInt32(data, 12));
            Assert.Equal(255, data[44 + 32 * 33 * 4]);         // first source row is the last XOR row
            Assert.Equal(31, data[44 + pixels.Length + 32 * 8]); // AND bits set where alpha is 0
            Assert.Throws<ArgumentException>(() => CursorResource.Build(pixels, 33, 33, 0));
        }

        [Fact]
        public void SizeLimits()
        {
            Assert.Equal(67628, CursorResource.Build(Filled(128), 128, 64, 64).Length);
            Assert.Throws<ArgumentException>(() => CursorResource.Build(Filled(129), 129, 64, 64));
            Assert.Throws<ArgumentException>(() => CursorResource.Build(Filled(15), 15, 0, 0));
            Assert.Throws<ArgumentException>(() => CursorResource.Build(Filled(16), 17, 0, 0));
        }

        [Fact]
        public void HotspotRoundsLikeJavaScript()
        {
            Assert.Equal(2, CursorResource.Hotspot(30, 2.0 / 28));
            Assert.Equal(64, CursorResource.Hotspot(128, .5)); // 63.5 → 64, not banker's 64/63
            Assert.Equal(0, CursorResource.Hotspot(128, 0));
            Assert.Equal(127, CursorResource.Hotspot(128, 1));
        }

        static byte[] Filled(int n)
        {
            var b = new byte[n * n * 4];
            for (int i = 0; i < b.Length; i++) b[i] = 255;
            return b;
        }
    }

    public class HueTests
    {
        [Fact]
        public void ShiftsColourKeepsGreyAndAlpha()
        {
            Assert.Equal(System.Drawing.Color.FromArgb(0, 255, 0).ToArgb(), CursorRenderer.ShiftHue(System.Drawing.Color.FromArgb(255, 0, 0), 120).ToArgb());
            Assert.Equal(System.Drawing.Color.FromArgb(0, 0, 255).ToArgb(), CursorRenderer.ShiftHue(System.Drawing.Color.FromArgb(255, 0, 0), -120).ToArgb());
            var pixels = new Pixels(16, new byte[16 * 16 * 4]);
            for (int i = 0; i < pixels.Bgra.Length; i += 4) { pixels.Bgra[i] = 0; pixels.Bgra[i + 1] = 0; pixels.Bgra[i + 2] = 255; pixels.Bgra[i + 3] = 200; }
            pixels.Bgra[0] = pixels.Bgra[1] = pixels.Bgra[2] = 90; // grey pixel
            Pixels shifted = CursorRenderer.ShiftHue(pixels, 120);
            Assert.Equal(new byte[] { 90, 90, 90, 200 }, shifted.Bgra.Take(4).ToArray());
            Assert.Equal(new byte[] { 0, 255, 0, 200 }, shifted.Bgra.Skip(4).Take(4).ToArray());
            Assert.Same(pixels, CursorRenderer.ShiftHue(pixels, 0));
        }

        static CursorArt Solid(System.Drawing.Color c) { return BitmapArt.FromPng(TestImages.Png(32, 32, c)); }

        [Fact]
        public void LookChangesPixelsAndHotspot()
        {
            using (CursorArt art = Solid(System.Drawing.Color.FromArgb(255, 0, 0)))
            {
                Pixels grey = CursorRenderer.Render(art, 32, new Look { Saturation = -100 });
                Assert.Equal(grey.Bgra[16 * 32 * 4 + 16 * 4], grey.Bgra[16 * 32 * 4 + 16 * 4 + 2]); // no colour left
                Pixels white = CursorRenderer.Render(art, 32, new Look { Brightness = 100 });
                Assert.Equal(255, white.Bgra[16 * 32 * 4 + 16 * 4]);
                Pixels faded = CursorRenderer.Render(art, 32, new Look { Opacity = 50 });
                Assert.Equal(128, faded.Bgra[16 * 32 * 4 + 16 * 4 + 3]);
                // An outline pads the image: the corner stays clear, the edge just inside is the outline colour.
                Pixels outlined = CursorRenderer.Render(art, 32, new Look { Edge = Look.EdgeLight });
                Assert.Equal(0, outlined.Bgra[3]);
            }
            var look = new Look { Edge = Look.EdgeDark, Mirror = true };
            Assert.Equal(2, look.Pad(32));
            Assert.Equal(2 + 27, look.HotX(32, 0));   // the top-left tip moves to the right when mirrored
            Assert.Equal(2, look.HotY(32, 0));
            Assert.Equal(0, new Look().HotX(32, 0));
        }
    }

    // Ported from osu!wave tests/test.cjs ("Windows cursor session shares skin, hotspot and optional texture…").
    public class PayloadTests
    {
        static Pixels Square(int n) { var b = new byte[n * n * 4]; for (int i = 0; i < b.Length; i++) b[i] = 255; return new Pixels(n, b); }

        [Fact]
        public void DefaultsShareTheArrowAndUseDots()
        {
            var payload = new CursorPayload { Image = Square(128), X = 55, Y = 67 };
            string[] lines = payload.Serialize(4242).Split('\n');
            Assert.Equal("4242", lines[0]);
            Assert.Equal(lines[1], lines[2]);
            Assert.Equal("dot", lines[3]);
            Assert.Equal("plain", lines[4]);
            // length (ms), width, opacity (%), fade, style, hue, rainbow, click effect, click colour (-1: the trail's),
            // click size (%), click length (ms), click opacity (%), buttons, pressed size (0: off), trail colour (-1: from the hue)
            Assert.Equal("145 100 100 2 0 0 0 0 -1 100 350 100 0 0 -1", lines[5]);
            Assert.Equal("two", lines[6]);     // arrow and link only
            Assert.Equal("0", lines[7]);       // a still cursor
            Assert.Equal("0", lines[8]);       // that doesn't spin
            Assert.Equal("", lines[9]);
            Assert.Equal(10, lines.Length);
        }

        [Fact]
        public void HandTailAndTrail()
        {
            var payload = new CursorPayload { Image = Square(128), X = 55, Y = 67, Hand = Square(26), Tail = new byte[64 * 64 * 4], Trail = true };
            string[] lines = payload.Serialize(1).Split('\n');
            Assert.Equal(13, BitConverter.ToUInt16(Convert.FromBase64String(lines[2]), 0));
            Assert.Equal(64 * 64 * 4, Convert.FromBase64String(lines[3]).Length);
            Assert.Equal("trail", lines[4]);
        }

        [Fact]
        public void RejectsWrongShapes()
        {
            Assert.Throws<ArgumentException>(() => new CursorPayload { Image = Square(128), Tail = new byte[65 * 65 * 4] }.Serialize(1));
            Assert.Throws<ArgumentException>(() => new CursorPayload { Image = Square(128), Hand = Square(33) }.Serialize(1));
            Assert.Throws<ArgumentException>(() => new Pixels(128, new byte[16 * 16 * 4]));
            Assert.Throws<ArgumentException>(() => new CursorPayload().Serialize(1));
            Assert.Throws<ArgumentException>(() => new CursorPayload { Image = Square(128), Tune = new TrailTune { Life = 49 } }.Serialize(1));
            Assert.Throws<ArgumentException>(() => new CursorPayload { Image = Square(128), Tune = new TrailTune { Life = 601 } }.Serialize(1));
            Assert.Throws<ArgumentException>(() => new CursorPayload { Image = Square(128), Tune = new TrailTune { Width = 24 } }.Serialize(1));
            Assert.Throws<ArgumentException>(() => new CursorPayload { Image = Square(128), Tune = new TrailTune { Width = 301 } }.Serialize(1));
            Assert.Throws<ArgumentException>(() => new CursorPayload { Image = Square(128), Tune = new TrailTune { Opacity = 5 } }.Serialize(1));
            Assert.Throws<ArgumentException>(() => new CursorPayload { Image = Square(128), Tune = new TrailTune { Click = 5 } }.Serialize(1));
            Assert.Throws<ArgumentException>(() => new CursorPayload { Image = Square(128), Roles = "some" }.Serialize(1));
            Assert.Throws<ArgumentException>(() => new CursorPayload { Image = Square(128), Cycle = 500 }.Serialize(1));
        }

        [Fact]
        public void AllPointersGoesInThePayload()
        {
            CursorShape shape = CursorShape.Default();
            shape.AllPointers = true;
            Assert.Equal("all", shape.ToPayload().Serialize(1).Split('\n')[6]);
            shape.KeepText = true;
            Assert.Equal("most", shape.ToPayload().Serialize(1).Split('\n')[6]); // every pointer but the text one
        }

        [Fact]
        public void OtherRolesAreDistinctWindowsPointers()
        {
            int[] roles = CursorSession.OtherRoles;
            Assert.Equal(roles.Length, new System.Collections.Generic.HashSet<int>(roles).Count);
            Assert.DoesNotContain(32512, roles); // arrow and hand are handled separately
            Assert.DoesNotContain(32649, roles);
            Assert.Contains(32513, roles);       // I-beam (typing)
            Assert.Contains(32514, roles);       // busy
            Assert.Contains(32650, roles);       // working in background
        }

        [Fact]
        public void TrailOptionsGoInThePayload()
        {
            CursorShape shape = CursorShape.Default();
            shape.TrailLength = 300;
            shape.TrailWidth = 250;
            shape.TrailOpacity = 150;
            shape.TrailFade = 3;
            shape.TrailStyle = TrailTune.StyleRibbon;
            shape.Click = TrailTune.ClickRing;
            shape.Hue = 40;
            shape.ClickColour = CursorShape.ClickCustom;
            shape.ClickRgb = 0x123456;
            Assert.Equal("300 250 150 3 2 40 0 1 1193046 100 350 100 0 0 " + shape.CursorColour(), shape.ToPayload().Serialize(1).Split('\n')[5]); // trail matches the cursor's colour
            shape.TrailColour = CursorShape.ColourCustom;
            shape.TrailHue = -90;
            Assert.Equal("300 250 150 3 2 -90 0 1 1193046 100 350 100 0 0 -1", shape.ToPayload().Serialize(1).Split('\n')[5]);
            shape.TrailColour = CursorShape.ColourRainbow;
            Assert.Equal("300 250 150 3 2 40 1 1 1193046 100 350 100 0 0 -1", shape.ToPayload().Serialize(1).Split('\n')[5]);
            shape.Click = TrailTune.ClickBurst; shape.ClickSize = 200; shape.ClickLength = 600; shape.ClickOpacity = 40;
            shape.Buttons = TrailTune.ButtonsPrimary; shape.ShrinkSize = 70;
            Assert.Equal("300 250 150 3 2 40 1 3 1193046 200 600 40 1 0 -1", shape.ToPayload().Serialize(1).Split('\n')[5]); // shrinking is off
            shape.Shrink = true;
            Assert.Equal("300 250 150 3 2 40 1 3 1193046 200 600 40 1 70 -1", shape.ToPayload().Serialize(1).Split('\n')[5]);
            shape.ShrinkSize = 96;
            Assert.False(shape.IsValid());
        }

        [Fact]
        public void ClickColourMatchesTheCursorTheTrailOrAPick()
        {
            CursorShape shape = CursorShape.Default();
            shape.Click = TrailTune.ClickRing;
            // The built-in cursor is white in the middle with a pink ring: the pink is its colour.
            System.Drawing.Color arrow = System.Drawing.Color.FromArgb(shape.Tune().ClickRgb);
            Assert.True(arrow.R > 200 && arrow.G < 160 && arrow.B > 120, arrow.ToString());
            // Recolouring the cursor recolours the match.
            shape.Hue = 180;
            System.Drawing.Color turned = System.Drawing.Color.FromArgb(shape.Tune().ClickRgb);
            Assert.True(turned.G > turned.R && turned.B > turned.R, turned.ToString());
            shape.ClickColour = CursorShape.ClickMatchTrail;
            Assert.Equal(-1, shape.Tune().ClickRgb);
            shape.ClickColour = CursorShape.ClickCustom;
            shape.ClickRgb = 0x00FF00;
            Assert.Equal(0x00FF00, shape.Tune().ClickRgb);
            Assert.True(shape.IsValid());
            shape.ClickRgb = 0x1000000;
            Assert.False(shape.IsValid());
        }

        [Fact]
        public void AMatchingTrailUsesTheCursorsColour()
        {
            CursorShape shape = CursorShape.Default();
            shape.TrailStyle = TrailTune.StyleRibbon;
            shape.Hue = 180;
            Assert.Equal(shape.CursorColour(), shape.Tune().TrailRgb);
            Assert.NotEqual(CursorShape.DefaultClickRgb, shape.Tune().TrailRgb);
            shape.TrailColour = CursorShape.ColourCustom;
            Assert.Equal(-1, shape.Tune().TrailRgb);
            shape.TrailColour = CursorShape.ColourRainbow;
            Assert.Equal(-1, shape.Tune().TrailRgb);
        }

        [Fact]
        public void MainColourPicksTheColourOrTheBiggerTone()
        {
            using (CursorArt red = BitmapArt.FromPng(TestImages.Png(32, 32, System.Drawing.Color.FromArgb(220, 30, 30))))
                Assert.Equal(System.Drawing.Color.FromArgb(220, 30, 30).ToArgb(), CursorRenderer.MainColour(CursorRenderer.Render(red, 32)).ToArgb());
            // No colour at all: white wins over a thinner black part.
            var pixels = new Pixels(16, new byte[16 * 16 * 4]);
            for (int i = 0; i < pixels.Bgra.Length; i += 4)
            {
                byte v = i < 16 * 4 * 4 ? (byte)0 : (byte)255; // top four rows black, the rest white
                pixels.Bgra[i] = pixels.Bgra[i + 1] = pixels.Bgra[i + 2] = v; pixels.Bgra[i + 3] = 255;
            }
            Assert.Equal(System.Drawing.Color.White.ToArgb(), CursorRenderer.MainColour(pixels).ToArgb());
        }

        [Fact]
        public void CentreFindsTheMiddleOfWhatIsDrawn()
        {
            // A solid square drawn off the middle of a 128 px image, with a faint glow further right.
            var bitmap = new System.Drawing.Bitmap(128, 128);
            using (var g = System.Drawing.Graphics.FromImage(bitmap))
            {
                g.Clear(System.Drawing.Color.Transparent);
                using (var glow = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(60, 255, 255, 0)))
                    g.FillRectangle(glow, 70, 30, 50, 40);
                using (var solid = new System.Drawing.SolidBrush(System.Drawing.Color.Yellow))
                    g.FillRectangle(solid, 20, 30, 40, 40);
            }
            byte[] png;
            using (var stream = new System.IO.MemoryStream()) { bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png); png = stream.ToArray(); }
            var skin = new SkinData { Name = "off centre", Base = new SkinPart { Png = png, Scale = 1 }, Centered = true };
            CursorShape shape = CursorShape.FromSkin(skin, CursorShape.Default());
            Assert.False(shape.Corner);
            Assert.Equal(39.5 / 127, shape.X, 3);   // the square's middle, not 0.5, and the glow doesn't pull it right
            Assert.Equal(49.5 / 127, shape.Y, 3);
            Assert.True(shape.IsCentred());
            shape.X = shape.Y = .5;
            Assert.False(shape.IsCentred());        // the old "middle of the image" point no longer counts as centred
            shape.Centre();
            shape.Size = 64;
            Assert.Equal(20, shape.ToPayload().X);  // round(63 × 39.5 / 127): the hotspot lands on the square's middle
        }

        [Fact]
        public void TuneLineRoundTripsAndRejectsJunk()
        {
            var tune = new TrailTune { Life = 300, Width = 50, Opacity = 200, Fade = 1, Style = 1, Hue = -180, Rainbow = true, Click = 4, ClickRgb = 0xABCDEF,
                ClickSize = 250, ClickLength = 150, ClickOpacity = 10, Buttons = 2, Shrink = 50, TrailRgb = 0xFEDCBA };
            TrailTune back = TrailTune.Parse(tune.ToString());
            Assert.Equal(tune.ToString(), back.ToString());
            Assert.Throws<ArgumentException>(() => TrailTune.Parse("145 100"));
            Assert.Throws<ArgumentException>(() => TrailTune.Parse("145 100 100 2 0 0 0 0 -1"));       // the old nine-number line
            Assert.Throws<ArgumentException>(() => TrailTune.Parse("145 100 100 2 0 0 2 0 -1 100 350 100 0 0 -1"));
            Assert.Throws<ArgumentException>(() => TrailTune.Parse("145 100 100 2 0 181 0 0 -1 100 350 100 0 0 -1"));
            Assert.Throws<ArgumentException>(() => TrailTune.Parse("145 100 100 2 0 0 0 1 16777216 100 350 100 0 0 -1"));
            Assert.Throws<ArgumentException>(() => TrailTune.Parse("145 100 100 2 0 0 0 1 -2 100 350 100 0 0 -1"));
            Assert.Throws<ArgumentException>(() => TrailTune.Parse("145 100 100 2 0 0 0 5 -1 100 350 100 0 0 -1"));  // no such effect
            Assert.Throws<ArgumentException>(() => TrailTune.Parse("145 100 100 2 0 0 0 1 -1 49 350 100 0 0 -1"));
            Assert.Throws<ArgumentException>(() => TrailTune.Parse("145 100 100 2 0 0 0 1 -1 100 1001 100 0 0 -1"));
            Assert.Throws<ArgumentException>(() => TrailTune.Parse("145 100 100 2 0 0 0 1 -1 100 350 101 0 0 -1"));
            Assert.Throws<ArgumentException>(() => TrailTune.Parse("145 100 100 2 0 0 0 1 -1 100 350 100 3 0 -1"));
            Assert.Throws<ArgumentException>(() => TrailTune.Parse("145 100 100 2 0 0 0 1 -1 100 350 100 0 40 -1")); // too small to shrink to
            Assert.Throws<ArgumentException>(() => TrailTune.Parse("145 100 100 2 0 0 0 1 -1 100 350 100 0 100 -1"));
            Assert.Throws<ArgumentException>(() => TrailTune.Parse("145 100 100 2 0 0 0 1 -1 100 350 100 0 0"));     // the old fourteen-number line
            Assert.Throws<ArgumentException>(() => TrailTune.Parse("145 100 100 2 0 0 0 1 -1 100 350 100 0 0 16777216"));
            Assert.Throws<ArgumentException>(() => TrailTune.Parse(null));
        }

        [Fact]
        public void ShrunkCursorKeepsItsSizeAndClickPoint()
        {
            byte[] blob = CursorResource.Build(Square(64), 10, 20);
            byte[] small = CursorResource.Shrunk(blob, 50);
            Assert.Equal(blob.Length, small.Length);
            Assert.Equal(10, BitConverter.ToUInt16(small, 0));
            Assert.Equal(20, BitConverter.ToUInt16(small, 2));
            // Rows are bottom-up: alpha at (x, y) is at 44 + 4 × (64 × (63 − y) + x) + 3.
            Func<byte[], int, int, byte> alpha = (d, x, y) => d[44 + 4 * (64 * (63 - y) + x) + 3];
            Assert.Equal(255, alpha(small, 10, 20));   // the click point is still covered
            // Halved around (10.5, 20.5), the 64 px square now spans about x 5..37, y 10..42.
            Assert.Equal(255, alpha(small, 30, 35));
            Assert.Equal(0, alpha(small, 40, 45));
            Assert.Equal(0, alpha(small, 2, 2));
            Assert.Equal(255, alpha(blob, 40, 45));
        }

        [Fact]
        public void ShrinkEasesInAndOut()
        {
            Assert.Equal(0, CursorSession.EaseInOut(0), 9);
            Assert.Equal(.5, CursorSession.EaseInOut(.5), 9);
            Assert.Equal(1, CursorSession.EaseInOut(1), 9);
            Assert.True(CursorSession.EaseInOut(.1) < .1);   // slow start
            Assert.True(CursorSession.EaseInOut(.9) > .9);   // slow finish
        }

        [Fact]
        public void ColourCycleIsAValidAnimatedCursor()
        {
            byte[] blob = CursorResource.Build(Square(32), 3, 4);
            byte[] ani = new Motion(2400, 0, 32, 2).Animated(blob);
            Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(ani, 0, 4));
            Assert.Equal(ani.Length - 8, BitConverter.ToInt32(ani, 4));
            Assert.Equal("ACON", System.Text.Encoding.ASCII.GetString(ani, 8, 4));
            Assert.Equal(24, BitConverter.ToInt32(ani, 24));   // frames
            Assert.Equal(6, BitConverter.ToInt32(ani, 48));    // 2.4 s / 24 frames = 100 ms = 6 jiffies
            // The first frame is a .cur with the blob's hotspot.
            int first = Motion.OrderAt + 4 * 24 + 12;
            Assert.Equal("icon", System.Text.Encoding.ASCII.GetString(ani, first, 4));
            Assert.Equal(2, BitConverter.ToInt16(ani, first + 8 + 2));
            Assert.Equal(3, BitConverter.ToUInt16(ani, first + 8 + 10));
            Assert.Equal(4, BitConverter.ToUInt16(ani, first + 8 + 12));
        }

        [Fact]
        public void DefaultShapeIsTheBuiltinCursorWithItsTrail()
        {
            CursorPayload payload = CursorShape.Default().ToPayload();
            Assert.Equal(CursorShape.DefaultSize, payload.Image.Size);
            Assert.Equal(20, payload.X); // the middle
            Assert.Equal(20, payload.Y);
            Assert.Null(payload.Hand);   // links use the same cursor
            Assert.Equal(64 * 64 * 4, payload.Tail.Length);
            Assert.True(CursorShape.Default().IsCentred());
        }
    }

    public class RendererTests
    {
        static Color At(Pixels p, int x, int y)
        {
            int i = (y * p.Size + x) * 4;
            return Color.FromArgb(p.Bgra[i + 3], p.Bgra[i + 2], p.Bgra[i + 1], p.Bgra[i]);
        }

        [Fact]
        public void MiddleScalesByBaseOverMiddleScale()
        {
            using (var b = BitmapArt.FromPng(TestImages.Png(64, 64, Color.Blue)))
            using (var m = BitmapArt.FromPng(TestImages.Png(32, 32, Color.Red)))
            {
                // base @2x, middle @1x: middle drawn at ratio × 2, covering the whole cursor
                Pixels doubled = CursorRenderer.Render(b, 128, m, 2);
                Assert.Equal(Color.Red.ToArgb(), At(doubled, 4, 4).ToArgb());
                Pixels same = CursorRenderer.Render(b, 128, m, 1);
                Assert.Equal(Color.Blue.ToArgb(), At(same, 4, 4).ToArgb());
                Assert.Equal(Color.Red.ToArgb(), At(same, 64, 64).ToArgb());
            }
        }

        [Fact]
        public void KeepsAspectAndCentres()
        {
            using (var art = BitmapArt.FromPng(TestImages.Png(64, 32, Color.Blue)))
            {
                Pixels p = CursorRenderer.Render(art, 64);
                Assert.Equal(0, At(p, 32, 4).A);
                Assert.Equal(255, At(p, 32, 32).A);
            }
        }

        [Fact]
        public void RejectsInvisibleImages()
        {
            using (var art = BitmapArt.FromPng(TestImages.Png(64, 64, Color.FromArgb(30, 255, 255, 255))))
                Assert.Throws<InvalidDataException>(() => CursorRenderer.Render(art, 64));
        }

        [Fact]
        public void SkinVisibleAt128ButEmptyAt16IsRejected()
        {
            // Three tiny opaque specks on a large canvas survive 128 px but fade below alpha 40 at 16 px.
            using (var bitmap = new Bitmap(1024, 1024))
            {
                using (Graphics g = Graphics.FromImage(bitmap))
                {
                    g.Clear(Color.Transparent);
                    g.FillRectangle(Brushes.White, 100, 100, 16, 16);
                    g.FillRectangle(Brushes.White, 500, 500, 16, 16);
                    g.FillRectangle(Brushes.White, 900, 900, 16, 16);
                }
                byte[] png;
                using (var s = new MemoryStream()) { bitmap.Save(s, System.Drawing.Imaging.ImageFormat.Png); png = s.ToArray(); }
                using (var art = BitmapArt.FromPng(png)) CursorRenderer.Render(art, 128);
                var skin = new SkinData { Name = "specks", Base = new SkinPart { Png = png, Scale = 1 }, Centered = true };
                Assert.ThrowsAny<Exception>(() => CursorShape.FromSkin(skin, CursorShape.Default()));
            }
        }

        [Fact]
        public void TailIsPremultiplied()
        {
            using (var art = BitmapArt.FromPng(TestImages.Png(64, 64, Color.FromArgb(128, 255, 255, 255))))
            {
                byte[] tail = CursorRenderer.RenderTail(art);
                int i = (32 * 64 + 32) * 4;
                Assert.InRange(tail[i + 3], 126, 130);
                Assert.InRange(tail[i], 124, 132); // 255 × 128/255, not 255
            }
        }

        [Fact]
        public void BuiltinArtRendersAtEverySize()
        {
            for (int n = 16; n <= 128; n += 7)
                foreach (BuiltinArt art in new[] { BuiltinArt.Cursor(), BuiltinArt.Trail(), BuiltinArt.Icon() })
                    Assert.Equal(n, CursorRenderer.Render(art, n).Size);
        }
    }
}
