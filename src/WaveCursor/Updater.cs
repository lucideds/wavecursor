using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace WaveCursor
{
    /// <summary>A newer release on GitHub that the updater can install.</summary>
    internal sealed class ReleaseInfo
    {
        public Version Version;
        public string Page;     // the release's GitHub page
        public string Zip;      // wavecursor-&lt;version&gt;.zip, or null if the release has none
        public string Checksum; // wavecursor-&lt;version&gt;.zip.sha256, or null
        public long ZipSize;
        public bool Nightly;    // from the rolling nightly pre-release

        public bool Installable { get { return Zip != null && Checksum != null; } }
        public string Name { get { return (Nightly ? "nightly " : "") + Updater.Text(Version); } }
    }

    /// <summary>
    /// Opt-in updates from this project's GitHub releases. Checking asks GitHub's public API for the latest release:
    /// no ID, nothing about the PC. Installing downloads the release zip, refuses it unless it matches the release's
    /// SHA-256 checksum, unpacks it to a temp folder and starts that copy with --update, which waits for this app to
    /// quit (putting the pointers back), copies itself over the app folder and starts the new version.
    /// </summary>
    internal static class Updater
    {
        const string Api = "https://api.github.com/repos/" + AppInfo.UpdateRepo + "/releases/latest";
        /// <summary>The rolling pre-release the workflow replaces on every passing push to main.</summary>
        const string NightlyApi = "https://api.github.com/repos/" + AppInfo.UpdateRepo + "/releases/tags/nightly";
        static readonly System.Text.RegularExpressions.Regex NightlyZip =
            new System.Text.RegularExpressions.Regex(@"^wavecursor-(\d+\.\d+\.\d+\.\d+)\.zip$");
        const string PagePrefix = "https://github.com/" + AppInfo.UpdateRepo + "/releases/";
        const string DownloadPrefix = "https://github.com/" + AppInfo.UpdateRepo + "/releases/download/";
        internal const string TempPrefix = "wavecursor-update-";
        const long MaxZip = 64L * 1024 * 1024, MaxUnpacked = 160L * 1024 * 1024;
        const int MaxEntries = 512;

        public static Version Current { get { return Trim(typeof(AppInfo).Assembly.GetName().Version); } }

        /// <summary>Major.minor.patch, plus the run number for nightly builds (1.2.0.57).</summary>
        static Version Trim(Version v)
        {
            return v.Revision > 0 ? new Version(v.Major, v.Minor, Math.Max(0, v.Build), v.Revision) : new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }

        public static string Text(Version v) { return v.Major + "." + v.Minor + "." + v.Build + (v.Revision > 0 ? "." + v.Revision : ""); }

        // ------------------------------------------------------------ check

        /// <summary>
        /// The latest stable release, or with <paramref name="nightly"/> the current nightly build; null when there is
        /// none. Throws when GitHub can't be reached.
        /// </summary>
        public static ReleaseInfo Latest(bool nightly = false)
        {
            byte[] json;
            try { json = Fetch(nightly ? NightlyApi : Api, 1024 * 1024, "application/vnd.github+json"); }
            catch (WebException e) when (e.Response is HttpWebResponse r && r.StatusCode == HttpStatusCode.NotFound) { return null; }
            return nightly ? ParseNightly(Encoding.UTF8.GetString(json)) : Parse(Encoding.UTF8.GetString(json));
        }

        /// <summary>
        /// Reads the nightly pre-release. Its tag is just "nightly", so the version comes from its zip's name
        /// (wavecursor-1.2.0.57.zip). Links must point into this project's releases.
        /// </summary>
        internal static ReleaseInfo ParseNightly(string json)
        {
            var release = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            object tag, assets;
            if (release == null || !release.TryGetValue("tag_name", out tag) || (tag as string) != "nightly") return null;
            if (!release.TryGetValue("assets", out assets) || !(assets is System.Collections.ArrayList)) return null;
            foreach (object item in (System.Collections.ArrayList)assets)
            {
                var asset = item as Dictionary<string, object>;
                object name;
                if (asset == null || !asset.TryGetValue("name", out name) || !(name is string)) continue;
                var match = NightlyZip.Match((string)name);
                Version version;
                if (match.Success && Version.TryParse(match.Groups[1].Value, out version))
                {
                    // Same reading as a stable release, now that the version is known.
                    var info = Parse(json, Trim(version));
                    if (info != null) info.Nightly = true;
                    return info;
                }
            }
            return null;
        }

        /// <summary>Reads GitHub's release JSON. Links must point into this project's releases; anything else is ignored.</summary>
        internal static ReleaseInfo Parse(string json, Version known = null)
        {
            var release = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            object tag, page, assets;
            if (release == null || !release.TryGetValue("tag_name", out tag) || !(tag is string)) return null;
            Version version = known;
            if (version == null && !Version.TryParse(((string)tag).TrimStart('v', 'V'), out version)) return null;
            version = Trim(version);
            var info = new ReleaseInfo { Version = version, Page = PagePrefix + "tag/" + Uri.EscapeDataString((string)tag) };
            if (release.TryGetValue("html_url", out page) && page is string && ((string)page).StartsWith(PagePrefix, StringComparison.Ordinal))
                info.Page = (string)page;
            string zipName = "wavecursor-" + Text(version) + ".zip";
            if (release.TryGetValue("assets", out assets) && assets is System.Collections.ArrayList)
                foreach (object item in (System.Collections.ArrayList)assets)
                {
                    var asset = item as Dictionary<string, object>;
                    object name, url, size;
                    if (asset == null || !asset.TryGetValue("name", out name) || !asset.TryGetValue("browser_download_url", out url)) continue;
                    string link = url as string;
                    if (link == null || !link.StartsWith(DownloadPrefix, StringComparison.Ordinal)) continue;
                    if ((string)name == zipName)
                    {
                        info.Zip = link;
                        if (asset.TryGetValue("size", out size)) try { info.ZipSize = Convert.ToInt64(size); } catch { }
                    }
                    else if ((string)name == zipName + ".sha256") info.Checksum = link;
                }
            return info;
        }

        public static bool IsNewer(ReleaseInfo release) { return release != null && release.Version > Current; }

        // ------------------------------------------------------------ download

        /// <summary>Downloads, checks and unpacks <paramref name="release"/>. Returns the folder holding the new wavecursor.exe.</summary>
        public static string Download(ReleaseInfo release)
        {
            if (!release.Installable) throw new InvalidOperationException("This release has no checked download.");
            if (release.ZipSize > MaxZip) throw new InvalidDataException("The download is too large.");
            byte[] zip = Fetch(release.Zip, MaxZip, "application/octet-stream");
            string expected = Encoding.ASCII.GetString(Fetch(release.Checksum, 4096, "text/plain"));
            if (!Matches(zip, expected)) throw new InvalidDataException("The download doesn't match its checksum, so it wasn't installed.");
            string folder = Path.Combine(Path.GetTempPath(), TempPrefix + Guid.NewGuid().ToString("N"), "app");
            Unpack(zip, folder);
            if (!File.Exists(Path.Combine(folder, AppInfo.ExeName + ".exe"))) throw new InvalidDataException("The download has no " + AppInfo.ExeName + ".exe.");
            return folder;
        }

        /// <summary>True when <paramref name="checksumFile"/> (sha256sum output: "&lt;hex&gt;  name") matches the bytes.</summary>
        internal static bool Matches(byte[] data, string checksumFile)
        {
            string hex = (checksumFile ?? "").Trim().Split(' ', '\t', '\r', '\n')[0].ToLowerInvariant();
            if (hex.Length != 64 || hex.Any(c => !Uri.IsHexDigit(c))) return false;
            using (SHA256 sha = SHA256.Create())
                return string.Concat(sha.ComputeHash(data).Select(b => b.ToString("x2"))) == hex;
        }

        /// <summary>Unpacks a zip into <paramref name="folder"/>, refusing paths that leave it and oversized archives.</summary>
        internal static void Unpack(byte[] zip, string folder)
        {
            string root = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
            Directory.CreateDirectory(root);
            long total = 0;
            using (var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
            {
                if (archive.Entries.Count > MaxEntries) throw new InvalidDataException("Too many files in the download.");
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    string path = Path.GetFullPath(Path.Combine(root, entry.FullName.Replace('/', '\\')));
                    if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Bad path in the download: " + entry.FullName);
                    if (entry.FullName.EndsWith("/") || entry.Name.Length == 0) { Directory.CreateDirectory(path); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    using (Stream input = entry.Open())
                    using (FileStream output = File.Create(path))
                    {
                        var buffer = new byte[81920];
                        int read;
                        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            total += read;
                            if (total > MaxUnpacked) throw new InvalidDataException("The download unpacks too large.");
                            output.Write(buffer, 0, read);
                        }
                    }
                }
            }
        }

        static byte[] Fetch(string url, long max, string accept)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = AppInfo.ExeName + "-updater"; // GitHub requires one; it names the app, not the user
            request.Accept = accept;
            request.Timeout = request.ReadWriteTimeout = 30000;
            request.AllowAutoRedirect = true;                 // release files redirect to GitHub's download host
            using (var response = (HttpWebResponse)request.GetResponse())
            {
                if (!response.ResponseUri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)) throw new WebException("Not HTTPS");
                if (response.ContentLength > max) throw new InvalidDataException("The download is too large.");
                using (Stream stream = response.GetResponseStream())
                using (var memory = new MemoryStream())
                {
                    var buffer = new byte[81920];
                    int read;
                    while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        if (memory.Length + read > max) throw new InvalidDataException("The download is too large.");
                        memory.Write(buffer, 0, read);
                    }
                    return memory.ToArray();
                }
            }
        }

        // ------------------------------------------------------------ install

        /// <summary>True when this app's folder can be written to (not under Program Files without admin rights).</summary>
        public static bool CanWrite(string folder)
        {
            try
            {
                string probe = Path.Combine(folder, ".wavecursor-write-test-" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        /// <summary>Starts the unpacked copy as the installer. The caller quits straight after.</summary>
        public static void Launch(string newApp, string target, bool apply, bool settings)
        {
            string args = "--update \"" + target.TrimEnd('\\') + "\" " + Process.GetCurrentProcess().Id +
                          (apply ? " --apply" : "") + (settings ? " --settings" : "");
            Process.Start(new ProcessStartInfo(Path.Combine(newApp, AppInfo.ExeName + ".exe"), args) { UseShellExecute = false, WorkingDirectory = newApp });
        }

        /// <summary>
        /// The --update role, run from the unpacked copy: wait for the old app (and its helper) to quit, copy this
        /// copy's files over <paramref name="target"/>, then start the new version there.
        /// </summary>
        public static int Install(string target, int oldPid, bool apply, bool settings)
        {
            string source = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            try
            {
                if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)) return 1;
                try { using (Process old = Process.GetProcessById(oldPid)) old.WaitForExit(30000); } catch (ArgumentException) { }
                CopyInto(source, target, TimeSpan.FromSeconds(20));
                string relaunch = "--updated" + (apply ? " --apply" : "") + (settings ? " --settings" : "");
                Process.Start(new ProcessStartInfo(Path.Combine(target, AppInfo.ExeName + ".exe"), relaunch) { UseShellExecute = false, WorkingDirectory = target });
                return 0;
            }
            catch (Exception e)
            {
                System.Windows.Forms.MessageBox.Show("wave cursor couldn't finish updating: " + e.Message +
                    "\n\nThe new version is in:\n" + source + "\n\nCopy its files into:\n" + target,
                    AppInfo.Name, System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Warning);
                return 6;
            }
        }

        /// <summary>Copies every file under <paramref name="source"/> over <paramref name="target"/>, retrying files still in use.</summary>
        internal static void CopyInto(string source, string target, TimeSpan patience)
        {
            DateTime giveUp = DateTime.UtcNow + patience;
            foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                string to = Path.Combine(target, file.Substring(source.Length).TrimStart('\\'));
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                while (true)
                {
                    try { File.Copy(file, to, true); break; }
                    catch (IOException) when (DateTime.UtcNow < giveUp) { Thread.Sleep(250); }
                    catch (UnauthorizedAccessException) when (DateTime.UtcNow < giveUp) { Thread.Sleep(250); }
                }
            }
        }

        /// <summary>Removes unpacked updates left in %TEMP% by earlier updates (best effort).</summary>
        public static void CleanUp()
        {
            try
            {
                foreach (string dir in Directory.GetDirectories(Path.GetTempPath(), TempPrefix + "*"))
                    try { if (Directory.GetLastWriteTimeUtc(dir) < DateTime.UtcNow.AddMinutes(-2)) Directory.Delete(dir, true); } catch { }
            }
            catch { }
        }
    }
}
