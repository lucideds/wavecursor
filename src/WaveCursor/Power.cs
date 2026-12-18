using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WaveCursor
{
    /// <summary>Reports Windows battery saver / energy saver so the trail can pause while it's on.</summary>
    internal sealed class PowerSaver : NativeWindow, IDisposable
    {
        const int WM_POWERBROADCAST = 0x0218, PBT_POWERSETTINGCHANGE = 0x8013;
        static readonly Guid PowerSavingStatus = new Guid("e00958c0-c213-4ace-ac77-fecced2eeea5");
        static readonly Guid EnergySaverStatus = new Guid("550e8400-e29b-41d4-a716-446655440000");

        [DllImport("user32.dll")] static extern IntPtr RegisterPowerSettingNotification(IntPtr recipient, ref Guid setting, int flags);
        [DllImport("user32.dll")] static extern bool UnregisterPowerSettingNotification(IntPtr handle);

        [StructLayout(LayoutKind.Sequential)]
        struct PowerBroadcastSetting { public Guid PowerSetting; public int DataLength; public int Data; }

        readonly IntPtr[] registrations = new IntPtr[2];
        bool savingOn, energyOn;

        public event EventHandler Changed;
        public bool On { get { return savingOn || energyOn; } }

        public PowerSaver()
        {
            CreateHandle(new CreateParams { Caption = "wavecursor-power" }); // top-level hidden window: gets broadcasts
            Guid a = PowerSavingStatus, b = EnergySaverStatus;
            registrations[0] = RegisterPowerSettingNotification(Handle, ref a, 0);
            registrations[1] = RegisterPowerSettingNotification(Handle, ref b, 0); // Windows 11 24H2+, else 0
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_POWERBROADCAST && (int)m.WParam == PBT_POWERSETTINGCHANGE && m.LParam != IntPtr.Zero)
            {
                var setting = (PowerBroadcastSetting)Marshal.PtrToStructure(m.LParam, typeof(PowerBroadcastSetting));
                bool before = On;
                // Registration sends the current value straight away.
                if (setting.PowerSetting == PowerSavingStatus) savingOn = setting.Data != 0;
                else if (setting.PowerSetting == EnergySaverStatus) energyOn = setting.Data != 0;
                if (before != On && Changed != null) Changed(this, EventArgs.Empty);
                m.Result = (IntPtr)1;
                return;
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            foreach (IntPtr r in registrations) if (r != IntPtr.Zero) UnregisterPowerSettingNotification(r);
            if (Handle != IntPtr.Zero) DestroyHandle();
        }
    }
}
