using System.Runtime.InteropServices;

namespace AmtPtpControlPanel.WinUI3
{
    public enum TrackpadConnection
    {
        None,
        Usb,
        Bluetooth,
    }

    public sealed class TrackpadStatus
    {
        public TrackpadConnection Connection { get; init; }

        /// <summary>True if one of the drivers' control interfaces answers.</summary>
        public bool DriverActive { get; init; }

        /// <summary>Battery level 0-100, or null if it could not be read.</summary>
        public uint? Battery { get; init; }

        /// <summary>"Bluetooth", "USB" or "Windows": where the battery level came from.</summary>
        public string? BatterySource { get; init; }

        /// <summary>True if the Bluetooth driver is there but its control device needs elevation.</summary>
        public bool BluetoothNeedsAdmin { get; init; }

        /// <summary>The USB driver runs, but only lets administrators read the battery.</summary>
        public bool UsbNeedsAdmin { get; init; }

        public DateTime Time { get; init; }
    }

    /// <summary>
    /// Reads whether a Magic Trackpad 2 is connected, whether the driver is active, and the
    /// battery level, all without elevation where Windows allows it. Blocking (named pipe,
    /// DeviceIoControl, configuration manager): call <see cref="GetAsync"/>.
    /// </summary>
    public static class DeviceStatus
    {
        // Hardware IDs from AmtPtpDevice.inf: the 2015 model (0265) and the USB-C model (0324).
        private static readonly string[] UsbIds = { @"USB\VID_05AC&PID_0265", @"USB\VID_05AC&PID_0324" };
        private static readonly string[] BluetoothIds = { "_VID&0001004C_PID&0265", "_VID&0001004C_PID&0324" };

        public static Task<TrackpadStatus> GetAsync() => Task.Run(Get);

