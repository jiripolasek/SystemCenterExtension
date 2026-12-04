// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class BluetoothDevicePage : SystemCenterListPage
{
    private readonly Lock _statusGate = new();
    private readonly LiveListItems _items = new();
    private BluetoothDeviceGroup _lastDevice;
    private BluetoothDeviceStatus? _status;

    public BluetoothDevicePage(SystemCenterService service, BluetoothDeviceGroup device, Action? stateChanged = null)
        : base(service, stateChanged)
    {
        this._lastDevice = device;

        this.Name = "Device options";
        this.UpdateDevice(device.Name, Icons.BluetoothDevice(device.Kind));
    }

    internal void UpdateDevice(string name, IconInfo icon)
    {
        if (this.Title != name)
        {
            this.Title = name;
            this.PlaceholderText = $"Search actions for {name}";
        }

        if (this.Icon?.Dark?.Icon != icon.Dark?.Icon)
        {
            this.Icon = icon;
        }
    }

    public override IListItem[] GetItems()
    {
        lock (this._statusGate)
        {
            return this.BuildItems(this.Service.GetBluetoothStatus(this.RefreshIfChanged));
        }
    }

    private void RefreshIfChanged()
    {
        lock (this._statusGate)
        {
            if (this._status is null || !this.ApplyStatus(this.ReadStatus(this.Service.GetBluetoothStatus())))
            {
                return;
            }
        }

        this.RefreshSoft();
    }

    private BluetoothDeviceStatus ReadStatus(BluetoothStatusSnapshot bluetooth)
    {
        var previous = this._lastDevice;
        var groups = bluetooth.DeviceGroups().ToArray();
        var device = Array.Find(groups, candidate => string.Equals(candidate.Id, previous.Id, StringComparison.OrdinalIgnoreCase));
        if (device is null)
        {
            var previousIds = previous.Endpoints.Select(endpoint => endpoint.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var matches = groups.Where(candidate =>
                (!BluetoothBattery.HasContainer(previous.Endpoints[0].ContainerId)
                 || !BluetoothBattery.HasContainer(candidate.Endpoints[0].ContainerId))
                && candidate.Endpoints.Any(endpoint => previousIds.Contains(endpoint.Id))).Take(2).ToArray();
            if (matches.Length == 1)
            {
                device = matches[0];
            }
        }

        if (device is null)
        {
            var state = previous.IsPaired ? bluetooth.KnownState : bluetooth.NearbyState;
            var message = bluetooth.CheckingRadio || bluetooth.RadioReadFailed || state != BluetoothLoadState.Ready
                ? BluetoothPage.DeviceListMessage(bluetooth, previous.IsPaired)
                : "Device is no longer available";
            return new(null, message, false, Icons.Bluetooth);
        }

        if (BluetoothBattery.HasContainer(device.Endpoints[0].ContainerId)
            || !BluetoothBattery.HasContainer(previous.Endpoints[0].ContainerId))
        {
            this._lastDevice = device;
        }

        return new(device, null, bluetooth.IsOn, Icons.BluetoothStatus(bluetooth));
    }

    private IListItem[] BuildItems(BluetoothStatusSnapshot bluetooth)
    {
        this.ApplyStatus(this.ReadStatus(bluetooth));
        return this._items.Items!;
    }

    private bool ApplyStatus(BluetoothDeviceStatus status)
    {
        if (this._status is { } previous && status.SameAs(previous))
        {
            return false;
        }

        this._status = status;
        return this._items.Update(this.CreateItems(status));
    }

    private IListItem[] CreateItems(BluetoothDeviceStatus status)
    {
        if (status.Device is not { } device)
        {
            return
                [StatusItem(this._lastDevice.Name, status.UnavailableMessage!, "Overview", Icons.BluetoothDevice(this._lastDevice.Kind))];
        }

        var icon = Icons.BluetoothDevice(device.Kind);
        this.UpdateDevice(device.Name, icon);
        var items = new List<IListItem>();

        if (device.Endpoints.Length > 1)
        {
            items.Add(SeparatorItem("Transports"));
            foreach (var endpoint in device.Endpoints)
            {
                var state = endpoint.IsConnected ? "Connected" : "Not connected";
                if (endpoint.BatteryPercent is int level)
                {
                    state += endpoint.IsConnected ? $" - {level}%" : $" - {level}% last known";
                }

                items.Add(StatusItem(endpoint.Technology, state, "Transports", Icons.Bluetooth));
            }
        }

        items.Add(SeparatorItem("Actions"));

        items.Add(
            ActionItem(
                "Settings", "Open Bluetooth settings", "Actions", "Bluetooth settings",
                () => this.Service.OpenUri("ms-settings:bluetooth")
                    ? CommandResult.Hide()
                    : KeepOpenToast("Windows could not open Bluetooth settings."), Icons.Settings));

        items.Add(
            ActionItem(
                "Devices panel", "Open the classic Devices and Printers panel", "Actions", "Devices panel",
                () => this.Service.OpenClassicBluetoothDevices()
                    ? CommandResult.Hide()
                    : KeepOpenToast("Windows could not open Devices and Printers."), Icons.Settings));

        items.Add(SeparatorItem("Overview"));
        items.Add(StatusItem("Device", device.Name, "Overview", icon));
        if (device.ContainerBattery is int sharedLevel)
        {
            items.Add(
                StatusItem(
                    "Device battery", $"{sharedLevel}% last reported by Windows (transport unspecified)", "Overview",
                    Icons.BatteryLevel(sharedLevel)));
        }

        if (device.Endpoints.Length == 1 && device.Endpoints[0].BatteryPercent is int percent)
        {
            items.Add(
                StatusItem(
                    "Battery", device.IsConnected ? $"{percent}%" : $"{percent}% last known", "Overview", Icons.BatteryLevel(percent)));
        }

        items.Add(
            StatusItem("Connection", device.IsConnected ? "Connected" : "Not connected", "Overview", Icons.Checkbox(device.IsConnected)));
        items.Add(
            StatusItem("Paired", device.IsPaired ? "Paired with this PC" : "Not paired", "Overview", Icons.Checkbox(device.IsPaired)));
        items.Add(StatusItem("Technology", device.Technology, "Overview", Icons.Bluetooth));
        items.Add(StatusItem("Details", device.Status, "Overview", Icons.Bluetooth));
        items.Add(StatusItem("Bluetooth radio", status.RadioOn ? "On" : "Off", "Overview", status.RadioIcon));

        return [.. items];
    }

    private sealed record BluetoothDeviceStatus(BluetoothDeviceGroup? Device, string? UnavailableMessage, bool RadioOn, IconInfo RadioIcon)
    {
        internal bool SameAs(BluetoothDeviceStatus other)
        {
            return this.UnavailableMessage == other.UnavailableMessage
                   && this.RadioOn == other.RadioOn
                   && this.RadioIcon.Dark?.Icon == other.RadioIcon.Dark?.Icon
                   && (this.Device is { } device
                       ? other.Device is { } previous && device.Endpoints.SequenceEqual(previous.Endpoints)
                       : other.Device is null);
        }
    }
}
