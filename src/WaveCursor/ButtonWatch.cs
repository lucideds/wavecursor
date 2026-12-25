using System;
using System.Runtime.InteropServices;

namespace WaveCursor
{
    /// <summary>
    /// Polls the mouse buttons for the click effect and shrinking (GetAsyncKeyState, no hook; nothing is recorded).
    /// Windows also says whether a button went down since the last call, so a click shorter than the gap between two polls still counts.
    /// Poll once per frame: reading clears that flag.
    /// </summary>
    internal sealed class ButtonWatch
    {
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);

        readonly Func<int, short> read;
        readonly bool[] was = new bool[5];
        int watching = -1;

        /// <summary>Whether a button that counts is held.</summary>
        public bool Down { get; private set; }
        /// <summary>Whether one went down since the last poll, even if it is up again or another one was already held.</summary>
        public bool Pressed { get; private set; }

        public ButtonWatch(Func<int, short> read = null) { this.read = read ?? GetAsyncKeyState; }

        /// <summary>Forgets the state: the next poll reports no press, only what is held.</summary>
        public void Reset() { watching = -1; Down = Pressed = false; }

        public void Poll(int buttons)
        {
            bool fresh = watching != buttons; // presses from before are not ours
            watching = buttons;
            Down = Pressed = false;
            if (buttons == TrailTune.ButtonsPrimary)
                // The physical buttons are read, so with the buttons swapped in Windows the primary one is the right-hand one.
                Read(GetSystemMetrics(23) != 0 ? 2 : 1, fresh); // SM_SWAPBUTTON
            else
            {
                Read(1, fresh);
                Read(2, fresh);
                if (buttons == TrailTune.ButtonsAll) Read(4, fresh);
            }
        }

        void Read(int key, bool fresh)
        {
            int state = read(key);
            bool down = (state & 0x8000) != 0;
            if (!fresh && ((state & 1) != 0 || (down && !was[key]))) Pressed = true;
            was[key] = down;
            Down |= down;
        }
    }
}
