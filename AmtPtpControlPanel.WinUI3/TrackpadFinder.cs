using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace AmtPtpControlPanel.WinUI3
{
    /// <summary>
    /// Looks for a Magic Trackpad that is switched on but not paired yet, so the app can
    /// offer to pair it, like Swift Pair does for Surface accessories. The trackpad does
    /// not advertise Swift Pair, so this searches for unpaired Bluetooth devices itself.
    ///
    /// Searching keeps the Bluetooth radio busy (audio over Bluetooth may stutter), so it
    /// runs in short rounds with pauses, and only while no Magic Trackpad is paired.
    /// </summary>
    public sealed class TrackpadFinder : IDisposable
    {
        private static readonly TimeSpan ScanTime = TimeSpan.FromSeconds(15);
        private static readonly TimeSpan PauseTime = TimeSpan.FromSeconds(15);

        private readonly DispatcherQueue _dispatcher;
        private readonly DispatcherQueueTimer _cycle;
        private readonly Dictionary<string, DeviceInformation> _seen = new();
        private DeviceWatcher? _watcher;
        private bool _enabled;
        private bool _scanning;

        /// <summary>Raised on the UI thread when an unpaired Magic Trackpad shows up.</summary>
        public event Action<string, string>? Found;

        /// <summary>Optional file that lists every device found (diagnostics, --scan-log).</summary>
        public string? LogPath { get; set; }

        public bool IsRunning => _enabled;

        public TrackpadFinder(DispatcherQueue dispatcher)
        {
            _dispatcher = dispatcher;
            _cycle = dispatcher.CreateTimer();
            _cycle.IsRepeating = false;
            _cycle.Tick += (s, e) =>
            {
                if (!_enabled)
                    return;
                if (_scanning)
                {
                    StopScan();
                    _cycle.Interval = PauseTime;
                    _cycle.Start();
                }
                else
                {
                    StartScan();
                }
            };
        }

        public void Start()
        {
            if (_enabled)
                return;
            _enabled = true;
            Log("start");
            StartScan();
        }

        public void Stop()
        {
            if (!_enabled)
                return;
            _enabled = false;
            _cycle.Stop();
            StopScan();
            Log("stop");
        }

        public void Dispose() => Stop();

        private void StartScan()
        {
            _seen.Clear();
            try
            {
                _watcher = DeviceInformation.CreateWatcher(
                    BluetoothDevice.GetDeviceSelectorFromPairingState(false),
                    new[] { "System.Devices.Aep.DeviceAddress", "System.Devices.Aep.IsPaired" },
                    DeviceInformationKind.AssociationEndpoint);
                _watcher.Added += Watcher_Added;
                _watcher.Updated += Watcher_Updated;
                _watcher.Start();
                _scanning = true;
            }
            catch (Exception ex)
            {
                // Bluetooth off or not present: try again next round.
                Log("scan failed: " + ex.Message);
                _watcher = null;
                _scanning = false;
            }

            _cycle.Interval = _scanning ? ScanTime : PauseTime;
            _cycle.Start();
        }

        private void StopScan()
        {
            DeviceWatcher? watcher = _watcher;
            _watcher = null;
            _scanning = false;
            if (watcher == null)
                return;

            watcher.Added -= Watcher_Added;
            watcher.Updated -= Watcher_Updated;
            try
            {
                if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
                    watcher.Stop();
            }
            catch
            {
            }
        }

        private void Watcher_Added(DeviceWatcher sender, DeviceInformation info)
        {
            _dispatcher.TryEnqueue(() =>
            {
                if (!ReferenceEquals(sender, _watcher))
                    return;
                _seen[info.Id] = info;
                Log($"added {info.Name} ({info.Id})");
                Check(info);
            });
        }

        private void Watcher_Updated(DeviceWatcher sender, DeviceInformationUpdate update)
        {
            _dispatcher.TryEnqueue(() =>
            {
                if (!ReferenceEquals(sender, _watcher) || !_seen.TryGetValue(update.Id, out DeviceInformation? info))
                    return;
                // The name often arrives after the device itself.
                string before = info.Name;
                info.Update(update);
                if (info.Name != before)
                    Log($"named {info.Name} ({info.Id})");
                Check(info);
            });
        }

        private void Check(DeviceInformation info)
        {
            if (!_enabled || !IsTrackpadName(info.Name) || info.Pairing.IsPaired)
                return;

            Stop();
            Found?.Invoke(info.Id, info.Name);
        }

        /// <summary>"Magic Trackpad", "Magic Trackpad 2" or a name given on a Mac ("Lesley's Trackpad").</summary>
        private static bool IsTrackpadName(string? name) =>
            !string.IsNullOrWhiteSpace(name) && name.Contains("Trackpad", StringComparison.OrdinalIgnoreCase);

        /// <summary>True if a Magic Trackpad is already paired with this PC (connected or not).</summary>
        public static async Task<bool> IsTrackpadPairedAsync()
        {
            try
            {
                DeviceInformationCollection paired = await DeviceInformation.FindAllAsync(
                    BluetoothDevice.GetDeviceSelectorFromPairingState(true));
                return paired.Any(d => IsTrackpadName(d.Name));
            }
            catch
            {
                // When in doubt, do not search.
                return true;
            }
        }

        /// <summary>
        /// Pairs the trackpad without further questions, like Swift Pair. Only pairing
        /// without a code is accepted here; anything that would need a code to be compared
        /// is left to the Windows "Add a device" dialog, which can show it.
        /// </summary>
        public static async Task<bool> PairAsync(string id)
        {
            try
            {
                DeviceInformation info = await DeviceInformation.CreateFromIdAsync(id);
                if (info.Pairing.IsPaired)
                    return true;
                if (!info.Pairing.CanPair)
                    return false;

                DeviceInformationCustomPairing custom = info.Pairing.Custom;
                void Requested(DeviceInformationCustomPairing s, DevicePairingRequestedEventArgs a)
                {
                    if (a.PairingKind == DevicePairingKinds.ConfirmOnly)
                        a.Accept();
                }

                custom.PairingRequested += Requested;
                try
                {
                    DevicePairingResult result = await custom.PairAsync(DevicePairingKinds.ConfirmOnly);
                    return result.Status is DevicePairingResultStatus.Paired or DevicePairingResultStatus.AlreadyPaired;
                }
                finally
                {
                    custom.PairingRequested -= Requested;
                }
            }
            catch
            {
                return false;
            }
        }

        private void Log(string line)
        {
            if (LogPath == null)
                return;
            try
            {
                File.AppendAllText(LogPath, $"{DateTime.Now:HH:mm:ss} {line}{Environment.NewLine}");
            }
            catch
            {
            }
        }
    }
}
