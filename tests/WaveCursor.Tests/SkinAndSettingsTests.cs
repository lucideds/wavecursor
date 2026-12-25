using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace WaveCursor.Tests
{
    public class SkinCatalogueTests : IDisposable
    {
        readonly string temp = Path.Combine(Path.GetTempPath(), "wavecursor-tests-" + Guid.NewGuid().ToString("N"));
        public SkinCatalogueTests() { Directory.CreateDirectory(temp); }
        public void Dispose() { try { Directory.Delete(temp, true); } catch { } }

        static readonly byte[] Small = TestImages.Png(32, 32, Color.Red);
        static readonly byte[] Big = TestImages.Png(64, 64, Color.Blue);

        [Fact]
        public void OskPrefers2xAndReadsCursorCentre()
        {
            using (var zip = TestImages.Zip(("cursor.png", Small), ("cursor@2x.png", Big), ("skin.ini", Encoding.UTF8.GetBytes("[General]\r\n  cursorcentre : 0\r\n"))))
            {
                SkinData skin = SkinCatalogue.ReadOsk(zip, "a.osk");
                Assert.Equal(64, TestImages.Width(skin.Base.Png));
                Assert.Equal(2, skin.Base.Scale);
                Assert.False(skin.Centered);
            }
            using (var zip = TestImages.Zip(("cursor.png", Small), ("skin.ini", Encoding.UTF8.GetBytes("CursorCentre: 1"))))
                Assert.True(SkinCatalogue.ReadOsk(zip, "a.osk").Centered);
        }

        [Fact]
        public void OskInNestedFolderWithMiddleAndTrail()
        {
            using (var zip = TestImages.Zip(("My Skin/cursor.png", Small), ("My Skin/cursormiddle@2x.png", Big), ("My Skin/cursortrail.png", Small)))
            {
                SkinData skin = SkinCatalogue.ReadOsk(zip, "a.osk");
                Assert.Equal(2, skin.Middle.Scale);
                Assert.NotNull(skin.Trail);
            }
        }

        [Fact]
        public void RootCursorWinsOverNested()
        {
            using (var zip = TestImages.Zip(("x/cursor.png", Small), ("cursor.png", Big)))
                Assert.Equal(64, TestImages.Width(SkinCatalogue.ReadOsk(zip, "a.osk").Base.Png));
        }

        [Fact]
        public void IgnoresEntriesOutsideWhitelist()
        {
            using (var zip = TestImages.Zip(("a/b/cursor.png", Small), ("cursor.jpg", Small), ("a/b/c/cursor@2x.png", Small), ("hitcircle.png", Small)))
                Assert.Throws<InvalidDataException>(() => SkinCatalogue.ReadOsk(zip, "a.osk"));
        }

        [Fact]
        public void SkipsOversizeEntry()
        {
            var noise = new byte[SkinCatalogue.MaxPng + 8192];
            new Random(1).NextBytes(noise);
            Array.Copy(Big, noise, Big.Length);
            using (var zip = TestImages.Zip(("cursor@2x.png", noise), ("cursor.png", Small)))
                Assert.Equal(32, TestImages.Width(SkinCatalogue.ReadOsk(zip, "a.osk").Base.Png));
        }

        [Fact]
        public void ZipBombCapStopsInflating()
        {
            using (var stream = new MemoryStream(new byte[1000]))
                Assert.Throws<InvalidDataException>(() => SkinCatalogue.ReadCapped(stream, 999));
            using (var stream = new MemoryStream(new byte[1000]))
                Assert.Equal(1000, SkinCatalogue.ReadCapped(stream, 1000).Length);
        }

        [Fact]
        public void PngChecks()
        {
            SkinCatalogue.CheckPng(TestImages.Png(1024, 1, Color.Red));
            Assert.Throws<InvalidDataException>(() => SkinCatalogue.CheckPng(TestImages.Png(1025, 1, Color.Red)));
            Assert.Throws<InvalidDataException>(() => SkinCatalogue.CheckPng(Encoding.ASCII.GetBytes("GIF89a this is not a png at all....")));
        }

        [Fact]
        public void StableFoldersSongsAndSiblings()
        {
            string skins = Path.Combine(temp, "osu!", "Skins");
            string one = Directory.CreateDirectory(Path.Combine(skins, "beta")).FullName;
            string two = Directory.CreateDirectory(Path.Combine(skins, "Alpha")).FullName;
            Directory.CreateDirectory(Path.Combine(skins, "no cursor"));
            Directory.CreateDirectory(Path.Combine(temp, "osu!", "Songs"));
            File.WriteAllBytes(Path.Combine(one, "cursor.png"), Small);
            File.WriteAllBytes(Path.Combine(one, "cursor@2x.png"), Big);
            File.WriteAllBytes(Path.Combine(one, "cursortrail.png"), Small);
            File.WriteAllText(Path.Combine(one, "skin.ini"), "CursorCentre: 0");
            File.WriteAllBytes(Path.Combine(two, "cursor.png"), Small);

            var found = SkinCatalogue.Installed(new[] { Path.Combine(temp, "osu!", "Songs"), Path.Combine(temp, "osu!") });
            Assert.Equal(new[] { "Alpha", "beta" }, found.Select(f => f.Name).ToArray());
            Assert.EndsWith("cursor@2x.png", found[1].CursorPath);
            Assert.Equal("stable · beta", found[1].Label);

            SkinData skin = SkinCatalogue.Read(found[1].CursorPath);
            Assert.Equal("beta", skin.Name);
            Assert.False(skin.Centered);
            Assert.NotNull(skin.Trail);

            string loose = Path.Combine(temp, "arrow.png");
            File.WriteAllBytes(loose, Small);
            SkinData single = SkinCatalogue.Read(loose);
            Assert.Equal("arrow.png", single.Name);
            Assert.True(single.Centered);
            Assert.Null(single.Trail);
        }

        [Fact]
        public void SkipsJunctionedSkinFolders()
        {
            string skins = Directory.CreateDirectory(Path.Combine(temp, "root", "Skins")).FullName;
            string real = Directory.CreateDirectory(Path.Combine(temp, "elsewhere")).FullName;
            File.WriteAllBytes(Path.Combine(real, "cursor.png"), Small);
            var mk = Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + Path.Combine(skins, "linked") + "\" \"" + real + "\"")
                { CreateNoWindow = true, UseShellExecute = false });
            mk.WaitForExit();
            Assert.Equal(0, mk.ExitCode);
            Assert.Empty(SkinCatalogue.Installed(new[] { Path.Combine(temp, "root") }));
        }

        [Fact]
        public void FileAssociationCommand()
        {
            Assert.Equal(@"C:\Games\osu!\osu!.exe", SkinCatalogue.ExeFromCommand("\"C:\\Games\\osu!\\osu!.exe\" \"%1\""));
            Assert.Equal(@"C:\osu\osu!.exe", SkinCatalogue.ExeFromCommand(@"C:\osu\osu!.exe %1"));
            Assert.Null(SkinCatalogue.ExeFromCommand(""));
            Assert.Null(SkinCatalogue.ExeFromCommand("\"C:\\x\\notexe.bat\" %1"));
        }

        [Fact]
        public void GalleryPicturesComeOnlyFromTheListOnThePage()
        {
            string good = Path.Combine(temp, "cursor.png"), bad = Path.Combine(temp, "bad.png");
            File.WriteAllBytes(good, Small);
            File.WriteAllText(bad, "not a png");
            var skins = new[] { new SkinEntry { Name = "a", CursorPath = good }, new SkinEntry { Name = "b", CursorPath = bad } }.ToList();
            var saved = new[] { CursorShape.Default() }.ToList();
            Func<string, Func<byte[]>> at = path => WebSettingsForm.ThumbnailSource(path, 7, skins, 8, saved);
            Assert.Equal(96, TestImages.Width(at("thumb/skin/7/0")()));
            Assert.Null(at("thumb/skin/7/1")()); // can't be read: the page shows a dimmed tile
            Assert.Equal(96, TestImages.Width(at("thumb/saved/8/0")()));
            foreach (string path in new[] { "thumb/skin/6/0", "thumb/skin/8/0", "thumb/skin/7/2", "thumb/skin/7/-1", "thumb/saved/7/0", "thumb/saved/8/1",
                "thumb/skin/7", "thumb/skin/7/0/x", "thumb/other/7/0", "thumb/skin/x/y" })
                Assert.Null(at(path));
        }

        [Fact]
        public void FromSkinBuilds128ImageAnd64Tail()
        {
            var skin = new SkinData { Name = "s", Base = new SkinPart { Png = Big, Scale = 2 }, Trail = new SkinPart { Png = Small, Scale = 1 }, Centered = false };
            CursorShape shape = CursorShape.FromSkin(skin, CursorShape.Default());
            Assert.Equal(128, CursorShape.PngSize(shape.Image));
            Assert.Equal(64, CursorShape.PngSize(shape.Tail));
            Assert.True(shape.Corner);
            Assert.Equal(0, shape.X);
            Assert.True(shape.IsValid());
            Assert.Equal(16384, shape.ToPayload().Tail.Length);
        }
    }

    public class SettingsTests
    {
        [Fact]
        public void CorruptOrOutOfRangeGivesDefaults()
        {
            Assert.Equal(CursorShape.DefaultSize, AppSettings.Parse(Encoding.UTF8.GetBytes("{not json")).Applied.Size);
            Assert.Equal(CursorShape.DefaultSize, AppSettings.Parse(Encoding.UTF8.GetBytes("{\"version\":1,\"applied\":{\"size\":200,\"x\":0,\"y\":0,\"name\":\"a\"}}")).Applied.Size);
            Assert.Equal(CursorShape.DefaultSize, AppSettings.Parse(Encoding.UTF8.GetBytes("{\"version\":1,\"applied\":{\"size\":64,\"x\":2,\"y\":0,\"name\":\"a\"}}")).Applied.Size);
            Assert.Equal(CursorShape.DefaultSize, AppSettings.Parse(Encoding.UTF8.GetBytes("{\"version\":1,\"applied\":{\"size\":64,\"x\":0,\"y\":0,\"image\":\"AAAA\"}}")).Applied.Size);
            Assert.Equal(CursorShape.DefaultSize, AppSettings.Parse(Encoding.UTF8.GetBytes("{\"version\":2}")).Applied.Size);
            Assert.Equal(64, AppSettings.Parse(Encoding.UTF8.GetBytes("{\"version\":1,\"applied\":{\"size\":64,\"x\":0,\"y\":0}}")).Applied.Size);
            // Files from before trail options load with osu!wave's trail; out-of-range options mean defaults.
            AppSettings old = AppSettings.Parse(Encoding.UTF8.GetBytes("{\"version\":1,\"applied\":{\"size\":64,\"x\":0,\"y\":0}}"));
            Assert.Equal(145, old.Applied.TrailLength);
            Assert.Equal(100, old.Applied.TrailWidth);
            Assert.Equal(CursorShape.DefaultSize, AppSettings.Parse(Encoding.UTF8.GetBytes("{\"version\":1,\"applied\":{\"size\":64,\"x\":0,\"y\":0,\"trailLength\":5000}}")).Applied.Size);
            Assert.Equal(CursorShape.DefaultSize, AppSettings.Parse(Encoding.UTF8.GetBytes("{\"version\":1,\"applied\":{\"size\":64,\"x\":0,\"y\":0,\"trailWidth\":1}}")).Applied.Size);
            AppSettings tuned = AppSettings.Parse(Encoding.UTF8.GetBytes("{\"version\":1,\"applied\":{\"size\":64,\"x\":0,\"y\":0,\"trailLength\":400,\"trailWidth\":200}}"));
            Assert.Equal(400, tuned.Applied.TrailLength);
            Assert.Equal(200, tuned.Applied.TrailWidth);
            Assert.Equal(TrailTune.DefaultClickSize, tuned.Applied.ClickSize);   // missing from older files
            Assert.Equal(TrailTune.DefaultClickLength, tuned.Applied.ClickLength);
            Assert.Equal(TrailTune.DefaultClickOpacity, tuned.Applied.ClickOpacity);
            Assert.Equal(TrailTune.DefaultShrink, tuned.Applied.ShrinkSize);
            Assert.False(tuned.Applied.Shrink);
            Assert.Equal(0, old.Applied.Hue);
            Assert.Equal(100, old.Applied.Opacity);      // missing look and trail options get their defaults
            Assert.Equal(100, old.Applied.TrailOpacity);
            Assert.Equal(2, old.Applied.TrailFade);
            Assert.Equal(CursorShape.DefaultSize, AppSettings.Parse(Encoding.UTF8.GetBytes("{\"version\":1,\"applied\":{\"size\":64,\"x\":0,\"y\":0,\"opacity\":10}}")).Applied.Size);
            Assert.Equal(CursorShape.DefaultSize, AppSettings.Parse(Encoding.UTF8.GetBytes("{\"version\":1,\"applied\":{\"size\":64,\"x\":0,\"y\":0,\"edge\":9}}")).Applied.Size);
            Assert.Equal(-90, AppSettings.Parse(Encoding.UTF8.GetBytes("{\"version\":1,\"applied\":{\"size\":64,\"x\":0,\"y\":0,\"hue\":-90}}")).Applied.Hue);
            Assert.Equal(CursorShape.DefaultSize, AppSettings.Parse(Encoding.UTF8.GetBytes("{\"version\":1,\"applied\":{\"size\":64,\"x\":0,\"y\":0,\"hue\":400}}")).Applied.Size);
        }

        [Fact]
        public void SaveLoadRoundTripAtomically()
        {
            string dir = Path.Combine(Path.GetTempPath(), "wavecursor-settings-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(dir, "settings.json");
            try
            {
                var settings = new AppSettings { KeptOnce = true };
                settings.Applied.Size = 77;
                settings.Applied.AllPointers = true;
                settings.StableRoots.Add(@"D:\osu!");
                settings.Saved.Add(new SavedCursor { Name = "big pink", Cursor = CursorShape.Default() });
                settings.Saved[0].Cursor.Size = 90;
                settings.Saved[0].Cursor.Mirror = true;
                settings.HotkeyModifiers = HotkeyWindow.Ctrl | HotkeyWindow.Alt;
                settings.HotkeyKey = 'C';
                settings.Save(path);
                settings.Applied.Size = 78;
                settings.Save(path); // replaces the existing file
                AppSettings loaded = AppSettings.Load(path);
                Assert.Equal(78, loaded.Applied.Size);
                Assert.True(loaded.Applied.AllPointers);
                Assert.True(loaded.KeptOnce);
                Assert.Equal(@"D:\osu!", loaded.StableRoots.Single());
                Assert.Equal("big pink", loaded.Saved.Single().Name);
                Assert.Equal(90, loaded.Saved[0].Cursor.Size);
                Assert.True(loaded.Saved[0].Cursor.Mirror);
                Assert.Equal(100, loaded.Saved[0].Cursor.Opacity);
                Assert.Equal('C', loaded.HotkeyKey);
                Assert.Equal("Ctrl+Alt+C", HotkeyWindow.Describe(loaded.HotkeyModifiers, loaded.HotkeyKey));
                Assert.False(File.Exists(path + ".tmp"));
                Assert.Contains("\"applyAtSignIn\"", File.ReadAllText(path));
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        static void WithSettingsFile(Action<string> test)
        {
            string dir = Path.Combine(Path.GetTempPath(), "wavecursor-settings-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try { test(Path.Combine(dir, "settings.json")); }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        static string[] Backups(string path) { return Directory.GetFiles(Path.GetDirectoryName(path), "settings.json.*.bad"); }

        [Fact]
        public void OneBadSavedCursorDoesNotLoseTheRest()
        {
            WithSettingsFile(path =>
            {
                var settings = new AppSettings { KeptOnce = true };
                settings.Applied.Size = 77;
                settings.Saved.Add(new SavedCursor { Name = "good", Cursor = CursorShape.Default() });
                settings.Saved.Add(new SavedCursor { Name = "bad", Cursor = CursorShape.Default() });
                settings.Saved[1].Cursor.Size = 999;
                settings.Save(path);
                Assert.Empty(Backups(path));
                string before = File.ReadAllText(path);

                AppSettings loaded = AppSettings.Load(path);
                Assert.Equal("good", loaded.Saved.Single().Name);
                Assert.Equal(77, loaded.Applied.Size);
                Assert.True(loaded.KeptOnce);
                loaded.Save(path);
                loaded.Save(path); // only the first save needs a copy
                Assert.Equal(before, File.ReadAllText(Backups(path).Single()));
                Assert.False(AppSettings.Load(path).Incomplete);
            });
        }

        [Fact]
        public void ABadAppliedCursorKeepsSavedOnesButNeedsATrialAgain()
        {
            var settings = AppSettings.Parse(Encoding.UTF8.GetBytes(
                "{\"version\":1,\"keptOnce\":true,\"applied\":{\"size\":999},\"saved\":[{\"name\":\"a\",\"cursor\":{\"size\":40}}]}"));
            Assert.Equal(CursorShape.DefaultSize, settings.Applied.Size);
            Assert.False(settings.KeptOnce);
            Assert.Equal(53, settings.Saved.Single().Cursor.Size); // the old arrow at 40, as the round cursor
        }

        [Fact]
        public void OnlyAFirstRunGetsTheTour()
        {
            WithSettingsFile(path =>
            {
                Assert.True(AppSettings.Load(path).Tour);                     // no file yet
                Assert.True(AppSettings.Load(Path.Combine(path, "x", "settings.json")).Tour); // no folder either
                File.WriteAllText(path, "{\"version\":1,\"applied\":{\"size\":64,\"x\":0,\"y\":0}}");
                Assert.False(AppSettings.Load(path).Tour);                    // updated from an older version
                File.WriteAllText(path, "{not json");
                Assert.False(AppSettings.Load(path).Tour);
                File.Delete(path);
                AppSettings settings = AppSettings.Load(path);
                settings.Save(path);
                Assert.True(AppSettings.Load(path).Tour);                     // not shown yet, only saved
                settings.Tour = false;
                settings.Save(path);
                Assert.False(AppSettings.Load(path).Tour);
            });
        }

        [Fact]
        public void CorruptFileIsKeptBeforeItIsReplaced()
        {
            WithSettingsFile(path =>
            {
                Assert.False(AppSettings.Load(path).Incomplete); // no file yet: nothing to keep
                File.WriteAllText(path, "{not json");
                AppSettings.Load(path).Save(path);
                Assert.Equal("{not json", File.ReadAllText(Backups(path).Single()));
            });
        }

        [Fact]
        public void LockedFileIsRetriedAndNeverOverwrittenBlindly()
        {
            WithSettingsFile(path =>
            {
                var settings = new AppSettings();
                settings.Applied.Size = 77;
                settings.Save(path);
                AppSettings loaded;
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    loaded = AppSettings.Load(path);
                    Assert.True(loaded.Incomplete);
                    Assert.ThrowsAny<IOException>(() => loaded.Save(path));
                }
                Assert.Equal(77, AppSettings.Load(path).Applied.Size);
                loaded.Save(path);
                Assert.Equal(77, AppSettings.Load(Backups(path).Single()).Applied.Size);
            });
        }

        [Fact]
        public void LiveOptionsAreTakenOnlyForTheKeptCursorWhileItIsOn()
        {
            CursorShape applied = CursorShape.Default(), draft = applied.Clone();
            draft.Trail = true;
            draft.Click = TrailTune.ClickRing;
            Assert.False(TrayApp.TakeTrail(applied, draft, SessionState.Trial));
            Assert.False(applied.Trail);
            Assert.True(TrayApp.TakeTrail(applied, draft, SessionState.Active));
            Assert.True(applied.SameTrail(draft));
            Assert.False(TrayApp.TakeTrail(applied, draft, SessionState.Active)); // nothing new to save
            draft.Size = 60;
            draft.Trail = false;
            Assert.False(TrayApp.TakeTrail(applied, draft, SessionState.Active)); // another cursor
            Assert.True(applied.Trail);
        }

        [Fact]
        public void SettingsWindowStaysInsideTheWorkingArea()
        {
            var area = new Rectangle(0, 0, 1920, 1032);
            Assert.Equal(new Rectangle(600, 100, 675, 760), WebSettingsForm.Fit(new Point(600, 100), new Size(675, 760), area)); // fits: not moved
            Assert.Equal(new Rectangle(600, 38, 563, 994), WebSettingsForm.Fit(new Point(600, 116), new Size(563, 994), area));  // moved up
            Assert.Equal(new Rectangle(600, 0, 675, 1032), WebSettingsForm.Fit(new Point(600, 116), new Size(675, 1193), area)); // too tall: scrolls
            Assert.Equal(-476, WebSettingsForm.Fit(new Point(-1000, -400), new Size(450, 2000), new Rectangle(-1080, -476, 1080, 1920)).Top);
        }

        [Fact]
        public void StartupEntryExePath()
        {
            Assert.Equal(@"C:\Apps\wave cursor\wavecursor.exe", Startup.ExeFromRunValue("\"C:\\Apps\\wave cursor\\wavecursor.exe\" --signin"));
            Assert.Equal(@"C:\x\wavecursor.exe", Startup.ExeFromRunValue(@"C:\x\wavecursor.exe --signin"));
            Assert.Equal(@"C:\x\wavecursor.exe", Startup.ExeFromRunValue(@"C:\x\wavecursor.exe"));
            Assert.Null(Startup.ExeFromRunValue(""));
            Assert.Null(Startup.ExeFromRunValue(null));
            Assert.Null(Startup.ExeFromRunValue("\"unterminated"));
        }

        /// <summary>Versions up to 1.3.0 wrote a "language" that nothing used.</summary>
        [Fact]
        public void FilesWithTheOldLanguageSettingStillLoad()
        {
            foreach (string language in new[] { "\"auto\"", "\"de\"", "null" })
            {
                AppSettings old = AppSettings.Parse(Encoding.UTF8.GetBytes(
                    "{\"version\":1,\"applied\":{\"size\":64,\"x\":0,\"y\":0},\"keptOnce\":true,\"applyAtSignIn\":true,\"stableRoots\":[\"D:\\\\osu\"],\"language\":" + language +
                    ",\"saved\":[{\"name\":\"mine\",\"cursor\":{\"size\":48,\"x\":0,\"y\":0}}],\"hotkeyModifiers\":2,\"hotkeyKey\":75,\"checkUpdates\":true,\"nightly\":true}"));
                Assert.False(old.Incomplete); // nothing lost, so no .bad copy either
                Assert.Equal(64, old.Applied.Size);
                Assert.True(old.KeptOnce && old.ApplyAtSignIn && old.CheckUpdates && old.Nightly);
                Assert.Equal(new[] { @"D:\osu" }, old.StableRoots);
                Assert.Equal("mine", Assert.Single(old.Saved).Name);
                Assert.Equal(75, old.HotkeyKey);
            }
        }

        static AppSettings WithSaved(params int[] sizes)
        {
            var settings = new AppSettings();
            foreach (int size in sizes)
            {
                CursorShape shape = CursorShape.Default();
                shape.Size = size;
                settings.Saved.Add(new SavedCursor { Name = size.ToString(), Cursor = shape });
            }
            return settings;
        }

        [Fact]
        public void NextSavedCursorGoesRound()
        {
            Assert.Null(new AppSettings().NextSaved(null));
            AppSettings settings = WithSaved(20, 30, 50);
            Assert.Equal("20", settings.NextSaved(null).Name);   // the applied one isn't saved: start at the first
            settings.Applied = settings.Saved[1].Cursor.Clone();
            Assert.Equal("50", settings.NextSaved(null).Name);
            Assert.Equal("20", settings.NextSaved(settings.Saved[2]).Name); // round to the start
            Assert.Equal("50", settings.NextSaved(new SavedCursor()).Name);  // deleted since: go by the applied one
            // Two that differ only in their trail are still two.
            settings.Saved[0].Cursor = settings.Saved[1].Cursor.Clone();
            settings.Saved[0].Cursor.Trail = !settings.Applied.Trail;
            Assert.Equal("50", settings.NextSaved(null).Name);
        }

        [Fact]
        public void OnlyCursorsKeptBeforeArePickedAtRandom()
        {
            AppSettings settings = WithSaved(20, 30, 50, 60);
            Assert.Null(settings.RandomSaved(new Random(1)));
            Assert.True(settings.MarkKept(settings.Saved[1].Cursor));
            Assert.False(settings.MarkKept(settings.Saved[1].Cursor)); // no news
            settings.MarkKept(settings.Saved[3].Cursor);
            var random = new Random(1);
            for (int i = 0; i < 30; i++) Assert.Contains(settings.RandomSaved(random).Name, new[] { "30", "60" });
            settings.Applied = settings.Saved[1].Cursor.Clone();
            for (int i = 0; i < 30; i++) Assert.Equal("60", settings.RandomSaved(random).Name); // something new each time
            settings.Saved.RemoveAt(3);
            Assert.Equal("30", settings.RandomSaved(random).Name);
        }

        [Fact]
        public void KeptMarksSurviveAndOldFilesGetThem()
        {
            const string file = "{\"version\":1,\"keptOnce\":KEPT,\"applied\":{\"size\":64,\"x\":0,\"y\":0},\"saved\":[" +
                "{\"name\":\"a\",\"cursor\":{\"size\":64,\"x\":0,\"y\":0,\"trail\":true}},{\"name\":\"b\",\"cursor\":{\"size\":50,\"x\":0,\"y\":0}}]}";
            AppSettings old = AppSettings.Parse(Encoding.UTF8.GetBytes(file.Replace("KEPT", "true")));
            Assert.Equal(new[] { true, false }, old.Saved.Select(c => c.Kept));
            Assert.DoesNotContain(true, AppSettings.Parse(Encoding.UTF8.GetBytes(file.Replace("KEPT", "false"))).Saved.Select(c => c.Kept));
            WithSettingsFile(path =>
            {
                old.Applied.Size = 70;
                old.NextModifiers = HotkeyWindow.Ctrl; old.NextKey = 'N'; old.RandomAtSignIn = true;
                old.Save(path);
                AppSettings back = AppSettings.Load(path);
                Assert.Equal(new[] { true, false }, back.Saved.Select(c => c.Kept));
                Assert.True(back.NextKey == 'N' && back.RandomAtSignIn);
            });
            // Someone else's file can't say its cursor was kept.
            string json = Encoding.UTF8.GetString(CursorFile.Serialize(old.Saved[0]));
            Assert.DoesNotContain("kept", json);
            Assert.False(CursorFile.Parse(Encoding.UTF8.GetBytes(json.Replace("\"name\": \"a\"", "\"name\": \"a\", \"kept\": true"))).Kept);
        }

        [Fact]
        public void ShapeChangeDetection()
        {
            CursorShape a = CursorShape.Default(), b = a.Clone();
            b.Trail = true;
            b.Name = "other";
            b.TrailLength = 500;
            b.TrailWidth = 50;
            Assert.True(a.SameShape(b)); // trail options change live, without a new trial
            b.AllPointers = true;
            Assert.False(a.SameShape(b)); // which pointers change needs a new trial
            b.Size = 31;
            Assert.False(a.SameShape(b));
            CursorShape c = a.Clone();
            c.Hue = 60;
            Assert.False(a.SameShape(c)); // a new colour needs a new trial
            foreach (Action<CursorShape> look in new Action<CursorShape>[] {
                x => x.Saturation = 10, x => x.Brightness = 10, x => x.Opacity = 50, x => x.Edge = 1, x => x.Mirror = true, x => x.Cycle = 5,
                x => { x.AllPointers = true; x.KeepText = true; } })
            {
                CursorShape d = a.Clone(); d.AllPointers = a.AllPointers; look(d);
                Assert.False(a.SameShape(d));
            }
            CursorShape e = a.Clone();
            e.TrailOpacity = 50; e.TrailFade = 1; e.TrailStyle = 2; e.TrailColour = 2; e.TrailHue = 10; e.Click = 1;
            e.ClickSize = 150; e.ClickLength = 500; e.ClickOpacity = 50; e.Buttons = 1; e.Shrink = true; e.ShrinkSize = 60;
            Assert.True(a.SameShape(e));  // trail, click and press options are live
            Assert.False(a.SameTrail(e));
            a.CopyTrailFrom(e);
            Assert.True(a.SameTrail(e));
        }
    }
}
