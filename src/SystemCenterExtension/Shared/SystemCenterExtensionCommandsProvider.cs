// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.Win32;
using Windows.ApplicationModel;
using Windows.Devices.Radios;
using Windows.Networking.Connectivity;
using static JPSoftworks.SystemCenterExtension.FeatureCommandItems;

namespace JPSoftworks.SystemCenterExtension;

public partial class SystemCenterExtensionCommandsProvider : CommandProvider
{
    private static readonly TimeSpan DockRefreshInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MicrophonePollInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan InputLanguagePollInterval = TimeSpan.FromMilliseconds(500);

    private readonly AccessibilityFeatureProvider _accessibility;
    private readonly AudioFeatureProvider _audio;
    private readonly BluetoothFeatureProvider _bluetooth;
    private readonly DisplayFeatureProvider _display;
    private readonly InputLanguageFeatureProvider _inputLanguage;
    private readonly MediaPrivacyFeatureProvider _mediaPrivacy;
    private readonly NetworkFeatureProvider _network;
    private readonly NotificationAreaFeatureProvider _notifications;
    private readonly PowerFeatureProvider _power;
    private readonly StorageFeatureProvider _storage;
    private readonly SystemMenuFeatureProvider _systemMenu;
    private readonly SystemCenterService _service = new();
    private readonly SystemCenterExtensionPage _systemCenterPage;
    private readonly CommandItem[] _commands;
    private readonly FeatureCommandsProvider[] _featureProviders;
    private readonly CmdPalProviderVisibility _visibility;
    private readonly Dictionary<ICommandItem, ListItem> _quickControlRows = new(ReferenceEqualityComparer.Instance);
    private readonly CommandPickerPage _quickControlsPage;
    private readonly ListItem _volumePageItem;
    private readonly WrappedDockItem _quickControlsBand;
    private readonly string? _legacyGeneratedTopLevelCommandPrefix;
    private readonly RadioWatcher _radioWatcher;
    private readonly NetworkStatusChangedEventHandler _networkStatusChangedHandler;
    private readonly PowerModeChangedEventHandler _powerModeChangedHandler;
    private readonly UserPreferenceChangedEventHandler _userPreferenceChangedHandler;
    private readonly Timer _dockRefreshTimer;
    private readonly Timer _microphoneActivityTimer;
    private readonly Timer _inputLanguagePollTimer;
    private readonly object _monitorGate = new();
    private VpnConnectionWatcher? _vpnWatcher;
    private RefreshScope _pendingRefresh;
    private bool _refreshRunning;
    private bool _backgroundMonitoringStarted;
    private volatile bool _disposed;
    private string _lastDockStateKey = string.Empty;

    internal FeatureCommandsProvider VolumeProvider { get; }

    internal FeatureCommandsProvider AccessibilityProvider { get; }

    internal FeatureCommandsProvider TrayNotificationsProvider { get; }

    internal FeatureCommandsProvider AudioProvider { get; }

    internal FeatureCommandsProvider ConnectivityProvider { get; }

    internal FeatureCommandsProvider DisplayProvider { get; }

    internal FeatureCommandsProvider PowerProvider { get; }

    internal FeatureCommandsProvider SystemToolsProvider { get; }

    public SystemCenterExtensionCommandsProvider()
        : this(new CmdPalProviderVisibility(GetProviderKeyPrefix(), CmdPalCaller.SettingsPath))
    {
    }

