using Microsoft.Win32;

namespace AmtPtpControlPanel.WinUI3
{
    public sealed class TrackpadSettings
    {
        // These defaults are only used when a value is missing from the registry, so they
        // must match the fallbacks in the drivers (PtpFilterReadSettings in
        // AmtPtpHidFilter/Driver.c and AmtPtpServiceTouchInputInterruptType5 in
        // AmtPtpDeviceUsbUm/InputInterrupt.c). Otherwise the UI shows settings that the
        // trackpad is not actually using.
        public int ButtonDisabled;
        public int FeedbackClick = 0x08081E;
        public int FeedbackRelease = 0x020218;
        public int StopPressure = -1;
        public int StopSize = -1;
        public int IgnoreButtonFinger;
        public int IgnoreNearFingers = 1;
        public int PalmRejection = 0;
        public int InvertMovement = 0;
        public int AllowNonAdminAccess = 0;

        /// <summary>
        /// Returns every setting as name/value pairs, in the order the drivers know them.
        /// Used to hand the settings to the elevated helper process on its command line.
        /// </summary>
        public IEnumerable<KeyValuePair<string, int>> GetValues()
        {
            yield return new("ButtonDisabled", ButtonDisabled);
            yield return new("FeedbackClick", FeedbackClick);
            yield return new("FeedbackRelease", FeedbackRelease);
            yield return new("StopPressure", StopPressure);
            yield return new("StopSize", StopSize);
            yield return new("IgnoreButtonFinger", IgnoreButtonFinger);
            yield return new("IgnoreNearFingers", IgnoreNearFingers);
            yield return new("PalmRejection", PalmRejection);
            yield return new("InvertMovement", InvertMovement);
            yield return new("AllowNonAdminAccess", AllowNonAdminAccess);
        }

        /// <summary>
        /// Sets one setting by name. Returns false for a name the drivers do not know, so
        /// the elevated helper never writes anything but the known values.
        /// </summary>
        public bool TrySetValue(string name, int value)
        {
            switch (name)
            {
                case "ButtonDisabled": ButtonDisabled = value; return true;
                case "FeedbackClick": FeedbackClick = value; return true;
                case "FeedbackRelease": FeedbackRelease = value; return true;
                case "StopPressure": StopPressure = value; return true;
                case "StopSize": StopSize = value; return true;
                case "IgnoreButtonFinger": IgnoreButtonFinger = value; return true;
                case "IgnoreNearFingers": IgnoreNearFingers = value; return true;
                case "PalmRejection": PalmRejection = value; return true;
                case "InvertMovement": InvertMovement = value; return true;
                case "AllowNonAdminAccess": AllowNonAdminAccess = value; return true;
                default: return false;
            }
        }
    }

    public static class SettingsService
    {
        private const string UmdfParametersPath =
            @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\WUDF\Services\AmtPtpDeviceUsbUm\Parameters";

        private const string FilterParametersPath =
            @"SYSTEM\CurrentControlSet\Services\AmtPtpHidFilter\Parameters";

        private const string WudfServicesBase =
            @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\WUDF\Services";

        private const string SystemServicesBase =
            @"SYSTEM\CurrentControlSet\Services";

        // Derived from TrackpadSettings.GetValues so the list cannot drift from it.
        private static readonly string[] ValueNames =
            new TrackpadSettings().GetValues().Select(v => v.Key).ToArray();

        public static TrackpadSettings Load()
        {
            TrackpadSettings s = new TrackpadSettings();

            try
            {
                // The USB driver's key is read first, as before. Installing or updating the
                // driver package recreates that key empty while the Bluetooth filter's key
                // survives, so a value missing from it is taken from the Bluetooth key.
                using (RegistryKey? usb = Registry.LocalMachine.OpenSubKey(UmdfParametersPath))
                using (RegistryKey? bt = Registry.LocalMachine.OpenSubKey(FilterParametersPath))
                {
                    int Get(string name, int fallback) => GetInt32(usb, name) ?? GetInt32(bt, name) ?? fallback;

                    s.ButtonDisabled = Get("ButtonDisabled", s.ButtonDisabled);
                    s.FeedbackClick = Get("FeedbackClick", s.FeedbackClick);
                    s.FeedbackRelease = Get("FeedbackRelease", s.FeedbackRelease);
                    s.StopPressure = Get("StopPressure", s.StopPressure);
                    s.StopSize = Get("StopSize", s.StopSize);
                    s.IgnoreButtonFinger = Get("IgnoreButtonFinger", s.IgnoreButtonFinger);
                    s.IgnoreNearFingers = Get("IgnoreNearFingers", s.IgnoreNearFingers);
                    s.PalmRejection = Get("PalmRejection", s.PalmRejection);
                    s.InvertMovement = Get("InvertMovement", s.InvertMovement);
                    s.AllowNonAdminAccess = Get("AllowNonAdminAccess", s.AllowNonAdminAccess);
                }
            }
            catch
            {
                // Fall back to defaults if the driver parameters cannot be read.
            }

            return s;
        }

