using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace WaveCursor
{
    /// <summary>
    /// A cursor as the user designed it. Holds rendered images (128 px cursor, 64 px tail), never skin paths,
    /// so it keeps working after the skin is moved or deleted.
    /// </summary>
    [DataContract]
    internal sealed class CursorShape
    {
        [DataMember(Name = "name", Order = 0)] public string Name = "wave cursor";
        [DataMember(Name = "size", Order = 1)] public int Size = 30;
        [DataMember(Name = "x", Order = 2)] public double X = BuiltinArt.ArrowX;
        [DataMember(Name = "y", Order = 3)] public double Y = BuiltinArt.ArrowY;
        [DataMember(Name = "corner", Order = 4)] public bool Corner = true;
        [DataMember(Name = "trail", Order = 5)] public bool Trail;
        [DataMember(Name = "image", Order = 6)] public string Image;
        [DataMember(Name = "tail", Order = 7)] public string Tail;
        [DataMember(Name = "trailLength", Order = 8)] public int TrailLength = CursorTrail.DefaultLife;
        [DataMember(Name = "trailWidth", Order = 9)] public int TrailWidth = CursorTrail.DefaultWidth;
        /// <summary>Replace every Windows pointer role (text, busy, resize…), not just the arrow and link.</summary>
        [DataMember(Name = "allPointers", Order = 10)] public bool AllPointers;
        /// <summary>Hue shift in degrees for the cursor, hand and trail. The stored images stay unshifted.</summary>
        [DataMember(Name = "hue", Order = 11)] public int Hue;

        public static CursorShape Default() { return new CursorShape(); }

        [OnDeserializing]
        void Defaults(StreamingContext context)
        {
            Name = "wave cursor"; Size = 30; X = BuiltinArt.ArrowX; Y = BuiltinArt.ArrowY; Corner = true;
            TrailLength = CursorTrail.DefaultLife; TrailWidth = CursorTrail.DefaultWidth; // missing in older files
        }

        public CursorShape Clone() { return (CursorShape)MemberwiseClone(); }

        /// <summary>A new image, tail, size or hotspot needs its own trial (shapeChanged() in osu!wave).</summary>
        public bool SameShape(CursorShape other)
        {
            return other != null && Image == other.Image && Tail == other.Tail && Size == other.Size && X == other.X && Y == other.Y &&
                   AllPointers == other.AllPointers && Hue == other.Hue;
        }

        public bool IsValid()
        {
            return Size >= 16 && Size <= 128 && Unit(X) && Unit(Y) && Name != null && Name.Length <= 260 &&
                   TrailLength >= CursorTrail.MinLife && TrailLength <= CursorTrail.MaxLife &&
                   TrailWidth >= CursorTrail.MinWidth && TrailWidth <= CursorTrail.MaxWidth &&
                   Hue >= CursorRenderer.MinHue && Hue <= CursorRenderer.MaxHue &&
                   (Image == null || PngSize(Image) == 128) && (Tail == null || PngSize(Tail) == 64);
        }

        static bool Unit(double v) { return !double.IsNaN(v) && !double.IsInfinity(v) && v >= 0 && v <= 1; }

        /// <summary>Square size of a base64 PNG, or -1 when it isn't one.</summary>
        internal static int PngSize(string base64)
        {
            if (base64.Length > 130000) return -1;
            try
            {
                byte[] png = Convert.FromBase64String(base64);
                SkinCatalogue.CheckPng(png);
                int w = png[16] << 24 | png[17] << 16 | png[18] << 8 | png[19];
                int h = png[20] << 24 | png[21] << 16 | png[22] << 8 | png[23];
                return w == h ? w : -1;
            }
            catch { return -1; }
        }

        /// <summary>Renders the shape for the helper. Throws if the image is unusable.</summary>
        public CursorPayload ToPayload()
        {
            var payload = new CursorPayload { Trail = Trail, TrailLength = TrailLength, TrailWidth = TrailWidth, AllPointers = AllPointers,
                                             DotColor = CursorRenderer.ShiftHue(CursorRenderer.DotColor, Hue) };
            using (CursorArt art = Art())
                payload.Image = CursorRenderer.ShiftHue(CursorRenderer.Render(art, Size), Hue);
            payload.X = CursorResource.Hotspot(Size, X);
            payload.Y = CursorResource.Hotspot(Size, Y);
            if (Image == null)
                using (BuiltinArt target = BuiltinArt.Target())
                    payload.Hand = CursorRenderer.ShiftHue(CursorRenderer.Render(target, 26), Hue);
            if (Tail != null)
                using (CursorArt tail = BitmapArt.FromPng(Convert.FromBase64String(Tail)))
                    payload.Tail = CursorRenderer.RenderTail(tail, Hue);
            return payload;
        }

        public CursorArt Art()
        {
            return Image == null ? (CursorArt)BuiltinArt.Arrow() : BitmapArt.FromPng(Convert.FromBase64String(Image));
        }

        /// <summary>Port of choose() in osu!wave src/cursor.js: a skin becomes a 128 px image plus 64 px tail.</summary>
        public static CursorShape FromSkin(SkinData skin, CursorShape current)
        {
            CursorShape shape = current.Clone();
            shape.Name = skin.Name;
            using (BitmapArt image = BitmapArt.FromPng(skin.Base.Png))
            using (BitmapArt middle = skin.Middle == null ? null : BitmapArt.FromPng(skin.Middle.Png))
            {
                double ratio = skin.Middle == null ? 1 : (double)skin.Base.Scale / skin.Middle.Scale;
                Pixels pixels = CursorRenderer.Render(image, 128, middle, ratio);
                // Validate at the smallest selectable size too.
                CursorRenderer.Render(image, 16, middle, ratio);
                shape.Image = Convert.ToBase64String(CursorRenderer.ToPng(pixels));
            }
            shape.Corner = !skin.Centered;
            shape.X = shape.Y = skin.Centered ? .5 : 0;
            shape.Tail = null;
            if (skin.Trail != null)
            {
                try
                {
                    using (BitmapArt trail = BitmapArt.FromPng(skin.Trail.Png))
                        shape.Tail = Convert.ToBase64String(CursorRenderer.ToPng(CursorRenderer.Render(trail, 64)));
                }
                catch { }
            }
            return shape;
        }
    }

    [DataContract]
    internal sealed class AppSettings
    {
        [DataMember(Name = "version", Order = 0)] public int Version = 1;
        [DataMember(Name = "applied", Order = 1)] public CursorShape Applied = CursorShape.Default();
        [DataMember(Name = "keptOnce", Order = 2)] public bool KeptOnce;
        [DataMember(Name = "applyAtSignIn", Order = 3)] public bool ApplyAtSignIn;
        [DataMember(Name = "stableRoots", Order = 4)] public List<string> StableRoots = new List<string>();
        [DataMember(Name = "language", Order = 5)] public string Language = "auto";

        public static string DefaultPath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    AppInfo.SettingsFolder, "settings.json");
            }
        }

        bool IsValid()
        {
            return Version == 1 && Applied != null && Applied.IsValid() && StableRoots != null && StableRoots.Count <= 32 &&
                   StableRoots.All(r => !string.IsNullOrWhiteSpace(r) && r.Length < 1024) && Language != null;
        }

        /// <summary>Any missing, corrupt or out-of-range file gives defaults.</summary>
        public static AppSettings Load(string path = null)
        {
            try
            {
                byte[] json = File.ReadAllBytes(path ?? DefaultPath);
                if (json.Length > 1024 * 1024) return new AppSettings();
                return Parse(json);
            }
            catch { return new AppSettings(); }
        }

        internal static AppSettings Parse(byte[] json)
        {
            try
            {
                using (var stream = new MemoryStream(json))
                {
                    var settings = (AppSettings)Serializer().ReadObject(stream);
                    return settings != null && settings.IsValid() ? settings : new AppSettings();
                }
            }
            catch { return new AppSettings(); }
        }

        /// <summary>Writes to a temp file, then swaps it in, so a crash never leaves half a file.</summary>
        public void Save(string path = null)
        {
            path = path ?? DefaultPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".tmp";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = JsonReaderWriterFactory.CreateJsonWriter(stream, Encoding.UTF8, false, true, "  "))
            {
                Serializer().WriteObject(writer, this);
                writer.Flush();
                stream.Flush(true);
            }
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }

        static DataContractJsonSerializer Serializer() { return new DataContractJsonSerializer(typeof(AppSettings)); }

        [OnDeserializing]
        void Defaults(StreamingContext context)
        {
            // DataContract skips constructors and field initialisers.
            Version = 1;
            Applied = CursorShape.Default();
            StableRoots = new List<string>();
            Language = "auto";
        }
    }
}
