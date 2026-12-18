using System;
using System.Windows.Forms;
using Microsoft.Win32;

namespace WaveCursor
{
    /// <summary>The app's only registry write: the optional HKCU Run value for starting with Windows.</summary>
    internal static class Startup
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        static string Command { get { return "\"" + Application.ExecutablePath + "\" --signin"; } }

        public static bool Enabled
        {
            get
            {
                try
                {
                    using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey))
                        return key != null && key.GetValue(AppInfo.RunValueName) is string;
                }
                catch { return false; }
            }
            set
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) key.SetValue(AppInfo.RunValueName, Command, RegistryValueKind.String);
                    else if (key.GetValue(AppInfo.RunValueName) != null) key.DeleteValue(AppInfo.RunValueName, false);
                }
            }
        }

        /// <summary>Points the Run value at this exe again if the portable folder moved.</summary>
        public static void Refresh()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    string current = key == null ? null : key.GetValue(AppInfo.RunValueName) as string;
                    if (current != null && !string.Equals(current, Command, StringComparison.OrdinalIgnoreCase))
                        key.SetValue(AppInfo.RunValueName, Command, RegistryValueKind.String);
                }
            }
            catch { }
        }
    }
}
