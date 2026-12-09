using System.Runtime.InteropServices;

namespace AmtPtpControlPanel.WinUI3
{
    /// <summary>
    /// Notification area ("system tray") icon for the Control Panel window, built on
    /// Shell_NotifyIcon. WinUI 3 has no tray support of its own, so the icon's callback
    /// messages are received by subclassing the main window's HWND, which keeps
    /// existing while the window is hidden.
    /// Left click (or Enter/Space on the icon) raises <see cref="OpenRequested"/>;
    /// right click shows a menu with Open and Exit.
    /// </summary>
    /// <summary>A check item in the tray menu.</summary>
    public sealed record TrayToggle(string Text, bool IsChecked, bool IsEnabled, Action Toggle);

    public sealed class TrayIcon : IDisposable
    {
        public event Action? OpenRequested;
        public event Action? ExitRequested;

        /// <summary>
        /// Raised when Windows reports that devices were added or removed
        /// (WM_DEVICECHANGE, also while the window is hidden).
        /// </summary>
        public event Action? DevicesChanged;

        private const uint IconId = 1;
        private const uint WM_APP_TRAY = 0x8000 + 1; // WM_APP + 1
        private const uint WM_CONTEXTMENU = 0x007B;
        private const uint WM_LBUTTONUP = 0x0202;
        private const uint NIN_SELECT = 0x0400;     // WM_USER
        private const uint NIN_KEYSELECT = 0x0401;  // WM_USER + 1

        private const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
        private const uint NIF_MESSAGE = 0x1, NIF_ICON = 0x2, NIF_TIP = 0x4, NIF_SHOWTIP = 0x80;
        private const uint NOTIFYICON_VERSION_4 = 4;

        private const uint MF_STRING = 0x0, MF_SEPARATOR = 0x800, MF_DEFAULT = 0x1000;
        private const uint TPM_RIGHTBUTTON = 0x2, TPM_RETURNCMD = 0x100, TPM_NONOTIFY = 0x80;
        private const uint MenuOpen = 1, MenuExit = 2;

        private const uint IMAGE_ICON = 1, LR_LOADFROMFILE = 0x10;
        private const int SM_CXSMICON = 49, SM_CYSMICON = 50;

        private readonly IntPtr _hwnd;
        private readonly IntPtr _hIcon;
        private readonly uint _taskbarCreatedMessage;
        // Kept in a field so the delegate is not collected while Windows still calls it.
        private readonly SubclassProc _subclassProc;
        private readonly UIntPtr _subclassId = (UIntPtr)0x41505450; // "APTP"
        private string _tooltip;
        private bool _added;
        private bool _disposed;
        private int _addRetries;

        // Right after sign-in the shell can refuse the icon without sending TaskbarCreated
        // later, so a failed add is retried for a minute.
        private const uint WM_TIMER = 0x0113;
        private static readonly UIntPtr RetryTimerId = (UIntPtr)0x41505451;
        private const int MaxAddRetries = 30;

        /// <summary>True while the icon is in the notification area.</summary>
        public bool IsAdded => _added;

        public string OpenText { get; set; } = "Open";
        public string ExitText { get; set; } = "Exit";

        /// <summary>Shown greyed out at the top of the menu, for example "Connected via Bluetooth - 78%".</summary>
        public string? StatusText { get; set; }

        /// <summary>Quick settings shown as check items in the menu, like a macOS menu bar extra.</summary>
        public IReadOnlyList<TrayToggle> Toggles { get; set; } = Array.Empty<TrayToggle>();

        /// <summary>Raised when a system setting changed (WM_SETTINGCHANGE), for example in Windows Settings.</summary>
        public event Action? SettingsChanged;

        private const uint WM_DEVICECHANGE = 0x0219;
        private const uint WM_SETTINGCHANGE = 0x001A;
        private const uint MF_GRAYED = 0x1;
        private const uint MF_CHECKED = 0x8;
        private const uint MenuToggleBase = 100;

