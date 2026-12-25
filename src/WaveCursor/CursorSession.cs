// Ported from osu!wave scripts/cursor-session.cs, Copyright (c) 2026 tohrumeow, MIT License.
//
// Temporary arrow and link pointers. EOF, including a crash of the UI process, ends the session.
// Never change the registry or install input hooks. The click effect and press options only poll whether a button is down.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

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

        /// <summary>
        /// The image one or more pointers show: still or animated, at full size and at every step of a press. While a
        /// button is held a pointer goes through Steps sizes, the last at the chosen one, and back when it is let go.
        /// </summary>
        sealed class Face : IDisposable
        {
            public const int Steps = 8;
            public readonly Motion Motion;
            readonly byte[] data;
            readonly string file;           // the full-size animation
            readonly byte[][] steps = new byte[Steps + 1][]; // still cursors only: a moving one needs a new frame each time
            int percent;
            // The animation at the pressed size. It can take a while to draw, so it is made in the background at the
            // first press, and the pointer holds still until it is there.
            Task<string> held;

            public Face(byte[] blob, int cycle, int spin, int pointers)
            {
                data = spin == 0 ? blob : CursorResource.Room(blob);
                Motion = new Motion(cycle, spin, BitConverter.ToInt32(data, 8), pointers);
                if (Motion.Moves) file = AnimatedFile(100);
            }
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
            /// <summary>Writes the animation to a temp file: LoadImage can't load one from memory (LR_LOADFROMFILE).</summary>
            string AnimatedFile(int size)
            {
                string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "wavecursor-" + Guid.NewGuid().ToString("N") + ".ani");
                System.IO.File.WriteAllBytes(path, Motion.Animated(data, size));
                return path;
            }
            static IntPtr Load(byte[] blob)
            {
                int n = BitConverter.ToInt32(blob, 8);
                return CreateIconFromResourceEx(blob, (uint)blob.Length, false, 0x30000, n, n, 0);
            }
            IntPtr Load(string path, int frame)
            {
                using (var stream = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Write, System.IO.FileShare.None))
                {
                    byte[] order = Motion.Order(frame);
                    stream.Position = Motion.OrderAt;
                    stream.Write(order, 0, order.Length);
                }
                return LoadImageW(IntPtr.Zero, path, 2, 0, 0, 0x10);
            }
            /// <summary>The size of step k of Steps on the way to percent, in even steps of size.</summary>
            static int StepPercent(int percent, int k)
            {
                return (int)Math.Floor(100 - (100 - percent) * (double)k / Steps + 0.5);
            }
            public IntPtr Full(int frame) { return file != null ? Load(file, frame) : Load(data); }
            /// <summary>Whether the pressed size moves already (a still cursor has nothing to wait for).</summary>
            public bool HeldReady(int size) { return size == percent && held != null && held.Status == TaskStatus.RanToCompletion; }
            /// <summary>Step k of the way to size, starting at (or, for steps on the way, holding) an animation's frame.</summary>
            public IntPtr Pressed(int size, int k, int frame)
            {
                if (size != percent) { Forget(); percent = size; }
                if (!Motion.Moves) return Load(steps[k] ?? (steps[k] = CursorResource.Posed(data, StepPercent(size, k), 0)));
                if (held == null) held = Task.Run(() => AnimatedFile(size));
                if (k == Steps && HeldReady(size)) return Load(held.Result, frame);
                return Load(Motion.Frame(data, StepPercent(size, k), frame));
            }
            /// <summary>Check mode: loads every step without showing it. False if Windows refuses one.</summary>
            public bool Verify(int size)
            {
                bool ok = true;
                for (int k = 1; k <= Steps; k++) ok &= Discard(Pressed(size, k, k % Motion.Frames));
                if (Motion.Moves)
                {
                    held.Wait();
                    ok &= Discard(Pressed(size, Steps, Motion.Frames - 1)) && Discard(Full(Motion.Frames - 1));
                }
                return ok;
            }
            static bool Discard(IntPtr handle) { return handle != IntPtr.Zero && DestroyCursor(handle); }
            void Forget()
            {
                Array.Clear(steps, 0, steps.Length);
                Task<string> old = held;
                held = null;
                if (old != null) old.ContinueWith(t => { if (t.Status == TaskStatus.RanToCompletion) DeleteQuietly(t.Result); else { var _ = t.Exception; } });
            }
            public void Dispose()
            {
                DeleteQuietly(file);
                if (held == null) return;
                try { if (held.Wait(3000)) DeleteQuietly(held.Result); } catch { }
            }
        }

        sealed class Pointer : IDisposable
        {
            readonly int id;
            readonly Face face;
            IntPtr replacement, saved;
            bool applied;
            ulong? print; // what the full-size pointer looks like once Windows has it
            /// <summary>The step on screen: 0 is the full-size pointer, Face.Steps the pressed one.</summary>
            public int Step { get; private set; }
            int stepSize;    // the pressed size Step belongs to
            bool stepMoves;  // the pressed animation is on, not a still of it
            // Where an animation is: it was at frame first when it came on screen at since (ms).
            int first;
            double since;
            public IntPtr Shared { get { return LoadCursorW(IntPtr.Zero, (IntPtr)id); } }
            /// <summary>Each role needs its own handle: SetSystemCursor consumes it.</summary>
            public Pointer(int id, Face face)
            {
                this.id = id;
                this.face = face;
                replacement = face.Full(0);
                if (replacement == IntPtr.Zero) throw new InvalidOperationException();
            }
            int FrameAt(double now) { return (int)((first + Math.Floor(Math.Max(0, now - since) / face.Motion.FrameTime)) % face.Motion.Frames); }
            /// <summary>Windows starts an animation over whenever its pointer comes on screen.</summary>
            public void CameOnScreen(double now) { since = now; }
            /// <summary>Shows step k (0 = full size) of the way to size. False if Windows refused it.</summary>
            public bool ShowStep(int size, int k, double now)
            {
                bool moves = k == Face.Steps && face.HeldReady(size);
                if (!applied || (k == Step && (k == 0 || stepSize == size && stepMoves == moves))) return true;
                int frame = FrameAt(now);
                if (!Swap(k == 0 ? face.Full(frame) : face.Pressed(size, k, frame))) return false;
                Step = k;
                stepSize = size;
                stepMoves = moves;
                if (k == 0 || moves) { first = frame; since = now; } // the stills between leave the animation's clock running
                if (k == 0) print = PointerPrint.Of(Shared);         // it may start at another frame than before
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
            /// Something else set this pointer since. Always false while it is pressed (the press ends by loading the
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
            public void PutBack(double now)
            {
                if (!Swap(face.Full(0))) return;
                first = 0;
                since = now;
                print = PointerPrint.Of(Shared);
            }
            public bool Applied { get { return applied; } }
            /// <summary>
            /// Puts the saved copy back. CopyImage keeps only the first frame of an animated pointer, so the caller
            /// reloads the user's scheme afterwards; the copies are what stays if that fails.
            /// </summary>
            public void Dispose()
            {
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

        static void Run(bool check)
        {
            uint owner = uint.Parse(Console.ReadLine());
            byte[] arrowData = Face.ReadBlob(), handData = Face.ReadBlob();
            string tail = Console.ReadLine();
            byte[] texture = tail == "dot" ? null : Convert.FromBase64String(tail);
            if (texture != null && texture.Length != 64 * 64 * 4) throw new ArgumentException();
            enabled = Console.ReadLine() == "trail";
            tune = TrailTune.Parse(Console.ReadLine());
            string roles = Console.ReadLine();
            if (roles != CursorPayload.RolesTwo && roles != CursorPayload.RolesMost && roles != CursorPayload.RolesAll) throw new ArgumentException("roles");
            int cycle = ReadTime(), spin = ReadTime();

            var pointers = new List<Pointer>();
            Face arrowFace = null, handFace = null;
            try
            {
                int[] others = roles == CursorPayload.RolesTwo ? new int[0] :
                    OtherRoles.Where(id => roles == CursorPayload.RolesAll || id != IBeam).ToArray();
                arrowFace = new Face(arrowData, cycle, spin, 2 + others.Length);
                handFace = arrowData.SequenceEqual(handData) ? arrowFace : new Face(handData, cycle, spin, 2 + others.Length);
                pointers.Add(new Pointer(Arrow, arrowFace));
                pointers.Add(new Pointer(Hand, handFace));
                foreach (int id in others) pointers.Add(new Pointer(id, arrowFace));
                // Save every original before changing any. The arrow and hand must exist; other roles may not.
                for (int i = pointers.Count - 1; i >= 0; i--)
                {
                    if (i < 2) pointers[i].Save();
                    else if (!pointers[i].TrySave()) { pointers[i].Dispose(); pointers.RemoveAt(i); }
                }
                if (!check)
                    foreach (Pointer p in pointers) p.Apply();
                // An animated cursor's files stay until the end: letting go of a button loads them again.
                Run(check, owner, BitConverter.ToInt32(arrowData, 8), texture, pointers, new[] { arrowFace, handFace }.Distinct().ToArray());
            }
            finally
            {
                // Put every pointer back, even if one of them fails.
                Exception failure = null;
                bool replaced = pointers.Any(p => p.Applied);
                for (int i = pointers.Count - 1; i >= 0; i--)
                {
                    try { pointers[i].Dispose(); } catch (Exception e) { failure = e; }
                }
                // The saved copies are still images: reload the scheme so busy pointers move again.
                if (replaced && ResetPointers()) failure = null;
                if (arrowFace != null) arrowFace.Dispose();
                if (handFace != null && handFace != arrowFace) handFace.Dispose();
                if (failure != null) throw failure;
            }
        }

        /// <summary>Milliseconds for one loop of an animation, or 0 for none.</summary>
        static int ReadTime()
        {
            int ms = int.Parse(Console.ReadLine(), System.Globalization.CultureInfo.InvariantCulture);
            if (ms != 0 && (ms < CursorPayload.MinCycle || ms > CursorPayload.MaxCycle)) throw new ArgumentException("time");
            return ms;
        }

        static void DeleteQuietly(string path)
        {
            if (path != null) try { System.IO.File.Delete(path); } catch { }
        }

        static void Run(bool check, uint owner, int size, byte[] texture, List<Pointer> pointers, Face[] faces)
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
                    foreach (Face f in faces)
                        if (!f.Verify(TrailTune.MinShrink) || !f.Verify(TrailTune.MaxGrow)) throw new InvalidOperationException();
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
                        interval = Math.Min(interval, Press(pointers, ours, tuned, buttons.Down, (long)began) ? 8 : 16);
                    }
                    else ReleaseAll(pointers, ours, began);
                    double wait = double.IsPositiveInfinity(interval) ? interval :
                        FrameTimer.Next(ref due, began, clock.Elapsed.TotalMilliseconds, interval);
                    if (!check) wait = Math.Min(wait, Math.Max(0, nextCheck - clock.Elapsed.TotalMilliseconds));
                    timer.Wait(Math.Min(wait, remaining));
                }
                ReleaseAll(pointers, ours, clock.Elapsed.TotalMilliseconds);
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
                pointers[i].PutBack(now);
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

        static int onScreen = -1; // which of our pointers was, the last time Press looked
        // How far into the press the pointer is (0 full size, 1 pressed), and when that was worked out.
        static double pressing;
        static long pressedAt;
        /// <summary>How long the pointer takes to reach its pressed size, and to come back (ms).</summary>
        public const int PressTime = 100;

        /// <summary>Ease in and out (cubic), the same curve as the page's cubic-bezier(.65,0,.35,1).</summary>
        internal static double EaseInOut(double t)
        {
            return t < .5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
        }

        /// <summary>
        /// While a button is held, the pointer on screen (if it is one of ours) shrinks or grows around its click point over
        /// PressTime ms, eased in and out; letting go brings it back the same way. A pointer that changes during the
        /// press (arrow to link) follows along, and every one is back to full size once the press has run out.
        /// True while it is still moving.
        /// </summary>
        static bool Press(List<Pointer> pointers, IntPtr[] ours, TrailTune tuned, bool down, long now)
        {
            double dt = Math.Max(0, Math.Min(50, now - pressedAt)) / (double)PressTime;
            pressedAt = now;
            pressing = Math.Max(0, Math.Min(1, pressing + (down ? dt : -dt)));
            int step = (int)Math.Floor(EaseInOut(pressing) * Face.Steps + 0.5);
            var info = new CursorInfo { size = Marshal.SizeOf(typeof(CursorInfo)) };
            int visible = GetCursorInfo(ref info) && info.flags == 1 ? Array.IndexOf(ours, info.cursor) : -1;
            if (visible != onScreen)
            {
                onScreen = visible;
                if (visible >= 0) pointers[visible].CameOnScreen(now);
            }
            for (int i = 0; i < pointers.Count; i++)
            {
                // Only the pointer on screen starts to change; one that already has keeps following the press.
                if (pointers[i].Step == 0 && (i != visible || !down)) continue;
                if (pointers[i].ShowStep(tuned.Shrink, step, now)) ours[i] = pointers[i].Shared; // in case Windows hands out a new shared handle
            }
            return down ? pressing < 1 : pressing > 0;
        }

        static void ReleaseAll(List<Pointer> pointers, IntPtr[] ours, double now)
        {
            pressing = 0;
            for (int i = 0; i < pointers.Count; i++)
                if (pointers[i].Step != 0)
                {
                    pointers[i].ShowStep(0, 0, now);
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
