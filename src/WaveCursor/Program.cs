using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace WaveCursor
{
    internal static class Program
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string className, string title);
        [DllImport("user32.dll")]
        static extern bool PostMessageW(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        /// <summary>
        /// One exe, several roles:
        ///   (none)      tray / settings UI, single instance
        ///   --signin    UI started by the Run key; applies the kept cursor if "Apply cursor at startup" is on
        ///   --session   helper: owns the system pointers until EOF or "restore"
        ///   --check     helper dry run: validates the payload, never calls SetSystemCursor
        ///   --restore   emergency: reload the user's pointer scheme and exit
        /// </summary>
        [STAThread]
        static int Main(string[] args)
        {
            string mode = args.Length == 1 ? args[0] : args.Length == 0 ? "" : null;
            switch (mode)
            {
                case "--session": return CursorSession.Start(false);
                case "--check": return CursorSession.Start(true);
                case "--restore": return CursorSession.ResetPointers() ? 0 : 6;
                case "":
                case "--signin": return RunUi(mode == "--signin");
                default: return 1;
            }
        }

        static int RunUi(bool signIn)
        {
            using (var instance = new Mutex(false, AppInfo.InstanceMutex, out bool first))
            {
                if (!first)
                {
                    // Ask the running copy to show its settings window, then leave.
                    if (!signIn)
                    {
                        IntPtr other = FindWindowExW((IntPtr)(-3), IntPtr.Zero, null, AppInfo.InstanceWindowClass);
                        if (other != IntPtr.Zero) PostMessageW(other, InstanceWindow.ShowMessage, IntPtr.Zero, IntPtr.Zero);
                    }
                    return 0;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var app = new TrayApp(signIn))
                    Application.Run(app);
                return 0;
            }
        }
    }

    /// <summary>Message-only window a second launch can find and poke.</summary>
    internal sealed class InstanceWindow : NativeWindow, IDisposable
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int RegisterWindowMessageW(string name);

        public static readonly int ShowMessage = RegisterWindowMessageW("wavecursor-show-settings");
        readonly Action onShow;

        public InstanceWindow(Action onShow)
        {
            this.onShow = onShow;
            CreateHandle(new CreateParams { Caption = AppInfo.InstanceWindowClass, Parent = (IntPtr)(-3) });
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == ShowMessage) { onShow(); return; }
            base.WndProc(ref m);
        }

        public void Dispose() { if (Handle != IntPtr.Zero) DestroyHandle(); }
    }
}