        public TrayIcon(IntPtr hwnd, string iconPath, string tooltip)
        {
            _hwnd = hwnd;
            _tooltip = tooltip;
            _hIcon = LoadImage(IntPtr.Zero, iconPath, IMAGE_ICON,
                GetSystemMetrics(SM_CXSMICON), GetSystemMetrics(SM_CYSMICON), LR_LOADFROMFILE);

            // Explorer broadcasts this after it restarts; every tray icon must be added again.
            _taskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");

            _subclassProc = WndProc;
            SetWindowSubclass(_hwnd, _subclassProc, _subclassId, UIntPtr.Zero);

            Add();
        }

        public string Tooltip
        {
            get => _tooltip;
            set
            {
                _tooltip = value;
                if (_added)
                {
                    NOTIFYICONDATA data = CreateData(NIF_TIP | NIF_SHOWTIP);
                    Shell_NotifyIcon(NIM_MODIFY, ref data);
                }
            }
        }

        private void Add()
        {
            NOTIFYICONDATA data = CreateData(NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP);
            _added = Shell_NotifyIcon(NIM_ADD, ref data);
            if (_added)
            {
                data.uVersion = NOTIFYICON_VERSION_4;
                Shell_NotifyIcon(NIM_SETVERSION, ref data);
                KillTimer(_hwnd, RetryTimerId);
            }
            else if (!_disposed && _addRetries < MaxAddRetries)
            {
                SetTimer(_hwnd, RetryTimerId, 2000, IntPtr.Zero);
            }
        }

        private NOTIFYICONDATA CreateData(uint flags)
        {
            string tip = _tooltip.Length > 127 ? _tooltip.Substring(0, 127) : _tooltip;
            return new NOTIFYICONDATA
            {
                cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
                hWnd = _hwnd,
                uID = IconId,
                uFlags = flags,
                uCallbackMessage = WM_APP_TRAY,
                hIcon = _hIcon,
                szTip = tip,
                szInfo = string.Empty,
                szInfoTitle = string.Empty,
            };
        }

        private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr refData)
        {
            if (msg == WM_APP_TRAY)
            {
                // NOTIFYICON_VERSION_4: the event is in the low word of lParam.
                uint trayEvent = (uint)((long)lParam & 0xFFFF);
                switch (trayEvent)
                {
                    // With NOTIFYICON_VERSION_4 a left click also sends WM_LBUTTONUP;
                    // NIN_SELECT alone, or the window would be opened twice.
                    case NIN_SELECT:
                    case NIN_KEYSELECT:
                        OpenRequested?.Invoke();
                        break;
                    case WM_CONTEXTMENU:
                        ShowMenu();
                        break;
                }
                return IntPtr.Zero;
            }

            if (msg == _taskbarCreatedMessage && _taskbarCreatedMessage != 0)
                Add();

            if (msg == WM_TIMER && (ulong)(long)wParam == (ulong)RetryTimerId)
            {
                KillTimer(_hwnd, RetryTimerId);
                if (!_added && !_disposed)
                {
                    _addRetries++;
                    Add();
                }
                return IntPtr.Zero;
            }

            if (msg == WM_DEVICECHANGE)
                DevicesChanged?.Invoke();

            if (msg == WM_SETTINGCHANGE)
                SettingsChanged?.Invoke();

            return DefSubclassProc(hWnd, msg, wParam, lParam);
        }

        private void ShowMenu()
        {
            IntPtr menu = CreatePopupMenu();
            if (menu == IntPtr.Zero)
                return;

            try
            {
                if (!string.IsNullOrEmpty(StatusText))
                {
                    AppendMenu(menu, MF_STRING | MF_GRAYED, UIntPtr.Zero, StatusText);
                    AppendMenu(menu, MF_SEPARATOR, UIntPtr.Zero, null);
                }
                IReadOnlyList<TrayToggle> toggles = Toggles;
                if (toggles.Count > 0)
                {
                    for (int i = 0; i < toggles.Count; i++)
                    {
                        uint flags = MF_STRING | (toggles[i].IsChecked ? MF_CHECKED : 0) | (toggles[i].IsEnabled ? 0 : MF_GRAYED);
                        AppendMenu(menu, flags, (UIntPtr)(MenuToggleBase + (uint)i), toggles[i].Text);
                    }
                    AppendMenu(menu, MF_SEPARATOR, UIntPtr.Zero, null);
                }
                AppendMenu(menu, MF_STRING | MF_DEFAULT, (UIntPtr)MenuOpen, OpenText);
                AppendMenu(menu, MF_SEPARATOR, UIntPtr.Zero, null);
                AppendMenu(menu, MF_STRING, (UIntPtr)MenuExit, ExitText);

                GetCursorPos(out POINT pt);
                // Without this the menu does not close when you click elsewhere.
                SetForegroundWindow(_hwnd);
                uint command = TrackPopupMenuEx(menu, TPM_RIGHTBUTTON | TPM_RETURNCMD | TPM_NONOTIFY,
                    pt.X, pt.Y, _hwnd, IntPtr.Zero);

                if (command == MenuOpen)
                    OpenRequested?.Invoke();
                else if (command == MenuExit)
                    ExitRequested?.Invoke();
                else if (command >= MenuToggleBase && command - MenuToggleBase < toggles.Count)
                    toggles[(int)(command - MenuToggleBase)].Toggle();
            }
            finally
            {
                DestroyMenu(menu);
            }
        }

