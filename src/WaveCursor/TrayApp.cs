using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WaveCursor
{
    /// <summary>Tray icon and menu. Owns the settings, the session and the settings window.</summary>
    internal sealed class TrayApp : ApplicationContext
    {
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);

        public readonly AppSettings Settings;
        public readonly SessionController Session;
        readonly NotifyIcon tray;
        readonly ContextMenuStrip menu;
        readonly ToolStripMenuItem toggle, keep, trail, saved, settingsItem, startup, signIn, reset, quit, updateItem, checkItem;
        readonly Timer updateTimer;
        bool balloonIsUpdate; // the last balloon offered an update, so clicking it installs
        readonly HotkeyWindow hotkey, nextHotkey;
        CursorShape tested; // what the running trial was started from, before power saver changed it
        CursorShape pendingSaved; // a saved cursor to put on once the one that is on has been put back
        bool pendingFromTray, pendingKeep;
        SavedCursor lastSaved; // the saved cursor put on last, so the next shortcut goes on from there
        bool startedSaved;     // the running session was started from a saved cursor, with its own trail
        readonly InstanceWindow instance;
        readonly PowerSaver power;
        Form form; // a WebSettingsForm, or ClassicSettingsForm without the WebView2 runtime
        ICursorEditor Editor { get { return form != null && !form.IsDisposed && form.Visible ? form as ICursorEditor : null; } }
        Icon icon;
        bool trayTrial, quitting;

        /// <summary>Raised when the applied settings change outside the settings window (tray trail toggle).</summary>
        public event EventHandler SettingsChanged;
        /// <summary>Raised when a startup option, or what it depends on (which cursors were kept), changes.</summary>
        public event EventHandler StartupChanged;

        public TrayApp(bool signInLaunch, UpdatedLaunch updated = null)
        {
            Settings = AppSettings.Load();
            // No control exists yet, so SynchronizationContext.Current is still null here. Bind the
            // controller to this (UI) thread explicitly, or its events would run on the thread pool.
            Session = new SessionController(Application.ExecutablePath, new WindowsFormsSynchronizationContext());
            Session.StateChanged += (s, e) => OnState();
            Session.Kept += (s, e) => OnKept();

            menu = new ContextMenuStrip { Renderer = new DarkMenuRenderer(), ShowImageMargin = false, ShowCheckMargin = true };
            toggle = new ToolStripMenuItem("Apply cursor", null, (s, e) => ToggleFromTray());
            keep = new ToolStripMenuItem("Keep this cursor", null, (s, e) => Session.Keep());
            trail = new ToolStripMenuItem("Trail", null, (s, e) => ToggleTrail());
            saved = new ToolStripMenuItem("Saved cursors");
            settingsItem = new ToolStripMenuItem("Settings…", null, (s, e) => ShowSettings());
            settingsItem.Font = new Font(settingsItem.Font, FontStyle.Bold);
            startup = new ToolStripMenuItem("Launch at startup", null, (s, e) => ReportStartupError(SetLaunchAtStartup(!LaunchAtStartup)));
            signIn = new ToolStripMenuItem("Apply cursor at startup", null, (s, e) => ReportStartupError(SetApplyAtStartup(!ApplyAtStartup)));
            reset = new ToolStripMenuItem("Reset Windows pointers", null, (s, e) => ResetPointers());
            updateItem = new ToolStripMenuItem("Update", null, (s, e) => InstallUpdate()) { Visible = false };
            updateItem.Font = new Font(updateItem.Font, FontStyle.Bold);
            checkItem = new ToolStripMenuItem("Check for updates", null, (s, e) => CheckForUpdates(true));
            quit = new ToolStripMenuItem("Quit", null, (s, e) => Quit());
            menu.Items.AddRange(new ToolStripItem[] {
                toggle, keep, trail, saved, new ToolStripSeparator(), settingsItem, new ToolStripSeparator(),
                startup, signIn, reset, new ToolStripSeparator(), updateItem, checkItem, quit });
            menu.Opening += (s, e) => RefreshMenu();

            tray = new NotifyIcon { ContextMenuStrip = menu, Text = AppInfo.Name, Visible = true };
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowSettings(); };
            tray.BalloonTipClicked += (s, e) =>
            {
                if (balloonIsUpdate) InstallUpdate();
                else if (Session.State == SessionState.Trial) Session.Keep();
            };

            instance = new InstanceWindow(ShowSettings);
            power = new PowerSaver();
            power.Changed += (s, e) => SyncTrail();
            hotkey = new HotkeyWindow(ToggleFromHotkey);
            if (Settings.HotkeyKey != 0 && !hotkey.Register(Settings.HotkeyModifiers, Settings.HotkeyKey))
                ShowTip(5000, AppInfo.Name, Taken(HotkeyText), ToolTipIcon.Warning);
            nextHotkey = new HotkeyWindow(NextFromHotkey);
            if (Settings.NextKey != 0 && !nextHotkey.Register(Settings.NextModifiers, Settings.NextKey))
                ShowTip(5000, AppInfo.Name, Taken(NextHotkeyText), ToolTipIcon.Warning);

            Startup.Refresh();
            OnState();

            // Daily update check, only when turned on: first shortly after starting, then hourly to see if a day has passed.
            updateTimer = new Timer { Interval = 15000 };
            updateTimer.Tick += (s, e) => { updateTimer.Interval = 3600000; if (UpdateDue) CheckForUpdates(false); };
            updateTimer.Start();

            if (updated != null)
            {
                Updater.CleanUp();
                Balloon(AppInfo.Name + " " + AppInfo.Version, "Updated. Your settings and saved cursors are unchanged.", false);
                if (updated.Apply && Settings.KeptOnce) Start(Settings.Applied, keep: true); // it was on, and known to work
                if (updated.Settings) ShowSettings();
            }
            else if (signInLaunch && Settings.ApplyAtSignIn && Settings.KeptOnce)
            {
                // Known to work, and nobody can be expected to click Keep 15 s after logging in.
                SavedCursor random = Settings.RandomAtSignIn ? Settings.RandomSaved(new Random()) : null;
                if (random != null) UseSaved(random, fromTray: true, keep: true);
                else Start(Settings.Applied, keep: true);
            }
            else if (!signInLaunch) ShowSettings();
        }

        // ------------------------------------------------------------ session

        public bool TrailWanted(CursorShape shape) { return shape.Trail && !power.On; }

        /// <summary>Power saver turns the trail, click effect and size change while pressed off; the saved choice stays.</summary>
        CursorShape EffectiveShape(CursorShape shape)
        {
            CursorShape copy = shape.Clone();
            copy.Trail = TrailWanted(shape);
            if (power.On) { copy.Click = TrailTune.ClickOff; copy.Shrink = copy.Grow = false; }
            return copy;
        }

        void Start(CursorShape shape, bool keep = false, bool saved = false)
        {
            startedSaved = saved;
            tested = shape.Clone();
            Session.Test(EffectiveShape(shape), keep);
        }

        /// <summary>Starts a trial of <paramref name="shape"/>; the trail respects power saver.</summary>
        public void Test(CursorShape shape, bool fromTray = false)
        {
            trayTrial = fromTray;
            lastSaved = null;
            Start(shape);
        }

        /// <summary>
        /// Sends the trail, click and press options of the shape the user is looking at to the running helper, and
        /// saves them when that shape is the kept cursor, so nothing shown live is lost when the window closes.
        /// </summary>
        public void SyncTrail()
        {
            CursorShape shape = Editor != null ? Editor.Draft : Settings.Applied;
            Session.SetTrailOptions(EffectiveShape(shape).Tune());
            Session.SetTrail(TrailWanted(shape));
            if (Editor != null) SaveTrailOf(shape);
        }

        /// <summary>
        /// Trail settings need no trial: when the editor is tuning the cursor that is already kept,
        /// save its trail choices at once so they survive a restart.
        /// </summary>
        void SaveTrailOf(CursorShape draft)
        {
            if (!TakeTrail(Settings.Applied, draft, Session.State)) return;
            // Sliders report every step: write the file once they settle.
            if (saveSoon == null)
            {
                saveSoon = new Timer { Interval = 400 };
                saveSoon.Tick += (s, e) => { saveSoon.Stop(); SaveSettings(); };
            }
            saveSoon.Stop();
            saveSoon.Start();
        }

        /// <summary>Copies the draft's live options to the kept cursor if it is that cursor and is on. True if anything changed.</summary>
        internal static bool TakeTrail(CursorShape applied, CursorShape draft, SessionState state)
        {
            if (state != SessionState.Active || !draft.SameShape(applied) || applied.SameTrail(draft)) return false;
            applied.CopyTrailFrom(draft);
            return true;
        }

        Timer saveSoon;

        void ToggleFromTray()
        {
            if (Session.Running) Session.Restore();
            else Test(Settings.Applied, fromTray: true);
        }

        /// <summary>The shortcut: a cursor kept before is known to work, so it goes straight on.</summary>
        void ToggleFromHotkey()
        {
            if (Session.Running) Session.Restore();
            else if (Settings.KeptOnce) Start(Settings.Applied, keep: true);
            else Test(Settings.Applied, fromTray: true);
        }

        /// <summary>
        /// The other shortcut: the next saved cursor. One kept before goes straight on; any other gets its 15 seconds.
        /// </summary>
        void NextFromHotkey()
        {
            SavedCursor next = Settings.NextSaved(lastSaved);
            if (next == null)
                ShowTip(5000, AppInfo.Name, "There are no saved cursors to switch to. Save one with the floppy disk button in the settings window.", ToolTipIcon.Info);
            else if (Session.State != SessionState.Active || pendingSaved != null || !next.Cursor.SameShape(Settings.Applied) || !next.Cursor.SameTrail(Settings.Applied))
                UseSaved(next, fromTray: true, keep: next.Kept);
        }

        void OnKept()
        {
            // Session.Shape has the power-saver-adjusted trail; store what the user chose instead,
            // including trail changes made during the trial.
            CursorShape kept = (tested ?? Session.Shape).Clone();
            CursorShape chosen = Editor != null && Editor.Draft.SameShape(kept) ? Editor.Draft :
                                 !startedSaved && Settings.Applied.SameShape(kept) ? Settings.Applied : kept;
            kept.CopyTrailFrom(chosen);
            Settings.Applied = kept;
            bool first = !Settings.KeptOnce;
            Settings.KeptOnce = true;
            bool news = Settings.MarkKept(kept);
            SaveSettings();
            if ((first || news) && StartupChanged != null) StartupChanged(this, EventArgs.Empty); // Apply at startup is available now
        }

        void OnState()
        {
            SessionState state = Session.State;
            SetIcon(state);
            tray.Text = AppInfo.Name + " · " + (state == SessionState.Active ? "on" : state == SessionState.Trial ? "trial" :
                state == SessionState.Error ? "error" : "off");
            if (state == SessionState.Trial && trayTrial)
                ShowTip(15000, "Keep this cursor?",
                    "Click here, or Keep in the tray menu, within 15 seconds. Otherwise Windows goes back to your previous cursor.",
                    ToolTipIcon.Info);
            if (state == SessionState.Error && (form == null || !form.Visible))
                ShowTip(8000, AppInfo.Name, Session.ErrorText, ToolTipIcon.Warning);
            if (state != SessionState.Trial && state != SessionState.Spawning) trayTrial = false;
            if ((state == SessionState.Off || state == SessionState.Error) && pendingSaved != null)
            {
                CursorShape next = pendingSaved;
                pendingSaved = null;
                if (state == SessionState.Off) StartSaved(next, pendingFromTray, pendingKeep);
            }
            if (form is ICursorEditor editor && !form.IsDisposed) editor.OnSessionState();
        }

        // ------------------------------------------------------------ menu

        void RefreshMenu()
        {
            bool running = Session.Running;
            toggle.Text = running ? "Restore Windows cursor" : "Apply cursor";
            keep.Visible = Session.State == SessionState.Trial;
            trail.Checked = Settings.Applied.Trail;
            saved.DropDownItems.Clear();
            foreach (SavedCursor item in Settings.Saved)
            {
                SavedCursor chosen = item;
                saved.DropDownItems.Add(new ToolStripMenuItem(item.Name.Replace("&", "&&"), null, (s, e) => UseSaved(chosen, fromTray: true)));
            }
            saved.Visible = Settings.Saved.Count > 0;
            startup.Checked = LaunchAtStartup;
            signIn.Checked = ApplyAtStartup;
            signIn.Enabled = Settings.KeptOnce && LaunchAtStartup;
            signIn.ToolTipText = !Settings.KeptOnce ? "Available after you've kept a cursor once." :
                                 !LaunchAtStartup ? "Turn on Launch at startup first." : null;
        }

        /// <summary>
        /// Starts a trial of a saved cursor. Keeping it makes it the applied cursor; <paramref name="keep"/> does that at
        /// once, for one that was kept before.
        /// </summary>
        void UseSaved(SavedCursor item, bool fromTray, bool keep = false)
        {
            lastSaved = item;
            if (Editor is WebSettingsForm web) web.LoadDraft(item.Cursor.Clone());
            if (Session.Running)
            {
                // The running helper has to put the pointers back first; OnState starts this one when it has.
                pendingSaved = item.Cursor.Clone();
                pendingFromTray = fromTray;
                pendingKeep = keep;
                Session.Restore();
            }
            else StartSaved(item.Cursor, fromTray, keep);
        }

        void StartSaved(CursorShape shape, bool fromTray, bool keep)
        {
            trayTrial = fromTray && !keep;
            Start(shape, keep, saved: true);
        }

        // ------------------------------------------------------------ saved cursors and shortcut (settings window)

        public event EventHandler SavedChanged;

        static readonly string TooManySaved = "You can save up to " + AppSettings.MaxSaved + " cursors. Delete one first.";

        /// <summary>Saves <paramref name="shape"/> under <paramref name="name"/>, replacing one with the same name. Returns an error or null.</summary>
        public string Save(string name, CursorShape shape)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return "Type a name first.";
            if (name.Length > SavedCursor.MaxName) name = name.Substring(0, SavedCursor.MaxName);
            if (!shape.IsValid()) return "This cursor can't be saved.";
            int at = Settings.Saved.FindIndex(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
            var item = new SavedCursor { Name = name, Cursor = shape.Clone(), Kept = Settings.KeptOnce && shape.SameShape(Settings.Applied) };
            if (at >= 0) Settings.Saved[at] = item;
            else if (Settings.Saved.Count >= AppSettings.MaxSaved) return TooManySaved;
            else Settings.Saved.Add(item);
            SaveSettings();
            OnSavedList();
            return null;
        }

        /// <summary>
        /// Adds a cursor from a file to the saved ones, never replacing one, and starts its trial. Returns an error or null.
        /// </summary>
        public string Import(string file)
        {
            if (Settings.Saved.Count >= AppSettings.MaxSaved) return TooManySaved;
            SavedCursor item;
            try { item = CursorFile.Read(file); }
            catch (CursorFileException e) { return e.Message; }
            item.Name = Settings.FreeName(item.Name);
            Settings.Saved.Add(item);
            SaveSettings();
            OnSavedList();
            UseSaved(item, fromTray: false);
            return null;
        }

        public void DeleteSaved(int index)
        {
            if (index < 0 || index >= Settings.Saved.Count) return;
            Settings.Saved.RemoveAt(index);
            SaveSettings();
            OnSavedList();
        }

        void OnSavedList()
        {
            if (SavedChanged != null) SavedChanged(this, EventArgs.Empty);
            if (StartupChanged != null) StartupChanged(this, EventArgs.Empty); // whether there is one to pick at random
        }

        public string HotkeyText { get { return HotkeyWindow.Describe(Settings.HotkeyModifiers, Settings.HotkeyKey); } }

        public string NextHotkeyText { get { return HotkeyWindow.Describe(Settings.NextModifiers, Settings.NextKey); } }

        static string Taken(string shortcut)
        {
            return "The shortcut " + shortcut + " is taken by another app. Pick another under App settings (the gear in the settings window).";
        }

        /// <summary>Sets (key 0: clears) the on/off shortcut. Returns an error, or null.</summary>
        public string SetHotkey(int modifiers, int key)
        {
            string error = Register(hotkey, modifiers, key, Settings.HotkeyModifiers, Settings.HotkeyKey, Settings.NextModifiers, Settings.NextKey);
            if (error != null) return error;
            Settings.HotkeyModifiers = key == 0 ? 0 : modifiers;
            Settings.HotkeyKey = key;
            SaveSettings();
            return null;
        }

        /// <summary>The same for the next saved cursor's shortcut.</summary>
        public string SetNextHotkey(int modifiers, int key)
        {
            string error = Register(nextHotkey, modifiers, key, Settings.NextModifiers, Settings.NextKey, Settings.HotkeyModifiers, Settings.HotkeyKey);
            if (error != null) return error;
            Settings.NextModifiers = key == 0 ? 0 : modifiers;
            Settings.NextKey = key;
            SaveSettings();
            return null;
        }

        /// <summary>Swaps a shortcut for a new one, or keeps the old one and says why not.</summary>
        static string Register(HotkeyWindow window, int modifiers, int key, int oldModifiers, int oldKey, int otherModifiers, int otherKey)
        {
            if (key != 0 && !HotkeyWindow.Allowed(modifiers, key)) return "Use Ctrl, Alt or both with a letter, number or F-key.";
            if (key != 0 && key == otherKey && modifiers == otherModifiers) return HotkeyWindow.Describe(modifiers, key) + " is already the other shortcut.";
            window.Unregister();
            if (key != 0 && !window.Register(modifiers, key))
            {
                if (oldKey != 0) window.Register(oldModifiers, oldKey);
                return HotkeyWindow.Describe(modifiers, key) + " is already used by another app.";
            }
            return null;
        }

        // ------------------------------------------------------------ updates (opt-in)

        /// <summary>A newer release found by the last check, or null.</summary>
        public ReleaseInfo Available { get; private set; }
        /// <summary>One line for the settings window: what the updater is doing or found.</summary>
        public string UpdateStatus { get; private set; } = "";
        public bool UpdateBusy { get; private set; }
        public event EventHandler UpdateChanged;

        bool UpdateDue
        {
            get { return Settings.CheckUpdates && DateTime.UtcNow - new DateTime(Settings.LastUpdateCheck, DateTimeKind.Utc) >= TimeSpan.FromHours(24); }
        }

        /// <summary>Stable releases, or nightly builds. Switching forgets what the other channel offered and checks again.</summary>
        public void SetNightly(bool nightly)
        {
            if (Settings.Nightly == nightly) return;
            Settings.Nightly = nightly;
            SaveSettings();
            Available = null;
            if (Settings.CheckUpdates) CheckForUpdates(false);
            else UpdateNow("");
        }

        public void SetCheckUpdates(bool on)
        {
            if (Settings.CheckUpdates != on) { Settings.CheckUpdates = on; SaveSettings(); }
            if (on && UpdateDue) CheckForUpdates(false);
            else UpdateNow(null);
        }

        void UpdateNow(string status)
        {
            if (status != null) UpdateStatus = status;
            updateItem.Text = Available != null ? "Update to " + Available.Name : "Update";
            updateItem.Visible = Available != null;
            checkItem.Enabled = !UpdateBusy;
            if (UpdateChanged != null) UpdateChanged(this, EventArgs.Empty);
        }

        /// <summary>Asks GitHub for the latest release. <paramref name="manual"/>: the user asked, so report every outcome.</summary>
        public void CheckForUpdates(bool manual)
        {
            if (UpdateBusy) return;
            UpdateBusy = true;
            UpdateNow("Checking…");
            bool nightly = Settings.Nightly;
            var context = System.Threading.SynchronizationContext.Current;
            System.Threading.Tasks.Task.Run(() =>
            {
                ReleaseInfo latest = null;
                Exception error = null;
                try { latest = Updater.Latest(nightly); } catch (Exception e) { error = e; }
                context.Post(_ => Checked(latest, error, manual), null);
            });
        }

        void Checked(ReleaseInfo latest, Exception error, bool manual)
        {
            UpdateBusy = false;
            if (error != null)
            {
                UpdateNow("Couldn't check for updates: " + error.Message);
                if (manual && Editor == null) Balloon(AppInfo.Name, UpdateStatus, false);
                return;
            }
            Settings.LastUpdateCheck = DateTime.UtcNow.Ticks;
            SaveSettings();
            Available = Updater.IsNewer(latest) ? latest : null;
            if (Available == null)
            {
                UpdateNow(latest == null && Settings.Nightly ? "There's no nightly build yet." :
                          "You have the latest " + (Settings.Nightly ? "build" : "version") + " (" + AppInfo.Version + ").");
                if (manual && Editor == null) Balloon(AppInfo.Name, UpdateStatus, false);
                return;
            }
            UpdateNow(AppInfo.Name + " " + Available.Name + " is available.");
            if (Editor == null || !manual) Balloon(AppInfo.Name + " " + Available.Name + " is available", "Click here to update. The app restarts; your settings stay.", true);
        }

        /// <summary>Downloads and installs <see cref="Available"/>, then quits so the installer can swap the files.</summary>
        public void InstallUpdate()
        {
            ReleaseInfo release = Available;
            if (release == null || UpdateBusy) return;
            string folder = System.IO.Path.GetDirectoryName(Application.ExecutablePath);
            if (!release.Installable || !Updater.CanWrite(folder))
            {
                // Can't install here (no checked download, or a protected folder): let the user download it.
                UpdateNow(!release.Installable ? "This release can't be installed from the app, so its page was opened." :
                          "The app's folder can't be changed without admin rights, so the release page was opened.");
                try { System.Diagnostics.Process.Start(release.Page); } catch { }
                return;
            }
            UpdateBusy = true;
            UpdateNow("Downloading " + release.Name + "…");
            bool apply = Session.State == SessionState.Active && Settings.KeptOnce, settings = Editor != null;
            var context = System.Threading.SynchronizationContext.Current;
            System.Threading.Tasks.Task.Run(() =>
            {
                string unpacked = null;
                Exception error = null;
                try { unpacked = Updater.Download(release); } catch (Exception e) { error = e; }
                context.Post(_ =>
                {
                    UpdateBusy = false;
                    if (error != null)
                    {
                        UpdateNow("Couldn't update: " + error.Message);
                        if (Editor == null) Balloon(AppInfo.Name, UpdateStatus, false);
                        return;
                    }
                    try { Updater.Launch(unpacked, folder, apply, settings); }
                    catch (Exception e) { UpdateNow("Couldn't start the update: " + e.Message); return; }
                    Quit(); // puts the pointers back; the installer waits for this process to end
                }, null);
            });
        }

        /// <summary>Any balloon but an update offer: clicking it must not install anything.</summary>
        void ShowTip(int ms, string title, string text, ToolTipIcon icon)
        {
            balloonIsUpdate = false;
            tray.ShowBalloonTip(ms, title, text, icon);
        }

        void Balloon(string title, string text, bool update)
        {
            balloonIsUpdate = update;
            tray.ShowBalloonTip(update ? 15000 : 5000, title, text, ToolTipIcon.Info);
        }

        void ToggleTrail()
        {
            Settings.Applied.Trail = !Settings.Applied.Trail;
            SaveSettings();
            if (Editor != null) Editor.Draft.Trail = Settings.Applied.Trail;
            SyncTrail();
            if (SettingsChanged != null) SettingsChanged(this, EventArgs.Empty);
        }

        // ------------------------------------------------------------ startup (tray menu and settings window)

        /// <summary>Starts in the tray when the user signs in (HKCU Run value).</summary>
        public bool LaunchAtStartup { get { return Startup.Enabled; } }

        /// <summary>Puts the kept cursor on at sign-in, without the trial. Needs Launch at startup and a kept cursor.</summary>
        public bool ApplyAtStartup { get { return Settings.ApplyAtSignIn && Settings.KeptOnce && LaunchAtStartup; } }

        public bool KeptOnce { get { return Settings.KeptOnce; } }

        /// <summary>Whether a random saved cursor goes on at sign-in, and whether there is one that may skip the trial.</summary>
        public bool RandomAtStartup { get { return Settings.RandomAtSignIn && CanRandom; } }
        public bool CanRandom { get { return Settings.Saved.Exists(c => c.Kept); } }

        public void SetRandomAtStartup(bool on)
        {
            on &= CanRandom;
            if (Settings.RandomAtSignIn != on) { Settings.RandomAtSignIn = on; SaveSettings(); }
            if (StartupChanged != null) StartupChanged(this, EventArgs.Empty);
        }

        /// <summary>Returns an error message, or null. Turning launch off also turns Apply at startup off.</summary>
        public string SetLaunchAtStartup(bool on)
        {
            string error = null;
            try { Startup.Enabled = on; }
            catch (Exception e) { error = "Couldn't change startup: " + e.Message; }
            if (!LaunchAtStartup && Settings.ApplyAtSignIn) { Settings.ApplyAtSignIn = false; SaveSettings(); }
            if (StartupChanged != null) StartupChanged(this, EventArgs.Empty);
            return error;
        }

        /// <summary>Returns an error message, or null. Only possible once a cursor was kept and with launch on.</summary>
        public string SetApplyAtStartup(bool on)
        {
            string error = null;
            if (on && !Settings.KeptOnce) error = "Keep a cursor once before applying it at startup.";
            else if (on && !LaunchAtStartup) error = "Turn on Launch at startup first.";
            else if (Settings.ApplyAtSignIn != on) { Settings.ApplyAtSignIn = on; SaveSettings(); }
            if (StartupChanged != null) StartupChanged(this, EventArgs.Empty);
            return error;
        }

        void ReportStartupError(string error)
        {
            if (error != null) ShowTip(5000, AppInfo.Name, error, ToolTipIcon.Warning);
        }

        void ResetPointers()
        {
            Session.Shutdown();
            if (!CursorSession.ResetPointers())
                ShowTip(5000, AppInfo.Name, "Windows didn't reload the pointers. Sign out and back in to reset them.", ToolTipIcon.Warning);
        }

        public void ShowSettings()
        {
            if (quitting) return;
            if (form == null || form.IsDisposed)
            {
                form = WebSettingsForm.Available ? (Form)new WebSettingsForm(this) : new ClassicSettingsForm(this);
                form.FormClosed += (s, e) => { form = null; SyncTrail(); };
            }
            form.Show();
            if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
            form.Activate();
        }

        public void SaveSettings()
        {
            try { Settings.Save(); }
            catch (Exception e) { ShowTip(5000, AppInfo.Name, "Couldn't save settings: " + e.Message, ToolTipIcon.Warning); }
        }

        void Quit()
        {
            quitting = true;
            if (form != null) form.Close();
            Session.Shutdown(2000);
            tray.Visible = false;
            ExitThread();
        }

        // ------------------------------------------------------------ icons

        void SetIcon(SessionState state)
        {
            Size size = SystemInformation.SmallIconSize;
            int n = Math.Max(16, size.Width);
            using (var bitmap = new Bitmap(n, n))
            {
                using (Graphics g = Graphics.FromImage(bitmap))
                using (BuiltinArt art = BuiltinArt.Icon())
                {
                    g.Clear(Color.Transparent);
                    art.Draw(g, new RectangleF(0, 0, n, n));
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    float d = n * .45f;
                    var badge = new RectangleF(n - d, n - d, d - .5f, d - .5f);
                    if (state == SessionState.Active || state == SessionState.Trial)
                        using (var brush = new SolidBrush(state == SessionState.Active ? Color.FromArgb(0x2e, 0xcc, 0x71) : Color.FromArgb(0xff, 0x80, 0xab)))
                            g.FillEllipse(brush, badge);
                    else if (state == SessionState.Error)
                    {
                        g.FillEllipse(Brushes.Orange, badge);
                        using (var pen = new Pen(Color.Black, Math.Max(1, n / 16f)))
                            g.DrawLine(pen, badge.X + d / 2, badge.Y + d * .22f, badge.X + d / 2, badge.Y + d * .62f);
                    }
                }
                IntPtr handle = bitmap.GetHicon();
                Icon next = Icon.FromHandle(handle);
                tray.Icon = next;
                if (icon != null) { DestroyIcon(icon.Handle); icon.Dispose(); }
                icon = next;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Session.Dispose();
                tray.Visible = false;
                tray.Dispose();
                menu.Dispose();
                instance.Dispose();
                hotkey.Dispose();
                nextHotkey.Dispose();
                updateTimer.Dispose();
                power.Dispose();
                if (saveSoon != null) { if (saveSoon.Enabled) SaveSettings(); saveSoon.Dispose(); }
                if (icon != null) { DestroyIcon(icon.Handle); icon.Dispose(); }
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>A message-only window that receives one shortcut (RegisterHotKey; not an input hook).</summary>
    internal sealed class HotkeyWindow : NativeWindow, IDisposable
    {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window, int id);
        public const int Alt = 1, Ctrl = 2, Shift = 4;
        const int Id = 1, NoRepeat = 0x4000;
        readonly Action pressed;
        bool registered;

        public HotkeyWindow(Action pressed)
        {
            this.pressed = pressed;
            CreateHandle(new CreateParams { Parent = (IntPtr)(-3) }); // HWND_MESSAGE
        }

        /// <summary>Ctrl and/or Alt (Shift optional) with a letter, digit or F1–F24.</summary>
        public static bool Allowed(int modifiers, int key)
        {
            bool keyOk = (key >= 'A' && key <= 'Z') || (key >= '0' && key <= '9') || (key >= 0x70 && key <= 0x87);
            return keyOk && (modifiers & ~(Alt | Ctrl | Shift)) == 0 && (modifiers & (Alt | Ctrl)) != 0;
        }

        public static string Describe(int modifiers, int key)
        {
            if (key == 0) return "";
            string text = ((modifiers & Ctrl) != 0 ? "Ctrl+" : "") + ((modifiers & Alt) != 0 ? "Alt+" : "") + ((modifiers & Shift) != 0 ? "Shift+" : "");
            return text + (key >= 0x70 && key <= 0x87 ? "F" + (key - 0x6F) : ((char)key).ToString());
        }

        public bool Register(int modifiers, int key)
        {
            Unregister();
            if (!Allowed(modifiers, key)) return false;
            registered = RegisterHotKey(Handle, Id, (uint)(modifiers | NoRepeat), (uint)key);
            return registered;
        }

        public void Unregister()
        {
            if (registered) UnregisterHotKey(Handle, Id);
            registered = false;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312 && (int)m.WParam == Id) pressed(); // WM_HOTKEY
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            Unregister();
            if (Handle != IntPtr.Zero) DestroyHandle();
        }
    }
}
