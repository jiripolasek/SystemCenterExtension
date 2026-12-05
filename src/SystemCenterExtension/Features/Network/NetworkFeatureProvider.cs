// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.Devices.Radios;
using static JPSoftworks.SystemCenterExtension.FeatureCommandItems;

namespace JPSoftworks.SystemCenterExtension;

internal sealed class NetworkFeatureProvider
{
    private readonly SystemCenterService _service;
    private readonly ListItem _dockNetworkPageItem;
    private readonly ListItem _dockLocalIpItem;
    private readonly ListItem _homeCopyAddressItem;
    private readonly ListItem _homeWifiItem;
    private readonly CommandItem _homeNetworkItem;
    private readonly VpnReconnectShortcut _vpnReconnect;

    private readonly QuickControlStatusChanged _updateQuickControlStatus;

    internal NetworkPage Page { get; }

    internal ListItem AirplaneModeItem { get; }

    internal ListItem HotspotItem { get; }

    internal CommandItem[] HomeCommands { get; }

    internal ListItem? ReconnectVpnItem => this._vpnReconnect.Item;

    internal WrappedDockItem DockBand { get; }

    internal WrappedDockItem LocalIpBand { get; }

    internal WrappedDockItem PublicIpBand { get; }

    internal NetworkFeatureProvider(
        SystemCenterService service,
        Action refresh,
        Action airplaneModeChanged,
        QuickControlStatusChanged updateQuickControlStatus,
        Action commandsChanged)
    {
        this._service = service;
        this._updateQuickControlStatus = updateQuickControlStatus;
        this._vpnReconnect = new VpnReconnectShortcut(commandsChanged);
        this.AirplaneModeItem = WindowsToggleCommands.CreateAirplaneMode(service, airplaneModeChanged);
        this.Page = new NetworkPage(service, this.AirplaneModeItem, refresh) { Id = CommandIds.Pages.Network };

        this._dockNetworkPageItem = CreatePageItem(this.Page, "Wi-Fi & network", string.Empty, Icons.Network);
        this._dockNetworkPageItem.MoreCommands = this.Page.GetConnectionActions();
        SetDockLabelHints(this._dockNetworkPageItem, "Network", "No network connection");
        this._dockLocalIpItem = this.Page.CreateLocalIpDockItem(this.UpdateLocalIpDock);
        SetDockLabelHints(this._dockLocalIpItem, "000.000.000.000", "Local IP address", tabularDigits: true);
        var publicIp = this.Page.PublicIpAddress.DockItem;
        SetDockLabelHints(publicIp, "000.000.000.000", "Public IP address", tabularDigits: true);
        this.DockBand = CreateSingleItemDockBand(CommandIds.Dock.Network, this.Page.Title, this._dockNetworkPageItem);
        this.LocalIpBand = CreateSingleItemDockBand(CommandIds.Dock.LocalIp, NetworkPage.LocalIpDockTitle, this._dockLocalIpItem);
        this.PublicIpBand = CreateSingleItemDockBand(CommandIds.Dock.PublicIp, PublicIpAddressCommands.DockTitle, publicIp);

        this._homeWifiItem = this.Page.WifiToggle;
        this._homeCopyAddressItem = this.Page.CopyLocalAddressCommand();
        this._homeCopyAddressItem.MoreCommands = this._dockLocalIpItem.MoreCommands;
        this._homeNetworkItem = new CommandItem(this._dockNetworkPageItem) { Title = "Browse Wi-Fi networks..." };
        this.HomeCommands =
        [
            this._homeCopyAddressItem,
            this.Page.PublicIpAddress.CreateCopyItem(forHome: true),
            this._homeWifiItem,
            this._homeNetworkItem,
            SystemCenterListPage.ActionItem(
                "Share current Wi-Fi...", string.Empty, "Network", "Share Wi-Fi", this.OpenWifiSharing, Icons.Network,
                CommandIds.Actions.WifiShare),
            new CommandItem(this.Page.ConnectVpn) { Title = this.Page.ConnectVpn.Title, Icon = this.Page.ConnectVpn.Icon },
            new CommandItem(this.Page.DisconnectVpn) { Title = this.Page.DisconnectVpn.Title, Icon = this.Page.DisconnectVpn.Icon },
        ];
        this.HotspotItem = WindowsToggleCommands.CreateHotspot(refresh);
    }

