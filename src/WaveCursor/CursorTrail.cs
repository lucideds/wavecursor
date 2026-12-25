// Ported from osu!wave scripts/cursor-trail.cs, Copyright (c) 2026 tohrumeow, MIT License.
//
// Optional, non-activating Windows trail, hidden over the owner's own windows
// (the settings window has its own preview). Only keep the last Life ms of motion
// (145 by default). With a click effect on, draw a short ring, pulse or burst where
// ButtonWatch saw a mouse button go down.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WaveCursor {

sealed class CursorTrail : IDisposable {
    // Largest trail window per side. A long trail flicked across a 4K screen spans well over
    // 1024 px, and a smaller cap cut off its tail. Surfaces past Keep are freed when the trail fades.
    const int Limit = 4096, Keep = 1024;
    // Trail lifetime in ms (osu!wave: 145) and width as a percentage of osu!wave's.
    public const int DefaultLife = 145, MinLife = 50, MaxLife = 600, DefaultWidth = 100, MinWidth = 25, MaxWidth = 300;
    int Life = DefaultLife;
    readonly int size;
    [StructLayout(LayoutKind.Sequential)]
    struct CursorInfo { public int size, flags; public IntPtr cursor; public Point position; }
    [StructLayout(LayoutKind.Sequential)]
    struct Blend { public byte op, flags, alpha, format; }
    [StructLayout(LayoutKind.Sequential)]
    struct Header {
        public int size, width, height;
        public short planes, bits;
        public int compression, bytes, x, y, used, important;
    }
    [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window,int command);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr window,IntPtr dst,ref Point point,ref Size size,
        IntPtr src,ref Point origin,int key,ref Blend blend,int flags);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc,ref Header header,uint usage,out IntPtr pixels,IntPtr section,uint offset);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr bitmap);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr bitmap);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);

    // along: how far the pointer had come (px) since the trail began.
    struct Sample { public Point point; public long at; public double along; }
    readonly List<Sample> path = new List<Sample>();
    // Click effects: where a button went down, and when. Each lasts tune.ClickLength ms.
    readonly List<Sample> ripples = new List<Sample>();
    bool overOwner;
    readonly MonitorRate rate = new MonitorRate();
    long lastActive; // when the pointer last moved or clicked
    readonly IntPtr[] ours; // the pointers this session replaced: the trail shows only while one is visible
    readonly uint owner;
    double width;
    readonly byte[] texture;
    TrailTune tune = new TrailTune();
    readonly Bitmap[] stamps = new Bitmap[32];
    readonly Color[] colours = new Color[32]; // per strength level: the dot, ribbon and ripple colour
    bool UseTexture { get { return texture != null && tune.Style == TrailTune.StyleAuto; } }
    bool Ribbon { get { return tune.Style == TrailTune.StyleRibbon; } }
    NativeWindow window;
    bool visible;
    Point last;
    IntPtr dc, dib, original;
    Bitmap surface;
    Graphics paint;

    public CursorTrail(uint owner,IntPtr[] ours,int size,byte[] texture) {
        this.owner = owner;
        this.ours = ours;
        this.texture = texture;
        this.size = size;
        width = size*(UseTexture ? .65 : .21);
    }
    /// <summary>Premultiplied 64×64 texture with its hue turned by <paramref name="degrees"/>.</summary>
    static byte[] Shifted(byte[] premultiplied,int degrees) {
        byte[] d = (byte[])premultiplied.Clone();
        if (degrees%360 == 0) return d;
        for (int i=0;i<d.Length;i+=4) {
            int a = d[i+3];
            if (a == 0) continue;
            for (int c=0;c<3;c++) d[i+c] = (byte)Math.Min(255,(d[i+c]*255+a/2)/a);
        }
        CursorRenderer.ShiftHue(d,0,d.Length,degrees);
        for (int i=0;i<d.Length;i+=4) {
            int a = d[i+3];
            for (int c=0;c<3;c++) d[i+c] = (byte)((d[i+c]*a+127)/255);
        }
        return d;
    }
    /// <summary>
    /// How far round the wheel (degrees) a rainbow trail is at <paramref name="strength"/>. The faint end can't be
    /// seen, so nearly all the colours have to pass while the trail is still strong: 288 degrees by strength .4.
    /// The same as levelHue in editor.js.
    /// </summary>
    internal static int RainbowTurn(double strength) { return (int)Math.Floor((1-strength)*480+.5); }
    static Bitmap TextureBitmap(byte[] premultiplied) {
        var source = new Bitmap(64,64,PixelFormat.Format32bppPArgb);
        BitmapData bits = source.LockBits(new Rectangle(0,0,64,64),ImageLockMode.WriteOnly,source.PixelFormat);
        try { Marshal.Copy(premultiplied,0,bits.Scan0,premultiplied.Length); }
        finally { source.UnlockBits(bits); }
        return source;
    }
    void Prepare() {
        // WS_POPUP, WS_EX_LAYERED | TRANSPARENT | NOACTIVATE | TOOLWINDOW | TOPMOST.
        window = new NativeWindow();
        window.CreateHandle(new CreateParams { Style=unchecked((int)0x80000000), ExStyle=0x080800A8 });
        dc = CreateCompatibleDC(IntPtr.Zero);
        if (dc == IntPtr.Zero) throw new InvalidOperationException();
        // Precompute the same size, opacity and colour curve as the renderer. Level i is strength (i+1)/32:
        // the newest part of the trail is the strongest. A rainbow trail turns older levels round the wheel.
        var textures = new Dictionary<int,Bitmap>();
        try {
            for (int i=0;i<stamps.Length;i++) {
                double strength = (i+1.0)/stamps.Length;
                int hue = tune.Hue + (tune.Rainbow ? RainbowTurn(strength) : 0);
                colours[i] = tune.TrailRgb >= 0 ? Color.FromArgb(tune.TrailRgb | unchecked((int)0xFF000000)) : CursorRenderer.ShiftHue(CursorRenderer.DotColor,hue);
                if (Ribbon) continue;
                int n = Math.Max(1,(int)Math.Round(width*(.32+.68*strength)));
                float alpha = (float)Math.Min(1,Math.Pow(strength,tune.Fade)*(UseTexture ? .53 : .4)*tune.Opacity/100.0);
                stamps[i] = new Bitmap(n,n,PixelFormat.Format32bppPArgb);
                using (Graphics g = Graphics.FromImage(stamps[i])) {
                    if (!UseTexture) {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        using (Brush brush = new SolidBrush(Color.FromArgb((int)(255*alpha),colours[i])))
                            g.FillEllipse(brush,0,0,n,n);
                    } else using (ImageAttributes options = new ImageAttributes()) {
                        int key = ((hue%360)+360)%360;
                        Bitmap source;
                        if (!textures.TryGetValue(key,out source)) textures[key] = source = TextureBitmap(Shifted(texture,key));
                        options.SetColorMatrix(new ColorMatrix { Matrix33=alpha });
                        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        g.DrawImage(source,new Rectangle(0,0,n,n),0,0,64,64,GraphicsUnit.Pixel,options);
                    }
                }
            }
        } finally {
            foreach (Bitmap b in textures.Values) b.Dispose();
        }
    }

    void ClearSurface() {
        if (paint != null) { paint.Dispose(); paint = null; }
        if (surface != null) { surface.Dispose(); surface = null; }
        if (original != IntPtr.Zero) { SelectObject(dc,original); original = IntPtr.Zero; }
        if (dib != IntPtr.Zero) { DeleteObject(dib); dib = IntPtr.Zero; }
    }
    void Resize(int w,int h) {
        // Reuse a small top-down, premultiplied surface, even on multi-monitor desktops.
        if (surface != null && surface.Width >= w && surface.Height >= h) return;
        w = (Math.Max(w,surface == null ? 0 : surface.Width)+127)/128*128;
        h = (Math.Max(h,surface == null ? 0 : surface.Height)+127)/128*128;
        ClearSurface();
        Header header = new Header { size=40, width=w, height=-h, planes=1, bits=32 };
        IntPtr pixels;
        dib = CreateDIBSection(dc,ref header,0,out pixels,IntPtr.Zero,0);
        if (dib == IntPtr.Zero) throw new InvalidOperationException();
        original = SelectObject(dc,dib);
        if (original == IntPtr.Zero) throw new InvalidOperationException();
        surface = new Bitmap(w,h,w*4,PixelFormat.Format32bppPArgb,pixels);
        paint = Graphics.FromImage(surface);
    }
    double ClickScale { get { return size*tune.ClickSize/100.0; } }
    double RippleStroke { get { return Math.Max(2,ClickScale/12); } }
    double RippleReach { get { return ClickScale*.8+RippleStroke; } }
    void Paint(long now,bool show) {
        if (window == null) Prepare();
        int pad = (int)Math.Ceiling(Math.Max(width/2,ripples.Count>0 ? RippleReach : 0))+1;
        var points = new List<Point>();
        foreach (Sample s in path) points.Add(s.point);
        foreach (Sample r in ripples) points.Add(r.point);
        Point tip = points[points.Count-1];
        int x=tip.X, y=tip.Y, right=x, bottom=y;
        for (int i=points.Count-2;i>=0;i--) {
            Point p = points[i];
            if (Math.Max(right,p.X)-Math.Min(x,p.X)+2*pad>Limit ||
                Math.Max(bottom,p.Y)-Math.Min(y,p.Y)+2*pad>Limit) {
                // Too far from the newest point: drop the older trail (and any ripple left that far behind).
                if (i<path.Count) path.RemoveRange(0,i+1);
                else ripples.RemoveRange(0,i-path.Count+1);
                break;
            }
            x=Math.Min(x,p.X); y=Math.Min(y,p.Y);
            right=Math.Max(right,p.X); bottom=Math.Max(bottom,p.Y);
        }
        Point pos = new Point(x-pad,y-pad), origin = Point.Empty;
        Size size = new Size(right-x+2*pad,bottom-y+2*pad);
        Resize(size.Width,size.Height);
        paint.SetClip(new Rectangle(origin,size));
        paint.CompositingMode = CompositingMode.SourceCopy;
        paint.FillRectangle(Brushes.Transparent,0,0,size.Width,size.Height);
        paint.CompositingMode = CompositingMode.SourceOver;
        if (path.Count>0) {
            if (Ribbon) PaintRibbon(now,pos);
            else PaintStamps(now,pos);
        }
        PaintRipples(now,pos);
        paint.Flush();
        // A ribbon is drawn solid (no dark joins where segments overlap), then faded as a whole.
        byte alpha = Ribbon ? (byte)Math.Min(255,Math.Round(255*.6*tune.Opacity/100)) : (byte)255;
        Blend blend = new Blend { alpha=alpha, format=1 };
        if (!UpdateLayeredWindow(window.Handle,IntPtr.Zero,ref pos,ref size,dc,ref origin,0,ref blend,2))
            throw new InvalidOperationException();
        if (show && !visible) { ShowWindow(window.Handle,4); visible=true; }
    }
    int Level(double age) { return (int)Math.Round(stamps.Length*(1-age/Life)); }
    void PaintStamps(long now,Point pos) {
        // Evenly spaced along the whole path, not per sample: more samples a second must not make the trail denser.
        double spacing = Math.Max(1,width*.12);
        Sample previous = path[0];
        foreach (Sample s in path) {
            double dx=s.point.X-previous.point.X, dy=s.point.Y-previous.point.Y, length=s.along-previous.along;
            for (double k=Math.Floor(previous.along/spacing)+1;k*spacing<=s.along;k++) {
                double f=(k*spacing-previous.along)/length, age=now-previous.at-(s.at-previous.at)*f;
                int level=Level(age);
                if (level<=0) continue;
                Bitmap stamp=stamps[level-1];
                int left=(int)Math.Round(previous.point.X+dx*f-pos.X)-stamp.Width/2;
                int top=(int)Math.Round(previous.point.Y+dy*f-pos.Y)-stamp.Height/2;
                paint.DrawImageUnscaled(stamp,left,top);
            }
            previous=s;
        }
    }
    void PaintRibbon(long now,Point pos) {
        paint.SmoothingMode = SmoothingMode.AntiAlias;
        Sample previous = path[0];
        double px=previous.point.X-pos.X, py=previous.point.Y-pos.Y;
        foreach (Sample s in path) {
            double dx=s.point.X-previous.point.X, dy=s.point.Y-previous.point.Y;
            int steps = Math.Max(1,(int)Math.Ceiling(Math.Sqrt(dx*dx+dy*dy)/Math.Max(1,width*.5)));
            for (int j=1;j<=steps;j++) {
                double f=(double)j/steps, age=now-previous.at-(s.at-previous.at)*f;
                double nx=previous.point.X+dx*f-pos.X, ny=previous.point.Y+dy*f-pos.Y;
                int level=Level(age);
                if (level>0) {
                    // The tail tapers to nothing; the fade setting makes it narrow sooner.
                    float d=(float)(width*Math.Pow((double)level/stamps.Length,tune.Fade/2.0));
                    using (Pen pen = new Pen(colours[level-1],Math.Max(1,d)) { StartCap=LineCap.Round, EndCap=LineCap.Round })
                        paint.DrawLine(pen,(float)px,(float)py,(float)nx,(float)ny);
                }
                px=nx; py=ny;
            }
            previous=s;
        }
    }
    // The same curves as clickFrame in editor.js: t runs 0..1 over the effect's length, eased out, and every
    // effect grows out of the click point.
    void PaintRipples(long now,Point pos) {
        if (ripples.Count==0) return;
        paint.SmoothingMode = SmoothingMode.AntiAlias;
        Color colour = tune.ClickRgb >= 0 ? Color.FromArgb(tune.ClickRgb | unchecked((int)0xFF000000)) : colours[stamps.Length-1];
        double scale = ClickScale, stroke = RippleStroke, strength = tune.ClickOpacity/100.0;
        foreach (Sample r in ripples) {
            double t = Math.Min(1,(now-r.at)/(double)tune.ClickLength);
            float cx = r.point.X-pos.X, cy = r.point.Y-pos.Y;
            switch (tune.Click) {
            case TrailTune.ClickPulse:
                Disc(cx,cy,scale*.8*Ease(t),Alpha(colour,(1-t)*.45*strength));
                break;
            case TrailTune.ClickBurst:
                // Eight short sparks fly out from the click point and fade.
                using (Pen pen = new Pen(Alpha(colour,(1-t)*.9*strength),(float)(stroke*(1-.5*t))) { StartCap=LineCap.Round, EndCap=LineCap.Round }) {
                    double e = Ease(t), inner = scale*.7*e, outer = scale*(.3+.4*e);
                    for (int i=0;i<8;i++) {
                        double a = i*Math.PI/4, ux = Math.Cos(a), uy = Math.Sin(a);
                        paint.DrawLine(pen,(float)(cx+ux*inner),(float)(cy+uy*inner),(float)(cx+ux*outer),(float)(cy+uy*outer));
                    }
                }
                break;
            case TrailTune.ClickDouble:
                // A second, smaller ring follows the first a quarter of the way in.
                Ring(cx,cy,scale*.8*Ease(t),stroke,Alpha(colour,(1-t)*.9*strength));
                if (t>.25) {
                    double u = (t-.25)/.75;
                    Ring(cx,cy,scale*.65*.8*Ease(u),stroke,Alpha(colour,(1-u)*.9*strength));
                }
                break;
            default:
                Ring(cx,cy,scale*.8*Ease(t),stroke,Alpha(colour,(1-t)*.9*strength));
                break;
            }
        }
    }
    static double Ease(double t) { return 1-(1-t)*(1-t); }
    static Color Alpha(Color c,double a) { return Color.FromArgb((int)Math.Round(255*Math.Max(0,Math.Min(1,a))),c); }
    void Ring(float cx,float cy,double radius,double stroke,Color colour) {
        if (colour.A==0 || radius<=0) return;
        float r = (float)radius;
        using (Pen pen = new Pen(colour,(float)stroke)) paint.DrawEllipse(pen,cx-r,cy-r,2*r,2*r);
    }
    void Disc(float cx,float cy,double radius,Color colour) {
        if (colour.A==0 || radius<=0) return;
        float r = (float)radius;
        using (Brush brush = new SolidBrush(colour)) paint.FillEllipse(brush,cx-r,cy-r,2*r,2*r);
    }
    void Hide() {
        path.Clear();
        ripples.Clear();
        if (visible) { ShowWindow(window.Handle,0); visible=false; }
        if (surface != null && (surface.Width > Keep || surface.Height > Keep)) ClearSurface();
    }
    /// <summary>
    /// One frame; <paramref name="pressed"/>: a button went down since the last one. Returns how long after this frame
    /// the next one is due (ms): the monitor's own rate while something is drawn.
    /// </summary>
    public double Tick(long now,bool trailOn,bool pressed) {
        if (window != null) Application.DoEvents();
        bool clicks = tune.Click != TrailTune.ClickOff;
        CursorInfo info = new CursorInfo { size=Marshal.SizeOf(typeof(CursorInfo)) };
        if (!GetCursorInfo(ref info) || info.flags!=1 || Array.IndexOf(ours,info.cursor)<0) {
            Hide();
            return 16;
        }
        while (path.Count>0 && now-path[0].at>=Life) path.RemoveAt(0);
        while (ripples.Count>0 && now-ripples[0].at>=tune.ClickLength) ripples.RemoveAt(0);
        if (last!=info.position) {
            last=info.position;
            uint pid;
            overOwner = GetWindowThreadProcessId(WindowFromPoint(last),out pid)==0 || pid==owner;
            if (overOwner) {
                Hide();
                return 16;
            }
            lastActive = now;
            if (trailOn) path.Add(Next(last,now));
        }
        if (clicks && pressed && !overOwner) {
            lastActive = now;
            ripples.Add(new Sample { point=info.position, at=now });
        }
        if (!trailOn) path.Clear();
        if (path.Count==0 && ripples.Count==0) {
            // Look out for the next move closely for a while, so a trail starts where the pointer did.
            Hide();
            if (now-lastActive<2000) return 8;
            rate.Forget();
            return 16;
        }
        Paint(now,true);
        return rate.Interval(info.position);
    }
    Sample Next(Point point,long now) {
        if (path.Count==0) return new Sample { point=point, at=now };
        Sample s = path[path.Count-1];
        double dx=point.X-s.point.X, dy=point.Y-s.point.Y;
        return new Sample { point=point, at=now, along=s.along+Math.Sqrt(dx*dx+dy*dy) };
    }
    /// <summary>Changes the options live. Anything but the length needs new stamps.</summary>
    public void Tune(TrailTune next) {
        if (next == null || !next.IsValid()) throw new ArgumentException();
        Life = next.Life;
        bool redraw = !tune.SameLook(next);
        tune = next.Clone();
        width = size*(UseTexture ? .65 : .21)*tune.Width/100.0;
        if (redraw) Suspend(); // stamps are rebuilt on the next frame
    }
    // Exercise handles, alpha and drawing without showing a window or sampling the desktop.
    public void Verify() {
        path.Add(Next(new Point(-74,1),0));
        path.Add(Next(new Point(80,30),32));
        Paint(32,false);
        // Halfway along, the line runs between two rows; the thinnest trail may land on either.
        int midX = 77+(int)Math.Ceiling(width/2)+1, midY = 16+(int)Math.Ceiling(width/2);
        if (surface.GetPixel(0,0).A!=0 || (!UseTexture && surface.GetPixel(midX,midY).A==0 && surface.GetPixel(midX,midY-1).A==0))
            throw new InvalidOperationException();
        Paint(144,false);
        // Every click effect, whatever the payload chose.
        int click = tune.Click;
        for (int kind=TrailTune.ClickRing;kind<=TrailTune.ClickDouble;kind++) {
            tune.Click = kind;
            ripples.Add(new Sample { point=new Point(80,30), at=140 });
            Paint(200,false);
            ripples.Clear();
        }
        tune.Click = click;
        Hide();
    }
    // Drop the HWND before blocking on the pipe with no message pump.
    public void Suspend() {
        if (window == null) return;
        Hide();
        ClearSurface();
        if (dc!=IntPtr.Zero) { DeleteDC(dc); dc=IntPtr.Zero; }
        for (int i=0;i<stamps.Length;i++) {
            if (stamps[i]!=null) { stamps[i].Dispose(); stamps[i]=null; }
        }
        if (window.Handle!=IntPtr.Zero) window.DestroyHandle();
        window=null;
    }
    public void Dispose() { Suspend(); }
}
}
