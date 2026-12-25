using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WaveCursor
{
    /// <summary>What the tray needs from a settings window.</summary>
    internal interface ICursorEditor
    {
        CursorShape Draft { get; }
        void OnSessionState();
    }

    /// <summary>
    /// The cursor editor as osu!wave draws it: its dialog markup, CSS and editor script (web/*), shown in WebView2.
    /// The page only draws and reports; skins, settings and the Windows session stay in this process.
    /// Pages come from resources inside the exe at https://wavecursor.example/; nothing else can load.
    /// Not a .local name: Chromium resolves those over mDNS first, which stalled page loads by about 2 seconds.
    /// </summary>
    internal sealed class WebSettingsForm : Form, ICursorEditor
    {
        const string Origin = "https://wavecursor.example/";
        const string BadSkin = "Could not load cursor. Choose a skin with cursor.png or a visible PNG up to 1024 × 1024 and 2 MB.";
        const int CssWidth = 450;

        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessageW(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        readonly TrayApp app;
        readonly WebView2 web = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Theme.Panel };
        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
        // The lists as the page has them. Its messages and picture addresses carry the list's number, so an index from
        // before a list changed is never looked up in the new one. Numbers start at the time: no address is used twice.
        List<SkinEntry> entries = new List<SkinEntry>();
        List<CursorShape> savedShapes = new List<CursorShape>();
        long listed = DateTime.UtcNow.Ticks / 10000, skinList, savedList;
        /// <summary>Pictures drawn at a time, so a fast scroll through many skins leaves the processor some room.</summary>
        readonly System.Threading.SemaphoreSlim drawing = new System.Threading.SemaphoreSlim(3);
        int cssHeight = 640;
        bool ready;

        public CursorShape Draft { get; private set; }

        /// <summary>True when the Edge WebView2 runtime is installed (always on Windows 11).</summary>
        public static bool Available
        {
            get
            {
                try { return !string.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString()); }
                catch { return false; }
            }
        }

        public WebSettingsForm(TrayApp app)
        {
            this.app = app;
            Draft = app.Settings.Applied.Clone();
            Text = AppInfo.Name;
            BackColor = Theme.Panel;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            Controls.Add(web);
            FitToPage();
            app.SettingsChanged += OnAppSettingsChanged;
            app.StartupChanged += OnStartupChanged;
            app.SavedChanged += OnSavedChanged;
            app.UpdateChanged += OnUpdateChanged;
            DpiChanged += (s, e) => FitToPage();
            Load += async (s, e) => await Start();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                p.ClassStyle |= 0x20000;   // CS_DROPSHADOW
                p.Style |= 0x00020000;     // WS_MINIMIZEBOX, so the taskbar button can minimise it
                return p;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int round = 2; // DWMWCP_ROUND on Windows 11
            try { DwmSetWindowAttribute(Handle, 33, ref round, 4); } catch (DllNotFoundException) { }
            Theme.DarkTitleBar(Handle);
        }

        void FitToPage()
        {
            float scale = DeviceDpi / 96f;
            // Before the window exists it will be centred on the pointer's screen. Asking for its handle here would create it too early.
            Rectangle area = (IsHandleCreated ? Screen.FromHandle(Handle) : Screen.FromPoint(MousePosition)).WorkingArea;
            Rectangle fitted = Fit(Location, new Size((int)Math.Ceiling(CssWidth * scale), (int)Math.Ceiling(cssHeight * scale)), area);
            if (IsHandleCreated && WindowState == FormWindowState.Normal) Bounds = fitted;
            else ClientSize = fitted.Size;
        }

        /// <summary>
        /// The window for a page of <paramref name="size"/>: no taller than the screen's working area (the page scrolls
        /// then), and moved up if its bottom would be below it.
        /// </summary>
        internal static Rectangle Fit(Point location, Size size, Rectangle area)
        {
            int height = Math.Min(size.Height, area.Height);
            int top = Math.Max(area.Top, Math.Min(location.Y, area.Bottom - height));
            return new Rectangle(location.X, top, size.Width, height);
        }

        async System.Threading.Tasks.Task Start()
        {
            try
            {
                string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.SettingsFolder, "WebView2");
                CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync(null, data);
                await web.EnsureCoreWebView2Async(environment);
            }
            catch (Exception e)
            {
                MessageBox.Show(this, "The settings window couldn't start WebView2: " + e.Message, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                Close();
                return;
            }
            CoreWebView2 core = web.CoreWebView2;
            CoreWebView2Settings settings = core.Settings;
#if !DEBUG
            settings.AreDevToolsEnabled = false;
#endif
            settings.AreDefaultContextMenusEnabled = false;
            settings.IsStatusBarEnabled = false;
            settings.IsZoomControlEnabled = false;
            settings.AreBrowserAcceleratorKeysEnabled = false;
            settings.IsGeneralAutofillEnabled = false;
            settings.IsPasswordAutosaveEnabled = false;
            core.AddWebResourceRequestedFilter(Origin + "*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += Serve;
            core.NavigationStarting += (s, e) => { if (!e.Uri.StartsWith(Origin, StringComparison.Ordinal)) e.Cancel = true; };
            core.NewWindowRequested += (s, e) => e.Handled = true;
            core.WebMessageReceived += Received;
            core.Navigate(Origin + "editor.html");
        }

        // ------------------------------------------------------------ page files

        static readonly Dictionary<string, string> Types = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { ".html", "text/html; charset=utf-8" }, { ".css", "text/css; charset=utf-8" }, { ".js", "text/javascript; charset=utf-8" },
            { ".svg", "image/svg+xml" }, { ".woff2", "font/woff2" },
        };

        void Serve(object sender, CoreWebView2WebResourceRequestedEventArgs e)
        {
            string path = new Uri(e.Request.Uri).AbsolutePath.TrimStart('/');
            if (path.StartsWith("thumb/", StringComparison.Ordinal)) { ServeThumbnail(path, e); return; }
            Stream stream = path.Length == 0 || path.Contains("..") ? null :
                Assembly.GetExecutingAssembly().GetManifestResourceStream("web/" + path);
            string type;
            if (stream == null || !Types.TryGetValue(Path.GetExtension(path), out type))
            {
                if (stream != null) stream.Dispose();
                e.Response = web.CoreWebView2.Environment.CreateWebResourceResponse(null, 404, "Not Found", "");
                return;
            }
            e.Response = web.CoreWebView2.Environment.CreateWebResourceResponse(stream, 200, "OK",
                "Content-Type: " + type + "\r\nCache-Control: no-store");
        }

        const int ThumbnailSize = 96; // shown at 48 CSS px, so sharp up to 200 % scaling

        /// <summary>thumb/skin/(list)/(index) or thumb/saved/(list)/(index), drawn off the UI thread.</summary>
        async void ServeThumbnail(string path, CoreWebView2WebResourceRequestedEventArgs e)
        {
            CoreWebView2Environment environment = web.CoreWebView2.Environment;
            Func<byte[]> draw = ThumbnailSource(path, skinList, entries, savedList, savedShapes);
            if (draw == null) { e.Response = environment.CreateWebResourceResponse(null, 404, "Not Found", ""); return; }
            try
            {
                using (e.GetDeferral())
                {
                    byte[] png = null;
                    await drawing.WaitAsync();
                    try { png = await System.Threading.Tasks.Task.Run(draw); }
                    finally { drawing.Release(); }
                    if (IsDisposed) return;
                    e.Response = png == null ? environment.CreateWebResourceResponse(null, 404, "Not Found", "") :
                        environment.CreateWebResourceResponse(new MemoryStream(png), 200, "OK", "Content-Type: image/png\r\nCache-Control: no-store");
                }
            }
            catch (Exception) { } // the window closed meanwhile, and WebView2 with it
        }

        /// <summary>What draws the picture at <paramref name="path"/>, or null if there is none.</summary>
        internal static Func<byte[]> ThumbnailSource(string path, long skinList, List<SkinEntry> skins, long savedList, List<CursorShape> saved)
        {
            string[] parts = path.Split('/');
            long list;
            int index;
            if (parts.Length != 4 || !long.TryParse(parts[2], out list) || !int.TryParse(parts[3], out index) || index < 0) return null;
            if (parts[1] == "skin" && list == skinList && index < skins.Count)
            {
                string file = skins[index].CursorPath;
                return () => SkinCatalogue.Thumbnail(file, ThumbnailSize);
            }
            if (parts[1] == "saved" && list == savedList && index < saved.Count)
            {
                CursorShape shape = saved[index];
                return () => shape.Thumbnail(ThumbnailSize);
            }
            return null;
        }

        // ------------------------------------------------------------ messages

        void Post(string type, Dictionary<string, object> data = null)
        {
            if (!ready || web.CoreWebView2 == null) return;
            var message = data ?? new Dictionary<string, object>();
            message["type"] = type;
            web.CoreWebView2.PostWebMessageAsJson(json.Serialize(message));
        }

        void Received(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            if (!e.Source.StartsWith(Origin, StringComparison.Ordinal)) return;
            Dictionary<string, object> m;
            try { m = json.Deserialize<Dictionary<string, object>>(e.WebMessageAsJson); }
            catch { return; }
            object type;
            if (m == null || !m.TryGetValue("type", out type)) return;
            switch (type as string)
            {
                case "ready":
                    ready = true;
                    Post("lazer", new Dictionary<string, object> { { "on", SkinCatalogue.LazerDetected() } });
                    ListSkins();
                    SendDraft();
                    OnSessionState();
                    SendStartup(null);
                    SendSaved();
                    SendHotkey(null);
                    SendNextHotkey(null);
                    Post("about", new Dictionary<string, object> { { "version", AppInfo.Version } });
                    SendUpdate();
                    if (app.Settings.Tour) Post("tour");
                    break;
                case "tourShown": // once is enough, however far it gets
                    if (app.Settings.Tour) { app.Settings.Tour = false; app.SaveSettings(); }
                    break;
                case "height":
                    cssHeight = Math.Max(200, Math.Min(2000, Number(m, "h", cssHeight)));
                    FitToPage();
                    break;
                case "drag":
                    ReleaseCapture();
                    SendMessageW(Handle, 0xA1, (IntPtr)2, IntPtr.Zero); // WM_NCLBUTTONDOWN, HTCAPTION
                    break;
                case "change": Change(m); break;
                case "pick":
                    int index = Number(m, "index", -1);
                    if (Listed(m, skinList) && index >= 0 && index < entries.Count) Choose(entries[index].CursorPath);
                    break;
                case "open": OpenFile(); break;
                case "drop":
                    // The path comes from WebView2, not from the page's text; Choose checks the file like any other.
                    CoreWebView2File dropped = e.AdditionalObjects == null ? null : e.AdditionalObjects.OfType<CoreWebView2File>().FirstOrDefault();
                    Choose(dropped == null ? null : dropped.Path);
                    break;
                case "folder": AddFolder(); break;
                case "reset": SetDraft(CursorShape.Default()); break;
                case "test": app.Test(Draft); break;
                case "keep": app.Session.Keep(); break;
                case "restore": app.Session.Restore(); break;
                case "close": Close(); break;
                case "save":
                    object name;
                    string saveError = app.Save(m.TryGetValue("name", out name) ? name as string : null, Draft);
                    if (saveError != null) SavedError(saveError);
                    break;
                case "load":
                    int load = Number(m, "index", -1);
                    if (Listed(m, savedList) && load >= 0 && load < app.Settings.Saved.Count) SetDraft(app.Settings.Saved[load].Cursor.Clone());
                    break;
                case "delete": if (Listed(m, savedList)) app.DeleteSaved(Number(m, "index", -1)); break;
                case "export": if (Listed(m, savedList)) Export(Number(m, "index", -1)); break;
                case "import": Import(); break;
                case "hotkey":
                    SendHotkey(app.SetHotkey(Number(m, "modifiers", 0), Number(m, "key", 0)));
                    break;
                case "nextHotkey":
                    SendNextHotkey(app.SetNextHotkey(Number(m, "modifiers", 0), Number(m, "key", 0)));
                    break;
                case "updates":
                    object on;
                    if (m.TryGetValue("on", out on) && on is bool) app.SetCheckUpdates((bool)on);
                    break;
                case "checkUpdate": app.CheckForUpdates(true); break;
                case "channel":
                    object nightly;
                    if (m.TryGetValue("nightly", out nightly) && nightly is bool) app.SetNightly((bool)nightly);
                    break;
                case "installUpdate": app.InstallUpdate(); break;
                case "startup":
                    // The app decides; the page redraws from what it reports back (StartupChanged → SendStartup).
                    object launch, apply, random;
                    string error = null;
                    if (m.TryGetValue("launch", out launch) && launch is bool) error = app.SetLaunchAtStartup((bool)launch);
                    else if (m.TryGetValue("apply", out apply) && apply is bool) error = app.SetApplyAtStartup((bool)apply);
                    else if (m.TryGetValue("random", out random) && random is bool) app.SetRandomAtStartup((bool)random);
                    if (error != null) SendStartup(error);
                    break;
            }
        }

        /// <summary>The message's index is from the list the app has now.</summary>
        static bool Listed(Dictionary<string, object> m, long list)
        {
            object v;
            try { return m.TryGetValue("list", out v) && Convert.ToInt64(v) == list; } catch { return false; }
        }

        static int Number(Dictionary<string, object> m, string key, int fallback)
        {
            object v;
            try { return m.TryGetValue(key, out v) ? Convert.ToInt32(v) : fallback; } catch { return fallback; }
        }

        static bool Fraction(Dictionary<string, object> m, string key, out double value)
        {
            object v;
            value = 0;
            try { if (!m.TryGetValue(key, out v)) return false; value = Convert.ToDouble(v); }
            catch { return false; }
            return !double.IsNaN(value) && value >= 0 && value <= 1;
        }

        /// <summary>The page changed size, hotspot or trail. Validate, then follow osu!wave: a new shape ends the session.</summary>
        void Change(Dictionary<string, object> m)
        {
            int size = Number(m, "size", Draft.Size);
            double x, y;
            if (size < 16 || size > 128 || !Fraction(m, "x", out x) || !Fraction(m, "y", out y)) return;
            Draft.Size = size;
            Draft.X = x;
            Draft.Y = y;
            object corner, trail, all;
            if (m.TryGetValue("corner", out corner) && corner is bool) Draft.Corner = (bool)corner;
            if (m.TryGetValue("trail", out trail) && trail is bool) Draft.Trail = (bool)trail;
            if (m.TryGetValue("allPointers", out all) && all is bool) Draft.AllPointers = (bool)all;
            object keepText, mirror;
            if (m.TryGetValue("keepText", out keepText) && keepText is bool) Draft.KeepText = (bool)keepText;
            if (m.TryGetValue("mirror", out mirror) && mirror is bool) Draft.Mirror = (bool)mirror;
            object shrink;
            if (m.TryGetValue("shrink", out shrink) && shrink is bool) Draft.Shrink = (bool)shrink;
            object grow;
            if (m.TryGetValue("grow", out grow) && grow is bool) Draft.Grow = (bool)grow && !Draft.Shrink;
            // Each value is taken only when it is in range; anything else keeps the current one.
            Draft.TrailLength = InRange(m, "trailLength", Draft.TrailLength, CursorTrail.MinLife, CursorTrail.MaxLife);
            Draft.TrailWidth = InRange(m, "trailWidth", Draft.TrailWidth, CursorTrail.MinWidth, CursorTrail.MaxWidth);
            Draft.TrailOpacity = InRange(m, "trailOpacity", Draft.TrailOpacity, TrailTune.MinOpacity, TrailTune.MaxOpacity);
            Draft.TrailFade = InRange(m, "trailFade", Draft.TrailFade, TrailTune.MinFade, TrailTune.MaxFade);
            Draft.TrailStyle = InRange(m, "trailStyle", Draft.TrailStyle, TrailTune.StyleAuto, TrailTune.StyleRibbon);
            Draft.TrailColour = InRange(m, "trailColour", Draft.TrailColour, CursorShape.ColourMatch, CursorShape.ColourRainbow);
            Draft.TrailHue = InRange(m, "trailHue", Draft.TrailHue, CursorRenderer.MinHue, CursorRenderer.MaxHue);
            Draft.Click = InRange(m, "click", Draft.Click, TrailTune.ClickOff, TrailTune.ClickDouble);
            Draft.ClickSize = InRange(m, "clickSize", Draft.ClickSize, TrailTune.MinClickSize, TrailTune.MaxClickSize);
            Draft.ClickLength = InRange(m, "clickLength", Draft.ClickLength, TrailTune.MinClickLength, TrailTune.MaxClickLength);
            Draft.ClickOpacity = InRange(m, "clickOpacity", Draft.ClickOpacity, TrailTune.MinClickOpacity, TrailTune.MaxClickOpacity);
            Draft.Buttons = InRange(m, "buttons", Draft.Buttons, TrailTune.ButtonsBoth, TrailTune.ButtonsAll);
            Draft.ShrinkSize = InRange(m, "shrinkSize", Draft.ShrinkSize, TrailTune.MinShrink, TrailTune.MaxShrink);
            Draft.GrowSize = InRange(m, "growSize", Draft.GrowSize, TrailTune.MinGrow, TrailTune.MaxGrow);
            Draft.ClickColour = InRange(m, "clickColour", Draft.ClickColour, CursorShape.ClickMatchCursor, CursorShape.ClickCustom);
            Draft.ClickRgb = InRange(m, "clickRgb", Draft.ClickRgb, 0, 0xFFFFFF);
            Draft.Hue = InRange(m, "hue", Draft.Hue, CursorRenderer.MinHue, CursorRenderer.MaxHue);
            Draft.Saturation = InRange(m, "saturation", Draft.Saturation, CursorShape.MinLevel, CursorShape.MaxLevel);
            Draft.Brightness = InRange(m, "brightness", Draft.Brightness, CursorShape.MinLevel, CursorShape.MaxLevel);
            Draft.Opacity = InRange(m, "opacity", Draft.Opacity, CursorShape.MinOpacity, 100);
            Draft.Edge = InRange(m, "edge", Draft.Edge, Look.EdgeNone, Look.EdgeShadow);
            Draft.Cycle = InRange(m, "cycle", Draft.Cycle, 0, CursorShape.MaxCycleSeconds);
            Draft.Spin = InRange(m, "spin", Draft.Spin, 0, CursorShape.MaxSpinSeconds);
            EndChangedSession();
            app.SyncTrail();
        }

        static int InRange(Dictionary<string, object> m, string key, int current, int min, int max)
        {
            int v = Number(m, key, current);
            return v >= min && v <= max ? v : current;
        }

        void EndChangedSession()
        {
            if (app.Session.Running && !Draft.SameShape(app.Session.Shape)) app.Session.Restore();
        }

        void SendDraft()
        {
            Post("draft", new Dictionary<string, object>
            {
                { "draft", new Dictionary<string, object>
                    {
                        { "name", Draft.Name }, { "size", Draft.Size }, { "x", Draft.X }, { "y", Draft.Y },
                        { "corner", Draft.Corner }, { "trail", Draft.Trail },
                        { "trailLength", Draft.TrailLength }, { "trailWidth", Draft.TrailWidth },
                        { "allPointers", Draft.AllPointers }, { "keepText", Draft.KeepText },
                        { "hue", Draft.Hue }, { "saturation", Draft.Saturation }, { "brightness", Draft.Brightness },
                        { "opacity", Draft.Opacity }, { "edge", Draft.Edge }, { "mirror", Draft.Mirror }, { "cycle", Draft.Cycle },
                        { "trailOpacity", Draft.TrailOpacity }, { "trailFade", Draft.TrailFade }, { "trailStyle", Draft.TrailStyle },
                        { "trailColour", Draft.TrailColour }, { "trailHue", Draft.TrailHue }, { "click", Draft.Click },
                        { "clickColour", Draft.ClickColour }, { "clickRgb", Draft.ClickRgb },
                        { "clickSize", Draft.ClickSize }, { "clickLength", Draft.ClickLength }, { "clickOpacity", Draft.ClickOpacity },
                        { "buttons", Draft.Buttons }, { "shrink", Draft.Shrink }, { "shrinkSize", Draft.ShrinkSize },
                        { "grow", Draft.Grow }, { "growSize", Draft.GrowSize }, { "spin", Draft.Spin },
                        { "image", Draft.Image == null ? null : "data:image/png;base64," + Draft.Image },
                        { "tail", Draft.TrailTexture() == null ? null : "data:image/png;base64," + Draft.TrailTexture() },
                    } },
            });
        }

        /// <summary>Shows <paramref name="shape"/> in the editor (a saved cursor picked from the tray).</summary>
        public void LoadDraft(CursorShape shape)
        {
            Draft = shape;
            SendDraft();
        }

        void OnSavedChanged(object sender, EventArgs e) { SendSaved(); }

        void OnUpdateChanged(object sender, EventArgs e) { SendUpdate(); }

        void SendUpdate()
        {
            Post("update", new Dictionary<string, object>
            {
                { "on", app.Settings.CheckUpdates }, { "nightly", app.Settings.Nightly }, { "status", app.UpdateStatus }, { "busy", app.UpdateBusy },
                { "available", app.Available == null ? null : app.Available.Name },
            });
        }

        void SendSaved()
        {
            savedList = ++listed;
            savedShapes = app.Settings.Saved.Select(c => c.Cursor).ToList();
            Post("saved", new Dictionary<string, object> { { "names", app.Settings.Saved.Select(c => c.Name).ToArray() }, { "list", savedList } });
        }

        void SavedError(string text) { Post("savedError", new Dictionary<string, object> { { "text", text } }); }

        /// <summary>What an export or import did, and the saved cursor it was about.</summary>
        void SavedNote(string text, SavedCursor item)
        {
            Post("savedNote", new Dictionary<string, object> { { "text", text }, { "index", app.Settings.Saved.IndexOf(item) } });
        }

        const string CursorFilter = "wave cursor files (*" + CursorFile.Extension + ")|*" + CursorFile.Extension;

        void Export(int index)
        {
            if (index < 0 || index >= app.Settings.Saved.Count) return;
            SavedCursor item = app.Settings.Saved[index];
            using (var dialog = new SaveFileDialog { Filter = CursorFilter, Title = "Export cursor", FileName = CursorFile.FileName(item.Name) })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    CursorFile.Write(dialog.FileName, item);
                    SavedNote("Exported to " + Path.GetFileName(dialog.FileName) + ".", item);
                }
                catch (CursorFileException e) { SavedError(e.Message); }
                catch (Exception e) { SavedError("Couldn't export the cursor: " + e.Message); }
            }
        }

        void Import()
        {
            using (var dialog = new OpenFileDialog { Filter = CursorFilter, Title = "Import cursor" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                string error = app.Import(dialog.FileName);
                if (error != null) { SavedError(error); return; }
                SavedCursor item = app.Settings.Saved[app.Settings.Saved.Count - 1];
                SavedNote("Imported as " + item.Name + ". Click Keep to use it.", item);
            }
        }

        void SendHotkey(string error)
        {
            Post("hotkey", new Dictionary<string, object> { { "text", app.HotkeyText }, { "error", error } });
        }

        void SendNextHotkey(string error)
        {
            Post("nextHotkey", new Dictionary<string, object> { { "text", app.NextHotkeyText }, { "error", error } });
        }

        void SetDraft(CursorShape shape)
        {
            Draft = shape;
            EndChangedSession();
            SendDraft();
            app.SyncTrail();
        }

        // ------------------------------------------------------------ skins

        long newestSearch;

        IEnumerable<string> Roots() { return app.Settings.StableRoots.Concat(SkinCatalogue.DefaultStableRoots()); }

        /// <summary>Looks for skins off the UI thread: a large Skins folder on a slow disk takes a while.</summary>
        async void ListSkins()
        {
            string[] roots = app.Settings.StableRoots.ToArray();
            long list = ++listed;
            newestSearch = list;
            List<SkinEntry> found = await System.Threading.Tasks.Task.Run(() =>
            {
                try { return SkinCatalogue.Installed(roots.Concat(SkinCatalogue.DefaultStableRoots())); }
                catch (Exception) { return new List<SkinEntry>(); } // a folder name Windows doesn't take
            });
            if (IsDisposed || list != newestSearch) return; // closed, or a folder was added meanwhile
            entries = found;
            skinList = list;
            Post("skins", new Dictionary<string, object> { { "skins", entries.Select(s => s.Name).ToArray() }, { "list", list } });
        }

        void Choose(string file)
        {
            try { SetDraft(CursorShape.FromSkin(SkinCatalogue.Read(file), Draft)); }
            catch { Post("error", new Dictionary<string, object> { { "text", BadSkin } }); }
        }

        void OpenFile()
        {
            using (var dialog = new OpenFileDialog { Filter = "osu! skins and images (*.osk;*.png)|*.osk;*.png", Title = "Choose cursor" })
            {
                string skinsDir = Roots().Select(r => Path.Combine(r, "Skins")).FirstOrDefault(Directory.Exists);
                if (skinsDir != null) dialog.InitialDirectory = skinsDir;
                if (dialog.ShowDialog(this) == DialogResult.OK) Choose(dialog.FileName);
            }
        }

        void AddFolder()
        {
            using (var dialog = new FolderBrowserDialog { Description = "Choose your osu! folder (the one with Skins in it, or Songs)." })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                string folder = dialog.SelectedPath;
                if (!app.Settings.StableRoots.Contains(folder, StringComparer.OrdinalIgnoreCase) && app.Settings.StableRoots.Count < 32)
                {
                    app.Settings.StableRoots.Add(folder);
                    app.SaveSettings();
                }
                ListSkins();
            }
        }

        // ------------------------------------------------------------ session

        public void OnSessionState()
        {
            SessionState state = app.Session.State;
            string name = state == SessionState.Trial ? "trial" : state == SessionState.Active ? "active" :
                          state == SessionState.Error ? "error" : state == SessionState.Spawning ? "spawning" : "off";
            Post("status", new Dictionary<string, object> { { "state", name }, { "text", app.Session.ErrorText } });
        }

        void OnStartupChanged(object sender, EventArgs e) { SendStartup(null); }

        void SendStartup(string error)
        {
            Post("startup", new Dictionary<string, object>
            {
                { "launch", app.LaunchAtStartup }, { "apply", app.ApplyAtStartup }, { "keptOnce", app.KeptOnce },
                { "random", app.RandomAtStartup }, { "canRandom", app.CanRandom }, { "error", error },
            });
        }

        void OnAppSettingsChanged(object sender, EventArgs e)
        {
            Post("trail", new Dictionary<string, object> { { "on", Draft.Trail } });
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Closing during a trial means "no": put the previous cursor back (matches osu!wave).
            if (app.Session.State == SessionState.Trial || app.Session.State == SessionState.Spawning) app.Session.Restore();
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                app.SettingsChanged -= OnAppSettingsChanged;
                app.StartupChanged -= OnStartupChanged;
                app.SavedChanged -= OnSavedChanged;
                app.UpdateChanged -= OnUpdateChanged;
                web.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
