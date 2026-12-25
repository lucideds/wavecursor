using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;

namespace WaveCursor
{
    /// <summary>A cursor file that can't be used; the message is written for the user.</summary>
    internal sealed class CursorFileException : Exception
    {
        public CursorFileException(string message) : base(message) { }
    }

    /// <summary>
    /// One saved cursor as a file to share: JSON with a format name, a format version, the cursor's name and the same
    /// cursor object as in settings.json. Files come from other people, so nothing in one is trusted.
    /// </summary>
    internal static class CursorFile
    {
        public const string Extension = ".wavecursor";
        /// <summary>
        /// Raise this when an older app would show a newer file wrongly or not at all, and keep reading every older
        /// version. A new optional field that older apps can safely ignore doesn't need it.
        /// </summary>
        public const int Version = 1;
        const string Format = "wavecursor";
        const int MaxString = 130000;       // CursorShape.PngSize's limit for an image
        public const int MaxFile = 512 * 1024; // two images and the options

        const string NotACursor = "This isn't a wave cursor file, or it's damaged.";

        /// <summary>Read on its own first: the rest of a newer file may not fit today's types.</summary>
        [DataContract]
        sealed class Header
        {
            [DataMember(Name = "format")] public string Format = null;
            [DataMember(Name = "version")] public int Version = 0;
        }

        [DataContract]
        sealed class Body
        {
            [DataMember(Name = "format", Order = 0)] public string Format;
            [DataMember(Name = "version", Order = 1)] public int Version;
            [DataMember(Name = "name", Order = 2)] public string Name;
            [DataMember(Name = "cursor", Order = 3)] public CursorShape Cursor;
        }

        public static void Write(string path, SavedCursor item) { File.WriteAllBytes(path, Serialize(item)); }

        internal static byte[] Serialize(SavedCursor item)
        {
            if (!Usable(item)) throw new CursorFileException("This cursor can't be exported.");
            using (var stream = new MemoryStream())
            {
                using (var writer = JsonReaderWriterFactory.CreateJsonWriter(stream, new UTF8Encoding(false), false, true, "  "))
                    new DataContractJsonSerializer(typeof(Body)).WriteObject(writer,
                        new Body { Format = Format, Version = Version, Name = item.Name, Cursor = item.Cursor.WithImages() });
                return stream.ToArray();
            }
        }

        /// <summary>Throws <see cref="CursorFileException"/> for a file that can't be used.</summary>
        public static SavedCursor Read(string path)
        {
            byte[] json;
            try { json = SkinCatalogue.ReadLocal(path, MaxFile); }
            catch (InvalidDataException) { throw new CursorFileException(NotACursor); }
            catch (Exception e) { throw new CursorFileException("Couldn't read the file: " + e.Message); }
            return Parse(json);
        }

        internal static SavedCursor Parse(byte[] json)
        {
            var header = Deserialize<Header>(json);
            if (header.Format != Format || header.Version < 1) throw new CursorFileException(NotACursor);
            if (header.Version > Version)
                throw new CursorFileException("This cursor was exported by a newer version of wave cursor. Update this app to import it.");
            var body = Deserialize<Body>(json);
            var item = new SavedCursor
            {
                Name = body.Name == null ? null : new string(body.Name.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim(),
                Cursor = body.Cursor,
            };
            if (!Usable(item)) throw new CursorFileException(NotACursor);
            return item;
        }

        static T Deserialize<T>(byte[] json) where T : class
        {
            T value = null;
            try
            {
                var quotas = new XmlDictionaryReaderQuotas { MaxDepth = 16, MaxStringContentLength = MaxString };
                using (XmlDictionaryReader reader = JsonReaderWriterFactory.CreateJsonReader(json, quotas))
                    value = (T)new DataContractJsonSerializer(typeof(T)).ReadObject(reader);
            }
            catch { }
            if (value == null) throw new CursorFileException(NotACursor);
            return value;
        }

        /// <summary>
        /// The checks settings.json gets, then a full render: IsValid reads only a PNG's header, and this also finds
        /// damaged and invisible images.
        /// </summary>
        static bool Usable(SavedCursor item)
        {
            if (!item.IsValid()) return false;
            try { item.Cursor.ToPayload(); return true; }
            catch { return false; }
        }

        /// <summary>A file name to suggest for a cursor's name.</summary>
        public static string FileName(string name)
        {
            char[] bad = Path.GetInvalidFileNameChars();
            string file = new string(name.Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim(' ', '.');
            return (file.Length == 0 ? "cursor" : file) + Extension;
        }
    }
}
