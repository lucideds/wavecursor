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
        readonly ToolStripMenuItem toggle, keep, trail, settingsItem, startup, signIn, reset, quit;
        readonly InstanceWindow instance;
        readonly PowerSaver power;
        Form form; // a WebSettingsForm, or ClassicSettingsForm without the WebView2 runtime
        ICursorEditor Editor { get { return form != null && !form.IsDisposed && form.Visible ? form as ICursorEditor : null; } }
        Icon icon;
        bool trayTrial, quitting;

        /// <summary>Raised when the applied settings change outside the settings window (tray trail toggle).</summary>
        public event EventHandler SettingsChanged;
        /// <summary>Raised when Launch at startup, Apply at startup, or whether a cursor was ever kept changes.</summary>
        public event EventHandler StartupChanged;

        public TrayApp(bool signInLaunch)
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
            settingsItem = new ToolStripMenuItem("Settings…", null, (s, e) => ShowSettings());
            settingsItem.Font = new Font(settingsItem.Font, FontStyle.Bold);
            startup = new ToolStripMenuItem("Launch at startup", null, (s, e) => ReportStartupError(SetLaunchAtStartup(!LaunchAtStartup)));
            signIn = new ToolStripMenuItem("Apply cursor at startup", null, (s, e) => ReportStartupError(SetApplyAtStartup(!ApplyAtStartup)));
            reset = new ToolStripMenuItem("Reset Windows pointers", null, (s, e) => ResetPointers());
            quit = new ToolStripMenuItem("Quit", null, (s, e) => Quit());
            menu.Items.AddRange(new ToolStripItem[] {
                toggle, keep, trail, new ToolStripSeparator(), settingsItem, new ToolStripSeparator(),
                startup, signIn, reset, new ToolStripSeparator(), quit });
            menu.Opening += (s, e) => RefreshMenu();

            tray = new NotifyIcon { ContextMenuStrip = menu, Text = AppInfo.Name, Visible = true };
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowSettings(); };
            tray.BalloonTipClicked += (s, e) => { if (Session.State == SessionState.Trial) Session.Keep(); };

            instance = new InstanceWindow(ShowSettings);
            power = new PowerSaver();
            power.Changed += (s, e) => SyncTrail();

            Startup.Refresh();
            OnState();

            if (signInLaunch && Settings.ApplyAtSignIn && Settings.KeptOnce)
            {
                // Known to work, and nobody can be expected to click Keep 15 s after logging in.
                Session.Test(EffectiveShape(Settings.Applied), keep: true);
            }
            else if (!signInLaunch) ShowSettings();
        }

        // ------------------------------------------------------------ session

        public bool TrailWanted(CursorShape shape) { return shape.Trail && !power.On; }

        CursorShape EffectiveShape(CursorShape shape)
        {
            CursorShape copy = shape.Clone();
            copy.Trail = TrailWanted(shape);
            return copy;
        }

        /// <summary>Starts a trial of <paramref name="shape"/>; the trail respects power saver.</summary>
        public void Test(CursorShape shape, bool fromTray = false)
        {
            trayTrial = fromTray;
            Session.Test(EffectiveShape(shape));
        }

        /// <summary>Tells the running helper whether to draw the trail for the shape the user is looking at.</summary>
        public void SyncTrail()
        {
            CursorShape shape = Editor != null ? Editor.Draft : Settings.Applied;
            Session.SetTrailOptions(shape.TrailLength, shape.TrailWidth);
            Session.SetTrail(TrailWanted(shape));
        }

        /// <summary>
        /// Trail settings need no trial: when the editor is tuning the cursor that is already kept,
        /// save its trail choices at once so they survive a restart.
        /// </summary>
        public void SaveTrailOf(CursorShape draft)
        {
            CursorShape applied = Settings.Applied;
            if (!draft.SameShape(applied) || Session.State != SessionState.Active) return;
            if (applied.Trail == draft.Trail && applied.TrailLength == draft.TrailLength && applied.TrailWidth == draft.TrailWidth) return;
            applied.Trail = draft.Trail;
            applied.TrailLength = draft.TrailLength;
            applied.TrailWidth = draft.TrailWidth;
            // Sliders report every step: write the file once they settle.
            if (saveSoon == null)
            {
                saveSoon = new Timer { Interval = 400 };
                saveSoon.Tick += (s, e) => { saveSoon.Stop(); SaveSettings(); };
            }
            saveSoon.Stop();
            saveSoon.Start();
        }

        Timer saveSoon;

        void ToggleFromTray()
        {
            if (Session.Running) Session.Restore();
            else Test(Settings.Applied, fromTray: true);
        }

        void OnKept()
        {
            // Session.Shape has the power-saver-adjusted trail; store what the user chose instead.
            CursorShape kept = Session.Shape.Clone();
            CursorShape chosen = Editor != null && Editor.Draft.SameShape(kept) ? Editor.Draft : Settings.Applied;
            kept.Trail = chosen.Trail;
            kept.TrailLength = chosen.TrailLength;
            kept.TrailWidth = chosen.TrailWidth;
            Settings.Applied = kept;
            bool first = !Settings.KeptOnce;
            Settings.KeptOnce = true;
            SaveSettings();
            if (first && StartupChanged != null) StartupChanged(this, EventArgs.Empty); // Apply at startup is available now
        }

        void OnState()
        {
            SessionState state = Session.State;
            SetIcon(state);
            tray.Text = AppInfo.Name + " · " + (state == SessionState.Active ? "on" : state == SessionState.Trial ? "trial" :
                state == SessionState.Error ? "error" : "off");
            if (state == SessionState.Trial && trayTrial)
                tray.ShowBalloonTip(15000, "Keep this cursor?",
                    "Click here, or Keep in the tray menu, within 15 seconds. Otherwise Windows goes back to your previous cursor.",
                    ToolTipIcon.Info);
            if (state == SessionState.Error && (form == null || !form.Visible))
                tray.ShowBalloonTip(8000, AppInfo.Name, Session.ErrorText, ToolTipIcon.Warning);
            if (state != SessionState.Trial && state != SessionState.Spawning) trayTrial = false;
            if (form is ICursorEditor editor && !form.IsDisposed) editor.OnSessionState();
        }

        // ------------------------------------------------------------ menu

        void RefreshMenu()
        {
            bool running = Session.Running;
            toggle.Text = running ? "Restore Windows cursor" : "Apply cursor";
            keep.Visible = Session.State == SessionState.Trial;
            trail.Checked = Settings.Applied.Trail;
            startup.Checked = LaunchAtStartup;
            signIn.Checked = ApplyAtStartup;
            signIn.Enabled = Settings.KeptOnce && LaunchAtStartup;
            signIn.ToolTipText = !Settings.KeptOnce ? "Available after you've kept a cursor once." :
                                 !LaunchAtStartup ? "Turn on Launch at startup first." : null;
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
            if (error != null) tray.ShowBalloonTip(5000, AppInfo.Name, error, ToolTipIcon.Warning);
        }

        void ResetPointers()
        {
            Session.Shutdown();
            if (!CursorSession.ResetPointers())
                tray.ShowBalloonTip(5000, AppInfo.Name, "Windows didn't reload the pointers. Sign out and back in to reset them.", ToolTipIcon.Warning);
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
            catch (Exception e) { tray.ShowBalloonTip(5000, AppInfo.Name, "Couldn't save settings: " + e.Message, ToolTipIcon.Warning); }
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
                using (BuiltinArt arrow = BuiltinArt.Arrow())
                {
                    g.Clear(Color.Transparent);
                    arrow.Draw(g, new RectangleF(0, 0, n * 28f / 30, n));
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
                power.Dispose();
                if (saveSoon != null) { if (saveSoon.Enabled) SaveSettings(); saveSoon.Dispose(); }
                if (icon != null) { DestroyIcon(icon.Handle); icon.Dispose(); }
            }
            base.Dispose(disposing);
        }
    }
}
