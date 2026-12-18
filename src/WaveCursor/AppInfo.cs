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
        public const string InstanceWindowClass = "wavecursor-instance";

        /// <summary>
        /// Shared with osu!wave on purpose: two apps must never both own the system pointers,
        /// or one would save the other's replaced cursor as the "original".
        /// </summary>
        public const string SessionMutex = @"Local\osu-wave-cursor-session";
    }
}
