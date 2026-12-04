// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.Devices.Radios;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class BluetoothPage : SystemCenterListPage
{
    private readonly object _itemsLock = new();
    private readonly RadioToggle _radioToggle;
    private BluetoothStatusSnapshot? _status;
    private bool _showNearby;

    private Dictionary<string, (ListItem Item, BluetoothDeviceGroup.BatteryTag? Battery)> _deviceRows = new(
        StringComparer.OrdinalIgnoreCase);

    internal ListItem BluetoothToggle { get; }

    public BluetoothPage(SystemCenterService service, Action? stateChanged = null)
        : base(service, stateChanged)
    {
        this._radioToggle = new RadioToggle(RadioKind.Bluetooth, Icons.BluetoothRadio, service.Bluetooth.RefreshRadio);
        this.BluetoothToggle = this._radioToggle.CreateHomeItem();
        this.Icon = Icons.Bluetooth;
        this.Title = "Bluetooth devices";
        this.Name = "Browse devices";
        this.PlaceholderText = "Search Bluetooth devices";
    }

    public override IListItem[] GetItems()
    {
        lock (this._itemsLock)
        {
            this._status = this.ReadStatus(this.RefreshIfChanged);
            return this.BuildItems(this._status);
        }
    }

    private void RefreshIfChanged()
    {
        bool structureChanged;
        lock (this._itemsLock)
        {
            if (this._status is not { } previous)
            {
                return;
            }

            var status = this.ReadStatus();
            var groups = this.VisibleDevices(status).ToArray();
            var knownStateChanged = previous.KnownState != status.KnownState
                                    && (previous.KnownState == BluetoothLoadState.Failed
                                        || status.KnownState == BluetoothLoadState.Failed
                                        || !groups.Any(device => device.IsPaired));
            structureChanged = previous.HasBluetoothRadio != status.HasBluetoothRadio
                               || previous.IsOn != status.IsOn
                               || previous.RadioReadFailed != status.RadioReadFailed
                               || previous.CheckingRadio != status.CheckingRadio
                               || knownStateChanged
                               || (this._showNearby && previous.NearbyState != status.NearbyState)
                               || !groups.Select(DevicePlacement).SequenceEqual(this.VisibleDevices(previous).Select(DevicePlacement));
            this._status = status;
            this._radioToggle.UpdatePageItem(RadioStatus(status), Icons.BluetoothStatus(status));
            if (!structureChanged)
            {
                foreach (var device in groups)
                {
                    if (this._deviceRows.TryGetValue(device.Id, out var row))
                    {
                        this._deviceRows[device.Id] = this.UpdateDeviceRow(device, row.Item.Section, row);
                    }
                }
            }
        }

        if (structureChanged)
        {
            this.RefreshSoft();
        }
    }

    private BluetoothStatusSnapshot ReadStatus(Action? updated = null)
    {
        var status = this.Service.GetBluetoothStatus(updated);
        this._showNearby &= status.IsOn;
        return status;
    }

    private static (string Id, bool IsPaired) DevicePlacement(BluetoothDeviceGroup device)
    {
        return (device.Id, device.IsPaired);
    }

    private IEnumerable<BluetoothDeviceGroup> VisibleDevices(BluetoothStatusSnapshot status)
    {
        return (this._showNearby ? status : status with { NewDevices = [] }).DeviceGroups().OrderByDescending(device => device.IsPaired);
    }

    private IListItem[] BuildItems(BluetoothStatusSnapshot bluetooth)
    {
        var items = new List<IListItem>();
        var groups = this.VisibleDevices(bluetooth).ToLookup(device => device.IsPaired);
        var nextRows = new Dictionary<string, (ListItem Item, BluetoothDeviceGroup.BatteryTag? Battery)>(StringComparer.OrdinalIgnoreCase);

        void AddDevice(BluetoothDeviceGroup device, string section)
        {
            if (!this._deviceRows.TryGetValue(device.Id, out var row))
            {
                row = (this.CreateBluetoothDeviceItem(device, section), null);
            }

            nextRows[device.Id] = this.UpdateDeviceRow(device, section, row);
            items.Add(row.Item);
        }

        items.Add(SeparatorItem("Devices"));
        if (!groups.Contains(true))
        {
            items.Add(StatusItem("Known devices", DeviceListMessage(bluetooth, paired: true), "Devices", Icons.Bluetooth));
        }
        else
        {
            foreach (var device in groups[true])
            {
                AddDevice(device, "Devices");
            }

            if (bluetooth.KnownState == BluetoothLoadState.Failed)
            {
                items.Add(
                    StatusItem(
                        "Some paired devices could not be refreshed", "Refresh paired devices to try again", "Devices", Icons.Refresh));
            }
        }

        if (this._showNearby)
        {
            items.Add(SeparatorItem("New Devices"));
            foreach (var device in groups[false])
            {
                AddDevice(device, "New Devices");
            }

            if (!groups.Contains(false) || bluetooth.NearbyState == BluetoothLoadState.Loading)
            {
                items.Add(StatusItem("New devices", DeviceListMessage(bluetooth, paired: false), "New Devices", Icons.Bluetooth));
            }
            else if (bluetooth.NearbyState == BluetoothLoadState.Failed)
            {
                items.Add(StatusItem("Nearby discovery was incomplete", "Scan again to retry", "New Devices", Icons.Refresh));
            }
        }

        items.Add(SeparatorItem("Actions"));
        items.Add(this._radioToggle.UpdatePageItem(RadioStatus(bluetooth), Icons.BluetoothStatus(bluetooth)));
        if (bluetooth.HasBluetoothRadio || bluetooth.RadioReadFailed)
        {
            items.Add(
                ActionItem(
                    "Refresh paired devices", string.Empty, "Actions", "Refresh paired", () =>
                    {
                        this.Service.GetBluetoothStatus(this.RefreshIfChanged, forceRefresh: true);
                        this.RefreshIfChanged();
                        return CommandResult.KeepOpen();
                    }, Icons.Refresh));
        }

        if (bluetooth.IsOn && (!this._showNearby || bluetooth.NearbyState != BluetoothLoadState.Loading))
        {
            var scanTitle = this._showNearby ? "Scan for nearby devices again" : "Find nearby devices";
            items.Add(
                ActionItem(scanTitle, "Unpaired devices", "Actions", "Scan nearby", () => this.SetNearbyVisible(true), Icons.Bluetooth));
        }

        if (this._showNearby)
        {
            items.Add(
                ActionItem(
                    "Hide nearby devices", string.Empty, "Actions", "Hide nearby", () => this.SetNearbyVisible(false), Icons.Bluetooth));
        }

        items.Add(this.CreateSettingsItem());

        this._deviceRows = nextRows;
        return [.. items];
    }

    internal ListItem CreateSettingsItem()
    {
        return ActionItem(
            "Open Bluetooth settings", string.Empty, "Actions", "Bluetooth settings",
            () => this.Service.OpenUri("ms-settings:bluetooth")
                ? CommandResult.Hide()
                : KeepOpenToast("Windows could not open Bluetooth settings."), Icons.Settings, CommandIds.Actions.BluetoothSettings);
    }

    private CommandResult SetNearbyVisible(bool visible)
    {
        lock (this._itemsLock)
        {
            if (visible)
            {
                if (!this.Service.Bluetooth.ScanNearby())
                {
                    return CommandResult.KeepOpen();
                }
            }
            else
            {
                this.Service.Bluetooth.ClearNearby();
            }

            this._showNearby = visible;
        }

        this.RefreshSoft();
        return CommandResult.KeepOpen();
    }

    private (ListItem Item, BluetoothDeviceGroup.BatteryTag? Battery) UpdateDeviceRow(
        BluetoothDeviceGroup device,
        string section,
        (ListItem Item, BluetoothDeviceGroup.BatteryTag? Battery) row)
    {
        if (row.Item.Title != device.Name)
        {
            row.Item.Title = device.Name;
            row.Item.MoreCommands = this.BuildBluetoothDeviceCommands(device.Name);
        }

        var icon = Icons.BluetoothDevice(device.Kind);
        if (row.Item.Icon?.Dark?.Icon != icon.Dark?.Icon)
        {
            row.Item.Icon = icon;
        }

        if (row.Item.Command is BluetoothDevicePage page)
        {
            page.UpdateDevice(device.Name, icon);
        }

        if (row.Item.Section != section)
        {
            row.Item.Section = section;
        }

        var subtitle = $"{device.Status} - {device.Technology}";
        if (row.Item.Subtitle != subtitle)
        {
            row.Item.Subtitle = subtitle;
        }

        var battery = device.GetBatteryTag();
        if (row.Battery != battery)
        {
            row.Item.Tags = battery is null ? [] : [TagItem(battery.Text, Icons.BatteryLevel(battery.IconPercent), battery.ToolTip)];
        }

        return (row.Item, battery);
    }

    internal IContextItem[] GetDockActions(ListItem airplaneMode)
    {
        var settings = this.CreateSettingsItem();
        return
        [
            new CommandContextItem(settings.Command!) { Title = settings.Title },
            ContextSeparator(),
            new CommandContextItem(this.BluetoothToggle.Command!) { Title = this.BluetoothToggle.Title },
            new CommandContextItem(airplaneMode.Command!) { Title = airplaneMode.Title },
        ];
    }

    internal static string DeviceListMessage(BluetoothStatusSnapshot bluetooth, bool paired)
    {
        if (bluetooth.CheckingRadio)
        {
            return "Checking Bluetooth radio...";
        }

        if (bluetooth.RadioReadFailed && !bluetooth.IsOn)
        {
            return "Could not check the Bluetooth radio. Refresh to retry.";
        }

        if (!bluetooth.IsOn && !paired)
        {
            return "Discovery requires Bluetooth to be on";
        }

        if (!bluetooth.HasBluetoothRadio)
        {
            return "No Bluetooth radio detected";
        }

        return (paired ? bluetooth.KnownState : bluetooth.NearbyState) switch
        {
            BluetoothLoadState.Loading => paired ? "Looking for paired devices..." : "Looking for nearby devices...",
            BluetoothLoadState.Failed => paired
                ? "Windows could not finish checking paired devices. Refresh to retry."
                : "Windows could not finish checking nearby devices. Scan again to retry.",
            _ => paired ? "No paired Bluetooth devices were found" : "No nearby devices found",
        };
    }

    private static RadioControl.Status RadioStatus(BluetoothStatusSnapshot bluetooth)
    {
        if (bluetooth.CheckingRadio)
        {
            return new("Checking state...", null);
        }

        if (bluetooth.RadioReadFailed)
        {
            return new("Status unavailable", null);
        }

        if (!bluetooth.HasBluetoothRadio)
        {
            return new("No Bluetooth radio", null);
        }

        var stateText = bluetooth.IsOn ? "On" : "Off";
        return bluetooth.CanToggle
            ? new(stateText, bluetooth.IsOn ? RadioState.Off : RadioState.On)
            : new($"{stateText} - control unavailable", null);
    }

    private ListItem CreateBluetoothDeviceItem(BluetoothDeviceGroup device, string section)
    {
        var item = NavigationItem(
            new BluetoothDevicePage(this.Service, device, this.StateChanged), device.Name, $"{device.Status} - {device.Technology}",
            section);
        item.MoreCommands = this.BuildBluetoothDeviceCommands(device.Name);
        return item;
    }

    private IContextItem[] BuildBluetoothDeviceCommands(string name)
    {
        return
        [
            ContextCommand(
                "Settings", $"Open Bluetooth settings for {name}", "Devices", "Bluetooth settings",
                () => this.Service.OpenUri("ms-settings:bluetooth")
                    ? CommandResult.Hide()
                    : KeepOpenToast("Windows could not open Bluetooth settings."), Icons.Settings),
            ContextSeparator(),
            ContextCommand(
                "Devices panel", "Open the classic Devices and Printers panel", "Devices", "Devices panel",
                () => this.Service.OpenClassicBluetoothDevices()
                    ? CommandResult.Hide()
                    : KeepOpenToast("Windows could not open Devices and Printers."), Icons.Settings),
        ];
    }
}