        public static void Save(TrackpadSettings s)
        {
            Save(WudfServicesBase, "AmtPtpDeviceUsbUm", s);
            Save(SystemServicesBase, "AmtPtpHidFilter", s);
        }

        /// <summary>
        /// Copies every value that exists in only one of the two drivers' Parameters keys
        /// into the other one, so that USB and Bluetooth use the same settings again after
        /// a driver install has emptied the USB key. Values present in both keys are left
        /// alone. Returns true if anything was written, so the caller can ask the drivers
        /// to reload their settings.
        /// </summary>
        public static bool SyncMissingValues()
        {
            bool changed = false;

            try
            {
                using (RegistryKey? usb = OpenParametersForWriting(WudfServicesBase + @"\AmtPtpDeviceUsbUm"))
                using (RegistryKey? bt = OpenParametersForWriting(SystemServicesBase + @"\AmtPtpHidFilter"))
                {
                    // Nothing to sync unless both drivers are installed.
                    if (usb == null || bt == null)
                        return false;

                    foreach (string name in ValueNames)
                    {
                        int? usbValue = GetInt32(usb, name);
                        int? btValue = GetInt32(bt, name);

                        if (usbValue == null && btValue != null)
                        {
                            usb.SetValue(name, btValue.Value);
                            changed = true;
                        }
                        else if (btValue == null && usbValue != null)
                        {
                            bt.SetValue(name, usbValue.Value);
                            changed = true;
                        }
                    }
                }
            }
            catch
            {
                // Best effort: pressing Apply writes both keys anyway.
            }

            return changed;
        }

        /// <summary>
        /// Read-only check: true if both drivers are installed and their Parameters keys
        /// differ, a value missing in one of them or set to something else.
        /// Lets the Control Panel tell a non-elevated user to press Apply instead of
        /// asking for elevation at startup.
        /// </summary>
        public static bool NeedsSync()
        {
            try
            {
                using (RegistryKey? usbService = Registry.LocalMachine.OpenSubKey(WudfServicesBase + @"\AmtPtpDeviceUsbUm"))
                using (RegistryKey? btService = Registry.LocalMachine.OpenSubKey(SystemServicesBase + @"\AmtPtpHidFilter"))
                {
                    if (usbService == null || btService == null)
                        return false;

                    using (RegistryKey? usb = usbService.OpenSubKey("Parameters"))
                    using (RegistryKey? bt = btService.OpenSubKey("Parameters"))
                    {
                        // Missing in one key, or present in both with a different value: the
                        // window shows the USB values, so Apply would make them equal.
                        foreach (string name in ValueNames)
                        {
                            if (GetInt32(usb, name) != GetInt32(bt, name))
                                return true;
                        }
                    }
                }
            }
            catch
            {
            }

            return false;
        }

        private static RegistryKey? OpenParametersForWriting(string serviceKeyPath)
        {
            using (RegistryKey? service = Registry.LocalMachine.OpenSubKey(serviceKeyPath, true))
            {
                return service?.CreateSubKey("Parameters", true);
            }
        }

        private static int? GetInt32(RegistryKey? key, string name)
        {
            try
            {
                if (key?.GetValue(name) is int i)
                    return i;
            }
            catch
            {
            }

            return null;
        }

        private static void Save(string baseKeyPath, string serviceName, TrackpadSettings s)
        {
            using (RegistryKey? services = Registry.LocalMachine.OpenSubKey(baseKeyPath, true))
            {
                if (services == null)
                    throw new System.Exception($"Unable to open registry key '{baseKeyPath}' for writing.");

                using (RegistryKey device = services.CreateSubKey(serviceName, true))
                using (RegistryKey parameters = device.CreateSubKey("Parameters", true))
                {
                    foreach (KeyValuePair<string, int> value in s.GetValues())
                        parameters.SetValue(value.Key, value.Value);
                }
            }
        }
    }
}
