// Port of osu!wave src/skin-cursor.cjs, Copyright (c) 2026 tohrumeow, MIT License.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace WaveCursor
{
    internal sealed class SkinPart
    {
        public byte[] Png;
        public int Scale; // 2 for @2x files, 1 otherwise
    }

    /// <summary>The cursor files of one skin, read into memory and checked.</summary>
    internal sealed class SkinData
    {
        public string Name;
        public SkinPart Base, Middle, Trail;
        public bool Centered;
        /// <summary>CursorRotate and CursorExpand. Like osu!, a skin that doesn't say has both; a single image has neither.</summary>
        public bool Rotate, Expand;
        /// <summary>How much larger the middle is drawn than the base, when only one of them is @2x.</summary>
        public double MiddleRatio { get { return Middle == null ? 1 : (double)Base.Scale / Middle.Scale; } }
    }

    internal sealed class SkinEntry
    {
        public string Name;
        public string CursorPath;
        public string Label { get { return "stable · " + Name; } }
        public override string ToString() { return Label; }
    }

    internal static class SkinCatalogue
    {
        public const int MaxPng = 2 * 1024 * 1024;
        public const int MaxIni = 128 * 1024;
        public const long MaxOsk = 256L * 1024 * 1024;
        public const int MaxEntries = 8192;

        static readonly Regex Whitelist = new Regex(
            @"^(?:[^/]+/)?(?:cursor(?:trail|middle)?(?:@2x)?\.png|skin\.ini)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static Regex Off(string key)
        {
            return new Regex(@"^\s*" + key + @"\s*:\s*0\b", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant);
        }
        static readonly Regex Corner = Off("CursorCentre"), Still = Off("CursorRotate"), Fixed = Off("CursorExpand");
        static readonly Regex CursorName = new Regex(@"^cursor(?:@2x)?\.png$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // ---------------------------------------------------------------- discovery

        /// <summary>Where osu!stable is installed: the default folder and the file-association command.</summary>
        public static List<string> DefaultStableRoots()
        {
            var roots = new List<string>();
            string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "osu!");
            if (Directory.Exists(local)) roots.Add(local);
            foreach (string key in new[] { @"osustable.File.osk\shell\open\command", @"osustable.Uri.osu\shell\open\command", @"osu\shell\open\command" })
            {
                try
                {
                    using (RegistryKey command = Registry.ClassesRoot.OpenSubKey(key))
                    {
                        string exe = ExeFromCommand(command == null ? null : command.GetValue(null) as string);
                        string folder = exe == null ? null : Path.GetDirectoryName(exe);
                        if (folder != null && Directory.Exists(folder) &&
                            !roots.Any(r => string.Equals(Path.GetFullPath(r), Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase)))
                            roots.Add(folder);
                    }
                }
                catch { }
            }
            return roots;
        }

        internal static string ExeFromCommand(string command)
        {
            if (string.IsNullOrWhiteSpace(command)) return null;
            command = command.Trim();
            string exe = command.StartsWith("\"")
                ? command.Substring(1, Math.Max(0, command.IndexOf('"', 1) - 1))
                : command.Split(' ')[0];
            return exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? exe : null;
        }

        /// <summary>lazer keeps skins in a Realm database we don't read; users export to .osk instead.</summary>
        public static bool LazerDetected()
        {
            string realm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "osu", "client.realm");
            return File.Exists(realm);
        }

        /// <summary>Skins with a cursor under each root's Skins folder. A root named Songs means its parent.</summary>
        public static List<SkinEntry> Installed(IEnumerable<string> roots)
        {
            var found = new List<SkinEntry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string root in roots ?? Enumerable.Empty<string>())
            {
                if (string.IsNullOrWhiteSpace(root)) continue;
                string trimmed = root.TrimEnd('\\', '/');
                string baseDir = string.Equals(Path.GetFileName(trimmed), "Songs", StringComparison.OrdinalIgnoreCase)
                    ? Path.GetDirectoryName(trimmed) : trimmed;
                if (baseDir == null) continue;
                string skins = Path.Combine(baseDir, "Skins");
                if (!seen.Add(Path.GetFullPath(skins)) || !Directory.Exists(skins)) continue;
                string[] folders;
                try { folders = Directory.GetDirectories(skins); } catch { continue; }
                foreach (string folder in folders)
                {
                    try
                    {
                        if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) continue;
                        string[] files = Directory.GetFiles(folder, "cursor*.png");
                        string file = files.FirstOrDefault(f => string.Equals(Path.GetFileName(f), "cursor@2x.png", StringComparison.OrdinalIgnoreCase))
                                   ?? files.FirstOrDefault(f => string.Equals(Path.GetFileName(f), "cursor.png", StringComparison.OrdinalIgnoreCase));
                        if (file != null) found.Add(new SkinEntry { Name = Path.GetFileName(folder), CursorPath = file });
                    }
                    catch { }
                }
            }
            found.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name));
            return found;
        }

        // ---------------------------------------------------------------- reading

        /// <summary>The gallery's picture of an installed skin's cursor as a PNG, or null for one that can't be used.</summary>
        public static byte[] Thumbnail(string file, int size)
        {
            try
            {
                SkinData skin = Read(file, false);
                using (BitmapArt image = BitmapArt.FromPng(skin.Base.Png))
                using (BitmapArt middle = skin.Middle == null ? null : BitmapArt.FromPng(skin.Middle.Png))
                    return CursorRenderer.ToPng(CursorRenderer.Render(image, size, middle, skin.MiddleRatio));
            }
            catch { return null; }
        }

        /// <summary>Reads a .png (with skin siblings when it is cursor[@2x].png) or a .osk archive.</summary>
        /// <param name="trail">False skips the trail image.</param>
        public static SkinData Read(string file, bool trail = true)
        {
            string name = Path.GetFileName(file);
            if (file.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                var first = new SkinPart
                {
                    Png = CheckPng(ReadLocal(file, MaxPng)),
                    Scale = name.EndsWith("@2x.png", StringComparison.OrdinalIgnoreCase) ? 2 : 1,
                };
                if (!CursorName.IsMatch(name)) return new SkinData { Name = name, Base = first, Centered = true };
                string folder = Path.GetDirectoryName(Path.GetFullPath(file));
                return Parts(Path.GetFileName(folder), (key, max) =>
                {
                    string path = Path.Combine(folder, key);
                    return File.Exists(path) ? ReadLocal(path, max) : null;
                }, first, trail);
            }
            if (!file.EndsWith(".osk", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("type");
            RequireRegularFile(file, MaxOsk);
            using (ZipArchive zip = ZipFile.OpenRead(file))
                return ReadOsk(zip, name);
        }

        /// <summary>Only whitelisted entries are inflated, each into memory with a hard cap. Nothing touches the disk.</summary>
        internal static SkinData ReadOsk(ZipArchive zip, string name)
        {
            if (zip.Entries.Count > MaxEntries) throw new InvalidDataException("size");
            var files = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                string key = entry.FullName.Replace('\\', '/').ToLowerInvariant();
                if (!Whitelist.IsMatch(key)) continue;
                if (entry.CompressedLength <= MaxPng + 4096 && !files.ContainsKey(key)) files[key] = entry;
            }
            string cursor = files.Keys.FirstOrDefault(k => k == "cursor@2x.png" || k == "cursor.png")
                         ?? files.Keys.FirstOrDefault(k => k.EndsWith("/cursor@2x.png") || k.EndsWith("/cursor.png"));
            if (cursor == null) throw new InvalidDataException("cursor");
            string folder = cursor.Substring(0, cursor.LastIndexOf('/') + 1);
            return Parts(name, (key, max) =>
            {
                ZipArchiveEntry entry;
                return files.TryGetValue(folder + key, out entry) ? ReadBounded(entry, max) : null;
            }, null, true);
        }

        static SkinData Parts(string name, Func<string, int, byte[]> read, SkinPart cursor, bool trail)
        {
            Func<string, SkinPart> part = key =>
            {
                foreach (string suffix in new[] { "@2x.png", ".png" })
                {
                    byte[] bytes;
                    try { bytes = read(key + suffix, MaxPng); } catch { continue; }
                    if (bytes == null) continue;
                    try { return new SkinPart { Png = CheckPng(bytes), Scale = suffix[0] == '@' ? 2 : 1 }; } catch { }
                }
                return null;
            };
            SkinPart baseImage = cursor ?? part("cursor");
            if (baseImage == null) throw new InvalidDataException("cursor");
            byte[] ini = null;
            try { ini = read("skin.ini", MaxIni); } catch { }
            string options = ini == null ? "" : Encoding.UTF8.GetString(ini);
            return new SkinData
            {
                Name = name,
                Base = baseImage,
                Middle = part("cursormiddle"),
                Trail = trail ? part("cursortrail") : null,
                Centered = !Corner.IsMatch(options),
                Rotate = !Still.IsMatch(options),
                Expand = !Fixed.IsMatch(options),
            };
        }

        /// <summary>PNG signature, IHDR, 1…1024 px each way, ≤ 2 MiB.</summary>
        public static byte[] CheckPng(byte[] bytes)
        {
            byte[] signature = { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a };
            if (bytes == null || bytes.Length < 33 || bytes.Length > MaxPng) throw new InvalidDataException("png");
            for (int i = 0; i < 8; i++) if (bytes[i] != signature[i]) throw new InvalidDataException("png");
            if (Encoding.ASCII.GetString(bytes, 12, 4) != "IHDR") throw new InvalidDataException("png");
            foreach (int offset in new[] { 16, 20 })
            {
                uint n = (uint)(bytes[offset] << 24 | bytes[offset + 1] << 16 | bytes[offset + 2] << 8 | bytes[offset + 3]);
                if (n == 0 || n > 1024) throw new InvalidDataException("size");
            }
            return bytes;
        }

        static void RequireRegularFile(string file, long max)
        {
            var info = new FileInfo(file);
            if (!info.Exists || (info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory | FileAttributes.Device)) != 0 ||
                info.Length > max) throw new InvalidDataException("size");
        }

        internal static byte[] ReadLocal(string file, int max)
        {
            RequireRegularFile(file, max);
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                return ReadCapped(stream, max);
        }

        static byte[] ReadBounded(ZipArchiveEntry entry, int max)
        {
            if (entry.Length > max) throw new InvalidDataException("size");
            using (Stream stream = entry.Open())
                return ReadCapped(stream, max);
        }

        /// <summary>Reads at most <paramref name="max"/> bytes and fails if the stream has more (zip-bomb guard).</summary>
        internal static byte[] ReadCapped(Stream stream, int max)
        {
            using (var output = new MemoryStream())
            {
                var buffer = new byte[81920];
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (output.Length + read > max) throw new InvalidDataException("size");
                    output.Write(buffer, 0, read);
                }
                return output.ToArray();
            }
        }
    }
}
