// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class NetworkAdapterCopyPage : SystemCenterListPage
{
    private readonly string _adapterId;

    public NetworkAdapterCopyPage(SystemCenterService service, ActiveNetworkAdapterSnapshot adapter, Action? stateChanged = null)
        : base(service, stateChanged)
    {
        this._adapterId = adapter.Id;

        this.Icon = Icons.Copy;
        this.Title = $"Copy {adapter.Name}";
        this.Name = "Copy info";
        this.PlaceholderText = $"Search copy actions for {adapter.Name}";
    }

    public override IListItem[] GetItems()
    {
        var adapter = this.Service.GetActiveNetworkAdapters().FirstOrDefault(candidate => string.Equals(
            candidate.Id, this._adapterId, StringComparison.OrdinalIgnoreCase));
        if (adapter is null)
        {
            return [StatusItem("Adapter disconnected", string.Empty, "Overview", Icons.NetworkOffline)];
        }

        var items = new List<IListItem>();
        items.Add(SeparatorItem("Copy"));

        foreach (var field in NetworkAdapterCopyHelper.GetCopyFields(adapter))
        {
            if (string.IsNullOrWhiteSpace(field.Value))
            {
                continue;
            }

            items.Add(
                ActionItem(
                    field.Title, string.Empty, "Copy", field.Title,
                    () => KeepOpenToast(this.Service.CopyTextToClipboard(field.Label, field.Value)), Icons.Copy));
        }

        items.Add(
            ActionItem(
                "Copy all", string.Empty, "Copy", "Copy all",
                () => KeepOpenToast(this.Service.CopyTextToClipboard("network info", NetworkAdapterCopyHelper.BuildAllInfo(adapter))),
                Icons.Copy));

        return [.. items];
    }
}
