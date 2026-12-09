using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace AmtPtpControlPanel.WinUI3
{
    /// <summary>
    /// Follows the Bluetooth link of the paired trackpad. Windows removes the trackpad's
    /// HID devices only some time after the link is gone, so the link status can tell
    /// sooner that the trackpad was switched off.
    /// </summary>
    public sealed class TrackpadLink : IDisposable
    {
        private readonly DispatcherQueue _dispatcher;
        private BluetoothDevice? _device;
        private bool _attaching;

        /// <summary>Raised on the UI thread when the link comes up or goes down.</summary>
        public event Action? Changed;

        /// <summary>Optional diagnostics log (--scan-log).</summary>
        public Action<string>? Log { get; set; }

        public TrackpadLink(DispatcherQueue dispatcher) => _dispatcher = dispatcher;

        /// <summary>Null while no paired trackpad is known, else whether its link is up.</summary>
        public bool? IsConnected
        {
            get
            {
                try
                {
                    return _device == null ? null : _device.ConnectionStatus == BluetoothConnectionStatus.Connected;
                }
                catch
                {
                    return null;
                }
            }
        }

        /// <summary>Finds the paired trackpad once; does nothing if it is already followed.</summary>
        public async Task AttachAsync()
        {
            if (_device != null || _attaching)
                return;
            _attaching = true;
            try
            {
                DeviceInformationCollection paired = await DeviceInformation.FindAllAsync(
                    BluetoothDevice.GetDeviceSelectorFromPairingState(true));
                DeviceInformation? info = paired.FirstOrDefault(d =>
                    d.Name?.Contains("Trackpad", StringComparison.OrdinalIgnoreCase) == true);
                if (info == null)
                    return;

                BluetoothDevice? device = await BluetoothDevice.FromIdAsync(info.Id);
                if (device == null)
                    return;

                device.ConnectionStatusChanged += Device_ConnectionStatusChanged;
                _device = device;
                Log?.Invoke($"link attached: {info.Name}, {device.ConnectionStatus}");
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
                Log?.Invoke("link " + status);
                Changed?.Invoke();
            });
        }

        public void Dispose()
        {
            if (_device != null)
            {
                _device.ConnectionStatusChanged -= Device_ConnectionStatusChanged;
                _device.Dispose();
                _device = null;
            }
        }
    }
}
