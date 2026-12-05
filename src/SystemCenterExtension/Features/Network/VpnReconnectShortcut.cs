// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.ComponentModel;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed class VpnReconnectShortcut
{
    private readonly Lock _gate = new();
    private readonly Action _commandsChanged;
    private readonly Func<VpnEndpoint, string?> _reconnect;
    private VpnEndpoint[] _active = [];
    private VpnEndpoint? _disconnected;
    private ListItem? _item;

    internal ListItem? Item
    {
        get
        {
            lock (this._gate)
            {
                return this._item;
            }
        }
    }

    internal VpnReconnectShortcut(Action commandsChanged, Func<VpnEndpoint, string?>? reconnect = null)
    {
        this._commandsChanged = commandsChanged;
        this._reconnect = reconnect ?? VpnConnections.ReconnectDisconnected;
    }

    internal void Refresh()
    {
        try
        {
            this.Observe(VpnConnections.GetActiveConnections());
        }
        catch (Win32Exception ex)
        {
            ExtensionErrors.Trace("Check disconnected VPN profiles", ex);
        }
    }

    internal void Observe(VpnEndpoint[] active)
    {
        bool changed;
        lock (this._gate)
        {
            var disconnected = this._active.Where(profile => !active.Any(profile.SameProfile)).DistinctBy(profile =>
                (profile.ProfileId, profile.Phonebook.ToUpperInvariant(), profile.Name.ToUpperInvariant())).Take(2).ToArray();
            this._active = active;

            var target = this._disconnected;
            if (disconnected.Length > 0)
            {
                target = disconnected is [{ HasProfileIdentity: true } profile] ? profile : null;
            }
            else if (target is not null && active.Any(target.SameProfile))
            {
                target = null;
            }

            changed = this.SetTarget(target);
        }

        if (changed)
        {
            this._commandsChanged();
        }
    }

    private CommandResult Reconnect(VpnEndpoint target)
    {
        lock (this._gate)
        {
            if (!ReferenceEquals(this._disconnected, target))
            {
                return Toast("The VPN connection changed. Search for Reconnect VPN again.");
            }
        }

        try
        {
            if (this._reconnect(target) is { } message)
            {
                return Toast(message);
            }

            bool changed;
            lock (this._gate)
            {
                changed = ReferenceEquals(target, this._disconnected) && this.SetTarget(null);
            }

            if (changed)
            {
                this._commandsChanged();
            }

            return Toast("The VPN profile is no longer available. Choose a profile in Connect VPN.");
        }
        catch (Win32Exception ex)
        {
            return Toast(ex.Message);
        }
    }

    private bool SetTarget(VpnEndpoint? target)
    {
        if (this._disconnected == target)
        {
            return false;
        }

        this._disconnected = target;
        this._item = target is null
            ? null
            : SystemCenterListPage.ActionItem(
                "Reconnect VPN", target.Name, "VPN", "Reconnect VPN", () => this.Reconnect(target), Icons.Vpn,
                CommandIds.Actions.VpnReconnect);
        return true;
    }

    private static CommandResult Toast(string message)
    {
        return SystemCenterToast.Create(message, CommandResult.KeepOpen());
    }
}
