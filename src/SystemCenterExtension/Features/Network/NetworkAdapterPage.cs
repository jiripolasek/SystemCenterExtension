// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class NetworkAdapterPage : SystemCenterListPage
{
    private readonly string _adapterId;

    public NetworkAdapterPage(SystemCenterService service, ActiveNetworkAdapterSnapshot adapter, Action? stateChanged = null)
        : base(service, stateChanged)
    {
        this._adapterId = adapter.Id;

        this.Icon = Icons.NetworkAdapter(adapter);
        this.Title = adapter.Name;
        this.Name = "Adapter options";
        this.PlaceholderText = $"Search actions for {adapter.Name}";
    }

    public override IListItem[] GetItems()
    {
        var items = new List<IListItem>();
        var adapter = this.Service.GetActiveNetworkAdapters().FirstOrDefault(candidate => string.Equals(
            candidate.Id, this._adapterId, StringComparison.OrdinalIgnoreCase));
        if (adapter is null)
        {
            return [StatusItem("Adapter disconnected", string.Empty, "Overview", Icons.NetworkOffline)];
        }

        this.Icon = Icons.NetworkAdapter(adapter);

        items.Add(SeparatorItem("Actions"));
        var copyInfoItem = NavigationItem(
            new NetworkAdapterCopyPage(this.Service, adapter, this.StateChanged), "Copy info", "Copy IP, MAC, gateway, and DNS details",
            "Actions", Icons.Copy);
        copyInfoItem.MoreCommands = this.BuildCopyCommands(adapter);
        items.Add(copyInfoItem);
        items.Add(
            ActionItem(
                "Settings", "Open network settings", "Actions", "Network settings",
                () => this.Service.OpenUri("ms-settings:network-status")
                    ? CommandResult.Hide()
                    : KeepOpenToast("Windows could not open Network settings."), Icons.Settings));
        items.Add(
            ActionItem(
                "Connections", "Open the classic Network Connections panel", "Actions", "Connections",
                () => this.Service.OpenNetworkConnections()
                    ? CommandResult.Hide()
                    : KeepOpenToast("Windows could not open Network Connections."), Icons.Settings));

        items.Add(SeparatorItem("Overview"));
        items.Add(StatusItem("Adapter", adapter.Name, "Overview", Icons.NetworkAdapter(adapter)));
        items.Add(StatusItem("Type", adapter.TypeLabel, "Overview", Icons.NetworkAdapter(adapter)));
        if (adapter.LinkSpeedText is string speed)
        {
            items.Add(StatusItem("Adapter link speed", speed, "Overview", Icons.NetworkAdapter(adapter)));
        }

        if (adapter.IsInternetConnection)
        {
            items.Add(StatusItem("Connection", "Current Windows connection", "Overview", Icons.CheckboxChecked));
        }

        items.Add(SeparatorItem("Network Info"));
        if (!string.IsNullOrWhiteSpace(adapter.MacAddress))
        {
            items.Add(StatusItem("MAC", adapter.MacAddress, "Network Info", Icons.Copy));
        }

        if (adapter.IPv4Addresses.Count > 0)
        {
            items.Add(StatusItem("IPv4", string.Join(", ", adapter.IPv4Addresses), "Network Info", Icons.NetworkAdapter(adapter)));
        }

        if (adapter.IPv6Addresses.Count > 0)
        {
            items.Add(StatusItem("IPv6", string.Join(", ", adapter.IPv6Addresses), "Network Info", Icons.NetworkAdapter(adapter)));
        }

        if (adapter.GatewayAddresses.Count > 0)
        {
            items.Add(StatusItem("Gateway", string.Join(", ", adapter.GatewayAddresses), "Network Info", Icons.NetworkAdapter(adapter)));
        }

        if (adapter.DnsServers.Count > 0)
        {
            items.Add(StatusItem("DNS", string.Join(", ", adapter.DnsServers), "Network Info", Icons.NetworkAdapter(adapter)));
        }

        return [.. items];
    }

    private IContextItem[] BuildCopyCommands(ActiveNetworkAdapterSnapshot adapter)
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
}