        private static TrackpadStatus Get()
        {
            List<string> present = GetPresentDeviceIds();

            bool usb = present.Any(id => UsbIds.Any(u => id.StartsWith(u, StringComparison.OrdinalIgnoreCase)));
            List<string> bluetoothNodes = present
                .Where(id => BluetoothIds.Any(b => id.Contains(b, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            // The BTHENUM nodes stay present as long as the trackpad is paired, also when it
            // is switched off; the HID nodes only exist while it is connected.
            bool bluetooth = bluetoothNodes.Any(id => id.StartsWith(@"HID\", StringComparison.OrdinalIgnoreCase));

            TrackpadConnection connection =
                usb ? TrackpadConnection.Usb :
                bluetooth ? TrackpadConnection.Bluetooth :
                TrackpadConnection.None;

            uint? battery = null;
            string? source = null;
            bool btNeedsAdmin = false;
            bool btDriver = false;

            // 1. Bluetooth driver: needs elevation unless "driver access without
            //    administrator rights" is on.
            if (BtDevice.SendIoctl(BtDevice.IOCTL_GET_BATTERY, out uint btLevel) && btLevel <= 100)
            {
                battery = btLevel;
                source = "Bluetooth";
                btDriver = true;
            }
            else if (BtDevice.LastOpenError == 0)
            {
                // The control device opened, so the driver runs; it just has no battery
                // level yet (right after connecting).
                btDriver = true;
            }
            else if (BtDevice.LastOpenError == BtDevice.ERROR_ACCESS_DENIED)
            {
                btNeedsAdmin = true;
                btDriver = true;
            }

            // 2. USB driver, through its named pipe (no elevation needed).
            bool usbDriver = false;
            bool usbNeedsAdmin = false;
            if (usb && UsbDevice.GetBattery(out uint usbLevel))
            {
                usbDriver = true;
                if (battery == null && usbLevel <= 100)
                {
                    battery = usbLevel;
                    source = "USB";
                }
            }
            else if (usb && UsbDevice.LastAccessDenied)
            {
                // Only the driver creates this pipe, so it is running.
                usbDriver = true;
                usbNeedsAdmin = true;
            }
            else if (usb && UsbDevice.LastResponded)
            {
                // The driver answered, but could not read the battery this time.
                usbDriver = true;
            }

            // 3. The level Windows itself keeps for Bluetooth devices (Settings > Bluetooth
            //    & devices). Best effort: not every device or driver fills it in.
            if (battery == null && bluetooth)
            {
                uint? windowsLevel = GetWindowsBluetoothBattery(bluetoothNodes);
                if (windowsLevel != null)
                {
                    battery = windowsLevel;
                    source = "Windows";
                }
            }

            return new TrackpadStatus
            {
                Connection = connection,
                DriverActive = connection == TrackpadConnection.Usb ? usbDriver : btDriver,
                Battery = connection == TrackpadConnection.None ? null : battery,
                BatterySource = connection == TrackpadConnection.None ? null : source,
                BluetoothNeedsAdmin = btNeedsAdmin && battery == null,
                UsbNeedsAdmin = usbNeedsAdmin && battery == null,
                Time = DateTime.Now,
            };
        }

        private static List<string> GetPresentDeviceIds()
        {
            List<string> result = new List<string>();
            try
            {
                // The list can grow between the two calls while devices come and go
                // (a Bluetooth connect adds several at once): then ask again.
                for (int attempt = 0; attempt < 5; attempt++)
                {
                    if (CM_Get_Device_ID_List_Size(out uint size, null, CM_GETIDLIST_FILTER_PRESENT) != CR_SUCCESS || size == 0)
                        return result;

                    char[] buffer = new char[size];
                    uint cr = CM_Get_Device_ID_List(null, buffer, size, CM_GETIDLIST_FILTER_PRESENT);
                    if (cr == CR_BUFFER_SMALL)
                        continue;
                    if (cr != CR_SUCCESS)
                        return result;

                    // A list of NUL-terminated strings, ended by an empty one.
                    result.AddRange(new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries));
                    break;
                }
            }
            catch
            {
            }
            return result;
        }

        private static uint? GetWindowsBluetoothBattery(IEnumerable<string> deviceIds)
        {
            foreach (string id in deviceIds)
            {
                if (CM_Locate_DevNode(out uint devInst, id, 0) != CR_SUCCESS)
                    continue;

                // The level may sit on the HID node or on one of its Bluetooth parents.
                for (int depth = 0; depth < 3; depth++)
                {
                    uint? level = ReadBatteryProperty(devInst);
                    if (level != null)
                        return level;

                    if (CM_Get_Parent(out uint parent, devInst, 0) != CR_SUCCESS)
                        break;
                    devInst = parent;
                }
            }
            return null;
        }

        private static uint? ReadBatteryProperty(uint devInst)
        {
            DEVPROPKEY key = BatteryKey;
            byte[] buffer = new byte[4];
            uint size = (uint)buffer.Length;
            if (CM_Get_DevNode_Property(devInst, ref key, out uint type, buffer, ref size, 0) != CR_SUCCESS)
                return null;

            if (type == DEVPROP_TYPE_BYTE && size >= 1 && buffer[0] <= 100)
                return buffer[0];
            return null;
        }

        // Battery level Windows shows for Bluetooth devices.
        private static readonly DEVPROPKEY BatteryKey = new DEVPROPKEY
        {
            fmtid = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"),
            pid = 2,
        };

        private const uint CR_SUCCESS = 0;
        private const uint CR_BUFFER_SMALL = 0x1A;
        private const uint CM_GETIDLIST_FILTER_PRESENT = 0x00000100;
        private const uint DEVPROP_TYPE_BYTE = 0x00000003;

        [StructLayout(LayoutKind.Sequential)]
        private struct DEVPROPKEY
        {
            public Guid fmtid;
            public uint pid;
        }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern uint CM_Get_Device_ID_List_Size(out uint size, string? filter, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern uint CM_Get_Device_ID_List(string? filter, char[] buffer, uint bufferLength, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern uint CM_Locate_DevNode(out uint devInst, string deviceId, uint flags);

        [DllImport("cfgmgr32.dll")]
        private static extern uint CM_Get_Parent(out uint parent, uint devInst, uint flags);

        [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_PropertyW")]
        private static extern uint CM_Get_DevNode_Property(uint devInst, ref DEVPROPKEY key, out uint type,
            byte[] buffer, ref uint size, uint flags);
    }
}
