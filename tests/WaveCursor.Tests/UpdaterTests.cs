using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace WaveCursor.Tests
{
    /// <summary>The updater's checks, without going online.</summary>
    public class UpdaterTests
    {
        const string Downloads = "https://github.com/" + AppInfo.UpdateRepo + "/releases/download/v9.0.0/";

        static string Release(string tag, params (string name, string url)[] assets)
        {
            string list = string.Join(",", assets.Select(a => "{\"name\":\"" + a.name + "\",\"browser_download_url\":\"" + a.url + "\",\"size\":1234}"));
            return "{\"tag_name\":\"" + tag + "\",\"html_url\":\"https://github.com/" + AppInfo.UpdateRepo + "/releases/tag/" + tag + "\",\"assets\":[" + list + "]}";
        }

        [Fact]
        public void ReadsTheReleaseAndItsCheckedDownload()
        {
            ReleaseInfo r = Updater.Parse(Release("v9.0.0",
                ("wavecursor-9.0.0.zip", Downloads + "wavecursor-9.0.0.zip"),
                ("wavecursor-9.0.0.zip.sha256", Downloads + "wavecursor-9.0.0.zip.sha256")));
            Assert.Equal(new Version(9, 0, 0), r.Version);
            Assert.Equal("9.0.0", r.Name);
            Assert.True(r.Installable);
            Assert.Equal(1234, r.ZipSize);
            Assert.True(Updater.IsNewer(r));
        }

        [Fact]
        public void IgnoresLinksOutsideThisProjectAndReleasesWithoutAChecksum()
        {
            ReleaseInfo foreign = Updater.Parse(Release("v9.0.0",
                ("wavecursor-9.0.0.zip", "https://example.com/wavecursor-9.0.0.zip"),
                ("wavecursor-9.0.0.zip.sha256", "https://github.com/someone-else/wavecursor/releases/download/v9.0.0/x.sha256")));
            Assert.Null(foreign.Zip);
            Assert.Null(foreign.Checksum);
            Assert.False(foreign.Installable);
            // The v1.1.0 release had no checksum file: offered as a page to open, never installed.
            ReleaseInfo bare = Updater.Parse(Release("v9.0.0", ("wavecursor-9.0.0.zip", Downloads + "wavecursor-9.0.0.zip")));
            Assert.False(bare.Installable);
            Assert.Null(Updater.Parse(Release("nightly")));
            Assert.Null(Updater.Parse("{}"));
        }

        [Fact]
        public void OnlyNewerVersionsAreOffered()
        {
            Version current = Updater.Current;
            Assert.False(Updater.IsNewer(Updater.Parse(Release("v" + Updater.Text(current)))));
            Assert.False(Updater.IsNewer(Updater.Parse(Release("v0.0.1"))));
            Assert.True(Updater.IsNewer(Updater.Parse(Release("v" + current.Major + "." + current.Minor + "." + (current.Build + 1)))));
            Assert.False(Updater.IsNewer(null));
        }

        [Fact]
        public void ChecksumMustMatch()
        {
            byte[] data = Encoding.UTF8.GetBytes("new version");
            string hex;
            using (SHA256 sha = SHA256.Create()) hex = string.Concat(sha.ComputeHash(data).Select(b => b.ToString("x2")));
            Assert.True(Updater.Matches(data, hex + "  wavecursor-9.0.0.zip\n"));   // sha256sum's own format
            Assert.True(Updater.Matches(data, hex.ToUpperInvariant()));
            Assert.False(Updater.Matches(Encoding.UTF8.GetBytes("tampered"), hex + "  wavecursor-9.0.0.zip"));
            Assert.False(Updater.Matches(data, "not a checksum"));
            Assert.False(Updater.Matches(data, ""));
        }

        static byte[] Zip(params (string name, string text)[] files)
        {
            using (var memory = new MemoryStream())
            {
                using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
                    foreach (var f in files)
                        using (var w = new StreamWriter(zip.CreateEntry(f.name).Open())) w.Write(f.text);
                return memory.ToArray();
            }
        }

        static string TempDir() { return Path.Combine(Path.GetTempPath(), "wavecursor-test-" + Guid.NewGuid().ToString("N")); }

        [Fact]
        public void UnpacksSafely()
        {
            string dir = TempDir();
            try
            {
                Updater.Unpack(Zip(("wavecursor.exe", "exe"), ("runtimes/win-x64/native/x.dll", "dll")), dir);
                Assert.Equal("exe", File.ReadAllText(Path.Combine(dir, "wavecursor.exe")));
                Assert.True(File.Exists(Path.Combine(dir, "runtimes", "win-x64", "native", "x.dll")));
                // A path that climbs out of the folder is refused.
                string evil = TempDir();
                Assert.Throws<InvalidDataException>(() => Updater.Unpack(Zip(("../escaped.txt", "x")), evil));
                Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(evil), "escaped.txt")));
                try { Directory.Delete(evil, true); } catch { }
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        [Fact]
        public void CopyIntoReplacesFilesAndKeepsOthers()
        {
            string source = TempDir(), target = TempDir();
            try
            {
                Directory.CreateDirectory(Path.Combine(source, "runtimes"));
                File.WriteAllText(Path.Combine(source, "wavecursor.exe"), "new");
                File.WriteAllText(Path.Combine(source, "runtimes", "x.dll"), "new dll");
                Directory.CreateDirectory(target);
                File.WriteAllText(Path.Combine(target, "wavecursor.exe"), "old");
                File.WriteAllText(Path.Combine(target, "notes.txt"), "the user's");
                Updater.CopyInto(source, target, TimeSpan.FromSeconds(1));
                Assert.Equal("new", File.ReadAllText(Path.Combine(target, "wavecursor.exe")));
                Assert.Equal("new dll", File.ReadAllText(Path.Combine(target, "runtimes", "x.dll")));
                Assert.Equal("the user's", File.ReadAllText(Path.Combine(target, "notes.txt")));
            }
            finally
            {
                try { Directory.Delete(source, true); } catch { }
                try { Directory.Delete(target, true); } catch { }
            }
        }

        [Fact]
        public void UpdatesAreOffUntilTurnedOnAndStableByDefault()
        {
            Assert.False(new AppSettings().CheckUpdates);
            Assert.False(AppSettings.Parse(Encoding.UTF8.GetBytes("{\"version\":1}")).CheckUpdates);
            Assert.False(new AppSettings().Nightly);
        }

        const string NightlyDownloads = "https://github.com/" + AppInfo.UpdateRepo + "/releases/download/nightly/";

        [Fact]
        public void ReadsTheNightlyVersionFromItsZip()
        {
            ReleaseInfo r = Updater.ParseNightly(Release("nightly",
                ("wavecursor-9.0.0.57.zip", NightlyDownloads + "wavecursor-9.0.0.57.zip"),
                ("wavecursor-9.0.0.57.zip.sha256", NightlyDownloads + "wavecursor-9.0.0.57.zip.sha256")));
            Assert.Equal(new Version(9, 0, 0, 57), r.Version);
            Assert.True(r.Nightly);
            Assert.True(r.Installable);
            Assert.Equal("nightly 9.0.0.57", r.Name);
            // Not the nightly tag, or no numbered zip: nothing to offer.
            Assert.Null(Updater.ParseNightly(Release("v9.0.0", ("wavecursor-9.0.0.57.zip", NightlyDownloads + "wavecursor-9.0.0.57.zip"))));
            Assert.Null(Updater.ParseNightly(Release("nightly", ("wavecursor-9.0.0.zip", NightlyDownloads + "wavecursor-9.0.0.zip"))));
            // A nightly zip hosted anywhere else is ignored.
            Assert.False(Updater.ParseNightly(Release("nightly",
                ("wavecursor-9.0.0.57.zip", "https://example.com/wavecursor-9.0.0.57.zip"),
                ("wavecursor-9.0.0.57.zip.sha256", NightlyDownloads + "wavecursor-9.0.0.57.zip.sha256"))).Installable);
        }

        [Fact]
        public void NightlyBuildsSortBetweenReleases()
        {
            // 1.2.0 < nightly 1.2.0.57 < nightly 1.2.0.58 < 1.2.1: switching back to Stable waits for the next release.
            Version stable = new Version(1, 2, 0), nightly = new Version(1, 2, 0, 57), later = new Version(1, 2, 0, 58), next = new Version(1, 2, 1);
            Assert.True(stable < nightly && nightly < later && later < next);
            Assert.Equal("1.2.0.57", Updater.Text(nightly));
            Assert.Equal("1.2.0", Updater.Text(stable));
        }
    }
}