        /// <summary>
        /// Shows a notification from the tray icon (a toast on Windows 10/11). Respects
        /// Focus/quiet hours, so it does not pop up during a presentation.
        /// </summary>
        public void ShowNotification(string title, string text)
        {
            if (!_added)
                return;

            NOTIFYICONDATA data = CreateData(NIF_INFO);
            data.szInfoTitle = title.Length > 63 ? title.Substring(0, 63) : title;
            data.szInfo = text.Length > 255 ? text.Substring(0, 255) : text;
            data.dwInfoFlags = NIIF_WARNING | NIIF_RESPECT_QUIET_TIME;
            Shell_NotifyIcon(NIM_MODIFY, ref data);
        }

        private const uint NIF_INFO = 0x10;
        private const uint NIIF_WARNING = 0x2, NIIF_RESPECT_QUIET_TIME = 0x80;

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            KillTimer(_hwnd, RetryTimerId);

            if (_added)
            {
                NOTIFYICONDATA data = CreateData(0);
                Shell_NotifyIcon(NIM_DELETE, ref data);
                _added = false;
            }

            RemoveWindowSubclass(_hwnd, _subclassProc, _subclassId);

            if (_hIcon != IntPtr.Zero)
                DestroyIcon(_hIcon);
        }

        /// <summary>Brings a window of this process to the foreground after it is shown.</summary>
        public static void BringToFront(IntPtr hwnd) => SetForegroundWindow(hwnd);

        private delegate IntPtr SubclassProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr refData);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct NOTIFYICONDATA
        {
            public uint cbSize;
            public IntPtr hWnd;
            public uint uID;
            public uint uFlags;
            public uint uCallbackMessage;
            public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
            public uint dwState;
            public uint dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
            public uint uVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
            public uint dwInfoFlags;
            public Guid guidItem;
            public IntPtr hBalloonIcon;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern bool Shell_NotifyIcon(uint message, ref NOTIFYICONDATA data);

        [DllImport("user32.dll")]
        private static extern UIntPtr SetTimer(IntPtr hwnd, UIntPtr id, uint elapse, IntPtr timerProc);

        [DllImport("user32.dll")]
        private static extern bool KillTimer(IntPtr hwnd, UIntPtr id);

        [DllImport("comctl32.dll")]
        private static extern bool SetWindowSubclass(IntPtr hWnd, SubclassProc proc, UIntPtr id, UIntPtr refData);

        [DllImport("comctl32.dll")]
        private static extern bool RemoveWindowSubclass(IntPtr hWnd, SubclassProc proc, UIntPtr id);

        [DllImport("comctl32.dll")]
        private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint RegisterWindowMessage(string message);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadImage(IntPtr hInst, string name, uint type, int cx, int cy, uint load);

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);

        [DllImport("user32.dll")]
        private static extern IntPtr CreatePopupMenu();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool AppendMenu(IntPtr menu, uint flags, UIntPtr id, string? text);

        [DllImport("user32.dll")]
        private static extern bool DestroyMenu(IntPtr menu);

        [DllImport("user32.dll")]
        private static extern uint TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr hwnd, IntPtr tpm);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT point);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);
    }
}