    internal SystemCenterExtensionCommandsProvider(CmdPalProviderVisibility visibility)
    {
        this._visibility = visibility;
        this.DisplayName = "System Center for Command Palette";
        this.Id = CommandIds.Provider;
        this.Icon = Icons.SystemCenter;

        Func<bool> isDisposed = () => this._disposed;

        this._network = new NetworkFeatureProvider(
            this._service, this.QueueNetworkRefresh,
            () => this.QueueRefresh(RefreshScope.Audio | RefreshScope.Network | RefreshScope.Wifi | RefreshScope.OtherPages),
            this.UpdateQuickControlStatus, () => this.ConnectivityProvider?.UpdateCommands());
        this._bluetooth = new BluetoothFeatureProvider(
            this._service, this._network.AirplaneModeItem, this.QueueRefresh, () => this.ConnectivityProvider?.UpdateCommands(),
            this.UpdateQuickControlStatus);
        this._mediaPrivacy = new MediaPrivacyFeatureProvider(this._service, this.QueueMediaPrivacyRefresh);
        this._audio = new AudioFeatureProvider(
            this._service, this._mediaPrivacy.UserMicrophoneAccess, this._monitorGate, isDisposed, this.QueueAudioRefresh,
            this.QueueAudioDeviceRefresh, () => this.QueueRefresh(RefreshScope.AudioDevices), this.UpdateAudioSummary,
            this.UpdateQuickControlStatus);
        this._power = new PowerFeatureProvider(
            this._service, this.QueueRefresh, () => this.PowerProvider?.UpdateCommands(), this.UpdateQuickControlStatus);
        this._display = new DisplayFeatureProvider(
            this._service, () => this.QueueRefresh(RefreshScope.Display), this.QueueNightLightRefresh);
        this._inputLanguage = new InputLanguageFeatureProvider(
            this._service, () => this.QueueRefresh(RefreshScope.InputLanguage), isDisposed, this.UpdateQuickControlStatus);
        this._accessibility = new AccessibilityFeatureProvider(this._service, this.QueueRefresh);
        this._systemMenu = new SystemMenuFeatureProvider(this._service, this._display.ShowDesktop);
        this._notifications = new NotificationAreaFeatureProvider(this._service, isDisposed);
        this._storage = new StorageFeatureProvider(
            this._service, this.QueueRefresh, isDisposed, () => this.SystemToolsProvider?.UpdateCommands());
        this._radioWatcher = new RadioWatcher(this.OnRadioChanged);

        var volumePage = new CommandPickerPage(
            CommandIds.Pages.Volume, "Volume", "Open volume controls", "Search volume commands", Icons.Speaker,
            () => [.. this._audio.VolumeCommands.Select(static item => item as IListItem ?? new ListItem(item))]);
        this._volumePageItem = new ListItem(volumePage) { Title = volumePage.Title, Icon = volumePage.Icon, Section = "System" };
        this._systemCenterPage = new SystemCenterExtensionPage(
            this._service, this._network.Page, this._bluetooth.Page, this._audio.Page, this._power.Page, this._display.Page,
            this._inputLanguage.Page, this._systemMenu.Page, this._accessibility.Page, this._notifications.TrayIcons.Manage,
            this._volumePageItem, this._visibility.EnabledGroups);

        (ProviderGroup Group, ICommandItem Band, string Description)[] dockControls =
        [
            (ProviderGroup.Accessibility, this._accessibility.DockBand, "Open Windows accessibility controls"),
            (ProviderGroup.Power, this._power.DockBand, "View power status and change power modes"),
            (ProviderGroup.Connectivity, this._bluetooth.DockBand, string.Empty),
            (ProviderGroup.Display, this._display.DockBand, string.Empty),
            (ProviderGroup.SystemTools, this._inputLanguage.DockBand, string.Empty),
            (ProviderGroup.Connectivity, this._network.LocalIpBand, "Copy your current local IP address"),
            (ProviderGroup.Audio, this._audio.MicrophoneBand, string.Empty),
            (ProviderGroup.TrayNotifications, this._notifications.NotificationsBand, "Open notification center"),
            (ProviderGroup.Connectivity, this._network.PublicIpBand, "Copy or refresh your public IP address"),
            (ProviderGroup.Display, this._display.ShowDesktopBand, this._display.ShowDesktopBand.Subtitle),
            (ProviderGroup.SystemTools, this._systemMenu.DockBand, "Open system tools, folders, and power actions"),
            (ProviderGroup.Display, this._display.TaskViewBand, this._display.TaskViewBand.Subtitle),
            (ProviderGroup.SystemTools, this._inputLanguage.TouchKeyboardBand, string.Empty),
            (ProviderGroup.TrayNotifications, this._notifications.TrayIconsBand, "Open or manage tray icons"),
            (ProviderGroup.Audio, this._audio.VolumeBand, "Adjust volume, mix app audio, and switch devices"),
            (ProviderGroup.Connectivity, this._network.DockBand, "Browse Wi-Fi networks and manage connections"),
        ];

        var quickControlRows = new (ProviderGroup Group, ListItem Item)[dockControls.Length];
        for (var index = 0; index < dockControls.Length; index++)
        {
            var (group, band, description) = dockControls[index];
            var row = CreateQuickControlRow(band, description);
            quickControlRows[index] = (group, row);
            this._quickControlRows.Add(band, row);
        }

        var systemMenuRow = this._quickControlRows[this._systemMenu.DockBand];
        var systemMenuWithoutDesktop = CreateQuickControlRow(this._systemMenu.DockBand, systemMenuRow.Subtitle, includeDesktop: false);
        this._quickControlsPage = new CommandPickerPage(
            CommandIds.Pages.QuickControls, "Quick controls", "Open quick controls", "Search quick controls", Icons.SystemCenter, () =>
            {
                var enabled = this._visibility.EnabledGroups();
                return
                [
                    .. quickControlRows.Where(row => enabled.HasFlag(row.Group)).Select(row =>
                        row.Item == systemMenuRow && !enabled.HasFlag(ProviderGroup.Display) ? systemMenuWithoutDesktop : row.Item),
                    .. enabled.HasFlag(ProviderGroup.Volume) ? new[] { this._volumePageItem } : [],
                ];
            });
        var quickControlsItem = DockPinning.ForCommand(
            new ListItem(this._quickControlsPage)
            {
                Title = this._quickControlsPage.Title,
                Icon = this._quickControlsPage.Icon,
                MoreCommands = [new CommandContextItem(this._systemCenterPage) { Title = "Open System Center" }],
            });
        this._quickControlsBand = CreateSingleItemDockBand(CommandIds.Dock.QuickControls, this._quickControlsPage.Title, quickControlsItem);
        this._commands =
        [
            DockPinning.ForCommand(new CommandItem(this._systemCenterPage)
            {
                Title = "System Center",
                Icon = Icons.SystemCenter,
                MoreCommands = [new CommandContextItem(this._systemCenterPage.ReportProblemItem.Command!)],
            }),
            quickControlsItem,
        ];

        this.VolumeProvider = new FeatureCommandsProvider(
            ProviderGroup.Volume, "volume", "Volume", Icons.Speaker, this._audio.VolumeCommands, [], this.QueueBackgroundInitialization,
            id => id == CommandIds.Pages.Volume ? this._volumePageItem : null);
        this.AccessibilityProvider = new FeatureCommandsProvider(
            ProviderGroup.Accessibility, "accessibility", "Accessibility", Icons.Accessibility, this._accessibility.HomeCommands,
            [this._accessibility.DockBand], this.QueueBackgroundInitialization, this._accessibility.Page.Restore);
        this.TrayNotificationsProvider = new FeatureCommandsProvider(
            ProviderGroup.TrayNotifications, "tray-notifications", "Tray & notifications", Icons.TrayOverflow,
            this._notifications.HomeCommands, [this._notifications.NotificationsBand, this._notifications.TrayIconsBand],
            this.QueueBackgroundInitialization, this._notifications.TrayIcons.Restore);
        this.AudioProvider = new FeatureCommandsProvider(
            ProviderGroup.Audio, "audio", "Audio devices & mixer", Icons.Mixer,
            [.. this._audio.HomeCommands, .. this._mediaPrivacy.HomeCommands], [this._audio.MicrophoneBand, this._audio.VolumeBand],
            this.QueueBackgroundInitialization, id => this._audio.FindStaticCommandItem(id) ?? this._audio.Page.Restore(id));
        this.ConnectivityProvider = new FeatureCommandsProvider(
            ProviderGroup.Connectivity, "connectivity", "Connectivity", Icons.Network,
            [.. this._network.HomeCommands, this._bluetooth.BrowseItem, this._network.AirplaneModeItem, this._network.HotspotItem],
            [this._bluetooth.DockBand, this._network.DockBand, this._network.LocalIpBand, this._network.PublicIpBand],
            this.QueueBackgroundInitialization,
            id => id == this._bluetooth.ToggleItem.Command?.Id
                ? this._bluetooth.ToggleItem
                : this._network.FindStaticCommandItem(id) ?? this._bluetooth.FindStaticCommandItem(id) ?? this._network.Page.Restore(id),
            this.GetDynamicConnectivityCommands);
        this.DisplayProvider = new FeatureCommandsProvider(
            ProviderGroup.Display, "display", "Display & desktop", Icons.Projection,
            [.. this._display.HomeCommands, this._display.NightLightItem],
            [this._display.DockBand, this._display.ShowDesktopBand, this._display.TaskViewBand], this.QueueBackgroundInitialization,
            this._display.FindStaticCommandItem);
        this.PowerProvider = new FeatureCommandsProvider(
            ProviderGroup.Power, "power", "Power & battery", Icons.Power, this._power.HomeCommands, [this._power.DockBand],
            this.QueueBackgroundInitialization,
            id => id.StartsWith(CommandIds.Actions.PowerModePrefix, StringComparison.Ordinal)
                ? this._power.FindModeCommand(id)
                : this._power.FindStaticCommandItem(id), () => this._power.HomeModes);
        this.SystemToolsProvider = new FeatureCommandsProvider(
            ProviderGroup.SystemTools, "system-tools", "System tools & session", Icons.SystemMenu,
            [this._systemMenu.MenuItem, .. this._inputLanguage.HomeCommands, .. this._systemMenu.HomeCommands, this._storage.EjectUsbItem],
            [this._inputLanguage.DockBand, this._inputLanguage.TouchKeyboardBand, this._systemMenu.DockBand],
            this.QueueBackgroundInitialization,
            id => id.StartsWith(CommandIds.Actions.UsbDriveEjectPrefix, StringComparison.Ordinal)
                ? this._storage.FindDriveCommand(id)
                : this._inputLanguage.FindStaticCommandItem(id) ?? this._systemMenu.Page.Restore(id), () => this._storage.HomeCommands);
        this._featureProviders =
        [
            this.VolumeProvider, this.AccessibilityProvider, this.TrayNotificationsProvider, this.AudioProvider,
            this.ConnectivityProvider, this.DisplayProvider, this.PowerProvider, this.SystemToolsProvider,
        ];
        this._power.InitializeHomeStatus();
        this._audio.InitializeHomeStatus();
        ExtensionErrors.TryMonitor(this._service.ForegroundApp.Start);

        this._legacyGeneratedTopLevelCommandPrefix = BuildLegacyGeneratedTopLevelCommandPrefix();

        this._service.DesktopIconsChanged += this.OnDesktopIconsChanged;
        this._service.EnergySaver.Changed += this.OnPowerChanged;
        this._service.Bluetooth.Changed += this.QueueRefresh;
        this._networkStatusChangedHandler = this.OnNetworkStatusChanged;
        this._powerModeChangedHandler = this.OnPowerModeChanged;
        this._userPreferenceChangedHandler = this.OnUserPreferenceChanged;

        this._microphoneActivityTimer = new Timer(
            _ => this.QueueRefresh(RefreshScope.MicrophoneActivity), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        this._dockRefreshTimer = new Timer(
            _ => this.QueueRefresh(RefreshScope.Audio | RefreshScope.OtherPages | RefreshScope.Wifi), null, Timeout.InfiniteTimeSpan,
            Timeout.InfiniteTimeSpan);
        this._inputLanguagePollTimer = new Timer(
            _ => this._inputLanguage.PollActiveWindowInputLanguage(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

        this.RaiseItemsChanged();
    }

    public override ICommandItem[] TopLevelCommands()
    {
        this.QueueBackgroundInitialization();
        return this._commands;
    }

    public override ICommandItem[] GetDockBands()
    {
        this.QueueBackgroundInitialization();
        return [this._quickControlsBand];
    }

    public override ICommandItem? GetCommandItem(string id)
    {
        this.QueueBackgroundInitialization();
        var enabled = this._visibility.EnabledGroups();
        return DockPinning.ResolveCommandOrBand(id, commandId => this.FindCommandItem(commandId, enabled));
    }

    private ICommandItem[] GetDynamicConnectivityCommands()
    {
        var commands = new List<ICommandItem>();
        if (this._bluetooth.ShowToggle)
        {
            commands.Add(this._bluetooth.ToggleItem);
        }

        if (this._network.ReconnectVpnItem is { } reconnect)
        {
            commands.Add(reconnect);
        }

        return [.. commands];
    }

    private ICommandItem? FindCommandItem(string id, ProviderGroup enabled)
    {
        if (this._commands.FirstOrDefault(candidate => candidate.Command?.Id == id) is { } ownItem)
        {
            return ownItem;
        }

        if (id == CommandIds.Pages.ReportProblem)
        {
            return this._systemCenterPage.ReportProblemItem;
        }

        if (id == CommandIds.Dock.QuickControls)
        {
            return this._quickControlsBand;
        }

        if (id == CommandIds.LegacyHome || this.IsLegacyGeneratedTopLevelCommandId(id))
        {
            return this._commands[0];
        }

        foreach (var provider in this._featureProviders)
        {
            if (enabled.HasFlag(provider.Group) && provider.FindCommandItem(id) is { } item)
            {
                return item;
            }
        }

        return null;
    }

    private static ListItem CreateQuickControlRow(ICommandItem band, string description, bool includeDesktop = true)
    {
        var title = band.Title[DockBandTitlePrefix.Length..];
        if (band is not WrappedDockItem { Items: [ListItem source] })
        {
            return DockPinning.ForBand(new ListItem(band) { Title = title, Subtitle = description }, band.Command.Id);
        }

        IContextItem[] ContextCommands()
        {
            return includeDesktop
                ? source.MoreCommands
                :
                [
                    .. source.MoreCommands.Where(static item =>
                        item is not ICommandContextItem command || command.Command?.Id != CommandIds.Actions.ShowDesktop)
                ];
        }

        var row = new ListItem
        {
            Command = source.Command,
            Title = title,
            Subtitle = description,
            Icon = source.Icon,
            MoreCommands = ContextCommands(),
        };
        source.PropChanged += (_, args) =>
        {
            switch (args.PropertyName)
            {
                case nameof(ListItem.Command):
                    row.Command = source.Command;
                    break;
                case nameof(ListItem.Icon):
                    row.Icon = source.Icon;
                    break;
                case nameof(ListItem.MoreCommands):
                    row.MoreCommands = ContextCommands();
                    break;
            }
        };
        return DockPinning.ForBand(row, band.Command.Id);
    }

    private void UpdateQuickControlStatus(ICommandItem band, string? text, string toolTip = "")
    {
        var row = this._quickControlRows[band];
        var current = row.Tags.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(text))
        {
            if (current is not null)
            {
                row.Tags = [];
            }
        }
        else if (current is null || current.Text != text || current.ToolTip != toolTip)
        {
            row.Tags = [new Tag(text) { ToolTip = toolTip }];
        }
    }

    private void UpdateAudioSummary(AudioStatusSnapshot audio, IconInfo icon)
    {
        this._systemCenterPage.UpdateAudioSummary(audio, icon);
    }

    private void QueueRefresh()
    {
        this.QueueRefresh(RefreshScope.Audio | RefreshScope.OtherPages);
    }

    private void QueueAudioRefresh()
    {
        this.QueueRefresh(RefreshScope.Audio);
    }

    private void QueueAudioDeviceRefresh()
    {
        this.QueueRefresh(RefreshScope.Audio | RefreshScope.AudioDevices);
    }

    private void QueueNetworkRefresh()
    {
        this.QueueRefresh(RefreshScope.Network | RefreshScope.Wifi | RefreshScope.OtherPages);
    }

    private void QueueNightLightRefresh()
    {
        this.QueueRefresh(RefreshScope.NightLight);
    }

    private void QueueMediaPrivacyRefresh()
    {
        this.QueueRefresh(RefreshScope.MediaPrivacy);
    }

    private void QueueRefresh(RefreshScope scope)
    {
        lock (this._monitorGate)
        {
            if (this._disposed)
            {
                return;
            }

            this._pendingRefresh |= scope;
            if (!this._refreshRunning)
            {
                this._refreshRunning = true;
                _ = Task.Run(this.RefreshQueuedChanges);
            }
        }
    }

    private void RefreshQueuedChanges()
    {
        while (true)
        {
            RefreshScope scope;
            lock (this._monitorGate)
            {
                if (this._disposed || this._pendingRefresh == RefreshScope.None)
                {
                    this._refreshRunning = false;
                    return;
                }

                scope = this._pendingRefresh;
                this._pendingRefresh = RefreshScope.None;
            }

            try
            {
                DiagnosticLog.Current.Logger.Debug("Refreshing System Center controls for {Scope}", scope);
                if (scope.HasFlag(RefreshScope.OtherPages) && this._visibility.Refresh())
                {
                    this._systemCenterPage.RefreshSoft();
                    this._quickControlsPage.Refresh();
                }

                if (scope.HasFlag(RefreshScope.Wifi) && !this._disposed)
                {
                    this._network.UpdateWifiRadio();
                }

                if (scope.HasFlag(RefreshScope.NightLight))
                {
                    this._display.UpdateNightLight();
                }

                if (scope.HasFlag(RefreshScope.MediaPrivacy))
                {
                    this._mediaPrivacy.UpdateVisuals();
                }

                if (scope.HasFlag(RefreshScope.MicrophoneActivity) && !scope.HasFlag(RefreshScope.Audio))
                {
                    this._audio.PollMicrophoneActivity();
                }

                var refreshDisplay = scope.HasFlag(RefreshScope.Display);
                var refreshOtherPages = scope.HasFlag(RefreshScope.OtherPages);
                if (refreshDisplay || refreshOtherPages)
                {
                    this._display.UpdateVisuals(refreshDisplay, this._systemCenterPage.UpdateDesktopIcons);
                }

                var volumeChanged = scope.HasFlag(RefreshScope.Audio)
                                    && this._audio.UpdateAudioVisuals(scope.HasFlag(RefreshScope.MicrophoneActivity));
                if (volumeChanged || refreshOtherPages || scope.HasFlag(RefreshScope.AudioDevices))
                {
                    this._audio.Page.Mixer.QueueRefresh();
                }

                if (scope.HasFlag(RefreshScope.AudioDevices) && !this._disposed)
                {
                    this._audio.RefreshDevices();
                }

                if (scope.HasFlag(RefreshScope.Network))
                {
                    this._network.RefreshPages();
                }
                else if (scope.HasFlag(RefreshScope.Vpn))
                {
                    this._network.RefreshVpnPages();
                }

                if (scope.HasFlag(RefreshScope.InputLanguage) || refreshOtherPages)
                {
                    this._inputLanguage.UpdateVisuals(this._systemCenterPage.UpdateInputLanguageSummary);
                }

                if (refreshOtherPages)
                {
                    this._notifications.UpdateNotificationVisuals(NotificationPresence.ReadCount());
                    this._network.UpdateToggleVisuals();
                    this._systemMenu.Page.Users.QueueRefresh();
                    this._systemMenu.Page.Drives.QueueRefresh();
                    this._storage.UpdateUsbCommands();
                    this.UpdateDockVisuals();
                }
            }
            catch (Exception ex)
            {
                ExtensionErrors.Trace("Refresh System Center controls", ex);
            }
        }
    }

    private void UpdateDockVisuals()
    {
        var network = this._service.GetNetworkStatus();
        var bluetooth = this._service.GetBluetoothStatus();
        var power = this._service.GetPowerStatus();
        var accessibility = this._service.GetAccessibilityStatus();
        var stateKey = BuildDockStateKey(network, bluetooth, power);

        if (this._disposed)
        {
            return;
        }

        this._power.UpdatePage(power);
        this._accessibility.UpdateVisuals(accessibility);
        this._power.UpdatePowerModeCommands(power);
        this._network.UpdateLocalIpDock(network.LocalAddress);
        if (string.Equals(this._lastDockStateKey, stateKey, StringComparison.Ordinal))
        {
            return;
        }

        this._systemCenterPage.UpdateSummaries(network, bluetooth, power);
        this._network.UpdateVisuals(network);
        this._bluetooth.UpdateVisuals(bluetooth);
        this._power.UpdateVisuals(power);
        this._display.UpdateDockBand();

        this._lastDockStateKey = stateKey;
        this._bluetooth.UpdateToggleAvailability(bluetooth.CanToggle);
    }

    private static string BuildDockStateKey(NetworkStatusSnapshot network, BluetoothStatusSnapshot bluetooth, PowerStatusSnapshot power)
    {
        return string.Join(
            "|", network.HasWifiAdapter, network.IsConnected, network.IsWifiConnection, network.ProfileName ?? string.Empty,
            network.LocalAddress ?? string.Empty, network.SignalPercent?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            bluetooth.HasBluetoothRadio, bluetooth.CheckingRadio, bluetooth.RadioReadFailed, bluetooth.IsOn, bluetooth.ConnectedCount,
            bluetooth.KnownState, bluetooth.CanToggle, power.HasBattery, power.IsCharging, power.IsPluggedIn,
            power.BatteryPercent?.ToString(CultureInfo.InvariantCulture) ?? string.Empty, power.IsBatterySaverOn,
            power.CurrentPowerModeName, power.ActivePlanName);
    }

    public override void Dispose()
    {
        lock (this._monitorGate)
        {
            if (this._disposed)
            {
                return;
            }

            this._disposed = true;
            ExtensionErrors.TryMonitor(this._radioWatcher.Dispose);
            this._vpnWatcher?.Dispose();
            this._mediaPrivacy.StopMonitoring();
            this._service.DesktopIconsChanged -= this.OnDesktopIconsChanged;
            this._service.EnergySaver.Changed -= this.OnPowerChanged;
            ExtensionErrors.TryMonitor(this._service.EnergySaver.Dispose);
            this._service.Bluetooth.Changed -= this.QueueRefresh;
            ExtensionErrors.TryMonitor(this._service.Bluetooth.Dispose);
            ExtensionErrors.TryMonitor(this._notifications.TrayIcons.Dispose);
            this._network.Page.PublicIpAddress.Dispose();
            this._audio.Dispose();
            ExtensionErrors.TryMonitor(this._service.ForegroundApp.Dispose);
            this._systemMenu.Page.Users.Dispose();
            this._systemMenu.Page.Drives.Dispose();
            ExtensionErrors.TryMonitor(this._power.Page.PeripheralBatteries.Dispose);
            this._dockRefreshTimer.Dispose();
            this._microphoneActivityTimer.Dispose();
            this._inputLanguagePollTimer.Dispose();
            if (this._backgroundMonitoringStarted)
            {
                ExtensionErrors.TryMonitor(() => NetworkInformation.NetworkStatusChanged -= this._networkStatusChangedHandler);
                ExtensionErrors.TryMonitor(() => SystemEvents.DisplaySettingsChanged -= this.OnDisplaySettingsChanged);
                ExtensionErrors.TryMonitor(() => SystemEvents.SessionSwitch -= this.OnSessionSwitch);
                ExtensionErrors.TryMonitor(() => SystemEvents.PowerModeChanged -= this._powerModeChangedHandler);
                ExtensionErrors.TryMonitor(() => SystemEvents.UserPreferenceChanged -= this._userPreferenceChangedHandler);
            }
        }

        this._display.Dispose();
        foreach (var provider in this._featureProviders)
        {
            provider.Dispose();
        }

        GC.SuppressFinalize(this);
        base.Dispose();
    }

    private void OnRadioChanged(RadioKind? kind)
    {
        if (kind is null or RadioKind.Bluetooth)
        {
            this._service.Bluetooth.RefreshRadio();
        }

        if (kind is null or RadioKind.WiFi)
        {
            this.QueueRefresh(RefreshScope.Wifi);
        }
    }

    private void OnNetworkStatusChanged(object sender)
    {
        if (this._disposed)
        {
            return;
        }

        this.QueueNetworkRefresh();
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        ExtensionErrors.RunCallback(
            "Notify session change", () =>
            {
                if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect)
                {
                    _ = UserSwitch.RestorePendingHint();
                }

                this._systemMenu.Page.Users.QueueRefresh();
            });
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        ExtensionErrors.RunCallback("Notify display change", () => this.QueueRefresh(RefreshScope.Display));
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        ExtensionErrors.RunCallback("Notify power change", this.OnPowerChanged);
    }

    private void OnPowerChanged()
    {
        if (!this._disposed)
        {
            this._systemMenu.Page.RefreshSleepSupport();
        }

        this.QueueRefresh(RefreshScope.OtherPages);
    }

    private void OnDesktopIconsChanged()
    {
        this.QueueRefresh(RefreshScope.Display);
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        ExtensionErrors.RunCallback(
            "Notify preference change", () =>
            {
                if (e.Category == UserPreferenceCategory.General)
                {
                    this.QueueRefresh(RefreshScope.Display | RefreshScope.InputLanguage);
                }
                else if (e.Category is UserPreferenceCategory.Keyboard or UserPreferenceCategory.Locale)
                {
                    this.QueueRefresh(RefreshScope.InputLanguage);
                }
            });
    }

    private void QueueBackgroundInitialization()
    {
        lock (this._monitorGate)
        {
            if (this._disposed || this._backgroundMonitoringStarted)
            {
                return;
            }

            this._backgroundMonitoringStarted = true;
            _ = Task.Run(() =>
            {
                lock (this._monitorGate)
                {
                    if (this._disposed)
                    {
                        return;
                    }

                    ExtensionErrors.TryMonitor(() => NetworkInformation.NetworkStatusChanged += this._networkStatusChangedHandler);
                    ExtensionErrors.TryMonitor(() =>
                        this._vpnWatcher = VpnConnectionWatcher.Start(() => this.QueueRefresh(RefreshScope.Vpn)));
                    ExtensionErrors.TryMonitor(() => SystemEvents.DisplaySettingsChanged += this.OnDisplaySettingsChanged);
                    ExtensionErrors.TryMonitor(() => SystemEvents.SessionSwitch += this.OnSessionSwitch);
                    ExtensionErrors.TryMonitor(() => SystemEvents.PowerModeChanged += this._powerModeChangedHandler);
                    ExtensionErrors.TryMonitor(() => SystemEvents.UserPreferenceChanged += this._userPreferenceChangedHandler);
                    ExtensionErrors.TryMonitor(this._display.StartMonitoring);
                    this._mediaPrivacy.StartMonitoring();
                    ExtensionErrors.TryMonitor(this._radioWatcher.Start);
                    ExtensionErrors.TryMonitor(this._network.Page.PublicIpAddress.Start);
                    this._audio.StartMonitoring();
                    this._dockRefreshTimer.Change(DockRefreshInterval, DockRefreshInterval);
                    this._microphoneActivityTimer.Change(MicrophonePollInterval, MicrophonePollInterval);
                    this._inputLanguagePollTimer.Change(InputLanguagePollInterval, InputLanguagePollInterval);
                }

                this.QueueRefresh(
                    RefreshScope.Audio
                    | RefreshScope.AudioDevices
                    | RefreshScope.OtherPages
                    | RefreshScope.Display
                    | RefreshScope.Wifi
                    | RefreshScope.NightLight
                    | RefreshScope.MediaPrivacy
                    | RefreshScope.Vpn);
            });
        }
    }

    private static string? GetProviderKeyPrefix()
    {
        try
        {
            return Package.Current.Id.FamilyName + "!App!";
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            return null;
        }
    }

    private static string? BuildLegacyGeneratedTopLevelCommandPrefix()
    {
        try
        {
            return CommandIds.LegacyGeneratedTopLevelPrefix(Package.Current.Id.FamilyName);
        }
        catch
        {
            return null;
        }
    }

    private bool IsLegacyGeneratedTopLevelCommandId(string id)
    {
        return !string.IsNullOrWhiteSpace(this._legacyGeneratedTopLevelCommandPrefix)
               && id.StartsWith(this._legacyGeneratedTopLevelCommandPrefix, StringComparison.Ordinal);
    }

    [Flags]
    private enum RefreshScope
    {
        None = 0, Audio = 1, OtherPages = 2, AudioDevices = 4, MicrophoneActivity = 8, Display = 16, Wifi = 32, Network = 64,
        InputLanguage = 128, NightLight = 256, MediaPrivacy = 512, Vpn = 1024,
    }
}
