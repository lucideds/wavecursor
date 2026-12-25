// Ported from osu!wave scripts/cursor-session.cs, Copyright (c) 2026 tohrumeow, MIT License.
//
// Temporary arrow and link pointers. EOF, including a crash of the UI process, ends the session.
// Never change the registry or install input hooks. The click effect and shrinking only poll whether a button is down.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace WaveCursor
{
    internal static class CursorSession
    {
        const int Arrow = 32512, Hand = 32649;
        /// <summary>
        /// Every other pointer role, given the arrow image when the payload says "all": I-beam, wait, cross, up,
        /// the four resize arrows, move, unavailable, app-starting, help, pin and person (the last two since Windows 10 1809).
        /// </summary>
        internal static readonly int[] OtherRoles = { 32513, 32514, 32515, 32516, 32642, 32643, 32644, 32645, 32646, 32648, 32650, 32651, 32671, 32672 };
        const uint SPI_SETCURSORS = 0x0057;
        [DllImport("user32.dll")] static extern IntPtr LoadCursorW(IntPtr instance, IntPtr id);
        [DllImport("user32.dll")] static extern IntPtr CopyImage(IntPtr handle, uint type, int w, int h, uint flags);
        [DllImport("user32.dll")] static extern bool SetSystemCursor(IntPtr cursor, int id);
        [DllImport("user32.dll")] static extern bool DestroyCursor(IntPtr cursor);
        [DllImport("user32.dll")] static extern bool SystemParametersInfoW(uint action, uint param, IntPtr value, uint flags);
        [DllImport("user32.dll")] static extern IntPtr CreateIconFromResourceEx(byte[] data, uint length, bool icon, uint version, int w, int h, uint flags);
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadImageW(IntPtr instance, string name, uint type, int w, int h, uint flags);
        const int IBeam = 32513;

        /// <summary>Reloads the user's saved pointer scheme from the registry.</summary>
        public static bool ResetPointers() { return SystemParametersInfoW(SPI_SETCURSORS, 0, IntPtr.Zero, 0); }

        /// <summary>The live shared handle Windows currently uses for the arrow pointer.</summary>
        public static IntPtr CurrentArrow() { return LoadCursorW(IntPtr.Zero, (IntPtr)Arrow); }

        sealed class Pointer : IDisposable
        {
            readonly int id, cycle;
            readonly byte[] data;
            readonly string animated;
            IntPtr replacement, saved;
            bool applied;
            ulong? print; // what the full-size pointer looks like once Windows has it
            // While a button is held the pointer steps through shrunk copies (Steps of them, the last at the
            // chosen size), then back. Each step is built once per size and kept until the size changes.
            public const int Steps = 8;
            readonly byte[][] steps = new byte[Steps + 1][];
            readonly string[] stepFiles = new string[Steps + 1];
            int stepsPercent;
            /// <summary>The step on screen: 0 is the full-size pointer, Steps the shrunk one.</summary>
            public int Step { get; private set; }
            public readonly int Size;
            public IntPtr Shared { get { return LoadCursorW(IntPtr.Zero, (IntPtr)id); } }
            /// <summary>Reads one base64 RT_CURSOR line and checks its exact shape.</summary>
            public static byte[] ReadBlob()
            {
                byte[] data = Convert.FromBase64String(Console.ReadLine());
                if (data.Length < 44 || data.Length > 67628) throw new ArgumentException();
                int n = BitConverter.ToInt32(data, 8);
                if (n < 16 || n > 128 || BitConverter.ToUInt16(data, 0) >= n ||
                    BitConverter.ToUInt16(data, 2) >= n || BitConverter.ToInt32(data, 4) != 40 ||
                    BitConverter.ToInt32(data, 12) != 2 * n || BitConverter.ToUInt16(data, 16) != 1 ||
                    BitConverter.ToUInt16(data, 18) != 32 || BitConverter.ToInt32(data, 20) != 0 ||
                    data.Length != 44 + 4 * n * n + ((n + 31) / 32) * 4 * n) throw new ArgumentException();
                return data;
            }
            /// <summary>Each role needs its own handle: SetSystemCursor consumes it.</summary>
            public Pointer(int id, byte[] data, string animated, int cycle)
            {
                this.id = id;
                this.data = data;
                this.animated = animated;
                this.cycle = cycle;
                Size = BitConverter.ToInt32(data, 8);
                replacement = Load(data, animated);
                if (replacement == IntPtr.Zero) throw new InvalidOperationException();
            }
            // An animated cursor can only be loaded from a file (LR_LOADFROMFILE); its frames are the same size.
            static IntPtr Load(byte[] blob, string file)
            {
                int n = BitConverter.ToInt32(blob, 8);
                return file != null ? LoadImageW(IntPtr.Zero, file, 2, 0, 0, 0x10) :
                    CreateIconFromResourceEx(blob, (uint)blob.Length, false, 0x30000, n, n, 0);
            }
            /// <summary>The size of step k of Steps on the way down to percent, in even steps of size.</summary>
            public static int StepPercent(int percent, int k)
            {
                return (int)Math.Floor(100 - (100 - percent) * (double)k / Steps + 0.5);
            }
            void Forget()
            {
                for (int k = 1; k <= Steps; k++)
                {
                    DeleteQuietly(stepFiles[k]);
                    stepFiles[k] = null;
                    steps[k] = null;
                }
            }
            void Build(int percent, int k)
            {
                if (stepsPercent != percent) { Forget(); stepsPercent = percent; }
                if (steps[k] != null) return;
                steps[k] = CursorResource.Shrunk(data, StepPercent(percent, k));
                stepFiles[k] = cycle != 0 ? AnimatedFile(steps[k], cycle) : null;
            }
            /// <summary>Builds every shrunk step (and its animated file) without showing it; check mode uses this.</summary>
            public void PrepareShrunk(int percent)
            {
                for (int k = 1; k <= Steps; k++) Build(percent, k);
            }
            /// <summary>Shows step k (0 = full size) of the way down to percent. False if Windows refused it.</summary>
            public bool ShowStep(int percent, int k)
            {
                if (!applied || (k == Step && (k == 0 || stepsPercent == percent))) return true;
                IntPtr handle;
                if (k == 0) handle = Load(data, animated);
                else
                {
                    Build(percent, k);
                    handle = Load(steps[k], stepFiles[k]);
                }
                if (!Swap(handle)) return false;
                Step = k;
                return true;
            }
            bool Swap(IntPtr handle)
            {
                if (handle == IntPtr.Zero) return false;
                if (SetSystemCursor(handle, id)) return true;
                DestroyCursor(handle);
                return false;
            }
            public void Save()
            {
                if (!TrySave()) throw new InvalidOperationException();
            }
            /// <summary>False when this Windows has no such pointer role (nothing is saved or changed then).</summary>
            public bool TrySave()
            {
                IntPtr original = Shared;
                if (original == IntPtr.Zero) return false;
                IntPtr copy = CopyImage(original, 2, 0, 0, 0);
                if (copy == IntPtr.Zero || copy == original) return false;
                saved = copy;
                return true;
            }
            public void Apply()
            {
                applied = SetSystemCursor(replacement, id);
                replacement = IntPtr.Zero; // Windows consumes the handle.
                if (!applied) throw new InvalidOperationException();
                print = PointerPrint.Of(Shared);
            }
            /// <summary>
            /// Something else set this pointer since. Always false while it is shrunk (the press ends by loading the
            /// full-size pointer again anyway) and when either look can't be read.
            /// </summary>
            public bool Replaced
            {
                get
                {
                    if (!applied || Step != 0 || print == null) return false;
                    ulong? now = PointerPrint.Of(Shared);
                    return now != null && now != print;
                }
            }
            /// <summary>Sets the full-size pointer again after something else replaced it.</summary>
            public void PutBack()
            {
                if (Swap(Load(data, animated))) print = PointerPrint.Of(Shared);
            }
            public bool Applied { get { return applied; } }
            /// <summary>
            /// Puts the saved copy back. CopyImage keeps only the first frame of an animated pointer, so the caller
            /// reloads the user's scheme afterwards; the copies are what stays if that fails.
            /// </summary>
            public void Dispose()
            {
                Forget();
                if (replacement != IntPtr.Zero) DestroyCursor(replacement);
                if (applied)
                {
                    if (!SetSystemCursor(saved, id)) throw new InvalidOperationException();
                }
                else if (saved != IntPtr.Zero) DestroyCursor(saved);
            }
        }

        static readonly AutoResetEvent changed = new AutoResetEvent(false);
        static volatile bool keep, stop, enabled;
        /// <summary>How often to check that the pointers are still ours (ms).</summary>
        const double CheckEvery = 1000;
        static bool contested; // another app kept replacing the pointers, so this session gave up
        static EventWaitHandle restoreAsked; // set by --restore
        // Trail, click-effect and press options, changed live by "tune <line>" (see TrailTune).
        static volatile TrailTune tune = new TrailTune();
        static void ReadCommands()
        {
            try
            {
                string cmd;
                while ((cmd = Console.ReadLine()) != null)
                {
                    if (cmd == "keep")
                    {
                        keep = true;
                        Console.WriteLine("active");
                    }
                    else if (cmd == "trail" || cmd == "plain") enabled = cmd == "trail";
                    else if (cmd.StartsWith("tune ", StringComparison.Ordinal)) tune = TrailTune.Parse(cmd.Substring(5));
                    else break;
                    changed.Set();
                }
            }
            catch { }
            finally { stop = true; changed.Set(); }
        }

        /// <summary>
        /// A RIFF ACON (.ani) file that walks the cursor round the colour wheel: <paramref name="frames"/> hue-shifted
        /// copies of one RT_CURSOR blob, each stored as a .cur file, shown for <paramref name="cycle"/> / frames ms.
        /// </summary>
        internal static byte[] Animated(byte[] blob, int cycle, int frames = 24)
        {
            int n = BitConverter.ToInt32(blob, 8);
            int jiffies = Math.Max(1, (int)Math.Round(cycle * 60.0 / 1000 / frames));
            var icons = new System.IO.MemoryStream();
            var w = new System.IO.BinaryWriter(icons);
            for (int f = 0; f < frames; f++)
            {
                byte[] dib = new byte[blob.Length - 4];
                Buffer.BlockCopy(blob, 4, dib, 0, dib.Length);
                CursorRenderer.ShiftHue(dib, 40, 4 * n * n, f * 360 / frames);
                int cur = 6 + 16 + dib.Length;
                w.Write(System.Text.Encoding.ASCII.GetBytes("icon")); w.Write(cur);
                w.Write((short)0); w.Write((short)2); w.Write((short)1);                // ICONDIR: a cursor with one image
                w.Write((byte)n); w.Write((byte)n); w.Write((byte)0); w.Write((byte)0);
                w.Write(BitConverter.ToUInt16(blob, 0)); w.Write(BitConverter.ToUInt16(blob, 2)); // hotspot
                w.Write(dib.Length); w.Write(22);
                w.Write(dib);
                if ((cur & 1) != 0) w.Write((byte)0);
            }
            w.Flush();
            var ani = new System.IO.MemoryStream();
            var o = new System.IO.BinaryWriter(ani);
            byte[] list = icons.ToArray();
            o.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); o.Write(4 + 8 + 36 + 12 + list.Length);
            o.Write(System.Text.Encoding.ASCII.GetBytes("ACON"));
            o.Write(System.Text.Encoding.ASCII.GetBytes("anih")); o.Write(36);
            o.Write(36); o.Write(frames); o.Write(frames); o.Write(0); o.Write(0); o.Write(0); o.Write(0);
            o.Write(jiffies); o.Write(1);                                                  // AF_ICON: frames are .cur data
            o.Write(System.Text.Encoding.ASCII.GetBytes("LIST")); o.Write(4 + list.Length);
            o.Write(System.Text.Encoding.ASCII.GetBytes("fram"));
            o.Write(list);
            o.Flush();
            return ani.ToArray();
        }

        /// <summary>Writes an animated cursor to a temp file for LoadImage; the caller deletes it.</summary>
        static string AnimatedFile(byte[] blob, int cycle)
        {
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "wavecursor-" + Guid.NewGuid().ToString("N") + ".ani");
            System.IO.File.WriteAllBytes(path, Animated(blob, cycle));
            return path;
        }

        static void Run(bool check)
        {
            uint owner = uint.Parse(Console.ReadLine());
            byte[] arrowData = Pointer.ReadBlob(), handData = Pointer.ReadBlob();
            string tail = Console.ReadLine();
            byte[] texture = tail == "dot" ? null : Convert.FromBase64String(tail);
            if (texture != null && texture.Length != 64 * 64 * 4) throw new ArgumentException();
            enabled = Console.ReadLine() == "trail";
            tune = TrailTune.Parse(Console.ReadLine());
            string roles = Console.ReadLine();
            if (roles != CursorPayload.RolesTwo && roles != CursorPayload.RolesMost && roles != CursorPayload.RolesAll) throw new ArgumentException("roles");
            int cycle = int.Parse(Console.ReadLine(), System.Globalization.CultureInfo.InvariantCulture);
            if (cycle != 0 && (cycle < CursorPayload.MinCycle || cycle > CursorPayload.MaxCycle)) throw new ArgumentException("cycle");

            var pointers = new List<Pointer>();
            string arrowAni = null, handAni = null;
            try
            {
                if (cycle != 0)
                {
                    arrowAni = AnimatedFile(arrowData, cycle);
                    handAni = AnimatedFile(handData, cycle);
                }
                Pointer arrow = new Pointer(Arrow, arrowData, arrowAni, cycle);
                pointers.Add(arrow);
                pointers.Add(new Pointer(Hand, handData, handAni, cycle));
                if (roles != CursorPayload.RolesTwo)
                    foreach (int id in OtherRoles)
                        if (roles == CursorPayload.RolesAll || id != IBeam) pointers.Add(new Pointer(id, arrowData, arrowAni, cycle));
                // Save every original before changing any. The arrow and hand must exist; other roles may not.
                for (int i = pointers.Count - 1; i >= 0; i--)
                {
                    if (i < 2) pointers[i].Save();
                    else if (!pointers[i].TrySave()) { pointers[i].Dispose(); pointers.RemoveAt(i); }
                }
                if (!check)
                    foreach (Pointer p in pointers) p.Apply();
                // An animated cursor's files stay until the end: letting go of a button loads them again.
                Run(check, owner, arrow.Size, texture, pointers);
            }
            finally
            {
                DeleteQuietly(arrowAni);
                DeleteQuietly(handAni);
                // Put every pointer back, even if one of them fails.
                Exception failure = null;
                bool replaced = pointers.Any(p => p.Applied);
                for (int i = pointers.Count - 1; i >= 0; i--)
                {
                    try { pointers[i].Dispose(); } catch (Exception e) { failure = e; }
                }
                // The saved copies are still images: reload the scheme so busy pointers move again.
                if (replaced && ResetPointers()) failure = null;
                if (failure != null) throw failure;
            }
        }

        static void DeleteQuietly(string path)
        {
            if (path != null) try { System.IO.File.Delete(path); } catch { }
        }

        static void Run(bool check, uint owner, int size, byte[] texture, List<Pointer> pointers)
        {
            Stopwatch clock = Stopwatch.StartNew();
            // The live shared handles of the pointers this session replaced; the trail shows only over these.
            IntPtr[] ours = pointers.Select(p => p.Shared).ToArray();
            using (FrameTimer timer = new FrameTimer(changed))
            using (CursorTrail trail = new CursorTrail(owner, ours, size, texture))
            {
                TrailTune tuned = tune;
                trail.Tune(tuned);
                if (check)
                {
                    trail.Verify();
                    foreach (Pointer p in pointers) p.PrepareShrunk(TrailTune.MinShrink);
                }
                Console.WriteLine("trial");
                Thread reader = new Thread(ReadCommands);
                reader.IsBackground = true;
                reader.Start();
                ButtonWatch buttons = new ButtonWatch();
                double due = 0, nextCheck = CheckEvery;
                var limit = new RepairLimit();
                while (!stop)
                {
                    bool confirmed = keep;
                    double began = clock.Elapsed.TotalMilliseconds;
                    double remaining = confirmed ? double.PositiveInfinity : 15000 - began;
                    if (!confirmed && remaining <= 0) break;
                    if (tune != tuned)
                    {
                        tuned = tune;
                        trail.Tune(tuned);
                    }
                    if (!check && began >= nextCheck)
                    {
                        if (restoreAsked.WaitOne(0)) break;
                        if (!PutBackReplaced(pointers, ours, limit, began)) { contested = true; break; }
                        nextCheck = began + CheckEvery;
                    }
                    double interval = double.PositiveInfinity;
                    if (!check && (tuned.Click != TrailTune.ClickOff || tuned.Shrink != TrailTune.ShrinkOff)) buttons.Poll(tuned.Buttons);
                    else buttons.Reset();
                    if (!check && (enabled || tuned.Click != TrailTune.ClickOff))
                        interval = trail.Tick((long)began, enabled, buttons.Pressed);
                    else trail.Suspend();
                    if (!check && tuned.Shrink != TrailTune.ShrinkOff)
                    {
                        interval = Math.Min(interval, Shrink(pointers, ours, tuned, buttons.Down, (long)began) ? 8 : 16);
                    }
                    else ReleaseAll(pointers, ours);
                    double wait = double.IsPositiveInfinity(interval) ? interval :
                        FrameTimer.Next(ref due, began, clock.Elapsed.TotalMilliseconds, interval);
                    if (!check) wait = Math.Min(wait, Math.Max(0, nextCheck - clock.Elapsed.TotalMilliseconds));
                    timer.Wait(Math.Min(wait, remaining));
                }
                ReleaseAll(pointers, ours);
            }
        }

        /// <summary>
        /// Sets our pointers again where Windows (a reloaded scheme) or another app replaced them.
        /// False when that has happened too often to be worth fighting.
        /// </summary>
        static bool PutBackReplaced(List<Pointer> pointers, IntPtr[] ours, RepairLimit limit, double now)
        {
            bool counted = false;
            for (int i = 0; i < pointers.Count; i++)
            {
                if (!pointers[i].Replaced) continue;
                if (!counted && !limit.Allow(now)) return false; // a whole scheme replaced at once counts as one
                counted = true;
                pointers[i].PutBack();
                ours[i] = pointers[i].Shared;
            }
            return true;
        }

        /// <summary>
        /// The emergency reset (--restore). A helper that is still running is told to stop, or it would put its own
        /// pointers back.
        /// </summary>
        public static bool RestoreFromOutside()
        {
            EventWaitHandle running;
            try { if (EventWaitHandle.TryOpenExisting(AppInfo.RestoreEvent, out running)) using (running) running.Set(); }
            catch (UnauthorizedAccessException) { }
            return ResetPointers();
        }

        [StructLayout(LayoutKind.Sequential)]
        struct CursorInfo { public int size, flags; public IntPtr cursor; public System.Drawing.Point position; }
        [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CursorInfo info);

        // How far into the shrink the pointer is (0 full size, 1 shrunk), and when that was worked out.
        static double pressing;
        static long pressedAt;
        /// <summary>How long the pointer takes to shrink, and to grow back (ms).</summary>
        public const int ShrinkTime = 100;

        /// <summary>Ease in and out (cubic), the same curve as the page's cubic-bezier(.65,0,.35,1).</summary>
        internal static double EaseInOut(double t)
        {
            return t < .5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
        }

        /// <summary>
        /// While a button is held, the pointer on screen (if it is one of ours) shrinks around its click point over
        /// ShrinkTime ms, eased in and out; letting go grows it back the same way. A pointer that changes during the
        /// press (arrow to link) follows along, and every one is back to full size once the press has run out.
        /// True while it is still moving.
        /// </summary>
        static bool Shrink(List<Pointer> pointers, IntPtr[] ours, TrailTune tuned, bool down, long now)
        {
            double dt = Math.Max(0, Math.Min(50, now - pressedAt)) / (double)ShrinkTime;
            pressedAt = now;
            pressing = Math.Max(0, Math.Min(1, pressing + (down ? dt : -dt)));
            int step = (int)Math.Floor(EaseInOut(pressing) * Pointer.Steps + 0.5);
            var info = new CursorInfo { size = Marshal.SizeOf(typeof(CursorInfo)) };
            int visible = GetCursorInfo(ref info) && info.flags == 1 ? Array.IndexOf(ours, info.cursor) : -1;
            for (int i = 0; i < pointers.Count; i++)
            {
                // Only the pointer on screen starts shrinking; one already shrunk keeps following the press.
                if (pointers[i].Step == 0 && (i != visible || !down)) continue;
                if (pointers[i].ShowStep(tuned.Shrink, step)) ours[i] = pointers[i].Shared; // in case Windows hands out a new shared handle
            }
            return down ? pressing < 1 : pressing > 0;
        }

        static void ReleaseAll(List<Pointer> pointers, IntPtr[] ours)
        {
            pressing = 0;
            for (int i = 0; i < pointers.Count; i++)
                if (pointers[i].Step != 0)
                {
                    pointers[i].ShowStep(0, 0);
                    ours[i] = pointers[i].Shared;
                }
        }

        /// <summary>Exit codes: 0 clean, 2 another session owns the pointers, 3 another app kept replacing them, 6 any failure.</summary>
        public static int Start(bool check)
        {
            try
            {
                try { SetProcessDpiAwarenessContext((IntPtr)(-4)); } catch (EntryPointNotFoundException) { }
                // A second app must never save the first app's temporary pointers.
                bool first;
                using (Mutex session = new Mutex(false, check ? null : AppInfo.SessionMutex, out first))
                {
                    if (!check && !first) return 2;
                    using (restoreAsked = new EventWaitHandle(false, EventResetMode.ManualReset, check ? null : AppInfo.RestoreEvent))
                        Run(check);
                }
                return contested ? 3 : 0;
            }
            catch { return 6; }
        }
    }
}
