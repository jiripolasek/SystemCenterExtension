// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class LocalIpAddressPage : SystemCenterListPage
{
    private readonly bool _ipv6Only;
    private readonly string _label;

    internal LocalIpAddressPage(SystemCenterService service, bool ipv6Only = false)
        : base(service)
    {
        this._ipv6Only = ipv6Only;
        this._label = ipv6Only ? "local IPv6 address" : "local IP address";
        this.Title = $"Copy {this._label}";
        this.Name = "Choose adapter";
        this.PlaceholderText = "Search network adapters";
        this.Icon = Icons.Network;
    }

    public override IListItem[] GetItems()
    {
        var items = this.Service.GetActiveNetworkAdapters().Select(adapter => (Adapter: adapter, Address: this.GetAddress(adapter)))
            .Where(item => item.Address is not null).Select(item => ActionItem(
                item.Adapter.Name, item.Address!, "Adapters", "Copy address", () => this.CopyAddress(item.Adapter.Id),
                Icons.NetworkAdapter(item.Adapter))).ToArray();
        return items.Length > 0
            ? items
            : [StatusItem($"No {this._label}", "No active adapter has an address to copy.", "Adapters", Icons.NetworkOffline)];
    }

    private CommandResult CopyAddress(string adapterId)
    {
        var adapter = this.Service.GetActiveNetworkAdapters().FirstOrDefault(candidate => candidate.Id == adapterId);
        return KeepOpenToast(this.Service.CopyTextToClipboard(this._label, this.GetAddress(adapter)));
    }

    private string? GetAddress(ActiveNetworkAdapterSnapshot? adapter)
    {
        return this._ipv6Only ? adapter?.LocalIpv6Address : adapter?.LocalAddress;
    }
}
