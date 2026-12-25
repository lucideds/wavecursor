// State machine ported from osu!wave src/system-cursor.cjs create() and src/cursor.js update(),
// Copyright (c) 2026 tohrumeow, MIT License.
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace WaveCursor
{
    internal enum SessionState { Off, Spawning, Trial, Active, Error }

    /// <summary>
    /// Starts and supervises the <c>--session</c> helper. The helper holds the system pointers; this
    /// process only talks to it over stdin, so any end of this process (crash included) restores them.
    /// Events are raised on the thread that created the controller (the UI thread).
    /// </summary>
    internal sealed class SessionController : IDisposable
    {
        readonly string exe;
        readonly bool checkOnly;
        readonly SynchronizationContext context;
        Process child;
        StreamWriter input;

        public SessionState State { get; private set; }
        public string ErrorText { get; private set; }
        /// <summary>The shape the running helper was started with (null when off).</summary>
        public CursorShape Shape { get; private set; }

        public event EventHandler StateChanged;
        /// <summary>The helper confirmed <c>keep</c>: the shape may be saved as applied.</summary>
        public event EventHandler Kept;

        /// <param name="context">Where events are raised. Defaults to the current context; there must be one,
        /// because the base SynchronizationContext would raise them on the thread pool.</param>
        public SessionController(string exe, SynchronizationContext context = null, bool checkOnly = false)
        {
            this.exe = exe;
            this.checkOnly = checkOnly;
            this.context = context ?? SynchronizationContext.Current
                ?? throw new InvalidOperationException("SessionController needs a SynchronizationContext (create it on the UI thread).");
        }

        public bool Running { get { return State == SessionState.Spawning || State == SessionState.Trial || State == SessionState.Active; } }

        /// <summary>Starts a 15 s trial of <paramref name="shape"/>. With <paramref name="keep"/> it is kept at once (sign-in).</summary>
        public void Test(CursorShape shape, bool keep = false)
        {
            if (child != null) return;
            string payload;
            try { payload = shape.ToPayload().Serialize(); }
            catch (Exception e) { Fail("Couldn't build the cursor: " + e.Message); return; }
            var info = new ProcessStartInfo(exe, checkOnly ? "--check" : "--session")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.ASCII,
            };
            Process proc;
            try { proc = Process.Start(info); }
            catch (Exception e) { Fail("Couldn't start the cursor helper: " + e.Message); return; }
            child = proc;
            Shape = shape.Clone();
            input = proc.StandardInput;
            input.AutoFlush = true;
            Set(SessionState.Spawning);
            var reader = new Thread(() => Watch(proc)) { IsBackground = true, Name = "session-stdout" };
            reader.Start();
            Send(payload);
            if (keep) Send("keep\n");
        }

        public void Keep()
        {
            if (State == SessionState.Trial) Send("keep\n");
        }

        public void SetTrail(bool on)
        {
            if (Running) Send(on ? "trail\n" : "plain\n");
        }

        /// <summary>Trail and click-effect options for the running helper; invalid ones are ignored.</summary>
        public void SetTrailOptions(TrailTune tune)
        {
            if (!Running || tune == null || !tune.IsValid()) return;
            Send("tune " + tune + "\n");
        }

        /// <summary>Asks the helper to put the original pointers back. Any line it doesn't know means restore.</summary>
        public void Restore()
        {
            if (child == null) return;
            Send("restore\n");
            try { input.Close(); } catch { }
        }

        /// <summary>Restore and wait for the helper to exit (used on quit).</summary>
        public void Shutdown(int milliseconds = 2000)
        {
            Process proc = child;
            Restore();
            if (proc != null) try { proc.WaitForExit(milliseconds); } catch { }
        }

        void Send(string text)
        {
            try { input.Write(text); } catch { } // a dead helper reports itself through its exit
        }

        void Watch(Process proc)
        {
            try
            {
                string line;
                while ((line = proc.StandardOutput.ReadLine()) != null)
                {
                    string word = line.Trim();
                    if (word == "trial" || word == "active") Post(proc, word);
                }
                proc.WaitForExit();
                int code = proc.ExitCode;
                Post(proc, "exit:" + code);
            }
            catch { Post(proc, "exit:6"); }
        }

        void Post(Process proc, string message)
        {
            context.Post(_ => Handle(proc, message), null);
        }

        void Handle(Process proc, string message)
        {
            if (proc != child) return;
            if (message == "trial") { Set(SessionState.Trial); return; }
            if (message == "active")
            {
                Set(SessionState.Active);
                if (Kept != null) Kept(this, EventArgs.Empty);
                return;
            }
            int code = int.Parse(message.Substring(5));
            child = null;
            Shape = null;
            try { input.Dispose(); } catch { }
            input = null;
            proc.Dispose();
            if (code == 0) Set(SessionState.Off);
            else Fail(code == 2 ? "Another cursor session is already running (osu!wave?)" :
                      code == 3 ? "Another app keeps changing the Windows pointers, so the cursor was turned off. Close that app, then apply again." :
                      "Cursor error. Check the pointer scheme in Windows Mouse settings.");
        }

        void Fail(string text)
        {
            ErrorText = text;
            Set(SessionState.Error);
        }

        void Set(SessionState state)
        {
            if (state != SessionState.Error) ErrorText = null;
            State = state;
            if (StateChanged != null) StateChanged(this, EventArgs.Empty);
        }

        public void Dispose() { Shutdown(); }
    }
}
