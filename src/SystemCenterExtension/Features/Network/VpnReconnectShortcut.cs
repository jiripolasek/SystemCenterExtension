// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.ComponentModel;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class VpnReconnectShortcut : ListItem
{
    private const string CommandTitle = "Reconnect VPN";
    private readonly Lock _gate = new();
    private readonly Action _commandsChanged;
    private readonly Func<VpnEndpoint, string?> _reconnect;
    private readonly CommandPickerPage _picker;
    private readonly List<VpnEndpoint> _disconnectedProfiles = [];
    private VpnEndpoint[] _active = [];
    private ShortcutState? _state;

    internal ListItem? Item => Volatile.Read(ref this._state) is null ? null : this;

    public override ICommand? Command => Volatile.Read(ref this._state)?.Command ?? this._picker;

    public override string Subtitle => Volatile.Read(ref this._state)?.Subtitle ?? "No disconnected VPNs";

    internal VpnReconnectShortcut(Action commandsChanged, Func<VpnEndpoint, string?>? reconnect = null)
    {
        this._commandsChanged = commandsChanged;
        this._reconnect = reconnect ?? VpnConnections.ReconnectDisconnected;
        this._picker = new CommandPickerPage(
            CommandIds.Actions.VpnReconnect, CommandTitle, "Choose VPN", "Search disconnected VPNs", Icons.Vpn, this.GetPickerItems);
        this.Title = CommandTitle;
        this.Icon = Icons.Vpn;
        this.Section = "VPN";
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
        ShortcutState? previous;
        lock (this._gate)
        {
            var changed = this._disconnectedProfiles.RemoveAll(profile => active.Any(profile.SameProfile)) > 0;
            foreach (var profile in this._active)
            {
                if (profile.HasProfileIdentity && !active.Any(profile.SameProfile) && !this._disconnectedProfiles.Any(profile.SameProfile))
                {
                    this._disconnectedProfiles.Add(profile);
                    changed = true;
                }
            }

            this._active = active;
            if (!changed)
            {
                return;
            }

            previous = this.UpdateState();
        }

        this.NotifyChanged(previous);
    }

    private CommandResult Reconnect(VpnEndpoint target, bool requireSingleProfile = false)
    {
        lock (this._gate)
        {
            if ((requireSingleProfile && this._disconnectedProfiles.Count != 1)
                || !this._disconnectedProfiles.Any(profile => ReferenceEquals(profile, target)))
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

            ShortcutState? previous = null;
            lock (this._gate)
            {
                if (this._disconnectedProfiles.RemoveAll(profile => ReferenceEquals(profile, target)) > 0)
                {
                    previous = this.UpdateState();
                }
            }

            if (previous is not null)
            {
                this.NotifyChanged(previous);
            }

            return Toast("The VPN profile is no longer available. Choose a profile in Connect VPN.");
        }
        catch (Win32Exception ex)
        {
            return Toast(ex.Message);
        }
    }

    private ShortcutState? UpdateState()
    {
        ShortcutState? next = this._disconnectedProfiles switch
        {
            [] => null,
            [var profile] => new(
                new ResultCommand(CommandTitle, () => this.Reconnect(profile, requireSingleProfile: true))
                {
                    Id = CommandIds.Actions.VpnReconnect, Icon = Icons.Vpn
                }, profile.Name),
            _ => new(this._picker, $"Choose from {this._disconnectedProfiles.Count} disconnected VPNs"),
        };

        // A host holding this result can read both properties from the first notification.
        return Interlocked.Exchange(ref this._state, next);
    }

    private IListItem[] GetPickerItems()
    {
        lock (this._gate)
        {
            return this._disconnectedProfiles.OrderBy(profile => profile.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(profile => profile.Phonebook, StringComparer.OrdinalIgnoreCase).Select(profile => SystemCenterListPage.ActionItem(
                    profile.Name, profile.AllUsers ? "All users" : "Current user", "VPN", "Reconnect", () => this.Reconnect(profile),
                    Icons.Vpn)).ToArray();
        }
    }

    private void NotifyChanged(ShortcutState? previous)
    {
        var current = Volatile.Read(ref this._state);
        if (!ReferenceEquals(previous?.Command ?? this._picker, current?.Command ?? this._picker))
        {
            this.OnPropertyChanged(nameof(this.Command));
        }

        if (previous?.Subtitle != current?.Subtitle)
        {
            this.OnPropertyChanged(nameof(this.Subtitle));
        }

        this._picker.Refresh();
        if ((previous is null) != (current is null))
        {
            this._commandsChanged();
        }
    }

    private static CommandResult Toast(string message)
    {
        return SystemCenterToast.Create(message, CommandResult.KeepOpen());
    }

    private sealed record ShortcutState(ICommand Command, string Subtitle);
}
