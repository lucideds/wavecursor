// Look and feel from osu!wave src/style.css and src/cursor.css, Copyright (c) 2026 tohrumeow, MIT License.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WaveCursor
{
    internal static class Theme
    {
        public static readonly Color Pink = Color.FromArgb(0xff, 0x80, 0xab);
        public static readonly Color PinkHover = Color.FromArgb(0xff, 0x99, 0xc6);
        public static readonly Color OnPink = Color.FromArgb(0x28, 0x17, 0x25);
        public static readonly Color Muted = Color.FromArgb(0xaa, 0xa8, 0xaf);
        public static readonly Color Status = Color.FromArgb(0xca, 0xc4, 0xce);
        public static readonly Color Panel = Color.FromArgb(0x1b, 0x1b, 0x1e);
        public static readonly Color Base = Color.FromArgb(0x10, 0x10, 0x12);
        public static readonly Color Stage = Color.FromArgb(0x12, 0x12, 0x15);
        public static readonly Color Text = Color.FromArgb(0xf7, 0xf6, 0xf7);
        public static readonly Color ToggleOff = Color.FromArgb(0x42, 0x41, 0x46);

        /// <summary>A translucent colour (#rrggbbaa in the CSS) flattened onto <paramref name="under"/>.</summary>
        public static Color Over(Color under, Color over, int alpha)
        {
            Func<int, int, int> mix = (a, b) => (a * (255 - alpha) + b * alpha) / 255;
            return Color.FromArgb(mix(under.R, over.R), mix(under.G, over.G), mix(under.B, over.B));
        }

        public static readonly Color Line = Over(Panel, Color.White, 0x16);
        public static readonly Color Hover = Over(Panel, Color.White, 0x0b);

        public static Font Font(float px, FontStyle style = FontStyle.Regular, bool semibold = false)
        {
            string family = semibold ? "Segoe UI Semibold" : "Segoe UI";
            return new Font(family, px, style, GraphicsUnit.Pixel);
        }

        public static GraphicsPath Rounded(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { path.AddRectangle(r); return path; }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void FillRounded(Graphics g, Color color, RectangleF r, float radius)
        {
            using (GraphicsPath path = Rounded(r, radius))
            using (var brush = new SolidBrush(color))
                g.FillPath(brush, path);
        }

        public static void StrokeRounded(Graphics g, Color color, float width, RectangleF r, float radius)
        {
            r.Inflate(-width / 2, -width / 2);
            using (GraphicsPath path = Rounded(r, radius))
            using (var pen = new Pen(color, width))
                g.DrawPath(pen, path);
        }

        /// <summary>The stage background: #121215 with a faint 8 px dot grid, rounded 7 px.</summary>
        public static void PaintStage(Graphics g, Rectangle r, float scale)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            FillRounded(g, Stage, r, 7 * scale);
            float step = 8 * scale, dot = Math.Max(1, 1.6f * scale);
            using (var brush = new SolidBrush(Over(Stage, Color.White, 0x15)))
                for (float y = r.Top + step / 2; y < r.Bottom; y += step)
                    for (float x = r.Left + step / 2; x < r.Right; x += step)
                        g.FillEllipse(brush, x - dot / 2, y - dot / 2, dot, dot);
            StrokeRounded(g, Line, Math.Max(1, scale), r, 7 * scale);
        }

        // ---------------------------------------------------------------- window chrome

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        /// <summary>Dark title bar coloured like the panel (Windows 10 2004+; caption colour on Windows 11).</summary>
        public static void DarkTitleBar(IntPtr hwnd)
        {
            try
            {
                int on = 1;
                DwmSetWindowAttribute(hwnd, 20, ref on, 4);              // DWMWA_USE_IMMERSIVE_DARK_MODE
                int caption = Panel.R | Panel.G << 8 | Panel.B << 16;
                DwmSetWindowAttribute(hwnd, 35, ref caption, 4);         // DWMWA_CAPTION_COLOR
                int border = Line.R | Line.G << 8 | Line.B << 16;
                DwmSetWindowAttribute(hwnd, 34, ref border, 4);          // DWMWA_BORDER_COLOR
            }
            catch (DllNotFoundException) { }
        }
    }

    /// <summary>Base for the painted controls: knows the UI scale and paints on the parent's colour.</summary>
    internal abstract class ThemedControl : Control
    {
        float scale = 1;
        protected bool Hovered, Pressed;

        protected ThemedControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
        }

        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public float UiScale { get { return scale; } set { scale = value; Invalidate(); } }
        protected float S(float v) { return v * scale; }

        protected override void OnMouseEnter(EventArgs e) { Hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { Hovered = false; Pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { Pressed = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { Pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected void FocusRing(Graphics g, RectangleF r, float radius)
        {
            if (Focused && ShowFocusCues) Theme.StrokeRounded(g, Theme.Pink, S(2), r, radius);
        }

        protected static Color Dim(Color c, Color under, bool enabled)
        {
            return enabled ? c : Theme.Over(under, c, 115); // opacity .45
        }
    }

    internal enum ButtonKind { Ghost, Tint, Solid, Link }

    /// <summary>osu!wave's flat buttons: ghost, pink tint, solid pink, and pink text with an icon.</summary>
    internal sealed class FlatButton : ThemedControl
    {
        public ButtonKind Kind;
        public bool Outline;
        public string IconPath; // 24 × 24 stroke icon (osu!wave icons.js)

        public FlatButton(string text, ButtonKind kind)
        {
            Text = text;
            Kind = kind;
            SetStyle(ControlStyles.Selectable | ControlStyles.StandardClick, true);
            TabStop = true;
        }

        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

        public override Size GetPreferredSize(Size proposed)
        {
            Size text = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPadding);
            float pad = Kind == ButtonKind.Solid ? 20 : Kind == ButtonKind.Link ? 7 : 10;
            float icon = IconPath != null ? 16 + 8 : 0;
            return new Size((int)Math.Ceiling(text.Width + S(icon) + S(pad) * 2), Height);
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) OnClick(EventArgs.Empty);
            base.OnKeyUp(e);
        }

        protected override bool IsInputKey(Keys key) { return key == Keys.Enter || base.IsInputKey(key); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool hot = Enabled && Hovered;
            Color under = BackColor, fill = Color.Empty, text;
            switch (Kind)
            {
                case ButtonKind.Solid:
                    fill = hot ? Theme.PinkHover : Theme.Pink;
                    text = Theme.OnPink;
                    break;
                case ButtonKind.Tint:
                    fill = Theme.Over(under, Theme.Pink, hot ? 0x28 : 0x14);
                    text = Theme.Pink;
                    break;
                case ButtonKind.Link:
                    if (hot) fill = Theme.Over(under, Color.White, 0x0b);
                    text = Theme.Pink;
                    break;
                default:
                    if (hot) fill = Theme.Over(under, Color.White, 0x0b);
                    text = hot ? Color.White : Theme.Muted;
                    break;
            }
            RectangleF r = ClientRectangle;
            if (Pressed && Enabled)
            {
                // button:active { transform: scale(.94) }
                float dx = r.Width * .03f, dy = r.Height * .03f;
                r.Inflate(-dx, -dy);
            }
            if (!fill.IsEmpty) Theme.FillRounded(g, Dim(fill, under, Enabled), r, S(6));
            if (Outline) Theme.StrokeRounded(g, Dim(Theme.Over(under, Theme.Pink, 0x66), under, Enabled), Math.Max(1, S(1)), r, S(6));
            text = Dim(text, fill.IsEmpty ? under : fill, Enabled);

            Size size = TextRenderer.MeasureText(g, Text, Font, Size.Empty, TextFormatFlags.NoPadding);
            float icon = IconPath != null ? S(16) : 0, gap = IconPath != null ? S(8) : 0;
            float left = r.X + (r.Width - (icon + gap + size.Width)) / 2;
            if (IconPath != null)
            {
                GraphicsState state = g.Save();
                g.TranslateTransform(left, r.Y + (r.Height - icon) / 2);
                g.ScaleTransform(icon / 24, icon / 24);
                using (GraphicsPath path = SvgPath.Parse(IconPath))
                using (var pen = new Pen(text, 1.75f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawPath(pen, path);
                g.Restore(state);
            }
            var textBox = new Rectangle((int)(left + icon + gap), (int)r.Y, size.Width + 2, (int)r.Height);
            TextRenderer.DrawText(g, Text, Font, textBox, text, TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix);
            FocusRing(g, r, S(6));
        }
    }

    /// <summary>input[type=range]: 4 px track with pink progress, 11 px white thumb.</summary>
    internal sealed class Slider : ThemedControl
    {
        int min = 0, max = 100, value;
        public event EventHandler ValueChanged;

        public Slider()
        {
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
        }

        public int Minimum { get { return min; } set { min = value; Value = this.value; } }
        public int Maximum { get { return max; } set { max = value; Value = this.value; } }
        public int Value
        {
            get { return value; }
            set
            {
                int v = Math.Max(min, Math.Min(max, value));
                if (v == this.value) return;
                this.value = v;
                Invalidate();
                if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
            }
        }

        float Thumb { get { return S(11); } }

        void SetFromMouse(int x)
        {
            float track = Width - Thumb;
            if (track <= 0) return;
            Value = min + (int)Math.Round((x - Thumb / 2) / track * (max - min));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            if (e.Button == MouseButtons.Left) { Capture = true; SetFromMouse(e.X); }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (Capture && Pressed) SetFromMouse(e.X);
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e) { Capture = false; base.OnMouseUp(e); }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            Value += e.Delta > 0 ? 1 : -1;
            base.OnMouseWheel(e);
        }

        protected override bool IsInputKey(Keys key)
        {
            switch (key & Keys.KeyCode)
            {
                case Keys.Left: case Keys.Right: case Keys.Up: case Keys.Down: return true;
            }
            return base.IsInputKey(key);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            switch (e.KeyCode)
            {
                case Keys.Left: case Keys.Down: Value -= 1; break;
                case Keys.Right: case Keys.Up: Value += 1; break;
                case Keys.PageDown: Value -= 8; break;
                case Keys.PageUp: Value += 8; break;
                case Keys.Home: Value = min; break;
                case Keys.End: Value = max; break;
            }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float thumb = Thumb, track = S(4), cy = Height / 2f;
            float fraction = max > min ? (float)(value - min) / (max - min) : 0;
            float x = thumb / 2 + fraction * (Width - thumb);
            var rail = new RectangleF(0, cy - track / 2, Width, track);
            Theme.FillRounded(g, Theme.Over(BackColor, Color.White, 0x38), rail, track / 2);
            Theme.FillRounded(g, Theme.Pink, new RectangleF(0, rail.Y, x, track), track / 2);
            using (var shadow = new SolidBrush(Color.FromArgb(0x55, 0, 0, 0)))
                g.FillEllipse(shadow, x - thumb / 2, cy - thumb / 2 + S(1), thumb, thumb);
            g.FillEllipse(Brushes.White, x - thumb / 2, cy - thumb / 2, thumb, thumb);
            if (Focused && ShowFocusCues)
                using (var pen = new Pen(Theme.Pink, S(2)))
                    g.DrawEllipse(pen, x - thumb / 2 - S(2), cy - thumb / 2 - S(2), thumb + S(4), thumb + S(4));
        }
    }

    /// <summary>The 36 × 20 pill switch osu!wave uses for checkboxes.</summary>
    internal sealed class Toggle : ThemedControl
    {
        bool on;
        public event EventHandler CheckedChanged;

        public Toggle()
        {
            SetStyle(ControlStyles.Selectable | ControlStyles.StandardClick, true);
            TabStop = true;
        }

        public bool Checked
        {
            get { return on; }
            set
            {
                if (on == value) return;
                on = value;
                Invalidate();
                if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
            }
        }

        protected override void OnClick(EventArgs e) { Focus(); Checked = !Checked; base.OnClick(e); }
        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space) Checked = !Checked;
            base.OnKeyUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var pill = new RectangleF(0, (Height - S(20)) / 2, S(36), S(20));
            Theme.FillRounded(g, Dim(on ? Theme.Pink : Theme.ToggleOff, BackColor, Enabled), pill, S(10));
            float knob = S(14);
            float x = pill.X + S(3) + (on ? S(16) : 0);
            g.FillEllipse(Brushes.White, x, pill.Y + S(3), knob, knob);
            FocusRing(g, RectangleF.Inflate(pill, S(2), S(2)), S(12));
        }
    }

    /// <summary>A select box: dark field with a chevron that opens a dark menu of choices.</summary>
    internal sealed class Select : ThemedControl
    {
        public sealed class Item
        {
            public string Text;
            public object Value;
            public bool Enabled = true;
            public bool Separator;
            public override string ToString() { return Text; }
        }

        public readonly List<Item> Items = new List<Item>();
        public string Placeholder = "";
        int selected = -1;
        ContextMenuStrip menu;

        /// <summary>Raised when the user picks an item (not when code sets SelectedIndex).</summary>
        public event EventHandler Picked;

        public Select()
        {
            SetStyle(ControlStyles.Selectable | ControlStyles.StandardClick, true);
            TabStop = true;
            BackColor = Theme.Panel;
        }

        public int SelectedIndex { get { return selected; } set { selected = value; Invalidate(); } }
        public Item SelectedItem { get { return selected >= 0 && selected < Items.Count ? Items[selected] : null; } }

        protected override void OnClick(EventArgs e) { Focus(); Open(); base.OnClick(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter || (e.Alt && e.KeyCode == Keys.Down) || e.KeyCode == Keys.F4) Open();
            base.OnKeyDown(e);
        }

        void Open()
        {
            if (menu != null) menu.Dispose();
            menu = new ContextMenuStrip { Renderer = new DarkMenuRenderer(), ShowImageMargin = false, ShowCheckMargin = true, Font = Font };
            for (int i = 0; i < Items.Count; i++)
            {
                Item item = Items[i];
                if (item.Separator) { menu.Items.Add(new ToolStripSeparator()); continue; }
                int index = i;
                var entry = new ToolStripMenuItem(item.Text) { Enabled = item.Enabled, Checked = i == selected };
                entry.Click += (s, e) =>
                {
                    selected = index;
                    Invalidate();
                    if (Picked != null) Picked(this, EventArgs.Empty);
                };
                menu.Items.Add(entry);
            }
            menu.MinimumSize = new Size(Width, 0);
            menu.Show(this, new Point(0, Height + (int)S(2)));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF r = ClientRectangle;
            Theme.FillRounded(g, Theme.Base, r, S(6));
            Theme.StrokeRounded(g, Hovered ? Theme.Over(Theme.Base, Theme.Pink, 0x80) : Theme.Over(Theme.Base, Color.White, 0x15), Math.Max(1, S(1)), r, S(6));
            Item item = SelectedItem;
            string text = item == null ? Placeholder : item.Text;
            Color color = Dim(item == null ? Theme.Muted : Theme.Text, Theme.Base, Enabled);
            var box = new Rectangle((int)S(12), 0, Width - (int)S(38), Height);
            TextRenderer.DrawText(g, text, Font, box, color,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            float cx = Width - S(18), cy = Height / 2f;
            using (var pen = new Pen(Theme.Muted, S(1.6f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(pen, new[] { new PointF(cx - S(4), cy - S(2)), new PointF(cx, cy + S(2)), new PointF(cx + S(4), cy - S(2)) });
            FocusRing(g, r, S(6));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && menu != null) menu.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>Dark menus for the select boxes and the tray.</summary>
    internal sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        sealed class Colors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return Theme.Panel; } }
            public override Color ImageMarginGradientBegin { get { return Theme.Panel; } }
            public override Color ImageMarginGradientMiddle { get { return Theme.Panel; } }
            public override Color ImageMarginGradientEnd { get { return Theme.Panel; } }
            public override Color MenuBorder { get { return Theme.Line; } }
            public override Color MenuItemBorder { get { return Theme.Hover; } }
            public override Color MenuItemSelected { get { return Theme.Hover; } }
            public override Color MenuItemSelectedGradientBegin { get { return Theme.Hover; } }
            public override Color MenuItemSelectedGradientEnd { get { return Theme.Hover; } }
            public override Color SeparatorDark { get { return Theme.Line; } }
            public override Color SeparatorLight { get { return Theme.Panel; } }
            public override Color CheckBackground { get { return Theme.Panel; } }
            public override Color CheckSelectedBackground { get { return Theme.Hover; } }
            public override Color CheckPressedBackground { get { return Theme.Hover; } }
        }

        public DarkMenuRenderer() : base(new Colors()) { RoundedEdges = false; }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = !e.Item.Enabled ? Theme.Over(Theme.Panel, Theme.Muted, 140) : e.Item.Selected ? Color.White : Theme.Text;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = e.ImageRectangle;
            float s = r.Height / 16f;
            using (var pen = new Pen(Theme.Pink, 2 * s) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(pen, new[] { new PointF(r.X + 3 * s, r.Y + 8.5f * s), new PointF(r.X + 6.5f * s, r.Y + 12 * s), new PointF(r.X + 13 * s, r.Y + 4.5f * s) });
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Theme.Muted;
            base.OnRenderArrow(e);
        }
    }

    /// <summary>The 96 px hotspot picker: the cursor on the stage with a pink marker at the click point.</summary>
    internal sealed class PointPicker : ThemedControl
    {
        Bitmap image;
        public double PointX, PointY;
        /// <summary>Raised with the new fractions after a click; X/Y are already updated.</summary>
        public event EventHandler PointSet;
        public event EventHandler Centred;

        public PointPicker()
        {
            SetStyle(ControlStyles.Selectable | ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, true);
            TabStop = true;
            Cursor = Cursors.Cross;
        }

        public Bitmap Image
        {
            set { if (image != null) image.Dispose(); image = value; Invalidate(); }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            Focus();
            if (e.Button != MouseButtons.Left) return;
            PointX = Math.Min(1, Math.Max(0, (double)e.X / Width));
            PointY = Math.Min(1, Math.Max(0, (double)e.Y / Height));
            if (PointSet != null) PointSet(this, EventArgs.Empty);
            base.OnMouseClick(e);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e) { Centre(); base.OnMouseDoubleClick(e); }
        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) Centre();
            base.OnKeyUp(e);
        }
        protected override bool IsInputKey(Keys key) { return key == Keys.Enter || base.IsInputKey(key); }

        void Centre()
        {
            PointX = PointY = .5;
            if (Centred != null) Centred(this, EventArgs.Empty);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            Theme.PaintStage(g, ClientRectangle, UiScale);
            if (image != null)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(image, ClientRectangle);
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float x = (float)(PointX * Width), y = (float)(PointY * Height);
            float d = S(9) + S(4);
            using (var halo = new SolidBrush(Color.FromArgb(0xbb, 0, 0, 0)))
                g.FillEllipse(halo, x - d / 2 - S(1), y - d / 2 - S(1), d + S(2), d + S(2));
            g.FillEllipse(Brushes.White, x - d / 2, y - d / 2, d, d);
            using (var pink = new SolidBrush(Theme.Pink))
                g.FillEllipse(pink, x - d / 2 + S(2), y - d / 2 + S(2), d - S(4), d - S(4));
            if (Focused && ShowFocusCues) Theme.StrokeRounded(g, Theme.Pink, S(2), ClientRectangle, S(7));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && image != null) image.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// "Move your mouse here": shows the draft cursor, and draws the trail the way osu!wave's renderer does
    /// (145 ms of samples, 0.21× dots or 0.65× texture, alpha strength² × 0.4 / 0.53).
    /// </summary>
    internal sealed class TryArea : ThemedControl
    {
        const int Life = 145;
        struct Sample { public PointF Point; public long At; }
        readonly List<Sample> path = new List<Sample>();
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly Timer frame = new Timer { Interval = 15 };
        Bitmap texture;

        public bool TrailOn;
        public int CursorSize = 30;

        public TryArea()
        {
            frame.Tick += (s, e) =>
            {
                Prune();
                Invalidate();
                if (path.Count == 0) frame.Stop();
            };
        }

        /// <summary>The 64 × 64 trail texture (straight alpha) or null for pink dots.</summary>
        public Bitmap Texture
        {
            set { if (texture != null) texture.Dispose(); texture = value; Invalidate(); }
        }

        void Prune()
        {
            long now = clock.ElapsedMilliseconds;
            while (path.Count > 0 && now - path[0].At > Life) path.RemoveAt(0);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (TrailOn)
            {
                var p = new Sample { Point = e.Location, At = clock.ElapsedMilliseconds };
                // Collapse bursts of input without losing the start of each curve.
                if (path.Count > 1 && p.At - path[path.Count - 2].At < 3) path[path.Count - 1] = p;
                else path.Add(p);
                if (path.Count > 128) path.RemoveRange(0, path.Count - 128);
                if (!frame.Enabled) frame.Start();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            path.Clear();
            Invalidate();
            base.OnMouseLeave(e);
        }

        public void ClearTrail() { path.Clear(); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            Theme.PaintStage(g, ClientRectangle, UiScale);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            if (!TrailOn || path.Count == 0) return;

            using (GraphicsPath clip = Theme.Rounded(ClientRectangle, S(7)))
                g.SetClip(clip);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            long now = clock.ElapsedMilliseconds;
            bool textured = texture != null;
            float width = CursorSize * (textured ? .65f : .21f);
            using (var attributes = new ImageAttributes())
            using (var dot = new SolidBrush(Theme.Pink))
            {
                Sample previous = path[0];
                foreach (Sample p in path)
                {
                    float dx = p.Point.X - previous.Point.X, dy = p.Point.Y - previous.Point.Y;
                    int steps = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(dx * dx + dy * dy) / Math.Max(1, width * .12f)));
                    for (int j = 1; j <= steps; j++)
                    {
                        float f = (float)j / steps;
                        float age = now - previous.At - (p.At - previous.At) * f;
                        float strength = Math.Max(0, Math.Min(1, 1 - age / Life));
                        if (strength <= 0) continue;
                        float d = width * (.32f + .68f * strength);
                        float x = previous.Point.X + dx * f, y = previous.Point.Y + dy * f;
                        float alpha = strength * strength * (textured ? .53f : .4f);
                        if (textured)
                        {
                            attributes.SetColorMatrix(new ColorMatrix { Matrix33 = alpha });
                            g.DrawImage(texture, new Rectangle((int)(x - d / 2), (int)(y - d / 2), (int)Math.Max(1, d), (int)Math.Max(1, d)),
                                0, 0, texture.Width, texture.Height, GraphicsUnit.Pixel, attributes);
                        }
                        else
                        {
                            dot.Color = Color.FromArgb((int)(255 * alpha), Theme.Pink);
                            g.FillEllipse(dot, x - d / 2, y - d / 2, d, d);
                        }
                    }
                    previous = p;
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                frame.Dispose();
                if (texture != null) texture.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>A plain label on the panel colour that measures its own wrapped height.</summary>
    internal sealed class TextLabel : Label
    {
        public TextLabel(Color color)
        {
            ForeColor = color;
            BackColor = Theme.Panel;
            UseMnemonic = false;
            AutoSize = false;
        }

        public int HeightFor(int width)
        {
            if (string.IsNullOrEmpty(Text)) return 0;
            return TextRenderer.MeasureText(Text, Font, new Size(width, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl).Height;
        }
    }
}
