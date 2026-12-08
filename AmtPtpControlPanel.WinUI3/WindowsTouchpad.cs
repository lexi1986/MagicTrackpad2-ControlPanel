using System.Runtime.InteropServices;

namespace AmtPtpControlPanel.WinUI3
{
    /// <summary>
    /// The user's Precision Touchpad settings that Windows itself applies: tapping, secondary
    /// click, scrolling, zooming, pointer speed. Read and written with
    /// SystemParametersInfo(SPI_GET/SETTOUCHPADPARAMETERS), available from Windows 11 24H2.
    /// These need no elevation, take effect right away and apply to every Precision
    /// Touchpad on the PC (a laptop's built-in one too), as in Windows Settings.
    /// </summary>
    public sealed class TouchpadParameters
    {
        // System information (read only).
        public bool TouchpadPresent { get; init; }
        public bool ExternalMousePresent { get; init; }

        // User settings.
        public bool AllowActiveWhenMousePresent { get; set; }
        public bool TapEnabled { get; set; }
        public bool TapAndDragEnabled { get; set; }
        public bool TwoFingerTapEnabled { get; set; }
        public bool RightClickZoneEnabled { get; set; }
        public bool PanEnabled { get; set; }
        public bool ZoomEnabled { get; set; }

        /// <summary>
        /// Windows' "reversed" flag. Not reversed is the macOS natural scrolling: the content
        /// follows your fingers.
        /// </summary>
        public bool ScrollDirectionReversed { get; set; }

        /// <summary>0 = most sensitive (no suppression after typing) ... 4 = least sensitive.</summary>
        public int SensitivityLevel { get; set; }

        /// <summary>1-20.</summary>
        public int CursorSpeed { get; set; }

        internal byte[] Raw { get; init; } = Array.Empty<byte>();
    }

    public static class WindowsTouchpad
    {
        private const uint SPI_GETTOUCHPADPARAMETERS = 0x00AE;
        private const uint SPI_SETTOUCHPADPARAMETERS = 0x00AF;
        private const uint SPIF_UPDATEINIFILE = 0x01;
        private const uint SPIF_SENDCHANGE = 0x02;
        private const uint TOUCHPAD_PARAMETERS_VERSION_1 = 1;

        // TOUCHPAD_PARAMETERS_V1: 3 UINTs, 2 bit-field DWORDs, 6 UINTs.
        private const int StructSize = 44;
        private const int StatusOffset = 12;
        private const int SettingsOffset = 16;
        private const int SensitivityOffset = 20;
        private const int CursorSpeedOffset = 24;

        // Bits in the status DWORD.
        private const int BitTouchpadPresent = 0;
        private const int BitExternalMouse = 2;

        // Bits in the settings DWORD, in the order of the struct.
        private const int BitAllowActiveWithMouse = 0;
        private const int BitTap = 2;
        private const int BitTapAndDrag = 3;
        private const int BitTwoFingerTap = 4;
        private const int BitRightClickZone = 5;
        private const int BitPan = 7;
        private const int BitZoom = 8;
        private const int BitScrollReversed = 9;

        /// <summary>Returns the current settings, or null before Windows 11 24H2.</summary>
        public static TouchpadParameters? Read()
        {
            byte[]? raw = ReadRaw();
            if (raw == null)
                return null;

            uint status = BitConverter.ToUInt32(raw, StatusOffset);
            uint settings = BitConverter.ToUInt32(raw, SettingsOffset);

            return new TouchpadParameters
            {
                Raw = raw,
                TouchpadPresent = Bit(status, BitTouchpadPresent),
                ExternalMousePresent = Bit(status, BitExternalMouse),
                AllowActiveWhenMousePresent = Bit(settings, BitAllowActiveWithMouse),
                TapEnabled = Bit(settings, BitTap),
                TapAndDragEnabled = Bit(settings, BitTapAndDrag),
                TwoFingerTapEnabled = Bit(settings, BitTwoFingerTap),
                RightClickZoneEnabled = Bit(settings, BitRightClickZone),
                PanEnabled = Bit(settings, BitPan),
                ZoomEnabled = Bit(settings, BitZoom),
                ScrollDirectionReversed = Bit(settings, BitScrollReversed),
                SensitivityLevel = (int)BitConverter.ToUInt32(raw, SensitivityOffset),
                CursorSpeed = (int)BitConverter.ToUInt32(raw, CursorSpeedOffset),
            };
        }

        /// <summary>
        /// Reads the current settings, lets <paramref name="change"/> modify them and writes
        /// them back, so a setting changed elsewhere in the meantime is not overwritten.
        /// Returns the settings as written, or null if that failed.
        /// </summary>
        public static TouchpadParameters? Update(Action<TouchpadParameters> change)
        {
            TouchpadParameters? current = Read();
            if (current == null)
                return null;

            change(current);

            byte[] raw = (byte[])current.Raw.Clone();
            uint settings = BitConverter.ToUInt32(raw, SettingsOffset);
            settings = SetBit(settings, BitAllowActiveWithMouse, current.AllowActiveWhenMousePresent);
            settings = SetBit(settings, BitTap, current.TapEnabled);
            settings = SetBit(settings, BitTapAndDrag, current.TapAndDragEnabled);
            settings = SetBit(settings, BitTwoFingerTap, current.TwoFingerTapEnabled);
            settings = SetBit(settings, BitRightClickZone, current.RightClickZoneEnabled);
            settings = SetBit(settings, BitPan, current.PanEnabled);
            settings = SetBit(settings, BitZoom, current.ZoomEnabled);
            settings = SetBit(settings, BitScrollReversed, current.ScrollDirectionReversed);
            BitConverter.GetBytes(settings).CopyTo(raw, SettingsOffset);
            BitConverter.GetBytes((uint)Math.Clamp(current.SensitivityLevel, 0, 4)).CopyTo(raw, SensitivityOffset);
            BitConverter.GetBytes((uint)Math.Clamp(current.CursorSpeed, 1, 20)).CopyTo(raw, CursorSpeedOffset);

            if (!SystemParametersInfo(SPI_SETTOUCHPADPARAMETERS, StructSize, raw, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE))
                return null;

            return Read();
        }

        private static byte[]? ReadRaw()
        {
            try
            {
                byte[] raw = new byte[StructSize];
                BitConverter.GetBytes(TOUCHPAD_PARAMETERS_VERSION_1).CopyTo(raw, 0);
                return SystemParametersInfo(SPI_GETTOUCHPADPARAMETERS, StructSize, raw, 0) ? raw : null;
            }
            catch
            {
                return null;
            }
        }

        private static bool Bit(uint value, int bit) => (value & (1u << bit)) != 0;

        private static uint SetBit(uint value, int bit, bool on) =>
            on ? value | (1u << bit) : value & ~(1u << bit);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SystemParametersInfo(uint action, uint uiParam, byte[] pvParam, uint winIni);
    }
}
