using System;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace WaveCursor
{
    /// <summary>The app's only registry write: the optional HKCU Run value for starting with Windows.</summary>
    internal static class Startup
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        static string Command { get { return "\"" + Application.ExecutablePath + "\" --signin"; } }

        /// <summary>On only when the Run value exists and still points at an exe that exists.</summary>
        public static bool Enabled
        {
            get
            {
                try
                {
                    using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey))
                    {
                        string exe = ExeFromRunValue(key == null ? null : key.GetValue(AppInfo.RunValueName) as string);
                        return exe != null && File.Exists(exe);
                    }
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

        /// <summary>The exe path in a Run value: <c>"C:\…\wavecursor.exe" --signin</c>, quoted or not.</summary>
        internal static string ExeFromRunValue(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            value = value.Trim();
            if (value.StartsWith("\""))
            {
                int end = value.IndexOf('"', 1);
                return end > 1 ? value.Substring(1, end - 1) : null;
            }
            int space = value.IndexOf(' ');
            return space < 0 ? value : value.Substring(0, space);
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
