// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Threading.Channels;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace JPSoftworks.SystemCenterExtension;

internal static class BluetoothDevices
{
    private const string ClassicMajorClass = "System.Devices.Aep.Bluetooth.Cod.Major";
    private const string ClassicMinorClass = "System.Devices.Aep.Bluetooth.Cod.Minor";
    private const string AppearanceCategory = "System.Devices.Aep.Bluetooth.Le.Appearance.Category";
    private const string AppearanceSubcategory = "System.Devices.Aep.Bluetooth.Le.Appearance.Subcategory";

    private static readonly string[] Properties =
    [
        "System.Devices.Aep.IsConnected", "System.Devices.Aep.IsPresent", "System.Devices.Aep.ContainerId", BluetoothBattery.BatteryLife,
        ClassicMajorClass, ClassicMinorClass, AppearanceCategory, AppearanceSubcategory,
    ];

    internal static async Task<BluetoothDeviceSnapshot[]> ReadAsync(
        bool paired,
        bool le,
        Action<BluetoothDeviceSnapshot[]> publish,
        CancellationToken token)
    {
        var selector = le
            ? BluetoothLEDevice.GetDeviceSelectorFromPairingState(paired)
            : BluetoothDevice.GetDeviceSelectorFromPairingState(paired);
        const DeviceInformationKind kind = DeviceInformationKind.AssociationEndpoint;
        if (paired)
        {
            var devices = await DeviceInformation.FindAllAsync(selector, Properties, kind).AsTask(token).WaitAsync(token)
                .ConfigureAwait(false);
            return Snapshot(devices, true, le);
        }

        var watcher = DeviceInformation.CreateWatcher(selector, Properties, kind);
        var devicesById = new Dictionary<string, DeviceInformation>(StringComparer.OrdinalIgnoreCase);
        var updates = Channel.CreateBounded<bool>(1);
        var gate = new object();

        void Added(DeviceWatcher sender, DeviceInformation device)
        {
            lock (gate)
            {
                devicesById[device.Id] = device;
            }

            updates.Writer.TryWrite(true);
        }

        void Updated(DeviceWatcher sender, DeviceInformationUpdate update)
        {
            lock (gate)
            {
                if (!devicesById.TryGetValue(update.Id, out var device))
                {
                    return;
                }

                try
                {
                    device.Update(update);
                }
                catch (Exception ex)
                {
                    ExtensionErrors.Trace("Update Bluetooth device information", ex);
                    return;
                }
            }

            updates.Writer.TryWrite(true);
        }

        void Removed(DeviceWatcher sender, DeviceInformationUpdate update)
        {
            lock (gate)
            {
                devicesById.Remove(update.Id);
            }

            updates.Writer.TryWrite(true);
        }

        void Completed(DeviceWatcher sender, object args)
        {
            updates.Writer.TryComplete();
        }

        void Stopped(DeviceWatcher sender, object args)
        {
            updates.Writer.TryComplete(new InvalidOperationException("Bluetooth discovery stopped."));
        }

        BluetoothDeviceSnapshot[] Current()
        {
            lock (gate)
            {
                return Snapshot(devicesById.Values, false, le);
            }
        }

        watcher.Added += Added;
        watcher.Updated += Updated;
        watcher.Removed += Removed;
        watcher.EnumerationCompleted += Completed;
        watcher.Stopped += Stopped;
        try
        {
            token.ThrowIfCancellationRequested();
            watcher.Start();
            while (await updates.Reader.WaitToReadAsync(token).ConfigureAwait(false))
            {
                updates.Reader.TryRead(out _);
                await Task.Delay(100, token).ConfigureAwait(false);
                publish(Current());
            }

            return Current();
        }
        finally
        {
            watcher.Added -= Added;
            watcher.Updated -= Updated;
            watcher.Removed -= Removed;
            watcher.EnumerationCompleted -= Completed;
            watcher.Stopped -= Stopped;
            if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
            {
                watcher.Stop();
            }
        }
    }

