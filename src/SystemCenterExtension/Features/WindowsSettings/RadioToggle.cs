// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.Devices.Radios;

namespace JPSoftworks.SystemCenterExtension;

internal sealed class RadioToggle
{
    private const string Section = "Actions";
    private static readonly SemaphoreSlim WifiGate = new(1, 1);
    private static readonly SemaphoreSlim BluetoothGate = new(1, 1);
    private readonly RadioKind _kind;
    private readonly string _name;
    private readonly Func<bool?, IconInfo> _icon;
    private readonly Action _refresh;
    private readonly ListItem _pageItem;
    private RadioControl.Status? _status;

    private string CommandId => this._kind == RadioKind.WiFi ? CommandIds.Actions.WifiToggle : CommandIds.Actions.BluetoothToggle;

    internal RadioToggle(RadioKind kind, Func<bool?, IconInfo> icon, Action refresh)
    {
        this._kind = kind;
        this._name = RadioControl.Name(kind);
        this._icon = icon;
        this._refresh = refresh;
        this._pageItem = SystemCenterListPage.StatusItem($"{this._name} radio", string.Empty, Section, icon(null));
    }

    internal ListItem CreateHomeItem()
    {
        return WindowsToggleCommands.Toggle(this.CommandId, this._name, this._icon(null), () => this.Change(null));
    }

    internal ListItem UpdatePageItem(RadioControl.Status status, IconInfo? statusIcon = null)
    {
        var icon = status.ToggleTarget is null && statusIcon is not null ? statusIcon : this._icon(status.IsOn);
        if (this._status == status && LiveListItems.SameIcon(this._pageItem.Icon, icon))
        {
            return this._pageItem;
        }

        ListItem updated;
        if (status.ToggleTarget is RadioState target)
        {
            var turnOn = target == RadioState.On;
            var title = $"Turn {this._name} {(turnOn ? "on" : "off")}";
            updated = SystemCenterListPage.ActionItem(
                title, status.Description, Section, turnOn ? "Turn on" : "Turn off", () => this.Change(turnOn), icon,
                this.CommandId);
        }
        else
        {
            updated = SystemCenterListPage.StatusItem($"{this._name} radio", status.Description, Section, icon);
        }

        LiveListItems.UpdateItem(this._pageItem, updated);
        this._status = status;
        return this._pageItem;
    }

    private CommandResult Change(bool? enabled)
    {
        var gate = this._kind == RadioKind.WiFi ? WifiGate : BluetoothGate;
        return WindowsToggleCommands.Change(
            gate, () =>
            {
                try
                {
                    return RadioControl.SetEnabledAsync(this._kind, enabled).GetAwaiter().GetResult();
                }
                finally
                {
                    this._refresh();
                }
            });
    }
}
