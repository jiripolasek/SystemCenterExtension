// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class VpnConnectionsPage : SystemCenterListPage
{
    private readonly bool _connect;
    private readonly Lock _choicesGate = new();
    private VpnChoices? _choices;

    internal VpnConnectionsPage(SystemCenterService service, bool connect)
        : base(service)
    {
        this._connect = connect;
        this.Title = connect ? "Connect VPN..." : "Disconnect VPN...";
        this.Name = "Choose VPN";
        this.Id = connect ? CommandIds.Pages.VpnConnect : CommandIds.Pages.VpnDisconnect;
        this.PlaceholderText = "Search VPN connections";
        this.Icon = Icons.Vpn;
    }

    public override IListItem[] GetItems()
    {
        VpnChoices choices;
        lock (this._choicesGate)
        {
            this._choices = choices = this.ReadChoices();
        }

        var items = new List<IListItem>();
        if (choices.Error is { } error)
        {
            items.Add(StatusItem("VPN connections unavailable", error, "VPN", this.Icon));
        }
        else
        {
            foreach (var choice in choices.Endpoints)
            {
                items.Add(this.CreateChoice(choice, this._connect ? "Disconnected" : "Connected"));
            }

            if (choices.Endpoints.Length == 0)
            {
                items.Add(
                    StatusItem(
                        this._connect ? "No VPN profiles available to connect" : "No active VPN connections", string.Empty, "VPN",
                        this.Icon));
            }
        }

        items.Add(this.CreateSettingsItem());
        return items.ToArray();
    }

    internal ListItem? Restore(string id)
    {
        if (id == CommandIds.Actions.VpnSettings)
        {
            return this.CreateSettingsItem();
        }

        if (!this._connect || !id.StartsWith(CommandIds.Actions.VpnConnectProfilePrefix, StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            var matches = VpnConnections.GetSavedProfiles().Where(profile => ConnectId(profile) == id).Take(2).ToArray();
            return matches is [var profile] ? this.CreateChoice(profile, "Saved profile") : null;
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    private static string ConnectId(VpnEndpoint profile)
    {
        if (!profile.HasProfileIdentity)
        {
            return string.Empty;
        }

        var book = SHA256.HashData(Encoding.UTF8.GetBytes(profile.Phonebook.ToUpperInvariant()));
        return $"{CommandIds.Actions.VpnConnectProfilePrefix}{profile.ProfileId:N}.{Convert.ToHexStringLower(book)}";
    }

    private ListItem CreateChoice(VpnEndpoint choice, string state)
    {
        var scope = choice.AllUsers ? "All users" : "Current user";
        var action = this._connect ? "Connect" : "Disconnect";
        var item = ActionItem(
            choice.Name, $"{state} - {scope}", "VPN", action, () => this.RunAction(() => VpnConnections.Change(choice, this._connect)),
            this.Icon, this._connect ? ConnectId(choice) : string.Empty);
        if (!this._connect && choice.CanReconnect)
        {
            item.MoreCommands =
            [
                ContextCommand(
                    "Reconnect", string.Empty, "VPN", "Reconnect", () => this.RunAction(() => VpnConnections.Reconnect(choice)),
                    Icons.Refresh),
            ];
        }

        return item;
    }

    private ListItem CreateSettingsItem()
    {
        return ActionItem(
            "Open VPN settings", string.Empty, "Settings", "Open VPN settings",
            () => this.Service.OpenUri("ms-settings:network-vpn")
                ? CommandResult.Hide()
                : KeepOpenToast("Windows could not open VPN settings."), Icons.Settings, CommandIds.Actions.VpnSettings);
    }

    internal void RefreshIfChanged()
    {
        lock (this._choicesGate)
        {
            if (this._choices is not { } previous)
            {
                return;
            }

            var choices = this.ReadChoices();
            if (choices.Error == previous.Error && choices.Endpoints.SequenceEqual(previous.Endpoints))
            {
                return;
            }

            this._choices = choices;
        }

        this.RefreshSoft();
    }

    private VpnChoices ReadChoices()
    {
        try
        {
            var choices = VpnConnections.GetChoices(this._connect).OrderBy(choice => choice.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(choice => choice.Phonebook, StringComparer.OrdinalIgnoreCase).ThenBy(choice => choice.SessionId).ToArray();
            return new(choices);
        }
        catch (Win32Exception ex)
        {
            return new([], ex.Message);
        }
    }

    private CommandResult RunAction(Func<string> action)
    {
        try
        {
            return KeepOpenToast(action());
        }
        catch (Win32Exception ex)
        {
            return KeepOpenToast(ex.Message);
        }
        finally
        {
            this.RefreshIfChanged();
        }
    }

    private sealed record VpnChoices(VpnEndpoint[] Endpoints, string? Error = null);
}