    private static BluetoothDeviceSnapshot[] Snapshot(IEnumerable<DeviceInformation> devices, bool paired, bool le)
    {
        return devices
            .Where(device => device.Pairing.IsPaired == paired
                             && (paired || device.Properties.GetValueOrDefault("System.Devices.Aep.IsPresent") is true))
            .DistinctBy(device => device.Id, StringComparer.OrdinalIgnoreCase).Select(device =>
            {
                var connected = device.Properties.GetValueOrDefault("System.Devices.Aep.IsConnected") is true;
                var present = device.Properties.GetValueOrDefault("System.Devices.Aep.IsPresent") is true;
                var subtitle = connected ? "Connected" : !paired ? "Detected" : present ? "Paired, nearby" : "Paired";
                return new BluetoothDeviceSnapshot(
                    device.Id, string.IsNullOrWhiteSpace(device.Name) ? "Unnamed Bluetooth device" : device.Name,
                    le ? "Low Energy" : "Classic", subtitle, connected, paired,
                    device.Properties.GetValueOrDefault("System.Devices.Aep.ContainerId") is Guid id ? id : Guid.Empty,
                    BluetoothBattery.Percent(device.Properties.GetValueOrDefault(BluetoothBattery.BatteryLife)))
                {
                    Kind = Classify(device.Properties, le),
                };
            }).OrderBy(device => device.Id, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static BluetoothDeviceKind Classify(IReadOnlyDictionary<string, object> properties, bool le)
    {
        return le
            ? LowEnergyKind(
                properties.GetValueOrDefault(AppearanceCategory) as ushort?, properties.GetValueOrDefault(AppearanceSubcategory) as ushort?)
            : ClassicKind(
                properties.GetValueOrDefault(ClassicMajorClass) as ushort?, properties.GetValueOrDefault(ClassicMinorClass) as ushort?);
    }

    // Bluetooth SIG Class of Device, with the major and minor fields already shifted.
    private static BluetoothDeviceKind ClassicKind(ushort? major, ushort? minor)
    {
        return (major, minor) switch
        {
            (0x01, _) => BluetoothDeviceKind.Computer,
            (0x02, _) => BluetoothDeviceKind.Phone,
            (0x04, 0x01 or 0x02) => BluetoothDeviceKind.Headset,
            (0x04, 0x04) => BluetoothDeviceKind.Microphone,
            (0x04, 0x05 or 0x0A) => BluetoothDeviceKind.Speaker,
            (0x04, 0x06) => BluetoothDeviceKind.Headphones,
            (0x04, 0x0C or 0x0D) => BluetoothDeviceKind.Camera,
            (0x04, 0x0E or 0x0F) => BluetoothDeviceKind.Display,
            (0x04, 0x12) => BluetoothDeviceKind.GameController,
            (0x05, ushort code) when (code & 0x10) != 0 => BluetoothDeviceKind.Keyboard,
            (0x05, ushort code) when (code & 0x20) != 0 => BluetoothDeviceKind.Mouse,
            (0x05, 0x01 or 0x02) => BluetoothDeviceKind.GameController,
            (0x06, ushort code) when (code & 0x20) != 0 => BluetoothDeviceKind.Printer,
            (0x06, ushort code) when (code & 0x08) != 0 => BluetoothDeviceKind.Camera,
            (0x06, ushort code) when (code & 0x04) != 0 => BluetoothDeviceKind.Display,
            (0x07, 0x01) => BluetoothDeviceKind.Watch,
            _ => BluetoothDeviceKind.Unknown,
        };
    }

    // Bluetooth SIG LE Appearance category and subcategory.
    private static BluetoothDeviceKind LowEnergyKind(ushort? category, ushort? subcategory)
    {
        return (category, subcategory) switch
        {
            (0x01, _) => BluetoothDeviceKind.Phone,
            (0x02, _) => BluetoothDeviceKind.Computer,
            (0x03, _) => BluetoothDeviceKind.Watch,
            (0x05 or 0x28, _) => BluetoothDeviceKind.Display,
            (0x0F, 0x01) => BluetoothDeviceKind.Keyboard,
            (0x0F, 0x02 or 0x09) => BluetoothDeviceKind.Mouse,
            (0x0F, 0x03 or 0x04) => BluetoothDeviceKind.GameController,
            (0x21, _) => BluetoothDeviceKind.Speaker,
            (0x22, 0x01) => BluetoothDeviceKind.Microphone,
            (0x25, 0x01) => BluetoothDeviceKind.Earbuds,
            (0x25, 0x02) => BluetoothDeviceKind.Headset,
            (0x25, _) => BluetoothDeviceKind.Headphones,
            (0x29, _) => BluetoothDeviceKind.HearingAid,
            (0x2A, _) => BluetoothDeviceKind.GameController,
            _ => BluetoothDeviceKind.Unknown,
        };
    }
}
