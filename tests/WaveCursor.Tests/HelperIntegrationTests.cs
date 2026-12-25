using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Xunit;

namespace WaveCursor.Tests
{
    /// <summary>Runs the real exe in --check mode, which never calls SetSystemCursor. Safe on a dev machine.</summary>
    public class HelperIntegrationTests
    {
        static string Exe { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "wavecursor.exe"); } }

        static Process Start(string mode)
        {
            return Process.Start(new ProcessStartInfo(Exe, mode)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true,
            });
        }

        [Fact]
        public void CheckModeVerifiesWithoutTouchingThePointer()
        {
            IntPtr before = CursorSession.CurrentArrow();
            CursorShape shape = CursorShape.Default();
            shape.Trail = true;
            using (Process helper = Start("--check"))
            {
                helper.StandardInput.Write(shape.ToPayload().Serialize());
                helper.StandardInput.Flush();
                Assert.Equal("trial", helper.StandardOutput.ReadLine());
                helper.StandardInput.Write("keep\n");
                helper.StandardInput.Flush();
                Assert.Equal("active", helper.StandardOutput.ReadLine());
                helper.StandardInput.Close(); // EOF = restore and exit
                Assert.True(helper.WaitForExit(5000));
                Assert.Equal(0, helper.ExitCode);
            }
            Assert.Equal(before, CursorSession.CurrentArrow());
        }

        [Fact]
        public void CheckModeWithSkinTexture()
        {
            var skin = new SkinData
            {
                Name = "s",
                Base = new SkinPart { Png = TestImages.Png(64, 64, System.Drawing.Color.Blue), Scale = 2 },
                Trail = new SkinPart { Png = TestImages.Png(32, 32, System.Drawing.Color.Red), Scale = 1 },
            };
            CursorShape shape = CursorShape.FromSkin(skin, CursorShape.Default());
            shape.Size = 128;
            using (Process helper = Start("--check"))
            {
                helper.StandardInput.Write(shape.ToPayload().Serialize());
                helper.StandardInput.Flush();
                Assert.Equal("trial", helper.StandardOutput.ReadLine());
                helper.StandardInput.Write("restore\n");
                helper.StandardInput.Flush();
                Assert.True(helper.WaitForExit(5000));
                Assert.Equal(0, helper.ExitCode);
            }
        }

        [Fact]
        public void CheckModeHandlesEveryPointerRole()
        {
            IntPtr before = CursorSession.CurrentArrow();
            CursorShape shape = CursorShape.Default();
            shape.AllPointers = true;
            shape.Trail = true;
            using (Process helper = Start("--check"))
            {
                helper.StandardInput.Write(shape.ToPayload().Serialize());
                helper.StandardInput.Flush();
                Assert.Equal("trial", helper.StandardOutput.ReadLine());
                helper.StandardInput.Close();
                Assert.True(helper.WaitForExit(5000));
                Assert.Equal(0, helper.ExitCode);
            }
            Assert.Equal(before, CursorSession.CurrentArrow());
            // Anything but "two" or "all" is rejected before any pointer is touched.
            using (Process helper = Start("--check"))
            {
                helper.StandardInput.Write(CursorShape.Default().ToPayload().Serialize().Replace("\ntwo\n", "\neverything\n"));
                helper.StandardInput.Close();
                Assert.True(helper.WaitForExit(5000));
                Assert.Equal(6, helper.ExitCode);
            }
        }

        [Fact]
        public void TrailOptionsArriveInThePayloadAndLive()
        {
            CursorShape shape = CursorShape.Default();
            shape.Trail = true;
            shape.TrailLength = 600;
            shape.TrailWidth = 300;
            using (Process helper = Start("--check"))
            {
                helper.StandardInput.Write(shape.ToPayload().Serialize());
                helper.StandardInput.Flush();
                Assert.Equal("trial", helper.StandardOutput.ReadLine());
                helper.StandardInput.Write("tune 50 25 200 3 2 90 1 2 16711680 250 1000 10 2 60 65280\nkeep\n");
                helper.StandardInput.Flush();
                Assert.Equal("active", helper.StandardOutput.ReadLine());
                helper.StandardInput.Close();
                Assert.True(helper.WaitForExit(5000));
                Assert.Equal(0, helper.ExitCode);
            }
            // A malformed tune ends the session safely, like any unknown command.
            using (Process helper = Start("--check"))
            {
                helper.StandardInput.Write(CursorShape.Default().ToPayload().Serialize());
                helper.StandardInput.Flush();
                Assert.Equal("trial", helper.StandardOutput.ReadLine());
                helper.StandardInput.Write("tune 9999 1 100 2 0 0 0 0 -1 100 350 100 0 0 -1\n");
                helper.StandardInput.Flush();
                Assert.True(helper.WaitForExit(5000));
                Assert.Equal(0, helper.ExitCode);
            }
            // Out-of-range options in the payload are rejected before anything is applied.
            using (Process helper = Start("--check"))
            {
                string payload = CursorShape.Default().ToPayload().Serialize().Replace("\n145 100 100 2 0 0 0 0 ", "\n9999 100 100 2 0 0 0 0 ");
                Assert.Contains("\n9999 ", payload);
                helper.StandardInput.Write(payload);
                helper.StandardInput.Close();
                Assert.True(helper.WaitForExit(5000));
                Assert.Equal(6, helper.ExitCode);
            }
        }

        [Fact]
        public void CheckModeWithEveryCustomisation() { CheckEverything(CursorShape.DefaultSize, 0, .5, true); }

        /// <summary>The helper loads every step of a press at both ends of its range, moving and still.</summary>
        [Theory]
        [InlineData(40, 10, .5)]
        [InlineData(128, 10, 0)] // the largest canvas
        [InlineData(16, 2, 1)]
        public void CheckModeWithASpinningCursor(int size, int spin, double point)
        {
            CheckEverything(size, spin, point, true);
            CheckEverything(size, spin, point, false);
        }

        void CheckEverything(int size, int spin, double point, bool cycle)
        {
            CursorShape shape = CursorShape.Default();
            shape.Size = size; shape.Spin = spin; shape.X = shape.Y = point;
            shape.Trail = true;
            shape.Hue = 120; shape.Saturation = 50; shape.Brightness = -20; shape.Opacity = 80;
            shape.Edge = Look.EdgeShadow; shape.Mirror = true; shape.Cycle = cycle ? 3 : 0;
            shape.AllPointers = true; shape.KeepText = true;
            shape.TrailStyle = TrailTune.StyleRibbon; shape.TrailColour = CursorShape.ColourRainbow; shape.Click = TrailTune.ClickPulse; shape.Shrink = true; shape.ShrinkSize = 50;
            using (Process helper = Start("--check"))
            {
                helper.StandardInput.Write(shape.ToPayload().Serialize());
                helper.StandardInput.Flush();
                Assert.Equal("trial", helper.StandardOutput.ReadLine());
                helper.StandardInput.Write("keep\n");
                helper.StandardInput.Flush();
                Assert.Equal("active", helper.StandardOutput.ReadLine());
                helper.StandardInput.Close();
                Assert.True(helper.WaitForExit(5000));
                Assert.Equal(0, helper.ExitCode);
            }
        }

        [Fact]
        public void BadPayloadExits6AndBadArgsExit1()
        {
            using (Process helper = Start("--check"))
            {
                helper.StandardInput.Write("1\nnot-base64!!\n");
                helper.StandardInput.Close();
                Assert.True(helper.WaitForExit(5000));
                Assert.Equal(6, helper.ExitCode);
            }
            using (Process helper = Start("--bogus"))
            {
                Assert.True(helper.WaitForExit(5000));
                Assert.Equal(1, helper.ExitCode);
            }
        }

        [Fact]
        public void ControllerStateMachineInCheckMode()
        {
            var controller = new SessionController(Exe, checkOnly: true);
            var states = new System.Collections.Concurrent.BlockingCollection<SessionState>();
            bool kept = false;
            controller.StateChanged += (s, e) => states.Add(controller.State);
            controller.Kept += (s, e) => kept = true;

            controller.Test(CursorShape.Default());
            Assert.Equal(SessionState.Spawning, Next(states));
            Assert.Equal(SessionState.Trial, Next(states));
            controller.SetTrail(true);
            controller.Keep();
            Assert.Equal(SessionState.Active, Next(states));
            controller.Restore();
            Assert.Equal(SessionState.Off, Next(states));
            Assert.True(kept);
            Assert.Null(controller.Shape);
        }

        /// <summary>
        /// Regression: pressing Test froze the app because TrayApp built the controller before any control
        /// existed, so helper events ran on the thread pool and touched WinForms controls from there.
        /// </summary>
        [Fact]
        public void ControllerRaisesEventsOnTheUiThreadThatCreatedIt()
        {
            Exception failure = null;
            int uiThread = 0;
            var seen = new System.Collections.Generic.List<(SessionState state, int thread)>();
            var ui = new Thread(() =>
            {
                try
                {
                    uiThread = Thread.CurrentThread.ManagedThreadId;
                    // Same order as TrayApp: no control yet, so there is no current context.
                    System.Threading.SynchronizationContext.SetSynchronizationContext(null);
                    Assert.Throws<InvalidOperationException>(() => new SessionController(Exe, checkOnly: true));
                    var controller = new SessionController(Exe, new System.Windows.Forms.WindowsFormsSynchronizationContext(), checkOnly: true);
                    controller.StateChanged += (s, e) =>
                    {
                        seen.Add((controller.State, Thread.CurrentThread.ManagedThreadId));
                        if (controller.State == SessionState.Trial) controller.Restore();
                        if (controller.State == SessionState.Off || controller.State == SessionState.Error)
                            System.Windows.Forms.Application.ExitThread();
                    };
                    var watchdog = new System.Windows.Forms.Timer { Interval = 10000 };
                    watchdog.Tick += (s, e) => System.Windows.Forms.Application.ExitThread();
                    watchdog.Start();
                    controller.Test(CursorShape.Default());
                    System.Windows.Forms.Application.Run();
                    watchdog.Dispose();
                }
                catch (Exception e) { failure = e; }
            });
            ui.SetApartmentState(ApartmentState.STA);
            ui.Start();
            Assert.True(ui.Join(20000));
            if (failure != null) throw new Exception("UI thread failed", failure);
            Assert.Equal(new[] { SessionState.Spawning, SessionState.Trial, SessionState.Off }, seen.ConvertAll(x => x.state).ToArray());
            Assert.All(seen, x => Assert.Equal(uiThread, x.thread));
        }

        static SessionState Next(System.Collections.Concurrent.BlockingCollection<SessionState> states)
        {
            Assert.True(states.TryTake(out SessionState s, 10000), "timed out waiting for a state change");
            return s;
        }
    }

    /// <summary>
    /// These change the real system pointer for a moment. They only run with WAVECURSOR_LIVE=1
    /// (dotnet test --filter Category=LiveCursor), on a VM or with the user's say-so.
    /// </summary>
    [Trait("Category", "LiveCursor")]
    public class LiveCursorTests
    {
        static bool Enabled { get { return Environment.GetEnvironmentVariable("WAVECURSOR_LIVE") == "1"; } }
        static string Exe { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "wavecursor.exe"); } }

        static Process Session(CursorShape shape = null)
        {
            var p = Process.Start(new ProcessStartInfo(Exe, "--session")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true,
            });
            p.StandardInput.Write((shape ?? CursorShape.Default()).ToPayload().Serialize());
            p.StandardInput.Flush();
            return p;
        }

        [Fact]
        public void SecondSessionExits2AndEofRestoresQuickly()
        {
            if (!Enabled) return;
            using (Process first = Session())
            {
                Assert.Equal("trial", first.StandardOutput.ReadLine());
                using (Process second = Session())
                {
                    Assert.True(second.WaitForExit(5000));
                    Assert.Equal(2, second.ExitCode);
                }
                var clock = Stopwatch.StartNew();
                first.StandardInput.Close();
                Assert.True(first.WaitForExit(1000));
                Assert.Equal(0, first.ExitCode);
                Assert.True(clock.ElapsedMilliseconds < 1000);
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr LoadCursorW(IntPtr instance, IntPtr id);
        [System.Runtime.InteropServices.DllImport("user32.dll")] // undocumented, but the only way to count frames
        static extern IntPtr GetCursorFrameInfo(IntPtr cursor, IntPtr reserved, int step, out uint rate, out uint count);

        static uint BusyFrames()
        {
            GetCursorFrameInfo(LoadCursorW(IntPtr.Zero, (IntPtr)32514), IntPtr.Zero, 0, out uint rate, out uint count);
            return count;
        }

        /// <summary>Regression: the busy pointer came back as a still image, because CopyImage keeps one frame.</summary>
        [Fact]
        public void AnimatedPointersStillMoveAfterRestore()
        {
            if (!Enabled) return;
            uint before = BusyFrames();
            CursorShape shape = CursorShape.Default();
            shape.AllPointers = true;
            using (Process p = Session(shape))
            {
                Assert.Equal("trial", p.StandardOutput.ReadLine());
                Assert.Equal(1u, BusyFrames());
                p.StandardInput.Close();
                Assert.True(p.WaitForExit(5000));
                Assert.Equal(0, p.ExitCode);
            }
            Assert.Equal(before, BusyFrames());
        }

        /// <summary>Issue #1: Windows reloads the scheme (a theme or mouse setting) while a cursor is on.</summary>
        [Fact]
        public void ReplacedPointersComeBackUntilItIsAFight()
        {
            if (!Enabled) return;
            ulong? original = PointerPrint.Of(CursorSession.CurrentArrow());
            using (Process p = Session())
            {
                Assert.Equal("trial", p.StandardOutput.ReadLine());
                p.StandardInput.Write("keep\n");
                p.StandardInput.Flush();
                Assert.Equal("active", p.StandardOutput.ReadLine());
                ulong? ours = PointerPrint.Of(CursorSession.CurrentArrow());
                Assert.NotEqual(original, ours);
                CursorSession.ResetPointers();
                Assert.Equal(original, PointerPrint.Of(CursorSession.CurrentArrow()));
                Thread.Sleep(2500);
                Assert.Equal(ours, PointerPrint.Of(CursorSession.CurrentArrow()));
                var clock = Stopwatch.StartNew();
                while (!p.WaitForExit(200) && clock.ElapsedMilliseconds < 15000) CursorSession.ResetPointers();
                Assert.True(p.HasExited);
                Assert.Equal(3, p.ExitCode);
            }
            Assert.Equal(original, PointerPrint.Of(CursorSession.CurrentArrow()));
        }

        [Fact]
        public void RestoreStopsARunningHelper()
        {
            if (!Enabled) return;
            ulong? original = PointerPrint.Of(CursorSession.CurrentArrow());
            using (Process p = Session())
            {
                Assert.Equal("trial", p.StandardOutput.ReadLine());
                using (Process restore = Process.Start(new ProcessStartInfo(Exe, "--restore") { UseShellExecute = false }))
                    Assert.True(restore.WaitForExit(5000));
                Assert.True(p.WaitForExit(3000));
                Assert.Equal(0, p.ExitCode);
            }
            Assert.Equal(original, PointerPrint.Of(CursorSession.CurrentArrow()));
        }

        [Fact]
        public void TrialRevertsAfter15Seconds()
        {
            if (!Enabled) return;
            using (Process p = Session())
            {
                Assert.Equal("trial", p.StandardOutput.ReadLine());
                Assert.True(p.WaitForExit(17000));
                Assert.Equal(0, p.ExitCode);
            }
            Thread.Sleep(100);
        }
    }
}
