// Ported from osu!wave scripts/cursor-trail.cs, Copyright (c) 2026 tohrumeow, MIT License.
//
// Optional, non-activating Windows trail, hidden over the owner's own windows
// (the settings window has its own preview). Only keep the last Life ms of motion
// (145 by default), never track mouse clicks.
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

    struct Sample { public Point point; public long at; }
    readonly List<Sample> path = new List<Sample>();
    readonly IntPtr[] ours; // the pointers this session replaced: the trail shows only while one is visible
    readonly uint owner;
    double width;
    readonly byte[] texture;
    readonly Color dot;
    readonly Bitmap[] stamps = new Bitmap[32];
    NativeWindow window;
    bool visible;
    Point last;
    IntPtr dc, dib, original;
    Bitmap surface;
    Graphics paint;

    public CursorTrail(uint owner,IntPtr[] ours,int size,byte[] texture,Color dot) {
        this.owner = owner;
        this.dot = dot;
        this.ours = ours;
        this.texture = texture;
        this.size = size;
        width = size*(texture == null ? .21 : .65);
    }
    void Prepare() {
        // WS_POPUP, WS_EX_LAYERED | TRANSPARENT | NOACTIVATE | TOOLWINDOW | TOPMOST.
        window = new NativeWindow();
        window.CreateHandle(new CreateParams { Style=unchecked((int)0x80000000), ExStyle=0x080800A8 });
        dc = CreateCompatibleDC(IntPtr.Zero);
        if (dc == IntPtr.Zero) throw new InvalidOperationException();
        using (Bitmap source = new Bitmap(64,64,PixelFormat.Format32bppPArgb)) {
            if (texture != null) {
                BitmapData bits = source.LockBits(new Rectangle(0,0,64,64),ImageLockMode.WriteOnly,source.PixelFormat);
                try { Marshal.Copy(texture,0,bits.Scan0,texture.Length); }
                finally { source.UnlockBits(bits); }
            }
            // Precompute the same size and opacity curve as the renderer.
            for (int i=0;i<stamps.Length;i++) {
                double strength = (i+1.0)/stamps.Length;
                int n = Math.Max(1,(int)Math.Round(width*(.32+.68*strength)));
                float alpha = (float)(strength*strength*(texture == null ? .4 : .53));
                stamps[i] = new Bitmap(n,n,PixelFormat.Format32bppPArgb);
                using (Graphics g = Graphics.FromImage(stamps[i])) {
                    if (texture == null) {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        using (Brush brush = new SolidBrush(Color.FromArgb((int)(255*alpha),dot.R,dot.G,dot.B)))
                            g.FillEllipse(brush,0,0,n,n);
                    } else using (ImageAttributes options = new ImageAttributes()) {
                        options.SetColorMatrix(new ColorMatrix { Matrix33=alpha });
                        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        g.DrawImage(source,new Rectangle(0,0,n,n),0,0,64,64,GraphicsUnit.Pixel,options);
                    }
                }
            }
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
    void Paint(long now,bool show) {
        if (window == null) Prepare();
        int pad = (int)Math.Ceiling(width/2)+1;
        Point tip = path[path.Count-1].point;
        int x=tip.X, y=tip.Y, right=x, bottom=y;
        for (int i=path.Count-2;i>=0;i--) {
            Point p = path[i].point;
            if (Math.Max(right,p.X)-Math.Min(x,p.X)+2*pad>Limit ||
                Math.Max(bottom,p.Y)-Math.Min(y,p.Y)+2*pad>Limit) {
                path.RemoveRange(0,i+1);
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
        Sample previous = path[0];
        foreach (Sample s in path) {
            double dx=s.point.X-previous.point.X, dy=s.point.Y-previous.point.Y;
            int steps = Math.Max(1,(int)Math.Ceiling(Math.Sqrt(dx*dx+dy*dy)/Math.Max(1,width*.12)));
            for (int j=1;j<=steps;j++) {
                double f=(double)j/steps, age=now-previous.at-(s.at-previous.at)*f;
                int level=(int)Math.Round(stamps.Length*(1-age/Life));
                if (level<=0) continue;
                Bitmap stamp=stamps[level-1];
                int left=(int)Math.Round(previous.point.X+dx*f-pos.X)-stamp.Width/2;
                int top=(int)Math.Round(previous.point.Y+dy*f-pos.Y)-stamp.Height/2;
                paint.DrawImageUnscaled(stamp,left,top);
            }
            previous=s;
        }
        paint.Flush();
        Blend blend = new Blend { alpha=255, format=1 };
        if (!UpdateLayeredWindow(window.Handle,IntPtr.Zero,ref pos,ref size,dc,ref origin,0,ref blend,2))
            throw new InvalidOperationException();
        if (show && !visible) { ShowWindow(window.Handle,4); visible=true; }
    }
    void Hide() {
        path.Clear();
        if (visible) { ShowWindow(window.Handle,0); visible=false; }
        if (surface != null && (surface.Width > Keep || surface.Height > Keep)) ClearSurface();
    }
    public int Tick(long now) {
        if (window != null) Application.DoEvents();
        CursorInfo info = new CursorInfo { size=Marshal.SizeOf(typeof(CursorInfo)) };
        if (!GetCursorInfo(ref info) || info.flags!=1 || Array.IndexOf(ours,info.cursor)<0) {
            Hide();
            return 25;
        }
        while (path.Count>0 && now-path[0].at>=Life) path.RemoveAt(0);
        if (last!=info.position) {
            last=info.position;
            uint pid;
            if (GetWindowThreadProcessId(WindowFromPoint(last),out pid)==0 || pid==owner) {
                Hide();
                return 16;
            }
            path.Add(new Sample { point=last, at=now });
        }
        if (path.Count==0) { Hide(); return 24; }
        Paint(now,true);
        return 10;
    }
    /// <summary>Changes length (ms) and width (% of osu!wave's) live. A new width needs new stamps.</summary>
    public void Tune(int life,int widthPercent) {
        if (life<MinLife || life>MaxLife || widthPercent<MinWidth || widthPercent>MaxWidth) throw new ArgumentException();
        Life = life;
        double next = size*(texture == null ? .21 : .65)*widthPercent/100.0;
        if (next != width) {
            width = next;
            Suspend(); // stamps are rebuilt at the new width on the next frame
        }
    }
    // Exercise handles, alpha and drawing without showing a window or sampling the desktop.
    public void Verify() {
        path.Add(new Sample { point=new Point(-74,1), at=0 });
        path.Add(new Sample { point=new Point(80,30), at=32 });
        Paint(32,false);
        if (surface.GetPixel(0,0).A!=0 || (texture==null && surface.GetPixel(77+(int)Math.Ceiling(width/2)+1,16+(int)Math.Ceiling(width/2)).A==0))
            throw new InvalidOperationException();
        Paint(144,false);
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