    internal void UpdateWifiRadio()
    {
        var status = RadioControl.ReadStatusAsync(RadioKind.WiFi).GetAwaiter().GetResult();
        if (this._homeWifiItem.Subtitle != status.Description)
        {
            this._homeWifiItem.Subtitle = status.Description;
        }

        UpdateActionIcon(this._homeWifiItem, Icons.WifiRadio(status.IsOn));
        this.Page.UpdateWifiRadioStatus(status);
    }

    internal void RefreshPages()
    {
        this.RefreshVpnPages();
        this.Page.RefreshIfChanged();
    }

    internal void RefreshVpnPages()
    {
        this._vpnReconnect.Refresh();
        this.Page.ConnectVpn.RefreshIfChanged();
        this.Page.DisconnectVpn.RefreshIfChanged();
    }

    internal void UpdateToggleVisuals()
    {
        var airplaneMode = AirplaneMode.ReadState();
        this.AirplaneModeItem.Subtitle = airplaneMode switch { true => "On", false => "Off", null => string.Empty };
        UpdateActionIcon(this.AirplaneModeItem, Icons.AirplaneMode(airplaneMode));

        var hotspot = WindowsToggleCommands.ReadHotspotState();
        this.HotspotItem.Subtitle = hotspot switch { true => "On", false => "Off", null => string.Empty };
        UpdateActionIcon(this.HotspotItem, Icons.MobileHotspot(hotspot));
    }

    internal void UpdateVisuals(NetworkStatusSnapshot network)
    {
        this._dockNetworkPageItem.Title = network switch
        {
            { IsConnected: false } => "Offline",
            { IsWifiConnection: true } => "Wi-Fi",
            _ => "Network",
        };
        this._dockNetworkPageItem.Subtitle = network.IsConnected ? network.Summary : "No network connection";
        this._homeNetworkItem.Subtitle = network.Summary;
        this._homeCopyAddressItem.Subtitle = network.LocalAddress ?? string.Empty;
        this._dockNetworkPageItem.Icon = Icons.Wifi(network);
        this.Page.Icon = Icons.Wifi(network);
        var networkStatus = network switch
        {
            { IsConnected: false } => "Offline",
            { IsWifiConnection: true } => "Wi-Fi connected",
            _ => "Connected",
        };
        this._updateQuickControlStatus(this.DockBand, networkStatus, network.Summary);

        this.DockBand.Subtitle = this._dockNetworkPageItem.Subtitle;
        this.DockBand.Icon = this._dockNetworkPageItem.Icon;
    }

    internal ICommandItem? FindStaticCommandItem(string id)
    {
        return id switch
        {
            CommandIds.Dock.Network => this.DockBand,
            CommandIds.Dock.LocalIp => this.LocalIpBand,
            CommandIds.Actions.CopyLocalIpFromDock => this._dockLocalIpItem,
            CommandIds.Dock.PublicIp => this.PublicIpBand,
            CommandIds.Actions.CopyPublicIpFromDock => this.Page.PublicIpAddress.DockItem,
            CommandIds.Actions.VpnReconnect => this.ReconnectVpnItem,
            _ => null,
        };
    }

    internal void UpdateLocalIpDock(string? address)
    {
        this._dockLocalIpItem.Title = address ?? NetworkPage.LocalIpDockTitle;
        this._dockLocalIpItem.Subtitle = address is null ? "No local address" : "Local IP address";
        this._updateQuickControlStatus(this.LocalIpBand, address);
    }

    private CommandResult OpenWifiSharing()
    {
        var adapters = this._service.GetActiveNetworkAdapters().Where(adapter => adapter.IsWireless).ToArray();
        var adapter = SystemCenterService.GetCurrentAdapter(adapters);
        if (adapter is null)
        {
            return SystemCenterToast.Create("Connect to a Wi-Fi network before sharing it.");
        }

        if (!this._service.OpenUri("ms-settings:network-wifi"))
        {
            return SystemCenterToast.Create("Windows could not open Wi-Fi settings.");
        }

        try
        {
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)
                && WindowsSettingsSwitch.InvokeButtonInGroup(
                    $"SystemSettings_Connections_Adapter_Wi-Fi_{adapter.Name}_ProfilePropertiesButton"))
            {
                return CommandResult.Hide();
            }
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            ExtensionErrors.Log("Open Wi-Fi network properties", ex);
        }

        return SystemCenterToast.Create("Open the connected network's properties to find its sharing options.", CommandResult.Hide());
    }
}
