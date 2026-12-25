using System;
using System.Collections.Generic;
using System.Drawing;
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
        [DataMember(Name = "size", Order = 1)] public int Size = DefaultSize;
        [DataMember(Name = "x", Order = 2)] public double X = .5;
        [DataMember(Name = "y", Order = 3)] public double Y = .5;
        [DataMember(Name = "corner", Order = 4)] public bool Corner;
        [DataMember(Name = "trail", Order = 5)] public bool Trail;
        [DataMember(Name = "image", Order = 6)] public string Image;
        [DataMember(Name = "tail", Order = 7)] public string Tail;
        [DataMember(Name = "trailLength", Order = 8)] public int TrailLength = CursorTrail.DefaultLife;
        [DataMember(Name = "trailWidth", Order = 9)] public int TrailWidth = CursorTrail.DefaultWidth;
        /// <summary>Replace every Windows pointer role (text, busy, resize…), not just the arrow and link.</summary>
        [DataMember(Name = "allPointers", Order = 10)] public bool AllPointers;
        /// <summary>Look: every one of these changes the pointer image, so needs a new trial. The stored images stay as drawn.</summary>
        [DataMember(Name = "hue", Order = 11)] public int Hue;
        [DataMember(Name = "saturation", Order = 12)] public int Saturation;
        [DataMember(Name = "brightness", Order = 13)] public int Brightness;
        [DataMember(Name = "opacity", Order = 14)] public int Opacity = 100;
        [DataMember(Name = "edge", Order = 15)] public int Edge;
        [DataMember(Name = "mirror", Order = 16)] public bool Mirror;
        /// <summary>Seconds for one trip round the colour wheel; 0 for a still cursor.</summary>
        [DataMember(Name = "cycle", Order = 17)] public int Cycle;
        /// <summary>With <see cref="AllPointers"/>: leave the text (I-beam) pointer as Windows draws it.</summary>
        [DataMember(Name = "keepText", Order = 18)] public bool KeepText;
        /// <summary>Trail options beyond length and width; like those, they change live.</summary>
        [DataMember(Name = "trailOpacity", Order = 19)] public int TrailOpacity = 100;
        [DataMember(Name = "trailFade", Order = 20)] public int TrailFade = 2;
        [DataMember(Name = "trailStyle", Order = 21)] public int TrailStyle;
        /// <summary>0: the cursor's main colour (a skin's trail texture: its own colours, turned by the cursor's hue).
        /// 1: <see cref="TrailHue"/>. 2: rainbow.</summary>
        [DataMember(Name = "trailColour", Order = 22)] public int TrailColour;
        [DataMember(Name = "trailHue", Order = 23)] public int TrailHue;
        [DataMember(Name = "click", Order = 24)] public int Click;
        /// <summary>0: the cursor's own main colour. 1: the trail's colour. 2: <see cref="ClickRgb"/>.</summary>
        [DataMember(Name = "clickColour", Order = 25)] public int ClickColour;
        [DataMember(Name = "clickRgb", Order = 26)] public int ClickRgb = DefaultClickRgb;
        /// <summary>Click effect size, length and opacity, and which buttons count (see <see cref="TrailTune"/>).</summary>
        [DataMember(Name = "clickSize", Order = 27)] public int ClickSize = TrailTune.DefaultClickSize;
        [DataMember(Name = "clickLength", Order = 28)] public int ClickLength = TrailTune.DefaultClickLength;
        [DataMember(Name = "clickOpacity", Order = 29)] public int ClickOpacity = TrailTune.DefaultClickOpacity;
        [DataMember(Name = "buttons", Order = 30)] public int Buttons;
        /// <summary>Shrink the pointer to <see cref="ShrinkSize"/> % while a button is held. Live, like the trail.</summary>
        [DataMember(Name = "shrink", Order = 31)] public bool Shrink;
        [DataMember(Name = "shrinkSize", Order = 32)] public int ShrinkSize = TrailTune.DefaultShrink;
        /// <summary>Seconds for one turn around the click point (a skin's CursorRotate), or 0. Part of the look: it needs a trial.</summary>
        [DataMember(Name = "spin", Order = 33)] public int Spin;
        /// <summary>Grow to <see cref="GrowSize"/> % while a button is held (a skin's CursorExpand). <see cref="Shrink"/> wins if both are set.</summary>
        [DataMember(Name = "grow", Order = 34)] public bool Grow;
        [DataMember(Name = "growSize", Order = 35)] public int GrowSize = TrailTune.DefaultGrow;

        public const int MinLevel = -100, MaxLevel = 100, MinOpacity = 30, MaxCycleSeconds = 20, MaxSpinSeconds = 20;
        public const int SkinSpin = 10; // seconds per turn in osu!
        public const int ColourMatch = 0, ColourCustom = 1, ColourRainbow = 2;
        public const int ClickMatchCursor = 0, ClickMatchTrail = 1, ClickCustom = 2, DefaultClickRgb = 0xFF80AB;

        public const int DefaultSize = 40; // the glow is part of it: the ring is about 29 px
        /// <summary>The click point of the built-in arrow (osu!wave's) that the app had up to 1.3.2, always drawn at the top left.</summary>
        const double ArrowX = 2.0 / 28, ArrowY = 2.0 / 30;

        public static CursorShape Default() { return new CursorShape(); }

        [OnDeserializing]
        void Defaults(StreamingContext context)
        {
            Name = "wave cursor"; Size = 30; X = ArrowX; Y = ArrowY; Corner = true;
            TrailLength = CursorTrail.DefaultLife; TrailWidth = CursorTrail.DefaultWidth; // missing in older files
            Opacity = 100; TrailOpacity = 100; TrailFade = 2; ClickRgb = DefaultClickRgb;
            ClickSize = TrailTune.DefaultClickSize; ClickLength = TrailTune.DefaultClickLength;
            ClickOpacity = TrailTune.DefaultClickOpacity; ShrinkSize = TrailTune.DefaultShrink; GrowSize = TrailTune.DefaultGrow;
        }

        /// <summary>
        /// A cursor saved with the built-in arrow gets today's round one: its click point moves to the middle, and it grows
        /// by a third because the ring fills less of the image than the arrow did.
        /// </summary>
        [OnDeserialized]
        void ReplaceArrow(StreamingContext context)
        {
            if (Image != null || !Corner || Math.Abs(X - ArrowX) > 1e-3 || Math.Abs(Y - ArrowY) > 1e-3) return;
            Corner = false;
            X = Y = .5;
            if (Size >= 16 && Size <= 128) Size = Math.Min(128, (int)Math.Floor(Size * 4 / 3.0 + .5));
        }

        public CursorShape Clone() { return (CursorShape)MemberwiseClone(); }

        /// <summary>A new image, tail, size, hotspot, look or set of pointers needs its own trial (shapeChanged() in osu!wave).</summary>
        public bool SameShape(CursorShape other)
        {
            return other != null && Image == other.Image && Tail == other.Tail && Size == other.Size && X == other.X && Y == other.Y &&
                   AllPointers == other.AllPointers && KeepText == other.KeepText && Hue == other.Hue &&
                   Saturation == other.Saturation && Brightness == other.Brightness && Opacity == other.Opacity &&
                   Edge == other.Edge && Mirror == other.Mirror && Cycle == other.Cycle && Spin == other.Spin;
        }

        /// <summary>Everything that changes live, without a trial.</summary>
        public bool SameTrail(CursorShape other)
        {
            return Trail == other.Trail && TrailLength == other.TrailLength && TrailWidth == other.TrailWidth &&
                   TrailOpacity == other.TrailOpacity && TrailFade == other.TrailFade && TrailStyle == other.TrailStyle &&
                   TrailColour == other.TrailColour && TrailHue == other.TrailHue && Click == other.Click &&
                   ClickColour == other.ClickColour && ClickRgb == other.ClickRgb && ClickSize == other.ClickSize &&
                   ClickLength == other.ClickLength && ClickOpacity == other.ClickOpacity && Buttons == other.Buttons &&
                   Shrink == other.Shrink && ShrinkSize == other.ShrinkSize && Grow == other.Grow && GrowSize == other.GrowSize;
        }

        public void CopyTrailFrom(CursorShape other)
        {
            Trail = other.Trail; TrailLength = other.TrailLength; TrailWidth = other.TrailWidth;
            TrailOpacity = other.TrailOpacity; TrailFade = other.TrailFade; TrailStyle = other.TrailStyle;
            TrailColour = other.TrailColour; TrailHue = other.TrailHue; Click = other.Click;
            ClickColour = other.ClickColour; ClickRgb = other.ClickRgb; ClickSize = other.ClickSize;
            ClickLength = other.ClickLength; ClickOpacity = other.ClickOpacity; Buttons = other.Buttons;
            Shrink = other.Shrink; ShrinkSize = other.ShrinkSize; Grow = other.Grow; GrowSize = other.GrowSize;
        }

        public Look Look()
        {
            return new Look { Hue = Hue, Saturation = Saturation, Brightness = Brightness, Opacity = Opacity, Edge = Edge, Mirror = Mirror };
        }

        /// <summary>The trail options as the helper takes them: the colour choice becomes a hue, a rainbow switch and, to match the cursor, a colour.</summary>
        public TrailTune Tune() { return Tune(true); }

        /// <param name="sample">False leaves "match cursor" unresolved (-1), so checking a shape never draws it.</param>
        TrailTune Tune(bool sample)
        {
            return new TrailTune
            {
                Life = TrailLength, Width = TrailWidth, Opacity = TrailOpacity, Fade = TrailFade, Style = TrailStyle,
                Hue = TrailColour == ColourCustom ? TrailHue : Hue, Rainbow = TrailColour == ColourRainbow, Click = Click,
                ClickRgb = ClickColour == ClickCustom ? ClickRgb : ClickColour == ClickMatchTrail || !sample ? -1 : CursorColour(),
                ClickSize = ClickSize, ClickLength = ClickLength, ClickOpacity = ClickOpacity, Buttons = Buttons,
                Shrink = Shrink ? ShrinkSize : Grow ? GrowSize : TrailTune.ShrinkOff,
                TrailRgb = TrailColour == ColourMatch && sample ? CursorColour() : -1,
            };
        }

        static string colourKey;
        static int colourValue;

        /// <summary>
        /// The cursor's main colour as 0xRRGGBB, recoloured by its look. An outline or shadow is decoration, so it is
        /// left out, as are opacity and mirroring. Kept for the last cursor asked about.
        /// </summary>
        public int CursorColour()
        {
            string key = (Image ?? "") + "|" + Hue + "|" + Saturation + "|" + Brightness;
            if (key == colourKey) return colourValue;
            int rgb;
            try
            {
                Look look = Look();
                look.Opacity = 100;
                look.Mirror = false;
                look.Edge = WaveCursor.Look.EdgeNone;
                using (CursorArt art = Art())
                    rgb = CursorRenderer.MainColour(CursorRenderer.Render(art, 32, look)).ToArgb() & 0xFFFFFF;
            }
            catch { rgb = DefaultClickRgb; }
            colourKey = key;
            colourValue = rgb;
            return rgb;
        }

        public bool IsValid()
        {
            return Size >= 16 && Size <= 128 && Unit(X) && Unit(Y) && Name != null && Name.Length <= 260 &&
                   Tune(false).IsValid() && TrailHue >= CursorRenderer.MinHue && TrailHue <= CursorRenderer.MaxHue &&
                   TrailColour >= ColourMatch && TrailColour <= ColourRainbow &&
                   ClickColour >= ClickMatchCursor && ClickColour <= ClickCustom && ClickRgb >= 0 && ClickRgb <= 0xFFFFFF &&
                   ShrinkSize >= TrailTune.MinShrink && ShrinkSize <= TrailTune.MaxShrink &&
                   GrowSize >= TrailTune.MinGrow && GrowSize <= TrailTune.MaxGrow &&
                   Hue >= CursorRenderer.MinHue && Hue <= CursorRenderer.MaxHue &&
                   Saturation >= MinLevel && Saturation <= MaxLevel && Brightness >= MinLevel && Brightness <= MaxLevel &&
                   Opacity >= MinOpacity && Opacity <= 100 && Edge >= WaveCursor.Look.EdgeNone && Edge <= WaveCursor.Look.EdgeShadow &&
                   Cycle >= 0 && Cycle <= MaxCycleSeconds && Spin >= 0 && Spin <= MaxSpinSeconds &&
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
            var payload = new CursorPayload
            {
                Trail = Trail, Tune = Tune(), Cycle = Cycle * 1000, Spin = Spin * 1000,
                Roles = !AllPointers ? CursorPayload.RolesTwo : KeepText ? CursorPayload.RolesMost : CursorPayload.RolesAll,
            };
            Look look = Look();
            using (CursorArt art = Art())
                payload.Image = CursorRenderer.Render(art, Size, look);
            payload.X = look.HotX(Size, X);
            payload.Y = look.HotY(Size, Y);
            string texture = TrailTexture();
            if (texture != null)
                using (CursorArt tail = BitmapArt.FromPng(Convert.FromBase64String(texture)))
                    payload.Tail = CursorRenderer.RenderTail(tail);
            return payload;
        }

        /// <summary>The gallery's picture of the cursor, with its look, as a PNG, or null if it can't be drawn.</summary>
        public byte[] Thumbnail(int size)
        {
            try { using (CursorArt art = Art()) return CursorRenderer.ToPng(CursorRenderer.Render(art, size, Look())); }
            catch { return null; }
        }

        /// <summary>Puts the click point at the centre of what the cursor draws (see CursorRenderer.VisualCentre).</summary>
        public void Centre()
        {
            Corner = false;
            X = Y = .5;
            if (Image == null) return;
            try
            {
                using (CursorArt art = Art())
                {
                    PointF c = CursorRenderer.VisualCentre(CursorRenderer.Render(art, 128));
                    X = Math.Round(c.X, 4);
                    Y = Math.Round(c.Y, 4);
                }
            }
            catch { }
        }

        /// <summary>True when the click point is where <see cref="Centre"/> puts it.</summary>
        public bool IsCentred()
        {
            CursorShape centred = Clone();
            centred.Centre();
            return !Corner && Math.Abs(X - centred.X) < 1e-3 && Math.Abs(Y - centred.Y) < 1e-3;
        }

        public CursorArt Art()
        {
            return Image == null ? (CursorArt)BuiltinArt.Cursor() : BitmapArt.FromPng(Convert.FromBase64String(Image));
        }

        static string builtinTrail;

        /// <summary>The trail image as a base64 PNG: the skin's, the built-in cursor's own, or null for a skin without one.</summary>
        public string TrailTexture()
        {
            if (Image != null || Tail != null) return Tail;
            if (builtinTrail == null)
                using (BuiltinArt trail = BuiltinArt.Trail())
                    builtinTrail = Convert.ToBase64String(CursorRenderer.ToPng(CursorRenderer.Render(trail, 64)));
            return builtinTrail;
        }

        /// <summary>A copy that holds its images even for the built-in cursor, whose drawing differs between versions of the app.</summary>
        public CursorShape WithImages()
        {
            CursorShape shape = Clone();
            if (Image != null) return shape;
            using (CursorArt art = Art())
                shape.Image = Convert.ToBase64String(CursorRenderer.ToPng(CursorRenderer.Render(art, 128)));
            shape.Tail = TrailTexture();
            return shape;
        }

        /// <summary>Port of choose() in osu!wave src/cursor.js: a skin becomes a 128 px image plus 64 px tail.</summary>
        public static CursorShape FromSkin(SkinData skin, CursorShape current)
        {
            CursorShape shape = current.Clone();
            shape.Name = skin.Name;
            using (BitmapArt image = BitmapArt.FromPng(skin.Base.Png))
            using (BitmapArt middle = skin.Middle == null ? null : BitmapArt.FromPng(skin.Middle.Png))
            {
                double ratio = skin.MiddleRatio;
                Pixels pixels = CursorRenderer.Render(image, 128, middle, ratio);
                // Validate at the smallest selectable size too.
                CursorRenderer.Render(image, 16, middle, ratio);
                shape.Image = Convert.ToBase64String(CursorRenderer.ToPng(pixels));
            }
            shape.Corner = !skin.Centered;
            shape.X = shape.Y = 0;
            if (skin.Centered) shape.Centre();
            shape.Spin = skin.Rotate ? SkinSpin : 0;
            shape.Grow = skin.Expand && !shape.Shrink; // someone who chose to shrink keeps that for every skin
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
        /// <summary>Saved cursors, shown in the Customise menu and the tray menu.</summary>
        [DataMember(Name = "saved", Order = 6)] public List<SavedCursor> Saved = new List<SavedCursor>();
        /// <summary>Global shortcut that turns the cursor on and off: RegisterHotKey modifiers and virtual key, 0 for none.</summary>
        [DataMember(Name = "hotkeyModifiers", Order = 7)] public int HotkeyModifiers;
        [DataMember(Name = "hotkeyKey", Order = 8)] public int HotkeyKey;
        /// <summary>Off until the user turns it on: the only thing in the app that goes online.</summary>
        [DataMember(Name = "checkUpdates", Order = 9)] public bool CheckUpdates;
        [DataMember(Name = "lastUpdateCheck", Order = 10)] public long LastUpdateCheck; // UTC ticks
        /// <summary>Update from the nightly pre-release (every passing push to main) instead of stable releases.</summary>
        [DataMember(Name = "nightly", Order = 11)] public bool Nightly;
        /// <summary>Global shortcut that switches to the next saved cursor, like <see cref="HotkeyKey"/>.</summary>
        [DataMember(Name = "nextModifiers", Order = 12)] public int NextModifiers;
        [DataMember(Name = "nextKey", Order = 13)] public int NextKey;
        /// <summary>With <see cref="ApplyAtSignIn"/>: put on a random saved cursor that was kept before, not the last one.</summary>
        [DataMember(Name = "randomAtSignIn", Order = 14)] public bool RandomAtSignIn;
        /// <summary>The tour is still to be shown. Only a first run sets it: a file from an older version doesn't have it.</summary>
        [DataMember(Name = "tour", Order = 15)] public bool Tour;

        public const int MaxSaved = 24;

        public static string DefaultPath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    AppInfo.SettingsFolder, "settings.json");
            }
        }

        /// <summary>
        /// Something in the file couldn't be read or used, so these settings hold less than it does.
        /// The first <see cref="Save"/> then keeps a copy of the file before replacing it.
        /// </summary>
        internal bool Incomplete { get; private set; }

        /// <summary><paramref name="name"/>, or "name (2)" and so on when a saved cursor already has it.</summary>
        internal string FreeName(string name)
        {
            string free = name;
            for (int n = 2; Saved.Any(c => string.Equals(c.Name, free, StringComparison.OrdinalIgnoreCase)); n++)
            {
                string suffix = " (" + n + ")";
                free = name.Substring(0, Math.Min(name.Length, SavedCursor.MaxName - suffix.Length)).TrimEnd() + suffix;
            }
            return free;
        }

        /// <summary>
        /// Remembers that <paramref name="shape"/> was kept, for every saved cursor with that pointer: it is known to
        /// work, so it can go on without the trial. True if that is news.
        /// </summary>
        internal bool MarkKept(CursorShape shape)
        {
            bool news = false;
            foreach (SavedCursor c in Saved)
                if (!c.Kept && c.Cursor.SameShape(shape)) c.Kept = news = true;
            return news;
        }

        /// <summary>
        /// The saved cursor after <paramref name="last"/>, or, when that is gone, after the one that is applied; the
        /// first one if neither is saved. Null with nothing saved.
        /// </summary>
        internal SavedCursor NextSaved(SavedCursor last)
        {
            if (Saved.Count == 0) return null;
            int at = last == null ? -1 : Saved.IndexOf(last);
            if (at < 0) at = Saved.FindIndex(c => c.Cursor.SameShape(Applied) && c.Cursor.SameTrail(Applied));
            if (at < 0) at = Saved.FindIndex(c => c.Cursor.SameShape(Applied));
            return Saved[(at + 1) % Saved.Count];
        }

        /// <summary>A random saved cursor that was kept before, not the applied one if there is a choice. Null if there is none.</summary>
        internal SavedCursor RandomSaved(Random random)
        {
            List<SavedCursor> kept = Saved.Where(c => c.Kept).ToList();
            List<SavedCursor> others = kept.Where(c => !c.Cursor.SameShape(Applied) || !c.Cursor.SameTrail(Applied)).ToList();
            if (others.Count > 0) kept = others;
            return kept.Count == 0 ? null : kept[random.Next(kept.Count)];
        }

        static bool BadHotkey(int modifiers, int key) { return modifiers < 0 || modifiers > 15 || key < 0 || key > 255; }

        static AppSettings Unreadable() { return new AppSettings { Incomplete = true }; }

        /// <summary>Puts defaults in place of invalid values and drops invalid saved cursors, keeping everything else.</summary>
        void Repair()
        {
            if (Applied == null || !Applied.IsValid())
            {
                Applied = CursorShape.Default();
                KeptOnce = false; // the cursor that was kept is gone, so nothing may skip the trial
                Incomplete = true;
            }
            if (StableRoots == null) { StableRoots = new List<string>(); Incomplete = true; }
            if (Saved == null) { Saved = new List<SavedCursor>(); Incomplete = true; }
            int dropped = StableRoots.RemoveAll(r => string.IsNullOrWhiteSpace(r) || r.Length >= 1024) +
                          Saved.RemoveAll(c => c == null || !c.IsValid());
            if (StableRoots.Count > 32) { StableRoots.RemoveRange(32, StableRoots.Count - 32); dropped++; }
            if (Saved.Count > MaxSaved) { Saved.RemoveRange(MaxSaved, Saved.Count - MaxSaved); dropped++; }
            if (dropped > 0) Incomplete = true;
            if (BadHotkey(HotkeyModifiers, HotkeyKey)) { HotkeyModifiers = HotkeyKey = 0; Incomplete = true; }
            if (BadHotkey(NextModifiers, NextKey)) { NextModifiers = NextKey = 0; Incomplete = true; }
            if (KeptOnce) MarkKept(Applied); // files from before 1.4.0 don't say which saved cursors were kept
            if (LastUpdateCheck < 0 || LastUpdateCheck > DateTime.MaxValue.Ticks) LastUpdateCheck = 0;
        }

        /// <summary>
        /// A missing file gives defaults, and so does one that is corrupt or stays locked, but those are marked
        /// <see cref="Incomplete"/>. A readable file loses only its invalid parts.
        /// </summary>
        public static AppSettings Load(string path = null)
        {
            path = path ?? DefaultPath;
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    byte[] json = File.ReadAllBytes(path);
                    return json.Length > 32 * 1024 * 1024 ? Unreadable() : Parse(json); // room for every saved cursor
                }
                catch (FileNotFoundException) { return new AppSettings { Tour = true }; }
                catch (DirectoryNotFoundException) { return new AppSettings { Tour = true }; }
                catch (Exception)
                {
                    // Probably held for a moment by a virus scanner, backup or sync tool.
                    if (attempt >= 5) return Unreadable();
                    System.Threading.Thread.Sleep(100);
                }
            }
        }

        internal static AppSettings Parse(byte[] json)
        {
            try
            {
                using (var stream = new MemoryStream(json))
                {
                    var settings = (AppSettings)Serializer().ReadObject(stream);
                    if (settings == null || settings.Version != 1) return Unreadable();
                    settings.Repair();
                    return settings;
                }
            }
            catch { return Unreadable(); }
        }

        /// <summary>
        /// Writes to a temp file, then swaps it in, so a crash never leaves half a file. A file that couldn't be fully
        /// loaded is first copied to settings.json.&lt;time&gt;.bad; if that fails, it isn't replaced.
        /// </summary>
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
            if (Incomplete)
            {
                if (File.Exists(path)) File.Copy(path, path + "." + DateTime.Now.ToString("yyyyMMdd-HHmmssfff", System.Globalization.CultureInfo.InvariantCulture) + ".bad");
                Incomplete = false;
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
            Saved = new List<SavedCursor>();
        }
    }

    /// <summary>A cursor the user saved under a name.</summary>
    [DataContract]
    internal sealed class SavedCursor
    {
        [DataMember(Name = "name", Order = 0)] public string Name;
        [DataMember(Name = "cursor", Order = 1)] public CursorShape Cursor;
        /// <summary>This pointer was kept once, so it may skip the trial. Never exported: a file from someone else starts with one.</summary>
        [DataMember(Name = "kept", Order = 2)] public bool Kept;

        public const int MaxName = 60;

        public bool IsValid() { return !string.IsNullOrWhiteSpace(Name) && Name.Length <= MaxName && Cursor != null && Cursor.IsValid(); }
    }
}
