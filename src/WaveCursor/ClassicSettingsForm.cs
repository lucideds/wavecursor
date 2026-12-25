// Layout and wording follow osu!wave's cursor editor (src/index.html #cursorEditor, src/cursor.css),
// Copyright (c) 2026 tohrumeow, MIT License.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WaveCursor
{
    /// <summary>Fallback editor for PCs without the WebView2 runtime: pick a skin, size, hotspot and trail, then Use in Windows → Keep.</summary>
    internal sealed class ClassicSettingsForm : Form, ICursorEditor
    {
        [DllImport("user32.dll")] static extern IntPtr CreateIconFromResourceEx(byte[] data, uint length, bool icon, uint version, int w, int h, uint flags);
        [DllImport("user32.dll")] static extern bool DestroyCursor(IntPtr cursor);

        const string FolderIcon = "M2 6Q2 4 4 4H9L12 7H20Q22 7 22 9V18Q22 20 20 20H4Q2 20 2 18ZM3 10H21";
        const string StatusOff = "Turn on the cursor, then click Keep within 15 seconds. It works across Windows, even with this window closed.";
        const string StatusTrial = "Click Keep within 15 seconds, or Windows will go back to your previous cursor.";
        const string StatusActive = "Cursor is on across Windows. Your previous cursor comes back when you quit.";
        const string BadSkin = "Couldn't open the cursor. Choose a skin with cursor.png, or a visible PNG up to 1024 × 1024 and 2 MB.";
        const string LazerHint = "osu!lazer skins: in lazer, open Settings → Skin → Export, then open the .osk here.";

        readonly TrayApp app;
        public CursorShape Draft { get; private set; }

        readonly TextLabel title = new TextLabel(Color.White) { Text = AppInfo.Name };
        readonly TextLabel nameLabel = new TextLabel(Color.White) { AutoEllipsis = true };
        readonly FlatButton open = new FlatButton("Open file", ButtonKind.Link) { IconPath = FolderIcon };
        readonly TextLabel intro = new TextLabel(Theme.Muted);
        readonly Select skins = new Select { Placeholder = "Installed osu! skins" };
        readonly PointPicker point = new PointPicker();
        readonly TryArea tryArea = new TryArea { Text = "Move your mouse here" };
        readonly TextLabel hotspotLabel = new TextLabel(Color.White) { Text = "Hotspot" };
        readonly Select anchor = new Select();
        readonly TextLabel sizeTitle = new TextLabel(Color.White) { Text = "Size" };
        readonly Slider size = new Slider { Minimum = 16, Maximum = 128 };
        readonly TextLabel sizeValue = new TextLabel(Theme.Pink) { TextAlign = ContentAlignment.MiddleRight };
        readonly TextLabel sizeNote = new TextLabel(Theme.Muted) { Text = "Windows shows custom cursors at the same pixel size on every monitor, whatever the display scaling." };
        readonly TextLabel trailLabel = new TextLabel(Color.White) { Text = "Cursor trail" };
        readonly Toggle trail = new Toggle();
        readonly TextLabel windowsLabel = new TextLabel(Color.White) { Text = "Windows cursor" };
        readonly FlatButton test = new FlatButton("Use in Windows", ButtonKind.Tint) { Outline = true };
        readonly FlatButton keep = new FlatButton("Keep", ButtonKind.Solid);
        readonly FlatButton restore = new FlatButton("Restore", ButtonKind.Tint);
        readonly TextLabel status = new TextLabel(Theme.Status);
        readonly TextLabel error = new TextLabel(Theme.Pink) { Visible = false };
        readonly FlatButton resetButton = new FlatButton("Default", ButtonKind.Ghost);
        readonly FlatButton done = new FlatButton("Done", ButtonKind.Solid);
        int line1, line2; // y of the two divider lines
        // Control.Visible reads false until the window is shown, so layout uses these instead.
        bool showTest = true, showKeep, showRestore, showError;

        List<SkinEntry> entries = new List<SkinEntry>();
        IntPtr tryHandle;
        Cursor tryCursor;
        bool loading;

        public ClassicSettingsForm(TrayApp app)
        {
            this.app = app;
            Draft = app.Settings.Applied.Clone();
            Text = AppInfo.Name;
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ShowIcon = false;
            DoubleBuffered = true;
            KeyPreview = true;

            intro.Text = "Choose an osu!stable skin, open a .osk, or load a PNG. You can also drop one here." +
                         (SkinCatalogue.LazerDetected() ? "\n" + LazerHint : "");
            anchor.Items.Add(new Select.Item { Text = "Centre" });
            anchor.Items.Add(new Select.Item { Text = "Top-left corner" });
            anchor.Items.Add(new Select.Item { Text = "Custom point", Enabled = false });

            Controls.AddRange(new Control[] {
                title, nameLabel, open, intro, skins, point, tryArea, hotspotLabel, anchor, sizeTitle, size, sizeValue, sizeNote,
                trailLabel, trail, windowsLabel, test, keep, restore, status, error, resetButton, done });

            skins.Picked += (s, e) => SkinPicked();
            open.Click += (s, e) => OpenFile();
            AllowDrop = true;
            DragEnter += (s, e) => { if (Dropped(e) != null) e.Effect = DragDropEffects.Copy; };
            DragDrop += (s, e) => { string file = Dropped(e); if (file != null) Choose(file); };
            size.ValueChanged += (s, e) => { if (!loading) { Draft.Size = size.Value; Changed(); } };
            anchor.Picked += (s, e) => AnchorPicked();
            trail.CheckedChanged += (s, e) =>
            {
                if (loading) return;
                Draft.Trail = trail.Checked;
                tryArea.TrailOn = Draft.Trail;
                tryArea.ClearTrail();
                app.SyncTrail();
            };
            point.PointSet += (s, e) => { Draft.X = point.PointX; Draft.Y = point.PointY; Draft.Corner = false; Changed(); };
            point.Centred += (s, e) => { Draft.Centre(); Changed(); };
            test.Click += (s, e) => { HideError(); app.Test(Draft); };
            keep.Click += (s, e) => app.Session.Keep();
            restore.Click += (s, e) => app.Session.Restore();
            resetButton.Click += (s, e) => SetDraft(CursorShape.Default());
            done.Click += (s, e) => Close();
            app.SettingsChanged += OnAppSettingsChanged;
            DpiChanged += (s, e) => { Relayout(); Changed(); };

            Relayout();
            SetDraft(Draft);
            ListSkins();
            OnSessionState();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.DarkTitleBar(Handle);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { Close(); e.Handled = true; }
            base.OnKeyDown(e);
        }

        // ------------------------------------------------------------ layout

        float scale;
        int S(float v) { return (int)Math.Round(v * scale); }

        /// <summary>Single column, 450 px wide with 26 px padding, like osu!wave's dialog. Re-run on DPI and text changes.</summary>
        void Relayout()
        {
            float next = DeviceDpi / 96f;
            if (Math.Abs(next - scale) > .001f)
            {
                scale = next;
                Font = Theme.Font(14 * scale);
                title.Font = Theme.Font(25 * scale, FontStyle.Bold);
                foreach (Control c in new Control[] { nameLabel, hotspotLabel, sizeTitle, trailLabel, open, resetButton, done })
                    c.Font = Theme.Font((c == open ? 13 : 14) * scale, FontStyle.Regular, semibold: true);
                windowsLabel.Font = Theme.Font(13 * scale, FontStyle.Bold);
                foreach (Control c in new Control[] { test, keep, restore }) c.Font = Theme.Font(12 * scale, FontStyle.Regular, semibold: true);
                foreach (Control c in new Control[] { intro, sizeValue, sizeNote, status, error, tryArea }) c.Font = Theme.Font(12 * scale);
                skins.Font = anchor.Font = Theme.Font(13 * scale);
                foreach (Control c in Controls) if (c is ThemedControl t) t.UiScale = scale;
            }
            SuspendLayout();
            int pad = S(26), width = S(450), x = pad, y = pad;

            title.SetBounds(x, y, width, S(34)); y += S(34) + S(12);

            int openWidth = open.GetPreferredSize(Size.Empty).Width;
            open.SetBounds(x + width - openWidth, y, openWidth, S(30));
            nameLabel.SetBounds(x, y, width - openWidth - S(12), S(30));
            nameLabel.TextAlign = ContentAlignment.MiddleLeft;
            y += S(30) + S(6);

            intro.SetBounds(x, y, width, intro.HeightFor(width)); y += intro.Height + S(12);
            skins.SetBounds(x, y, width, S(34)); y += S(34) + S(17);

            point.SetBounds(x, y, S(96), S(96));
            tryArea.SetBounds(x + S(96) + S(12), y, width - S(96) - S(12), S(96));
            y += S(96) + S(20);

            Row(hotspotLabel, anchor, S(200), S(34), ref y);
            int valueWidth = S(100), sliderWidth = (int)(width * .52f);
            sizeTitle.SetBounds(x, y, S(80), S(34));
            sizeTitle.TextAlign = ContentAlignment.MiddleLeft;
            sizeValue.SetBounds(x + width - valueWidth, y, valueWidth, S(34));
            size.SetBounds(x + width - valueWidth - S(12) - sliderWidth, y + S(9), sliderWidth, S(16));
            y += S(34) + S(2);
            sizeNote.SetBounds(x, y, width, sizeNote.HeightFor(width)); y += sizeNote.Height + S(12);
            Row(trailLabel, trail, S(36), S(34), ref y);

            y += S(6); line1 = y; y += S(14);
            int h = S(30), right = x + width;
            foreach (var (b, show) in new[] { (restore, showRestore), (keep, showKeep), (test, showTest) })
            {
                b.Visible = show;
                if (!show) continue;
                int w = Math.Max(S(64), b.GetPreferredSize(Size.Empty).Width);
                right -= w;
                b.SetBounds(right, y, w, h);
                right -= S(8);
            }
            windowsLabel.SetBounds(x, y, Math.Max(0, right - x), h);
            windowsLabel.TextAlign = ContentAlignment.MiddleLeft;
            y += h + S(8);
            status.SetBounds(x, y, width, status.HeightFor(width)); y += status.Height + S(6);
            error.Visible = showError;
            if (showError) { error.SetBounds(x, y, width, error.HeightFor(width)); y += error.Height + S(6); }

            y += S(14); line2 = y; y += S(16);
            int doneWidth = Math.Max(S(90), done.GetPreferredSize(Size.Empty).Width);
            done.SetBounds(x + width - doneWidth, y, doneWidth, S(34));
            int resetWidth = resetButton.GetPreferredSize(Size.Empty).Width;
            resetButton.SetBounds(x, y, resetWidth, S(34));
            y += S(34) + pad;

            ClientSize = new Size(width + pad * 2, y);
            ResumeLayout();
            Invalidate();
        }

        void Row(Label label, Control control, int controlWidth, int height, ref int y)
        {
            int pad = S(26), width = S(450);
            label.SetBounds(pad, y, width - controlWidth - S(12), height);
            label.TextAlign = ContentAlignment.MiddleLeft;
            int controlHeight = control is Toggle ? S(20) : height;
            control.SetBounds(pad + width - controlWidth, y + (height - controlHeight) / 2, controlWidth, controlHeight);
            y += height + S(10);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen = new Pen(Theme.Line, Math.Max(1, scale)))
            {
                e.Graphics.DrawLine(pen, S(26), line1, S(26) + S(450), line1);
                e.Graphics.DrawLine(pen, S(26), line2, S(26) + S(450), line2);
            }
        }

        // ------------------------------------------------------------ skins

        IEnumerable<string> Roots()
        {
            return app.Settings.StableRoots.Concat(SkinCatalogue.DefaultStableRoots());
        }

        void ListSkins()
        {
            entries = SkinCatalogue.Installed(Roots());
            skins.Items.Clear();
            foreach (SkinEntry entry in entries) skins.Items.Add(new Select.Item { Text = entry.Label, Value = entry });
            if (entries.Count > 0) skins.Items.Add(new Select.Item { Separator = true });
            skins.Items.Add(new Select.Item { Text = "Refresh list", Value = "refresh" });
            skins.Items.Add(new Select.Item { Text = "Add osu! folder…", Value = "folder" });
            skins.SelectedIndex = -1;
            skins.Placeholder = entries.Count > 0 ? "Installed osu! skins (" + entries.Count + ")" : "No osu! skins found";
        }

        void SkinPicked()
        {
            Select.Item item = skins.SelectedItem;
            skins.SelectedIndex = -1;
            if (item == null) return;
            if (item.Value is SkinEntry entry) Choose(entry.CursorPath);
            else if ((string)item.Value == "refresh") ListSkins();
            else if ((string)item.Value == "folder") AddFolder();
        }

        void OpenFile()
        {
            using (var dialog = new OpenFileDialog { Filter = "osu! skins and images (*.osk;*.png)|*.osk;*.png", Title = "Open a cursor" })
            {
                string skinsDir = Roots().Select(r => Path.Combine(r, "Skins")).FirstOrDefault(Directory.Exists);
                if (skinsDir != null) dialog.InitialDirectory = skinsDir;
                if (dialog.ShowDialog(this) == DialogResult.OK) Choose(dialog.FileName);
            }
        }

        /// <summary>The one .osk or .png being dragged, or null.</summary>
        static string Dropped(DragEventArgs e)
        {
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length != 1) return null;
            return files[0].EndsWith(".osk", StringComparison.OrdinalIgnoreCase) || files[0].EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? files[0] : null;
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

        void Choose(string file)
        {
            try
            {
                SkinData data = SkinCatalogue.Read(file);
                SetDraft(CursorShape.FromSkin(data, Draft));
            }
            catch { ShowError(BadSkin); }
        }

        // ------------------------------------------------------------ draft

        void SetDraft(CursorShape shape)
        {
            // Validate the final image even at the smallest selectable size.
            try { using (CursorArt art = shape.Art()) CursorRenderer.Render(art, 16); }
            catch { ShowError(BadSkin); return; }
            Draft = shape;
            HideError();
            loading = true;
            try
            {
                size.Value = Draft.Size;
                trail.Checked = Draft.Trail;
            }
            finally { loading = false; }
            tryArea.TrailOn = Draft.Trail;
            try { tryArea.Texture = Draft.Tail == null ? null : CursorRenderer.ToBitmap(Decode(Draft.Tail, 64)); }
            catch { tryArea.Texture = null; }
            Changed();
            app.SyncTrail();
        }

        static Pixels Decode(string base64, int n)
        {
            using (BitmapArt art = BitmapArt.FromPng(Convert.FromBase64String(base64)))
                return CursorRenderer.Render(art, n);
        }

        void AnchorPicked()
        {
            if (anchor.SelectedIndex == 2) return;
            Draft.Corner = anchor.SelectedIndex == 1;
            if (Draft.Corner) Draft.X = Draft.Y = 0;
            else Draft.Centre();
            if (Draft.Corner && Draft.Image == null) { Draft.X = BuiltinArt.ArrowX; Draft.Y = BuiltinArt.ArrowY; }
            Changed();
        }

        /// <summary>Redraws everything that depends on the draft; a new shape ends the running session.</summary>
        void Changed()
        {
            if (app.Session.Running && !Draft.SameShape(app.Session.Shape)) app.Session.Restore();
            nameLabel.Text = Draft.Name;
            sizeValue.Text = (Draft.Size / 64.0).ToString("0.##") + "× · " + Draft.Size + " px";
            anchor.SelectedIndex = Draft.Corner ? 1 : Draft.IsCentred() ? 0 : 2;
            point.PointX = Draft.X;
            point.PointY = Draft.Y;
            tryArea.CursorSize = Draft.Size;
            try
            {
                using (CursorArt art = Draft.Art())
                    point.Image = CursorRenderer.ToBitmap(CursorRenderer.Render(art, Math.Max(16, S(96))));
                SetTryCursor();
            }
            catch { ShowError(BadSkin); }
        }

        void SetTryCursor()
        {
            CursorPayload payload = Draft.ToPayload();
            byte[] blob = CursorResource.Build(payload.Image, payload.X, payload.Y);
            int n = payload.Image.Size;
            IntPtr handle = CreateIconFromResourceEx(blob, (uint)blob.Length, false, 0x30000, n, n, 0);
            if (handle == IntPtr.Zero) return;
            Cursor previous = tryCursor;
            tryArea.Cursor = tryCursor = new Cursor(handle);
            if (previous != null) previous.Dispose();
            if (tryHandle != IntPtr.Zero) DestroyCursor(tryHandle);
            tryHandle = handle;
        }

        void ShowError(string text)
        {
            error.Text = text;
            showError = true;
            Relayout();
        }

        void HideError()
        {
            if (!showError) return;
            showError = false;
            Relayout();
        }

        void OnAppSettingsChanged(object sender, EventArgs e)
        {
            loading = true;
            trail.Checked = Draft.Trail;
            loading = false;
            tryArea.TrailOn = Draft.Trail;
        }

        // ------------------------------------------------------------ session

        public void OnSessionState()
        {
            SessionState state = app.Session.State;
            bool running = state == SessionState.Trial || state == SessionState.Active || state == SessionState.Spawning;
            showTest = !running;
            showRestore = running;
            showKeep = state == SessionState.Trial;
            test.Enabled = restore.Enabled = state != SessionState.Spawning;
            status.Text = state == SessionState.Trial ? StatusTrial :
                          state == SessionState.Active ? StatusActive :
                          state == SessionState.Error ? app.Session.ErrorText :
                          state == SessionState.Spawning ? "Starting…" : StatusOff;
            status.ForeColor = state == SessionState.Error ? Theme.Pink : Theme.Status;
            Relayout();
            if (state == SessionState.Trial) keep.Focus();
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
                tryArea.Cursor = Cursors.Default;
                if (tryCursor != null) tryCursor.Dispose();
            }
            if (tryHandle != IntPtr.Zero) { DestroyCursor(tryHandle); tryHandle = IntPtr.Zero; }
            base.Dispose(disposing);
        }
    }
}
