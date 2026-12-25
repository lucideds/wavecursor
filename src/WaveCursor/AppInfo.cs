namespace WaveCursor
{
    /// <summary>Every user-visible or system-visible name lives here, so a rename touches one file.</summary>
    internal static class AppInfo
    {
        public const string Name = "wave cursor";
        public const string ExeName = "wavecursor";
        public const string SettingsFolder = "wavecursor";
        public const string RunValueName = "wavecursor";
        public const string InstanceMutex = @"Local\wavecursor-ui";
        /// <summary>Set by --restore: tells a running helper to stop instead of putting its pointers back.</summary>
        public const string RestoreEvent = @"Local\wavecursor-restore";
        public const string InstanceWindowClass = "wavecursor-instance";
        /// <summary>Where updates come from: this project's GitHub releases.</summary>
        public const string UpdateRepo = "lucideds/wavecursor";

        /// <summary>The project's &lt;Version&gt;, e.g. 1.2.0, or 1.2.0.57 for a nightly build (run 57).</summary>
        public static string Version
        {
            get
            {
                System.Version v = typeof(AppInfo).Assembly.GetName().Version;
                return v.Major + "." + v.Minor + "." + v.Build + (v.Revision > 0 ? "." + v.Revision : "");
            }
        }

        /// <summary>
        /// Shared with osu!wave on purpose: two apps must never both own the system pointers,
        /// or one would save the other's replaced cursor as the "original".
        /// </summary>
        public const string SessionMutex = @"Local\osu-wave-cursor-session";
    }
}
