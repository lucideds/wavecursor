// Ported from osu!wave scripts/cursor-session.cs, Copyright (c) 2026 tohrumeow, MIT License.
//
// Temporary arrow and link pointers. EOF, including a crash of the UI process, ends the session.
// Never change the registry or install input hooks. The click effect only polls whether a button is down.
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
            readonly int id;
            IntPtr replacement, saved;
            bool applied;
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
            public Pointer(int id, byte[] data, string animated)
            {
                this.id = id;
                int n = Size = BitConverter.ToInt32(data, 8);
                // An animated cursor can only be loaded from a file (LR_LOADFROMFILE); its frames are the same size.
                replacement = animated != null ? LoadImageW(IntPtr.Zero, animated, 2, 0, 0, 0x10) :
                    CreateIconFromResourceEx(data, (uint)data.Length, false, 0x30000, n, n, 0);
                if (replacement == IntPtr.Zero) throw new InvalidOperationException();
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
            }
            public void Dispose()
            {
                if (replacement != IntPtr.Zero) DestroyCursor(replacement);
                if (applied)
                {
                    if (!SetSystemCursor(saved, id) && !ResetPointers())
                        throw new InvalidOperationException();
                }
                else if (saved != IntPtr.Zero) DestroyCursor(saved);
            }
        }

        static readonly AutoResetEvent changed = new AutoResetEvent(false);
        static volatile bool keep, stop, enabled;
        // Trail and click-effect options, changed live by "tune <line>" (see TrailTune).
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
                Pointer arrow = new Pointer(Arrow, arrowData, arrowAni);
                pointers.Add(arrow);
                pointers.Add(new Pointer(Hand, handData, handAni));
                if (roles != CursorPayload.RolesTwo)
                    foreach (int id in OtherRoles)
                        if (roles == CursorPayload.RolesAll || id != IBeam) pointers.Add(new Pointer(id, arrowData, arrowAni));
                // Save every original before changing any. The arrow and hand must exist; other roles may not.
                for (int i = pointers.Count - 1; i >= 0; i--)
                {
                    if (i < 2) pointers[i].Save();
                    else if (!pointers[i].TrySave()) { pointers[i].Dispose(); pointers.RemoveAt(i); }
                }
                if (!check)
                    foreach (Pointer p in pointers) p.Apply();
                // Every handle is loaded: the files are no longer needed.
                DeleteQuietly(arrowAni); arrowAni = null;
                DeleteQuietly(handAni); handAni = null;
                Run(check, owner, arrow.Size, texture, pointers.Select(p => p.Shared).ToArray());
            }
            finally
            {
                DeleteQuietly(arrowAni);
                DeleteQuietly(handAni);
                // Put every pointer back, even if one of them fails.
                Exception failure = null;
                for (int i = pointers.Count - 1; i >= 0; i--)
                {
                    try { pointers[i].Dispose(); } catch (Exception e) { failure = e; }
                }
                if (failure != null) throw failure;
            }
        }

        static void DeleteQuietly(string path)
        {
            if (path != null) try { System.IO.File.Delete(path); } catch { }
        }

        static void Run(bool check, uint owner, int size, byte[] texture, IntPtr[] ours)
        {
            Stopwatch clock = Stopwatch.StartNew();
            using (CursorTrail trail = new CursorTrail(owner, ours, size, texture))
            {
                TrailTune tuned = tune;
                trail.Tune(tuned);
                if (check) trail.Verify();
                Console.WriteLine("trial");
                Thread reader = new Thread(ReadCommands);
                reader.IsBackground = true;
                reader.Start();
                while (!stop)
                {
                    bool confirmed = keep;
                    int remaining = confirmed ? Timeout.Infinite : 15000 - (int)clock.ElapsedMilliseconds;
                    if (!confirmed && remaining <= 0) break;
                    if (tune != tuned)
                    {
                        tuned = tune;
                        trail.Tune(tuned);
                    }
                    int delay = remaining;
                    if (!check && (enabled || tuned.Click != TrailTune.ClickOff))
                    {
                        int frame = trail.Tick(clock.ElapsedMilliseconds, enabled);
                        delay = remaining == Timeout.Infinite ? frame : Math.Min(remaining, frame);
                    }
                    else trail.Suspend();
                    changed.WaitOne(delay);
                }
            }
        }

        /// <summary>Exit codes: 0 clean, 2 another session owns the pointers, 6 any failure.</summary>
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
                    Run(check);
                }
                return 0;
            }
            catch { return 6; }
        }
    }
}
