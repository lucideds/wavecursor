using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Xunit;

namespace WaveCursor.Tests
{
    public class FrameTests
    {
        [Fact]
        public void FramesKeepTheirRateDespiteLateWakeUps()
        {
            double due = 0, began = 0;
            for (int i = 0; i < 100; i++) began += FrameTimer.Next(ref due, began, began, 4) + 0.5; // always 0.5 ms late
            Assert.InRange(began, 400, 401);
        }

        [Fact]
        public void SlowFramesLeaveTimeForTheRestOfThePc()
        {
            double due = 100;
            Assert.Equal(6, FrameTimer.Next(ref due, 100, 106, 4), 6);
            due = 100;
            Assert.Equal(10, FrameTimer.Next(ref due, 100, 150, 4), 6); // one hitch doesn't cause another
        }

        [Fact]
        public void AWaitEndsEarlyWhenACommandArrives()
        {
            using (var changed = new AutoResetEvent(true))
            using (var timer = new FrameTimer(changed))
            {
                var clock = Stopwatch.StartNew();
                timer.Wait(5000);
                Assert.True(clock.ElapsedMilliseconds < 1000);
                timer.Wait(5);
                Assert.True(clock.ElapsedMilliseconds >= 4);
            }
        }

        [Theory]
        [InlineData(0, 60)]
        [InlineData(1, 60)]
        [InlineData(144, 144)]
        [InlineData(360, 360)]
        [InlineData(1000, 500)]
        public void IntervalFollowsTheRefreshRate(int reported, int used)
        {
            Assert.Equal(1000.0 / used, MonitorRate.IntervalFor(reported), 6);
        }

        // Stands in for GetAsyncKeyState: bit 15 is held, bit 0 "went down since the last call", which reading clears.
        sealed class Mouse
        {
            readonly Dictionary<int, int> state = new Dictionary<int, int>();
            public void Press(int key) { state[key] = 0x8001; }
            public void Release(int key) { state[key] &= 1; }
            public short Read(int key)
            {
                int s;
                state.TryGetValue(key, out s);
                state[key] = s & 0x8000;
                return unchecked((short)s);
            }
        }

        [Fact]
        public void AClickBetweenTwoPollsCounts()
        {
            var mouse = new Mouse();
            var watch = new ButtonWatch(mouse.Read);
            watch.Poll(TrailTune.ButtonsBoth);
            mouse.Press(1);
            mouse.Release(1);
            watch.Poll(TrailTune.ButtonsBoth);
            Assert.True(watch.Pressed);
            Assert.False(watch.Down);
            watch.Poll(TrailTune.ButtonsBoth);
            Assert.False(watch.Pressed);
        }

        [Fact]
        public void AHeldButtonCountsOnceAndDoesNotHideOthers()
        {
            var mouse = new Mouse();
            var watch = new ButtonWatch(mouse.Read);
            watch.Poll(TrailTune.ButtonsBoth);
            mouse.Press(1);
            watch.Poll(TrailTune.ButtonsBoth);
            Assert.True(watch.Pressed && watch.Down);
            watch.Poll(TrailTune.ButtonsBoth);
            Assert.True(!watch.Pressed && watch.Down);
            mouse.Press(2); // while the left one is held
            watch.Poll(TrailTune.ButtonsBoth);
            Assert.True(watch.Pressed);
            mouse.Release(1);
            mouse.Press(1); // let go and pressed again between two polls
            watch.Poll(TrailTune.ButtonsBoth);
            Assert.True(watch.Pressed);
        }

        [Fact]
        public void PressesFromBeforeWatchingDoNotCount()
        {
            var mouse = new Mouse();
            var watch = new ButtonWatch(mouse.Read);
            mouse.Press(1);
            watch.Poll(TrailTune.ButtonsBoth);
            Assert.True(!watch.Pressed && watch.Down);
            mouse.Press(4);
            mouse.Release(4);
            watch.Poll(TrailTune.ButtonsAll); // the middle button only counts from now
            Assert.False(watch.Pressed);
        }
    }
}
