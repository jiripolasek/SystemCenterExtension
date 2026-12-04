// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.Devices.Radios;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class NetworkPage : SystemCenterListPage
{
    internal const string LocalIpDockTitle = "Local IP";

    private readonly Lock _statusGate = new();
    private readonly LiveListItems _items = new();
    private readonly RadioToggle _radioToggle;
    private readonly CommandContextItem _wifiToggleContextItem;
    private NetworkPageStatus? _status;
    private RadioControl.Status _wifiRadioStatus = new("Checking state...", null);

    internal ListItem WifiToggle { get; }

    internal IContextItem[] RadioActions { get; }

    internal VpnConnectionsPage ConnectVpn { get; }

    internal VpnConnectionsPage DisconnectVpn { get; }

    internal PublicIpAddressCommands PublicIpAddress { get; }

    public NetworkPage(SystemCenterService service, ListItem airplaneMode, Action? stateChanged = null)
        : base(service, stateChanged)
    {
        this.PublicIpAddress = new PublicIpAddressCommands(service);
        this._radioToggle = new RadioToggle(RadioKind.WiFi, Icons.WifiRadio, () => this.NotifyStateChanged());
        this.WifiToggle = this._radioToggle.CreateHomeItem();
        this._wifiToggleContextItem = new CommandContextItem(this.WifiToggle.Command!)
        {
            Title = this.WifiToggle.Title, Icon = this.WifiToggle.Icon,
        };
        this.RadioActions =
        [
            this._wifiToggleContextItem,
            new CommandContextItem(airplaneMode.Command!) { Title = airplaneMode.Title },
        ];
        this.ConnectVpn = new VpnConnectionsPage(service, connect: true);
        this.DisconnectVpn = new VpnConnectionsPage(service, connect: false);
        this.Icon = Icons.Network;
        this.Title = "Wi-Fi & network";
        this.Name = "Browse networks";
        this.PlaceholderText = "Search networks";
    }

    public override IListItem[] GetItems()
    {
        lock (this._statusGate)
        {
            this.ApplyStatus(this.ReadStatus(startScan: true));
            return this._items.Items!;
        }
    }

    private IListItem[] BuildItems(NetworkPageStatus status)
    {
        var items = new List<IListItem>();
        var activeAdapters = status.Adapters;
        var connection = SystemCenterService.GetCurrentAdapter(activeAdapters);
        var wifiStatus = status.Wifi;
        var wifiIsOff = status.Radio.ToggleTarget == RadioState.On;

        items.Add(SeparatorItem("Connection"));
        items.Add(this.CreateLocalAddressItem(connection, activeAdapters));
        items.Add(this.PublicIpAddress.CreateCopyItem());

        if (connection?.LinkSpeedText is string speed)
        {
            items.Add(StatusItem("Adapter link speed", $"{speed} - {connection.Name}", "Connection", Icons.NetworkAdapter(connection)));
        }

        items.Add(this.CreateSpeedTestItem());

        items.Add(SeparatorItem("VPN"));
        items.Add(NavigationItem(this.ConnectVpn, this.ConnectVpn.Title, "Choose a saved Windows VPN profile", "VPN"));
        items.Add(NavigationItem(this.DisconnectVpn, this.DisconnectVpn.Title, "Choose an active Windows VPN connection", "VPN"));

        items.Add(SeparatorItem("Active Adapters"));
        if (activeAdapters.Count == 0)
        {
            items.Add(StatusItem("Active adapters", "No active local network adapters detected", "Active Adapters", Icons.NetworkOffline));
        }
        else
        {
            foreach (var adapter in activeAdapters)
            {
                items.Add(this.CreateAdapterItem(adapter));
            }
        }

        items.Add(SeparatorItem("Nearby Wi-Fi"));
        if (wifiIsOff)
        {
            var subtitle = status.HasInternetAccess ? "Wi-Fi is off - Internet access available" : "Wi-Fi is off";
            var icon = (status.HasInternetAccess, connection?.TypeLabel) switch
            {
                (true, "Ethernet") => Icons.NetworkWired,
                (true, _) => Icons.PublicIpAddress,
                _ => Icons.NetworkOffline,
            };
            items.Add(StatusItem("Available networks", subtitle, "Nearby Wi-Fi", icon));
        }
        else if (!wifiStatus.HasWifiAdapter)
        {
            items.Add(StatusItem("Wi-Fi radio", "No Wi-Fi adapter detected on this device", "Nearby Wi-Fi", Icons.NetworkOffline));
        }
        else if (!WifiStatusSnapshot.CanScanWith(wifiStatus.AccessStatus))
        {
            var message = BuildWifiAccessMessage(wifiStatus.AccessStatus);
            items.Add(
                wifiStatus.AccessStatus == WifiAccessState.Unknown
                    ? ActionItem(
                        "Available networks", message, "Nearby Wi-Fi", "Request Wi-Fi access", this.RequestWifiAccess, Icons.Location)
                    : StatusItem("Available networks", message, "Nearby Wi-Fi", Icons.Network));
        }
        else
        {
            var isScanning = wifiStatus.IsScanning;

            if (isScanning)
            {
                var refreshMessage = wifiStatus.Networks.Count == 0
                    ? "Scanning for nearby Wi-Fi networks..."
                    : "Refreshing nearby Wi-Fi networks in the background";
                items.Add(StatusItem("Nearby networks", refreshMessage, "Nearby Wi-Fi", Icons.Refresh));
            }

            if (wifiStatus.Networks.Count == 0)
            {
                var emptyMessage = wifiStatus switch
                {
                    { IsScanning: true } => "Nearby Wi-Fi networks will appear here when the scan finishes",
                    { ScanFailed: true } => "Windows could not list nearby Wi-Fi networks. Try Rescan Wi-Fi",
                    _ => "No visible Wi-Fi networks found",
                };
                items.Add(
                    StatusItem("Available networks", emptyMessage, "Nearby Wi-Fi", isScanning ? Icons.Refresh : Icons.NetworkOffline));
            }
            else
            {
                foreach (var network in wifiStatus.Networks)
                {
                    items.Add(this.CreateNetworkItem(network));
                }
            }
        }

        items.Add(SeparatorItem("Actions"));
        items.Add(this._radioToggle.UpdatePageItem(status.Radio));

        if (!wifiIsOff && wifiStatus.HasWifiAdapter && !WifiStatusSnapshot.CanScanWith(wifiStatus.AccessStatus))
        {
            items.Add(
                ActionItem(
                    "Request or retry Wi-Fi access", "Allow Windows to list nearby networks, or retry after changing Location settings",
                    "Actions", "Request Wi-Fi access", this.RequestWifiAccess, Icons.Location));
            items.Add(
                ActionItem(
                    "Open location privacy settings", "Wi-Fi scans require location consent on modern Windows builds", "Actions",
                    "Location settings",
                    () => this.Service.OpenUri("ms-settings:privacy-location")
                        ? CommandResult.Hide()
                        : KeepOpenToast("Windows could not open Location settings."), Icons.Settings));
        }

        if (!wifiIsOff && wifiStatus.HasWifiAdapter && WifiStatusSnapshot.CanScanWith(wifiStatus.AccessStatus))
        {
            items.Add(
                ActionItem(
                    "Rescan Wi-Fi", string.Empty, "Actions", "Rescan Wi-Fi", () =>
                    {
                        this.Service.RefreshWifiScan();
                        var started = this.Service.QueueWifiScan(this.OnWifiScanUpdated, forceRefresh: true);
                        this.RefreshIfChanged();
                        this.NotifyStateChanged();
                        return KeepOpenToast(
                            started ? "Refreshing nearby Wi-Fi networks..." :
                            this.Service.IsWifiScanInProgress() ? "A Wi-Fi scan is already running." :
                            "Windows could not start a Wi-Fi scan.");
                    }, Icons.Refresh));
        }

        items.Add(this.CreateWifiSettingsItem());
        items.Add(this.CreateKnownNetworksItem());

        return [.. items];
    }

    internal ListItem? Restore(string id)
    {
        return id switch
        {
            CommandIds.Actions.NetworkSpeedTest => this.CreateSpeedTestItem(),
            CommandIds.Actions.WifiSettings => this.CreateWifiSettingsItem(),
            CommandIds.Actions.WifiKnownNetworks => this.CreateKnownNetworksItem(),
            _ => this.ConnectVpn.Restore(id),
        };
    }

    private ListItem CreateSpeedTestItem()
    {
        return ActionItem(
            "Internet speed test", "Open Cloudflare Speed Test in your browser", "Connection", "Open speed test", this.OpenSpeedTest,
            Icons.SpeedTest, CommandIds.Actions.NetworkSpeedTest);
    }

    private ListItem CreateWifiSettingsItem()
    {
        return ActionItem(
            "Open Wi-Fi settings", string.Empty, "Actions", "Wi-Fi settings", this.OpenWifiSettings, Icons.Settings,
            CommandIds.Actions.WifiSettings);
    }

    private ListItem CreateKnownNetworksItem()
    {
        return ActionItem(
            "Manage known networks", string.Empty, "Actions", "Known networks",
            () => this.Service.OpenUri("ms-settings:network-wifisettings")
                ? CommandResult.Hide()
                : KeepOpenToast("Windows could not open known network settings."), Icons.Settings, CommandIds.Actions.WifiKnownNetworks);
    }

    internal void RefreshIfChanged(bool startScan = false)
    {
        lock (this._statusGate)
        {
            if (this._status is null || !this.ApplyStatus(this.ReadStatus(startScan)))
            {
                return;
            }
        }

        this.RefreshSoft();
    }

    internal void UpdateWifiRadioStatus(RadioControl.Status status)
    {
        bool startScan;
        lock (this._statusGate)
        {
            if (this._wifiRadioStatus == status)
            {
                return;
            }

            startScan = status.ToggleTarget == RadioState.Off && this._wifiRadioStatus.ToggleTarget != RadioState.Off;
            if (startScan)
            {
                this.Service.ResetWifiScan();
            }

            this._wifiRadioStatus = status;
            this._wifiToggleContextItem.Icon = Icons.WifiRadio(status.IsOn);
        }

        this.RefreshIfChanged(startScan);
    }

    private bool ApplyStatus(NetworkPageStatus status)
    {
        var previous = this._status;
        if (previous is not null && status.SameAs(previous))
        {
            return false;
        }

        this._status = status;
        return this._items.Update(this.BuildItems(status), sameOrder: previous is null || status.HasSameTargets(previous));
    }

    private NetworkPageStatus ReadStatus(bool startScan)
    {
        var adapters = this.Service.GetActiveNetworkAdapters(out var hasInternetAccess);
        var wifi = this._wifiRadioStatus.ToggleTarget == RadioState.On
            ? new WifiStatusSnapshot(true, WifiAccessState.Unknown, false, [])
            : this.Service.GetWifiStatus();
        if (startScan
            && this._wifiRadioStatus.ToggleTarget != RadioState.On
            && wifi.HasWifiAdapter
            && WifiStatusSnapshot.CanScanWith(wifi.AccessStatus)
            && this.Service.QueueWifiScan(this.OnWifiScanUpdated))
        {
            wifi = wifi with { IsScanning = true };
        }

        return new(adapters, wifi, this._wifiRadioStatus, hasInternetAccess);
    }

    public IContextItem[] GetConnectionActions()
    {
        return
        [
            ContextCommand(
                "Network & internet settings", string.Empty, "Connection", "Network settings", this.OpenNetworkSettings, Icons.Settings),
            ContextCommand(
                "Diagnose network problems", string.Empty, "Connection", "Diagnose network problems",
                () => this.Service.OpenTroubleshooter("ms-contact-support://?ActivationType=NetworkDiagnostics")
                    ? CommandResult.Hide()
                    : KeepOpenToast("Windows could not open network troubleshooting."), Icons.Troubleshooting),
            ContextSeparator(),
            ContextCommand(
                "Copy local IP address", string.Empty, "Connection", "Copy IP address", this.CopyLocalAddress, Icons.Copy,
                Windows.System.VirtualKey.C),
            this.PublicIpAddress.CreateCopyContextItem(),
            this.PublicIpAddress.CreateSettingsContextItem(),
            ContextCommand(
                "Internet speed test", "Open Cloudflare Speed Test in your browser", "Connection", "Open speed test", this.OpenSpeedTest,
                Icons.SpeedTest, Windows.System.VirtualKey.S),
            ContextSeparator(),
            .. this.RadioActions,
        ];
    }

    internal ListItem CopyLocalAddressCommand()
    {
        return ActionItem(
            "Copy local IP address", string.Empty, "Connection", "Copy IP address", this.CopyLocalAddress, Icons.Copy,
            CommandIds.Actions.CopyLocalIp);
    }

    internal ListItem CreateLocalIpDockItem(Action<string?> updateAddress)
    {
        var item = ActionItem(
            LocalIpDockTitle, "No local address", "Connection", "Copy local IP address", this.CopyLocalAddress, Icons.NetworkWired,
            CommandIds.Actions.CopyLocalIpFromDock);
        item.MoreCommands =
        [
            ContextCommand(
                "Refresh local IP address", "Read the current address from Windows", "Connection", "Refresh local IP address", () =>
                {
                    var address = this.Service.GetNetworkStatus().LocalAddress;
                    updateAddress(address);
                    return KeepOpenToast(address is null ? "No current local IP address is available." : "Local IP address refreshed.");
                }, Icons.Refresh),
            ContextCommand(
                "Copy local IPv6 address", "Copy an IPv6 address from an active adapter", "Connection", "Copy local IPv6 address",
                () => this.CopyLocalAddress(this.Service.GetActiveNetworkAdapters(), ipv6Only: true), Icons.Copy),
            new CommandContextItem(new LocalIpAddressPage(this.Service)) { Title = "Choose adapter...", Icon = Icons.NetworkWired },
        ];
        return item;
    }

    private ListItem CreateLocalAddressItem(ActiveNetworkAdapterSnapshot? current, IReadOnlyList<ActiveNetworkAdapterSnapshot> adapters)
    {
        return current?.LocalAddress is string address
            ? ActionItem(
                "Local IP address", $"{address} - {current.Name}", "Connection", "Copy IP address",
                () => KeepOpenToast(this.Service.CopyTextToClipboard("local IP address", address)), Icons.Copy,
                CommandIds.Actions.CopyLocalIp)
            : ActionItem(
                "Local IP address",
                adapters.Any(adapter => adapter.LocalAddress is not null)
                    ? "Choose an adapter to copy its address"
                    : "No local address available", "Connection", "Copy IP address", this.CopyLocalAddress, Icons.Copy,
                CommandIds.Actions.CopyLocalIp);
    }

    private CommandResult CopyLocalAddress()
    {
        return this.CopyLocalAddress(this.Service.GetActiveNetworkAdapters(), ipv6Only: false);
    }

    private CommandResult CopyLocalAddress(IReadOnlyList<ActiveNetworkAdapterSnapshot> adapters, bool ipv6Only)
    {
        var label = ipv6Only ? "local IPv6 address" : "local IP address";
        var current = SystemCenterService.GetCurrentAdapter(adapters);
        var address = ipv6Only ? current?.LocalIpv6Address : current?.LocalAddress;
        if (address is not null)
        {
            return KeepOpenToast(this.Service.CopyTextToClipboard(label, address));
        }

        if (!adapters.Any(adapter => (ipv6Only ? adapter.LocalIpv6Address : adapter.LocalAddress) is not null))
        {
            return KeepOpenToast($"No active network adapter has a {label}.");
        }

        return CommandResult.Confirm(
            new ConfirmationArgs
            {
                Title = "Choose a network adapter",
                Description = $"Select the adapter whose {label} you want to copy.",
                PrimaryCommand = new LocalIpAddressPage(this.Service, ipv6Only),
            });
    }

    private CommandResult OpenSpeedTest()
    {
        return this.Service.OpenUri("https://speed.cloudflare.com/")
            ? CommandResult.Hide()
            : KeepOpenToast("Windows could not open the speed test.");
    }

    private CommandResult OpenNetworkSettings()
    {
        return this.Service.OpenUri("ms-settings:network-status")
            ? CommandResult.Hide()
            : KeepOpenToast("Windows could not open Network settings.");
    }

    private CommandResult RequestWifiAccess()
    {
        var message = this.Service.RequestWifiAccess();
        this.RefreshIfChanged(startScan: true);
        this.NotifyStateChanged(250);
        return KeepOpenToast(message);
    }

    private static string BuildWifiAccessMessage(WifiAccessState accessState)
    {
        return accessState switch
        {
            WifiAccessState.DeniedBySystem => "Wi-Fi scanning is blocked by policy or missing location permission",
            WifiAccessState.DeniedByUser => "Location access was denied by the user",
            WifiAccessState.Unavailable => "Windows could not verify Wi-Fi access. Check Location privacy settings",
            _ => "Request Wi-Fi access to allow Windows to list nearby networks",
        };
    }

    private ListItem CreateNetworkItem(WifiNetworkOption network)
    {
        var state = network switch
        {
            { IsConnected: true } => "connected",
            { IsSecure: false } => "open",
            { IsKnownProfile: true } => "secured, saved",
            { RequiresWindowsSetup: true } => "set up in Windows",
            { NeedsPassword: true } => "password required",
            _ => "encrypted",
        };
        var subtitle = $"{network.SignalPercent}% signal, {state}";

        var page = new WifiNetworkPage(this.Service, network, this.OnWifiScanUpdated);
        var item = NavigationItem(page, network.Ssid, subtitle, "Nearby Wi-Fi", Icons.Wifi(network));
        item.MoreCommands = this.BuildNetworkCommands(network);
        item.Tags = BuildNetworkTags(network);

        return item;
    }

    private ListItem CreateAdapterItem(ActiveNetworkAdapterSnapshot adapter)
    {
        var item = NavigationItem(
            new NetworkAdapterPage(this.Service, adapter, this.StateChanged), adapter.Name, adapter.Subtitle, "Active Adapters",
            Icons.NetworkAdapter(adapter));
        item.MoreCommands = this.BuildAdapterCommands(adapter);
        item.Tags = BuildAdapterTags(adapter);
        return item;
    }

    private IContextItem[] BuildNetworkCommands(WifiNetworkOption network)
    {
        var commands = new List<IContextItem>();

        if (network.RequiresWindowsSetup && !network.IsConnected)
        {
            commands.Add(
                ContextCommand(
                    "Connect in Windows", "Open Windows Wi-Fi setup for this network", "Nearby Wi-Fi", "Connect in Windows",
                    this.OpenWifiSettings, Icons.Settings));
        }
        else if (network.NeedsPassword)
        {
            commands.Add(
                new CommandContextItem(new WifiPasswordPage(this.Service, network, this.OnWifiScanUpdated))
                {
                    Title = "Connect", Subtitle = $"Enter the password for {network.Ssid}", Icon = Icons.NetworkSecure,
                });
        }
        else
        {
            commands.Add(
                ContextCommand(
                    network.IsConnected ? "Disconnect" : "Connect",
                    network.IsConnected ? $"Disconnect from {network.Ssid}" : $"Join {network.Ssid}", "Nearby Wi-Fi",
                    network.IsConnected ? "Disconnect" : "Connect", () =>
                    {
                        var message = network.IsConnected ? this.Service.DisconnectFromWifi(network) : this.Service.ConnectToWifi(network);

                        this.RefreshIfChanged();
                        this.NotifyStateChanged(500);
                        return KeepOpenToast(message);
                    }, network.IsConnected ? Icons.Disconnect : Icons.Connect));
        }

        if (network.IsKnownProfile)
        {
            commands.Add(
                ContextCommand(
                    "Forget", $"Remove the saved profile for {network.Ssid}", "Nearby Wi-Fi", "Forget",
                    () => this.ConfirmForget(network, this.OnWifiScanUpdated), Icons.Settings));
        }

        commands.Add(ContextSeparator());
        commands.Add(
            ContextCommand(
                "Settings", "Open Wi-Fi settings", "Nearby Wi-Fi", "Wi-Fi settings",
                () => this.Service.OpenUri("ms-settings:network-wifi")
                    ? CommandResult.Hide()
                    : KeepOpenToast("Windows could not open Wi-Fi settings."), Icons.Settings));
        commands.Add(ContextSeparator());
        commands.AddRange(this.RadioActions);

        return [.. commands];
    }

    private IContextItem[] BuildAdapterCommands(ActiveNetworkAdapterSnapshot adapter)
    {
        var copyInfoItem = new CommandContextItem(new NetworkAdapterCopyPage(this.Service, adapter, this.StateChanged))
        {
            Title = "Copy info",
            Subtitle = "Copy IP, MAC, gateway, and DNS details",
            Icon = Icons.Copy,
            MoreCommands = this.BuildAdapterCopyCommands(adapter),
        };

        return
        [
            copyInfoItem,
            ContextSeparator(),
            ContextCommand(
                "Settings", $"Open network settings for {adapter.Name}", "Active Adapters", "Network settings", this.OpenNetworkSettings,
                Icons.Settings),
            ContextSeparator(),
            ContextCommand(
                "Connections", "Open the classic Network Connections panel", "Active Adapters", "Connections",
                () => this.Service.OpenNetworkConnections()
                    ? CommandResult.Hide()
                    : KeepOpenToast("Windows could not open Network Connections."), Icons.Settings),
        ];
    }

    private IContextItem[] BuildAdapterCopyCommands(ActiveNetworkAdapterSnapshot adapter)
    {
        var commands = new List<IContextItem>();

        foreach (var field in NetworkAdapterCopyHelper.GetCopyFields(adapter))
        {
            commands.Add(
                ContextCommand(
                    field.Title, string.Empty, "Copy", field.Title,
                    () => KeepOpenToast(this.Service.CopyTextToClipboard(field.Label, field.Value)), Icons.Copy));
        }

        commands.Add(ContextSeparator());
        commands.Add(
            ContextCommand(
                "Copy all", string.Empty, "Copy", "Copy all",
                () => KeepOpenToast(this.Service.CopyTextToClipboard("network info", NetworkAdapterCopyHelper.BuildAllInfo(adapter))),
                Icons.Copy));

        return [.. commands];
    }

    private static ITag[] BuildNetworkTags(WifiNetworkOption network)
    {
        var tags = new List<ITag>
        {
            TagItem($"{network.SignalPercent}%", Icons.Wifi(network), "Signal strength"),
            TagItem(network.IsSecure ? "Secure" : "Open", network.IsSecure ? Icons.NetworkSecure : Icons.Wifi(network)),
        };

        if (network.IsConnected)
        {
            tags.Add(TagItem("Connected", Icons.Connect));
        }

        if (network.IsKnownProfile)
        {
            tags.Add(TagItem("Saved", Icons.CheckboxChecked));
        }

        return [.. tags];
    }

    private static ITag[] BuildAdapterTags(ActiveNetworkAdapterSnapshot adapter)
    {
        var tags = new List<ITag> { TagItem(adapter.TypeLabel, Icons.NetworkAdapter(adapter)), };

        if (adapter.IsInternetConnection)
        {
            tags.Add(TagItem("Current connection", Icons.CheckboxChecked));
        }

        return [.. tags];
    }

    private void OnWifiScanUpdated()
    {
        this.RefreshIfChanged(startScan: true);
        this.NotifyStateChanged(250);
    }

    private sealed record NetworkPageStatus(
        IReadOnlyList<ActiveNetworkAdapterSnapshot> Adapters,
        WifiStatusSnapshot Wifi,
        RadioControl.Status Radio,
        bool HasInternetAccess)
    {
        internal bool HasSameTargets(NetworkPageStatus other)
        {
            return this.Adapters.Select(adapter => adapter.Id).SequenceEqual(other.Adapters.Select(adapter => adapter.Id))
                   && this.Wifi.Networks.Count == other.Wifi.Networks.Count
                   && this.Wifi.Networks.Zip(other.Wifi.Networks).All(pair => pair.First.Matches(pair.Second));
        }

        internal bool SameAs(NetworkPageStatus other)
        {
            return this.Radio == other.Radio
                   && this.HasInternetAccess == other.HasInternetAccess
                   && this.Wifi == (other.Wifi with { Networks = this.Wifi.Networks })
                   && this.Wifi.Networks.SequenceEqual(other.Wifi.Networks)
                   && this.Adapters.Count == other.Adapters.Count
                   && this.Adapters.Zip(other.Adapters).All(pair => SameAdapter(pair.First, pair.Second));
        }

        private static bool SameAdapter(ActiveNetworkAdapterSnapshot first, ActiveNetworkAdapterSnapshot second)
        {
            return first
                   == (second with
                   {
                       IPv4Addresses = first.IPv4Addresses,
                       IPv6Addresses = first.IPv6Addresses,
                       GatewayAddresses = first.GatewayAddresses,
                       DnsServers = first.DnsServers,
                   })
                   && first.IPv4Addresses.SequenceEqual(second.IPv4Addresses)
                   && first.IPv6Addresses.SequenceEqual(second.IPv6Addresses)
                   && first.GatewayAddresses.SequenceEqual(second.GatewayAddresses)
                   && first.DnsServers.SequenceEqual(second.DnsServers);
        }
    }
}
