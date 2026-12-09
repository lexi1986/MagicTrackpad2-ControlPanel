using Microsoft.Win32;

namespace AmtPtpControlPanel.WinUI3
{
    /// <summary>
    /// Keeps one Control Panel per user session. With the window living in the
    /// notification area, starting the exe again (or the autostart plus a manual start)
    /// would otherwise add a second tray icon; instead the second process asks the first
    /// one to show its window and exits.
    /// </summary>
    public static class SingleInstance
    {
        private const string MutexName = @"Local\AmtPtpControlPanel.WinUI3.Instance";
        private const string ShowEventName = @"Local\AmtPtpControlPanel.WinUI3.Show";

        private static Mutex? _mutex;
        private static EventWaitHandle? _showEvent;
        private static RegisteredWaitHandle? _wait;

        private static readonly object _gate = new();
        private static Action? _showRequested;
        private static bool _showPending;

        /// <summary>
        /// Raised on a thread-pool thread when another start asks to show the window. A
        /// request that comes in before anyone listens (while this instance still starts)
        /// is kept and delivered to the first handler.
        /// </summary>
        public static event Action? ShowRequested
        {
            add
            {
                bool deliver;
                lock (_gate)
                {
                    _showRequested += value;
                    deliver = _showPending;
                    _showPending = false;
                }
                if (deliver)
                    value?.Invoke();
            }
            remove
            {
                lock (_gate)
                    _showRequested -= value;
            }
        }

        private static void OnShowSignal()
        {
            Action? handler;
            lock (_gate)
            {
                handler = _showRequested;
                if (handler == null)
                    _showPending = true;
            }
            handler?.Invoke();
        }

        /// <summary>
        /// Returns true if this is the first instance. Otherwise asks the running instance
        /// to show its window and returns false.
        /// </summary>
        public static bool TryStart()
        {
            try
            {
                _mutex = new Mutex(false, MutexName, out bool createdNew);
                if (!createdNew)
                {
                    _mutex.Dispose();
                    _mutex = null;
                    SignalRunningInstance();
                    return false;
                }
            }
            catch (UnauthorizedAccessException)
            {
                // The running instance is elevated; this one cannot reach it, but must not
                // add a second tray icon either.
                return false;
            }

            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            _wait = ThreadPool.RegisterWaitForSingleObject(_showEvent,
                (_, _) => OnShowSignal(), null, Timeout.Infinite, executeOnlyOnce: false);
            return true;
        }

        /// <summary>
        /// Gives up the instance, so a new process (the elevated restart) can take over.
        /// </summary>
        public static void Release()
        {
            _wait?.Unregister(null);
            _wait = null;
            _showEvent?.Dispose();
            _showEvent = null;
            _mutex?.Dispose();
            _mutex = null;
        }

        private static void SignalRunningInstance()
        {
            try
            {
                if (EventWaitHandle.TryOpenExisting(ShowEventName, out EventWaitHandle? showEvent))
                {
                    using (showEvent)
                        showEvent.Set();
                }
            }
            catch
            {
                // Showing the other window is a convenience only.
            }
        }
    }

    /// <summary>
    /// "Start with Windows": a value in the user's Run key (HKCU, no elevation needed)
    /// that starts the Control Panel hidden in the notification area.
    /// </summary>
    public static class Autostart
    {
        public const string TrayArgument = "--tray";

        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "AmtPtpControlPanel";

        public static bool StartedFromAutostart =>
            Environment.GetCommandLineArgs().Skip(1).Contains(TrayArgument, StringComparer.OrdinalIgnoreCase);

        public static bool IsEnabled
        {
            get
            {
                try
                {
                    using (RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath))
                        return key?.GetValue(ValueName) is string;
                }
                catch
                {
                    return false;
                }
            }
        }

        /// <summary>
        /// If the Run value points to an exe that no longer exists (the folder was moved),
        /// points it at this exe, so starting with Windows keeps working.
        /// </summary>
        public static void RepairPath()
        {
            try
            {
                string? command;
                using (RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath))
                    command = key?.GetValue(ValueName) as string;
                if (command == null)
                    return;

                // The value is "<exe>" --tray.
                int end = command.StartsWith('"') ? command.IndexOf('"', 1) : -1;
                string path = end > 1 ? command.Substring(1, end - 1) : command;
                if (!File.Exists(path))
                    SetEnabled(true);
            }
            catch
            {
                // Best effort only.
            }
        }

        /// <summary>Adds or removes the Run value. Returns false if that failed.</summary>
        public static bool SetEnabled(bool enabled)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath, true))
                {
                    if (enabled)
                    {
                        string? exe = Environment.ProcessPath;
                        if (exe == null)
                            return false;
                        key.SetValue(ValueName, $"\"{exe}\" {TrayArgument}", RegistryValueKind.String);
                    }
                    else
                    {
                        key.DeleteValue(ValueName, throwOnMissingValue: false);
                    }
                }
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
