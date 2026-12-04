// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class WifiNetworkPage : SystemCenterListPage
{
    private readonly WifiNetworkOption _fallbackNetwork;
    private readonly Lock _statusGate = new();
    private readonly LiveListItems _items = new();
    private WifiNetworkOption? _currentNetwork;

    public WifiNetworkPage(SystemCenterService service, WifiNetworkOption network, Action? stateChanged = null)
        : base(service, stateChanged)
    {
        this._fallbackNetwork = network;

        this.Icon = Icons.Wifi(network);
        this.Title = network.Ssid;
        this.Name = "Network options";
        this.PlaceholderText = $"Search actions for {network.Ssid}";
    }

    public override IListItem[] GetItems()
    {
        lock (this._statusGate)
        {
            var wifiStatus = this.Service.GetWifiStatus();
            this.ApplyStatus(wifiStatus.Networks.FirstOrDefault(this._fallbackNetwork.Matches));
            if (wifiStatus.HasWifiAdapter && WifiStatusSnapshot.CanScanWith(wifiStatus.AccessStatus))
            {
                this.Service.QueueWifiScan(this.OnNetworkChanged);
            }

            return this._items.Items!;
        }
    }

    private IListItem[] BuildItems(WifiNetworkOption? currentNetwork)
    {
        if (currentNetwork is null)
        {
            return
            [
                StatusItem(this.Title, "This network is no longer visible on the selected adapter.", "Overview", Icons.NetworkOffline),
                ActionItem("Open Wi-Fi settings", string.Empty, "Actions", "Wi-Fi settings", this.OpenWifiSettings, Icons.Settings),
            ];
        }

        var icon = Icons.Wifi(currentNetwork);
        if (this.Icon.Dark?.Icon != icon.Dark?.Icon)
        {
            this.Icon = icon;
        }

        var items = new List<IListItem>();
        items.Add(SeparatorItem("Actions"));

        if (currentNetwork.RequiresWindowsSetup && !currentNetwork.IsConnected)
        {
            items.Add(
                ActionItem(
                    "Connect in Windows", "Use Windows Wi-Fi setup for this network", "Actions", "Connect in Windows",
                    this.OpenWifiSettings, Icons.Settings));
        }
        else if (currentNetwork.NeedsPassword)
        {
            items.Add(
                NavigationItem(
                    new WifiPasswordPage(this.Service, currentNetwork, this.OnNetworkChanged), "Connect",
                    $"Enter the password for {currentNetwork.Ssid}", "Actions", Icons.NetworkSecure));
        }
        else
        {
            items.Add(
                ActionItem(
                    currentNetwork.IsConnected ? "Disconnect" : "Connect",
                    currentNetwork.IsConnected ? $"Disconnect from {currentNetwork.Ssid}" : $"Join {currentNetwork.Ssid}", "Actions",
                    currentNetwork.IsConnected ? "Disconnect" : "Connect", () =>
                    {
                        var message = currentNetwork.IsConnected
                            ? this.Service.DisconnectFromWifi(currentNetwork)
                            : this.Service.ConnectToWifi(currentNetwork);
                        this.OnNetworkChanged();
                        return KeepOpenToast(message);
                    }, currentNetwork.IsConnected ? Icons.Disconnect : Icons.Connect));
        }

        if (currentNetwork.IsKnownProfile)
        {
            items.Add(
                ActionItem(
                    "Forget", $"Remove the saved profile for {currentNetwork.Ssid}", "Actions", "Forget",
                    () => this.ConfirmForget(currentNetwork, this.OnNetworkChanged), Icons.Settings));
        }

        items.Add(
            ActionItem(
                "Settings", "Open Wi-Fi settings", "Actions", "Wi-Fi settings",
                () => this.Service.OpenUri("ms-settings:network-wifi")
                    ? CommandResult.Hide()
                    : KeepOpenToast("Windows could not open Wi-Fi settings."), Icons.Settings));

        items.Add(
            ActionItem(
                "Known networks", string.Empty, "Actions", "Known networks",
                () => this.Service.OpenUri("ms-settings:network-wifisettings")
                    ? CommandResult.Hide()
                    : KeepOpenToast("Windows could not open known network settings."), Icons.Settings));

        items.Add(
            ActionItem(
                "Rescan", string.Empty, "Actions", "Rescan", () =>
                {
                    this.Service.RefreshWifiScan();
                    var started = this.Service.QueueWifiScan(this.OnNetworkChanged, forceRefresh: true);
                    return KeepOpenToast(
                        started ? "Refreshing nearby Wi-Fi networks..." :
                        this.Service.IsWifiScanInProgress() ? "A Wi-Fi scan is already running." : "Windows could not start a Wi-Fi scan.");
                }, Icons.Refresh));

        items.Add(SeparatorItem("Overview"));
        items.Add(StatusItem("SSID", currentNetwork.Ssid, "Overview", Icons.Wifi(currentNetwork)));
        items.Add(
            StatusItem(
                "Status", BuildStatus(currentNetwork), "Overview",
                currentNetwork.IsConnected ? Icons.Connect : Icons.Wifi(currentNetwork)));
        items.Add(StatusItem("Signal", $"{currentNetwork.SignalPercent}% signal", "Overview", Icons.Wifi(currentNetwork)));
        items.Add(
            StatusItem(
                "Security", currentNetwork.IsSecure ? "Secured network" : "Open network", "Overview",
                currentNetwork.IsSecure ? Icons.NetworkSecure : Icons.Wifi(currentNetwork)));
        items.Add(
            StatusItem(
                "Saved profile", currentNetwork.IsKnownProfile ? "Saved in Windows" : "Not saved", "Overview",
                Icons.Checkbox(currentNetwork.IsKnownProfile)));

        return [.. items];
    }

    private bool ApplyStatus(WifiNetworkOption? network)
    {
        if (this._items.Items is not null && network == this._currentNetwork)
        {
            return false;
        }

        this._currentNetwork = network;
        return this._items.Update(this.BuildItems(network));
    }

    private void OnNetworkChanged()
    {
        bool changed;
        lock (this._statusGate)
        {
            changed = this._items.Items is not null
                      && this.ApplyStatus(this.Service.GetWifiStatus().Networks.FirstOrDefault(this._fallbackNetwork.Matches));
        }

        if (changed)
        {
            this.RefreshSoft();
        }

        this.NotifyStateChanged(250);
    }

    private static string BuildStatus(WifiNetworkOption network)
    {
        if (network.IsConnected)
        {
            return "Connected";
        }

        if (network.RequiresWindowsSetup)
        {
            return "Set up in Windows Wi-Fi settings";
        }

        if (network.NeedsPassword)
        {
            return "Password required";
        }

        return network.IsKnownProfile ? "Ready to connect" : "Available";
    }
}
