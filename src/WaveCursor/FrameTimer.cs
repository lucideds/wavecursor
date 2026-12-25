using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace WaveCursor
{
    /// <summary>
    /// Waits for a fraction of a millisecond at a time. An ordinary wait is rounded up to the 15.6 ms system tick,
    /// which held the trail at 64 frames a second on any monitor.
    /// </summary>
    internal sealed class FrameTimer : IDisposable
    {
        const uint HighResolution = 2, Access = 0x100002; // SYNCHRONIZE | TIMER_MODIFY_STATE
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWaitableTimerExW(IntPtr security, string name, uint flags, uint access);
        [DllImport("kernel32.dll")] static extern bool SetWaitableTimer(SafeWaitHandle timer, ref long due, int period, IntPtr routine, IntPtr arg, bool resume);

        sealed class Handle : WaitHandle
        {
            public Handle(IntPtr handle) { SafeWaitHandle = new SafeWaitHandle(handle, true); }
        }

        readonly Handle timer; // null before Windows 10 1803: plain waits, as before
        readonly WaitHandle[] both;
        readonly WaitHandle changed;

        /// <param name="changed">Ends a wait early.</param>
        public FrameTimer(WaitHandle changed)
        {
            this.changed = changed;
            IntPtr handle = CreateWaitableTimerExW(IntPtr.Zero, null, HighResolution, Access);
            if (handle == IntPtr.Zero) return;
            timer = new Handle(handle);
            both = new[] { changed, timer };
        }

        /// <summary>Waits <paramref name="ms"/> (forever if infinite), or until the event is set.</summary>
        public void Wait(double ms)
        {
            if (double.IsPositiveInfinity(ms)) { changed.WaitOne(); return; }
            long due = -(long)(ms * 10000); // negative: 100 ns units from now
            if (due >= 0) changed.WaitOne(0);
            else if (timer != null && SetWaitableTimer(timer.SafeWaitHandle, ref due, 0, IntPtr.Zero, IntPtr.Zero, false)) WaitHandle.WaitAny(both);
            else changed.WaitOne((int)Math.Ceiling(ms));
        }

        public void Dispose() { if (timer != null) timer.Dispose(); }

        /// <summary>
        /// How long to wait after a frame that was due at <paramref name="due"/>, began at <paramref name="began"/> and
        /// ended at <paramref name="now"/>, for one every <paramref name="interval"/> ms. Sets <paramref name="due"/> to
        /// the next one. Slow frames (up to 10 ms) are followed by a rest as long, so drawing never fills a CPU core.
        /// </summary>
        internal static double Next(ref double due, double began, double now, double interval)
        {
            // Count from when the frame was due, so late wake-ups don't add up; start over after a longer gap.
            double next = (began >= due && began - due < interval ? due : began) + interval;
            due = Math.Max(next, now + Math.Min(10, now - began));
            return due - now;
        }
    }

    /// <summary>The time between two frames of the monitor the pointer is on.</summary>
    internal sealed class MonitorRate
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct MonitorInfo
        {
            public int size, left, top, right, bottom, workLeft, workTop, workRight, workBottom, flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string device;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DevMode
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string device;
            public short spec, driver, size, extra;
            public int fields, x, y, orientation, fixedOutput;
            public short color, duplex, yResolution, trueType, collate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string form;
            public short logPixels;
            public int bits, width, height, displayFlags, frequency, icm, icmIntent, media, dither, reserved1, reserved2, panningWidth, panningHeight;
        }
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point point, int flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string device, int mode, ref DevMode settings);

        IntPtr monitor;
        double interval;

        /// <summary>Asks Windows again next time, in case the refresh rate was changed.</summary>
        public void Forget() { monitor = IntPtr.Zero; }

        public double Interval(Point pointer)
        {
            IntPtr on = MonitorFromPoint(pointer, 2); // the nearest one
            if (on == monitor && interval > 0) return interval;
            monitor = on;
            var info = new MonitorInfo { size = Marshal.SizeOf(typeof(MonitorInfo)) };
            var mode = new DevMode { size = (short)Marshal.SizeOf(typeof(DevMode)) };
            interval = IntervalFor(GetMonitorInfoW(on, ref info) && EnumDisplaySettingsW(info.device, -1, ref mode) ? mode.frequency : 0);
            return interval;
        }

        /// <summary>0 and 1 stand for the hardware's default rate.</summary>
        internal static double IntervalFor(int hertz)
        {
            return 1000.0 / (hertz <= 1 ? 60 : Math.Max(30, Math.Min(500, hertz)));
        }
    }
}
