using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace AmtPtpControlPanel.WinUI3
{
    /// <summary>
    /// Follows the Bluetooth link of the paired trackpads. Windows removes the trackpad's
    /// HID devices only some time after the link is gone, so the link status can tell
    /// sooner that the trackpad was switched off.
    /// </summary>
    public sealed class TrackpadLink : IDisposable
    {
        // Look for newly paired (or removed) trackpads at most this often.
        private static readonly TimeSpan Rescan = TimeSpan.FromSeconds(60);

        private readonly DispatcherQueue _dispatcher;
        private readonly Dictionary<string, BluetoothDevice> _devices = new();
        private DateTime _lastScan = DateTime.MinValue;
        private bool _attaching;

        /// <summary>Raised on the UI thread when a link comes up or goes down.</summary>
        public event Action? Changed;

        /// <summary>Optional diagnostics log (--scan-log).</summary>
        public Action<string>? Log { get; set; }

        public TrackpadLink(DispatcherQueue dispatcher) => _dispatcher = dispatcher;

        /// <summary>
        /// Null while no paired trackpad is known, else whether any of them is connected.
        /// More than one can be paired (an older and a newer model); only one being off
        /// must not hide the other.
        /// </summary>
        public bool? IsConnected
        {
            get
            {
                try
                {
                    if (_devices.Count == 0)
                        return null;
                    return _devices.Values.Any(d => d.ConnectionStatus == BluetoothConnectionStatus.Connected);
                }
                catch
                {
                    return null;
                }
            }
        }

        /// <summary>Finds the paired trackpads; cheap to call often, it rescans once a minute.</summary>
        public async Task AttachAsync()
        {
            // Right after pairing nothing is followed yet: look again soon.
            TimeSpan wait = _devices.Count == 0 ? TimeSpan.FromSeconds(5) : Rescan;
            if (_attaching || DateTime.UtcNow - _lastScan < wait)
                return;
            _attaching = true;
            _lastScan = DateTime.UtcNow;
            try
            {
                DeviceInformationCollection paired = await DeviceInformation.FindAllAsync(
                    BluetoothDevice.GetDeviceSelectorFromPairingState(true));
                HashSet<string> ids = paired
                    .Where(d => d.Name?.Contains("Trackpad", StringComparison.OrdinalIgnoreCase) == true)
                    .Select(d => d.Id)
                    .ToHashSet();

                // Unpaired since the last scan.
                foreach (string gone in _devices.Keys.Where(id => !ids.Contains(id)).ToList())
                {
                    Detach(_devices[gone]);
                    _devices.Remove(gone);
                    Log?.Invoke("link detached: " + gone);
                }

                foreach (string id in ids.Where(id => !_devices.ContainsKey(id)))
                {
                    BluetoothDevice? device = await BluetoothDevice.FromIdAsync(id);
                    if (device == null)
                        continue;
                    device.ConnectionStatusChanged += Device_ConnectionStatusChanged;
                    _devices[id] = device;
                    Log?.Invoke($"link attached: {device.Name}, {device.ConnectionStatus}");
                }
            }
            catch (Exception ex)
            {
                Log?.Invoke("link attach failed: " + ex.Message);
            }
            finally
            {
                _attaching = false;
            }
        }

        private void Device_ConnectionStatusChanged(BluetoothDevice sender, object args)
        {
            BluetoothConnectionStatus status = sender.ConnectionStatus;
            _dispatcher.TryEnqueue(() =>
            {
                Log?.Invoke($"link {sender.Name}: {status}");
                Changed?.Invoke();
            });
        }

        private void Detach(BluetoothDevice device)
        {
            device.ConnectionStatusChanged -= Device_ConnectionStatusChanged;
            device.Dispose();
        }

        public void Dispose()
        {
            foreach (BluetoothDevice device in _devices.Values)
                Detach(device);
            _devices.Clear();
        }
    }
}
