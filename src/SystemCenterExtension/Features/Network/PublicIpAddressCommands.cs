// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.Win32;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class PublicIpAddressCommands : IDisposable
{
    internal const string DockTitle = "Public IP";
    private const string SettingsPath = @"Software\SystemCenterExtension\PublicIpLookup";
    private const string ProviderValue = "Provider";
    private const string AutomaticPrefix = "automatic:";
    private const string CopyTitle = "Copy public IP address";
    private const string SettingsTitle = "Public IP lookup settings";

    private const string AutomaticDisclosure
        = "System Center contacts this provider now, at startup, and every 15 minutes while running, even if the band is unpinned.";

    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(15);

    private readonly Lock _gate = new();
    private readonly SystemCenterService _service;
    private readonly string _settingsPath;
    private readonly ResultCommand _copy;
    private readonly CommandPickerPage _copySetup;
    private readonly CommandPickerPage _refreshSetup;
    private readonly CommandPickerPage _ipv6Setup;
    private readonly CommandPickerPage _settings;
    private readonly Timer _refreshTimer;
    private readonly Dictionary<(PublicIpAddressProvider Provider, bool Ipv6Only), Task<string?>> _lookups = [];
    private CancellationTokenSource? _lookupCancellation;
    private string? _address;
    private bool _started;
    private bool _disposed;

    internal ListItem DockItem { get; }

    internal PublicIpAddressCommands(SystemCenterService service, string settingsPath = SettingsPath)
    {
        this._service = service;
        this._settingsPath = settingsPath;
        this._copy = new ResultCommand(CopyTitle, this.Copy) { Id = CommandIds.Actions.CopyPublicIp, Icon = Icons.Copy };
        this._copySetup = new CommandPickerPage(
            CommandIds.Pages.PublicIpSetup, "Choose a public IP provider", "Choose provider", "Search providers", Icons.PublicIpAddress,
            () => this.GetProviderItems(ProviderAction.Copy));
        this._refreshSetup = new CommandPickerPage(
            CommandIds.Pages.PublicIpRefreshSetup, "Choose a public IP provider", "Choose provider", "Search providers",
            Icons.PublicIpAddress, () => this.GetProviderItems(ProviderAction.Refresh));
        this._ipv6Setup = new CommandPickerPage(
            CommandIds.Pages.PublicIpv6Setup, "Choose a public IPv6 provider", "Choose provider", "Search providers", Icons.PublicIpAddress,
            () => this.GetProviderItems(ProviderAction.CopyIpv6));
        this._settings = new CommandPickerPage(
            CommandIds.Pages.PublicIpSettings, SettingsTitle, SettingsTitle, "Search providers", Icons.Settings,
            () => this.GetProviderItems(ProviderAction.Configure));
        var refresh = new ResultCommand("Refresh public IP address", this.Refresh) { Icon = Icons.Refresh };
        var copyIpv6 = new ResultCommand("Copy public IPv6 address", this.CopyIpv6) { Icon = Icons.Copy };
        this.DockItem = SystemCenterListPage.ActionItem(
            DockTitle, "Public IP address", "Connection", CopyTitle, this.CopyFromDock, Icons.PublicIpAddress,
            CommandIds.Actions.CopyPublicIpFromDock);
        this.DockItem.MoreCommands =
        [
            new CommandContextItem(refresh) { Title = refresh.Name, Icon = refresh.Icon },
            new CommandContextItem(copyIpv6) { Title = copyIpv6.Name, Icon = copyIpv6.Icon },
            this.CreateSettingsContextItem(),
        ];
        this._refreshTimer = new Timer(_ => ExtensionErrors.RunCallback("Refresh public IP address", this.RefreshAutomatically));
    }

    public void Dispose()
    {
        lock (this._gate)
        {
            if (this._disposed)
            {
                return;
            }

            this._disposed = true;
            this._refreshTimer.Dispose();
            this.CancelLookup();
        }
    }

    internal ListItem CreateCopyItem(bool forHome = false)
    {
        var item = new ListItem(this._copy)
        {
            Title = forHome ? CopyTitle : "Public IP address",
            Subtitle = "Look up your address using an external provider",
            Section = "Connection",
            Icon = Icons.Copy,
            MoreCommands = this.DockItem.MoreCommands,
        };
        return DockPinning.ForCommand(item);
    }

    internal CommandContextItem CreateCopyContextItem()
    {
        return new CommandContextItem(this._copy) { Title = CopyTitle, Icon = Icons.Copy };
    }

    internal CommandContextItem CreateSettingsContextItem()
    {
        return new CommandContextItem(this._settings) { Title = SettingsTitle, Icon = Icons.Settings };
    }

    internal void Start()
    {
        lock (this._gate)
        {
            if (this._disposed || this._started)
            {
                return;
            }

            this._started = true;
            this.ScheduleRefresh(this.ReadSettings().Automatic, TimeSpan.Zero);
        }
    }

    private CommandResult Copy()
    {
        return this.InvokeLookup(ProviderAction.Copy);
    }

    private CommandResult Refresh()
    {
        return this.InvokeLookup(ProviderAction.Refresh);
    }

    private CommandResult CopyIpv6()
    {
        return this.InvokeLookup(ProviderAction.CopyIpv6);
    }

    private CommandResult CopyFromDock()
    {
        lock (this._gate)
        {
            if (this._address is { } address)
            {
                return SystemCenterToast.Create(this._service.CopyTextToClipboard("public IP address", address), CommandResult.KeepOpen());
            }
        }

        return this.Copy();
    }

    private CommandResult InvokeLookup(ProviderAction action)
    {
        if (this.ReadSettings().Provider is { } provider)
        {
            return SystemCenterToast.Create(this.LookupAddress(provider, action), CommandResult.KeepOpen());
        }

        return CommandResult.Confirm(
            new ConfirmationArgs
            {
                Title = "Allow public IP lookups?",
                Description = "The provider you choose will see your public IP address whenever you request a lookup.",
                PrimaryCommand = action switch
                {
                    ProviderAction.Copy => this._copySetup,
                    ProviderAction.CopyIpv6 => this._ipv6Setup,
                    _ => this._refreshSetup,
                },
            });
    }

    private IListItem[] GetProviderItems(ProviderAction action)
    {
        var (selected, automatic) = this.ReadSettings();
        var configuring = action == ProviderAction.Configure;
        var commandName = action switch
        {
            ProviderAction.Copy => "Allow and copy",
            ProviderAction.CopyIpv6 => "Allow and copy IPv6 address",
            ProviderAction.Refresh => "Allow and refresh",
            _ => "Choose provider",
        };
        List<IListItem> items = [];
        foreach (var provider in PublicIpAddressProvider.Available)
        {
            var host = (action == ProviderAction.CopyIpv6 ? provider.Ipv6Endpoint : provider.Ipv4Endpoint).Host;
            var subtitle = provider == selected ? $"Selected - {host}" : host;
            items.Add(
                SystemCenterListPage.ActionItem(
                    provider.Name, subtitle, "Providers", commandName,
                    () => configuring ? this.ConfirmProvider(provider, automatic) : this.SetProvider(provider, automatic: false, action),
                    Icons.PublicIpAddress));
        }

        if (configuring && selected is not null)
        {
            var refreshTitle = automatic ? "Turn off automatic refresh" : "Enable automatic refresh";
            items.Add(
                SystemCenterListPage.ActionItem(
                    refreshTitle, automatic ? "Refresh only on demand" : "Refresh at startup and every 15 minutes", "Providers",
                    refreshTitle, () => automatic ? this.SetProvider(selected, automatic: false) : this.ConfirmAutomaticRefresh(selected),
                    Icons.AutomaticPublicIpRefresh(automatic)));
            items.Add(
                SystemCenterListPage.ActionItem(
                    "Disable public IP lookup", "Ask for permission again before contacting a provider", "Providers", "Disable lookup",
                    () => this.SetProvider(null, automatic: false), Icons.Settings));
        }

        return [.. items];
    }

    private CommandResult ConfirmProvider(PublicIpAddressProvider provider, bool automatic)
    {
        return CommandResult.Confirm(
            new ConfirmationArgs
            {
                Title = $"Use {provider.Name} for public IP lookups?",
                Description = $"{provider.Ipv4Endpoint.Host} will see your public IP address whenever System Center requests it."
                              + (automatic ? $" {AutomaticDisclosure}" : string.Empty),
                PrimaryCommand = new ResultCommand("Allow provider", () => this.SetProvider(provider, automatic)),
            });
    }

    private CommandResult ConfirmAutomaticRefresh(PublicIpAddressProvider provider)
    {
        return CommandResult.Confirm(
            new ConfirmationArgs
            {
                Title = "Enable automatic public IP refresh?",
                Description = $"{provider.Ipv4Endpoint.Host} will see your public IP address on each refresh. {AutomaticDisclosure}",
                PrimaryCommand = new ResultCommand("Enable automatic refresh", () => this.SetProvider(provider, automatic: true)),
            });
    }

    private (PublicIpAddressProvider? Provider, bool Automatic) ReadSettings()
    {
        using var key = Registry.CurrentUser.OpenSubKey(this._settingsPath);
        var value = key?.GetValue(ProviderValue) as string;
        var automatic = value?.StartsWith(AutomaticPrefix, StringComparison.Ordinal) == true;
        var id = automatic ? value![AutomaticPrefix.Length..] : value;
        var provider = PublicIpAddressProvider.Available.FirstOrDefault(option => option.Id == id);
        return (provider, provider is not null && automatic);
    }

    private CommandResult SetProvider(PublicIpAddressProvider? provider, bool automatic, ProviderAction action = ProviderAction.Configure)
    {
        lock (this._gate)
        {
            if (this._disposed)
            {
                return CommandResult.KeepOpen();
            }

            var previous = this.ReadSettings();
            if (previous != (provider, automatic))
            {
                using var key = Registry.CurrentUser.CreateSubKey(this._settingsPath);
                if (provider is null)
                {
                    key.DeleteValue(ProviderValue, throwOnMissingValue: false);
                }
                else
                {
                    var value = automatic ? AutomaticPrefix + provider.Id : provider.Id;
                    key.SetValue(ProviderValue, value, RegistryValueKind.String);
                }

                this.CancelLookup();
                if (previous.Provider != provider)
                {
                    this._address = null;
                    this.UpdateDockItem(failed: false);
                }

                this.ScheduleRefresh(automatic, TimeSpan.Zero);
            }
        }

        this._settings.Refresh();
        if (action != ProviderAction.Configure && provider is not null)
        {
            return SystemCenterToast.Create(this.LookupAddress(provider, action), CommandResult.GoBack());
        }

        var message = provider is null ? "Public IP lookup is off." :
            automatic ? $"Automatic public IP refresh is on with {provider.Name}." : $"Public IP lookup uses {provider.Name} on demand.";
        return SystemCenterToast.Create(message, CommandResult.KeepOpen());
    }

    private void RefreshAutomatically()
    {
        if (this.ReadSettings() is ({ } provider, true))
        {
            this.LookupAddress(provider, ProviderAction.Refresh, automatic: true);
        }
    }

    private void ScheduleRefresh(bool automatic, TimeSpan delay)
    {
        if (this._started)
        {
            this._refreshTimer.Change(automatic ? delay : Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    private void CancelLookup()
    {
        this._lookupCancellation?.Cancel();
        this._lookupCancellation?.Dispose();
        this._lookupCancellation = null;
        this._lookups.Clear();
    }

    private string LookupAddress(PublicIpAddressProvider provider, ProviderAction action, bool automatic = false)
    {
        var ipv6Only = action == ProviderAction.CopyIpv6;
        var key = (provider, ipv6Only);
        CancellationToken token;
        Task<string?>? request;
        lock (this._gate)
        {
            var settings = this.ReadSettings();
            if (this._disposed || settings.Provider != provider || (automatic && !settings.Automatic))
            {
                return "Public IP lookup was canceled.";
            }

            this._lookupCancellation ??= new CancellationTokenSource();
            token = this._lookupCancellation.Token;
            if (!this._lookups.TryGetValue(key, out request))
            {
                request = provider.GetAddressAsync(ipv6Only, token);
                this._lookups.Add(key, request);
            }
        }

        string? address = null;
        try
        {
            // Both the command and timer run on workers.
            address = request.GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
        }

        lock (this._gate)
        {
            if (token.IsCancellationRequested)
            {
                return "Public IP lookup was canceled.";
            }

            var completed = this._lookups.GetValueOrDefault(key) == request;
            if (completed)
            {
                this._lookups.Remove(key);
            }

            var settings = this.ReadSettings();
            if (settings.Provider != provider || (automatic && !settings.Automatic))
            {
                return "Public IP lookup was canceled.";
            }

            if (completed && !ipv6Only)
            {
                this.ScheduleRefresh(settings.Automatic, RefreshInterval);
                this._address = address ?? this._address;
                this.UpdateDockItem(failed: address is null);
            }

            if (ipv6Only)
            {
                return address is null
                    ? $"{provider.Name} could not provide a public IPv6 address."
                    : this._service.CopyTextToClipboard("public IPv6 address", address);
            }

            if (address is null)
            {
                return $"{provider.Name} could not provide a public IP address.";
            }

            return action == ProviderAction.Copy
                ? this._service.CopyTextToClipboard("public IP address", address)
                : "Public IP address refreshed.";
        }
    }

    private void UpdateDockItem(bool failed)
    {
        this.DockItem.Title = this._address is { } address ? (failed ? $"{address} (stale)" : address) : DockTitle;
        this.DockItem.Subtitle = failed ? "Public IP refresh failed" : "Public IP address";
    }

    private enum ProviderAction
    {
        Configure,
        Copy,
        CopyIpv6,
        Refresh,
    }
}
