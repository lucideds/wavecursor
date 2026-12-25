using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace WaveCursor.Tests
{
    public class CursorFileTests
    {
        static readonly string Image = Convert.ToBase64String(TestImages.Png(128, 128, Color.Red, new Rectangle(20, 20, 60, 60)));
        static readonly string Tail = Convert.ToBase64String(TestImages.Png(64, 64, Color.Blue));

        static SavedCursor Sample()
        {
            return new SavedCursor
            {
                Name = "big \"pink\" ★",
                Cursor = new CursorShape
                {
                    Name = "My Skin", Image = Image, Tail = Tail, Size = 90, X = .25, Y = .75, Corner = false, AllPointers = true, KeepText = true,
                    Hue = -90, Saturation = 20, Brightness = 10, Opacity = 80, Edge = 1, Mirror = true, Cycle = 5,
                    Trail = true, TrailLength = 400, TrailWidth = 200, TrailOpacity = 50, TrailFade = 1, TrailStyle = 2, TrailColour = 1, TrailHue = 30,
                    Click = 1, ClickColour = 2, ClickRgb = 0x123456, ClickSize = 150, ClickLength = 500, ClickOpacity = 50, Buttons = 1,
                    Shrink = true, ShrinkSize = 60, Spin = 7, Grow = true, GrowSize = 110,
                },
            };
        }

        static string Json(SavedCursor item) { return Encoding.UTF8.GetString(CursorFile.Serialize(item)); }
        static SavedCursor Parse(string json) { return CursorFile.Parse(Encoding.UTF8.GetBytes(json)); }
        static string Rejected(string json) { return Assert.Throws<CursorFileException>(() => Parse(json)).Message; }

        [Fact]
        public void RoundTripKeepsLookTrailAndEffects()
        {
            string path = Path.Combine(Path.GetTempPath(), "wavecursor-" + Guid.NewGuid().ToString("N") + CursorFile.Extension);
            try
            {
                SavedCursor item = Sample();
                CursorFile.Write(path, item);
                SavedCursor read = CursorFile.Read(path);
                Assert.Equal(item.Name, read.Name);
                // Every field, including ones added later.
                foreach (var field in typeof(CursorShape).GetFields().Where(f => !f.IsStatic))
                    Assert.Equal(field.GetValue(item.Cursor), field.GetValue(read.Cursor));
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public void TheBuiltInCursorIsExportedWithItsImages()
        {
            // Older versions drew an arrow for a cursor without an image.
            CursorShape read = Parse(Json(new SavedCursor { Name = "plain", Cursor = CursorShape.Default() })).Cursor;
            Assert.Equal(128, CursorShape.PngSize(read.Image));
            Assert.Equal(64, CursorShape.PngSize(read.Tail));
            Assert.Equal(.5, read.X);
        }

        [Fact]
        public void TheOldBuiltInArrowBecomesTheRoundCursor()
        {
            const string file = "{\"format\":\"wavecursor\",\"version\":1,\"name\":\"a\",\"cursor\":{\"size\":30,\"x\":X,\"y\":0.066666666666666666,\"corner\":true,\"hue\":60}}";
            CursorShape read = Parse(file.Replace("X", "0.071428571428571425")).Cursor;
            Assert.False(read.Corner);
            Assert.Equal(.5, read.X);
            Assert.Equal(.5, read.Y);
            Assert.Equal(40, read.Size);
            Assert.Equal(60, read.Hue);
            // A click point the user moved stays where it is.
            Assert.Equal(30, Parse(file.Replace("X", "0.4")).Cursor.Size);
        }

        [Fact]
        public void VersionOneFilesStayReadable()
        {
            // Written out by hand: this must keep loading whatever later versions add.
            SavedCursor item = Parse("{\"format\":\"wavecursor\",\"version\":1,\"name\":\"mine\",\"cursor\":{\"size\":48,\"x\":0,\"y\":0,\"hue\":60},\"later\":[1,{\"a\":2}]}");
            Assert.Equal("mine", item.Name);
            Assert.Equal(48, item.Cursor.Size);
            Assert.Equal(60, item.Cursor.Hue);
            Assert.Equal(100, item.Cursor.Opacity); // missing options get their defaults
        }

        [Fact]
        public void NewerVersionsAreNamedAsSuchEvenIfTheirContentsChanged()
        {
            Assert.Contains("newer version", Rejected("{\"format\":\"wavecursor\",\"version\":2,\"name\":{\"en\":\"x\"},\"cursor\":[1,2]}"));
        }

        [Theory]
        [InlineData("")]
        [InlineData("null")]
        [InlineData("[]")]
        [InlineData("{not json")]
        [InlineData("{\"version\":1,\"name\":\"a\",\"cursor\":{}}")]
        [InlineData("{\"format\":\"other\",\"version\":1,\"name\":\"a\",\"cursor\":{}}")]
        [InlineData("{\"format\":\"wavecursor\",\"name\":\"a\",\"cursor\":{}}")]
        [InlineData("{\"format\":\"wavecursor\",\"version\":0,\"name\":\"a\",\"cursor\":{}}")]
        [InlineData("{\"format\":\"wavecursor\",\"version\":1,\"name\":\"a\"}")]
        [InlineData("{\"format\":\"wavecursor\",\"version\":1,\"cursor\":{}}")]
        [InlineData("{\"format\":\"wavecursor\",\"version\":1,\"name\":\"\\n \",\"cursor\":{}}")]
        [InlineData("{\"format\":\"wavecursor\",\"version\":1,\"name\":\"a\",\"cursor\":{\"size\":999}}")]
        [InlineData("{\"format\":\"wavecursor\",\"version\":1,\"name\":\"a\",\"cursor\":{\"size\":\"big\"}}")]
        [InlineData("{\"format\":\"wavecursor\",\"version\":1,\"name\":\"a\",\"cursor\":{\"image\":\"C:\\\\x.png\"}}")]
        public void BadFilesAreRejected(string json) { Assert.Contains("isn't a wave cursor file", Rejected(json)); }

        [Fact]
        public void DamagedInvisibleAndWrongSizeImagesAreRejected()
        {
            byte[] damaged = Convert.FromBase64String(Image);
            for (int i = 33; i < damaged.Length; i++) damaged[i] = 0; // the header alone would pass IsValid
            string good = Json(Sample()), image = Image.Replace("/", "\\/");
            Assert.Contains(image, good);
            foreach (byte[] bad in new[] { damaged, TestImages.Png(128, 128, Color.Transparent), TestImages.Png(64, 64, Color.Red) })
                Rejected(good.Replace(image, Convert.ToBase64String(bad)));
        }

        [Fact]
        public void DeepNestingAndLargeFilesAreRejected()
        {
            Rejected("{\"format\":\"wavecursor\",\"version\":1,\"name\":\"a\",\"cursor\":{},\"x\":" + new string('[', 5000) + new string(']', 5000) + "}");
            string path = Path.GetTempFileName();
            try
            {
                File.WriteAllText(path, Json(Sample()) + new string(' ', CursorFile.MaxFile));
                Assert.Throws<CursorFileException>(() => CursorFile.Read(path));
            }
            finally { File.Delete(path); }
            Assert.Throws<CursorFileException>(() => CursorFile.Read(path)); // gone
        }

        [Fact]
        public void TwoImagesOfTheLargestAllowedSizeFit()
        {
            Assert.True(2 * 130000 + 4096 < CursorFile.MaxFile);
        }

        [Fact]
        public void ControlCharactersLeaveTheName()
        {
            Assert.Equal("a b", Parse("{\"format\":\"wavecursor\",\"version\":1,\"name\":\"a\\nb\\t\",\"cursor\":{}}").Name);
        }

        [Fact]
        public void InvalidCursorsAreNotExported()
        {
            SavedCursor item = Sample();
            item.Cursor.Size = 999;
            Assert.Throws<CursorFileException>(() => CursorFile.Serialize(item));
        }

        [Fact]
        public void SuggestedFileNames()
        {
            Assert.Equal("a_b_c.wavecursor", CursorFile.FileName("a/b:c"));
            Assert.Equal("cursor.wavecursor", CursorFile.FileName("..."));
        }

        [Fact]
        public void ImportedNamesNeverReplaceASavedCursor()
        {
            var settings = new AppSettings();
            Assert.Equal("Pink", settings.FreeName("Pink"));
            settings.Saved.Add(new SavedCursor { Name = "pink" });
            Assert.Equal("Pink (2)", settings.FreeName("Pink"));
            settings.Saved.Add(new SavedCursor { Name = "Pink (2)" });
            Assert.Equal("Pink (3)", settings.FreeName("Pink"));
            string longest = new string('x', SavedCursor.MaxName);
            settings.Saved.Add(new SavedCursor { Name = longest });
            Assert.Equal(new string('x', 56) + " (2)", settings.FreeName(longest));
        }
    }
}
