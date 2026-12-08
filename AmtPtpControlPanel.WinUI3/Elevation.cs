using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Security.Principal;

namespace AmtPtpControlPanel.WinUI3
{
    public enum ElevatedApplyResult
    {
        Ok,
        Cancelled,
        Failed,
    }

    /// <summary>
    /// The Control Panel runs without administrator rights (asInvoker). Reading the
    /// settings, the live view and the USB battery level work as a normal user; only
    /// writing the drivers' Parameters keys in HKLM and reloading the Bluetooth driver
    /// need elevation. For those, the same exe is started elevated with
    /// <see cref="ApplyArgument"/>: it writes the settings, asks both drivers to reload
    /// them and exits without showing a window.
    /// </summary>
    public static class Elevation
    {
        public const string ApplyArgument = "--apply-settings";

        private const int ExitOk = 0;
        private const int ExitSaveFailed = 1;
        private const int ExitBadArguments = 2;

        private const int ERROR_CANCELLED = 1223;

        private static readonly Lazy<bool> _isElevated = new Lazy<bool>(() =>
        {
            try
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                    return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        });

        public static bool IsElevated => _isElevated.Value;

        /// <summary>
        /// Called at startup. If the process was started as the elevated helper, applies
        /// the settings from the command line, then exits the process with an exit code
        /// for the caller. Otherwise returns and the normal UI starts.
        /// </summary>
        public static void RunHelperIfRequested()
        {
            string[] args = Environment.GetCommandLineArgs();
            if (args.Length < 2 || args[1] != ApplyArgument)
                return;

            Environment.Exit(RunHelper(args.Skip(2)));
        }

        private static int RunHelper(IEnumerable<string> args)
        {
            TrackpadSettings settings = new TrackpadSettings();

            foreach (string arg in args)
            {
                int separator = arg.IndexOf('=');
                if (separator <= 0)
                    return ExitBadArguments;

                string name = arg.Substring(0, separator);
                if (!int.TryParse(arg.Substring(separator + 1), NumberStyles.AllowLeadingSign,
                        CultureInfo.InvariantCulture, out int value))
                    return ExitBadArguments;

                if (!settings.TrySetValue(name, value))
                    return ExitBadArguments;
            }

            try
            {
                SettingsService.Save(settings);
            }
            catch
            {
                return ExitSaveFailed;
            }

            UsbDevice.ReloadSettings();
            BtDevice.SendIoctl(BtDevice.IOCTL_RELOAD_SETTINGS);
            return ExitOk;
        }

        /// <summary>
        /// Starts this exe elevated as the helper and waits for it. Windows shows the UAC
        /// prompt; if the user declines, returns <see cref="ElevatedApplyResult.Cancelled"/>.
        /// </summary>
        public static Task<ElevatedApplyResult> ApplySettingsElevatedAsync(TrackpadSettings settings)
        {
            return Task.Run(() =>
            {
                string? exe = Environment.ProcessPath;
                if (exe == null)
                    return ElevatedApplyResult.Failed;

                ProcessStartInfo info = new ProcessStartInfo(exe)
                {
                    UseShellExecute = true,
                    Verb = "runas",
                };
                info.ArgumentList.Add(ApplyArgument);
                foreach (KeyValuePair<string, int> value in settings.GetValues())
                    info.ArgumentList.Add(string.Create(CultureInfo.InvariantCulture, $"{value.Key}={value.Value}"));

                try
                {
                    using (Process? process = Process.Start(info))
                    {
                        if (process == null)
                            return ElevatedApplyResult.Failed;

                        process.WaitForExit();
                        return process.ExitCode == ExitOk ? ElevatedApplyResult.Ok : ElevatedApplyResult.Failed;
                    }
                }
                catch (Win32Exception ex) when (ex.NativeErrorCode == ERROR_CANCELLED)
                {
                    return ElevatedApplyResult.Cancelled;
                }
                catch
                {
                    return ElevatedApplyResult.Failed;
                }
            });
        }

        /// <summary>
        /// Starts a new elevated instance of the Control Panel and returns true if it
        /// started, so the caller can close this one.
        /// </summary>
        public static bool RestartElevated()
        {
            string? exe = Environment.ProcessPath;
            if (exe == null)
                return false;

            try
            {
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas" })?.Dispose();
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
