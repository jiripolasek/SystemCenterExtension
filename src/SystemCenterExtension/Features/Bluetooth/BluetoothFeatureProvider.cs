// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Globalization;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using static JPSoftworks.SystemCenterExtension.FeatureCommandItems;

namespace JPSoftworks.SystemCenterExtension;

internal sealed class BluetoothFeatureProvider
{
    private readonly ListItem _dockBluetoothPageItem;

    private readonly Action _raiseItemsChanged;
    private readonly QuickControlStatusChanged _updateQuickControlStatus;
    private volatile bool _showBluetoothToggle;

    internal BluetoothPage Page { get; }

    internal CommandItem BrowseItem { get; }

    internal ListItem ToggleItem { get; }

    internal bool ShowToggle => this._showBluetoothToggle;

    internal WrappedDockItem DockBand { get; }

    internal BluetoothFeatureProvider(
        SystemCenterService service,
        ListItem airplaneModeItem,
        Action refresh,
        Action raiseItemsChanged,
        QuickControlStatusChanged updateQuickControlStatus)
    {
        this._raiseItemsChanged = raiseItemsChanged;
        this._updateQuickControlStatus = updateQuickControlStatus;
        this.Page = new BluetoothPage(service, refresh) { Id = CommandIds.Pages.Bluetooth };
        this._dockBluetoothPageItem = CreatePageItem(this.Page, "Bluetooth devices", string.Empty, Icons.Bluetooth);
        this._dockBluetoothPageItem.MoreCommands = this.Page.GetDockActions(airplaneModeItem);
        SetDockLabelHints(this._dockBluetoothPageItem, "000", "Bluetooth devices", tabularDigits: true);
        this.DockBand = CreateSingleItemDockBand(CommandIds.Dock.Bluetooth, this.Page.Title, this._dockBluetoothPageItem);
        this.BrowseItem = new CommandItem(this.Page) { Title = "Browse Bluetooth devices...", Icon = Icons.Bluetooth };
        this.ToggleItem = this.Page.BluetoothToggle;
    }

    internal void UpdateVisuals(BluetoothStatusSnapshot bluetooth)
    {
        this._dockBluetoothPageItem.Title = bluetooth switch
        {
            { CheckingRadio: true } or { RadioReadFailed: true } or { HasBluetoothRadio: false } => "Bluetooth",
            { IsOn: false } => "Off",
            { KnownState: BluetoothLoadState.Ready, ConnectedCount: > 0 and var count } => count.ToString(CultureInfo.CurrentCulture),
            _ => "On",
        };
        var bluetoothSubtitle = FormatBluetoothSubtitle(bluetooth);
        this._dockBluetoothPageItem.Subtitle = bluetooth switch
        {
            { CheckingRadio: true } or { RadioReadFailed: true } or { HasBluetoothRadio: false } => bluetoothSubtitle,
            { IsOn: false } => "Bluetooth off",
            { KnownState: BluetoothLoadState.Loading } => "Checking paired Bluetooth devices...",
            { KnownState: BluetoothLoadState.Failed } => "Could not check paired Bluetooth devices",
            { ConnectedCount: 0 } => "Bluetooth - No devices connected",
            _ => $"Bluetooth - {bluetoothSubtitle}",
        };
        var icon = Icons.BluetoothStatus(bluetooth);
        this.BrowseItem.Subtitle = bluetoothSubtitle;
        this.BrowseItem.Icon = icon;
        this.ToggleItem.Subtitle = bluetooth.IsOn ? "On" : "Off";
        UpdateActionIcon(this.ToggleItem, bluetooth.CanToggle ? Icons.BluetoothRadio(bluetooth.IsOn) : icon);
        this._dockBluetoothPageItem.Icon = icon;
        this.Page.Icon = icon;
        var bluetoothStatus = bluetooth switch
        {
            { CheckingRadio: true } => "Checking",
            { RadioReadFailed: true } => "Unavailable",
            { HasBluetoothRadio: false } => "No radio",
            { IsOn: true, KnownState: BluetoothLoadState.Loading } => "Checking devices",
            { IsOn: true, KnownState: BluetoothLoadState.Failed } => "Devices unavailable",
            _ => bluetoothSubtitle,
        };
        this._updateQuickControlStatus(this.DockBand, bluetoothStatus, this._dockBluetoothPageItem.Subtitle);
        this.DockBand.Subtitle = this._dockBluetoothPageItem.Subtitle;
        this.DockBand.Icon = icon;
    }

    internal void UpdateToggleAvailability(bool canToggle)
    {
        if (this._showBluetoothToggle != canToggle)
        {
            this._showBluetoothToggle = canToggle;
            this._raiseItemsChanged();
        }
    }

    internal ICommandItem? FindStaticCommandItem(string id)
    {
        return id switch
        {
            CommandIds.Actions.BluetoothSettings => this.Page.CreateSettingsItem(),
            CommandIds.Dock.Bluetooth => this.DockBand,
            _ => null,
        };
    }

    private static string FormatBluetoothSubtitle(BluetoothStatusSnapshot bluetooth)
    {
        if (bluetooth.CheckingRadio)
        {
            return "Checking Bluetooth radio...";
        }

        if (bluetooth.RadioReadFailed)
        {
            return "Could not check the Bluetooth radio";
        }

        if (!bluetooth.HasBluetoothRadio)
        {
            return "No Bluetooth radio";
        }

        if (!bluetooth.IsOn)
        {
            return "Off";
        }

        var connectedCount = bluetooth.ConnectedCount;
        return connectedCount switch
        {
            0 => "On",
            1 => "1 device connected",
            _ => $"{connectedCount} devices connected",
        };
    }
}
