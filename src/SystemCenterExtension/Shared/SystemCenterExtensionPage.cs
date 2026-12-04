// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class SystemCenterExtensionPage : SystemCenterListPage
{
    private readonly ListItem _audioItem;
    private readonly ListItem _bluetoothItem;
    private readonly ListItem _inputLanguageItem;
    private readonly ListItem _networkItem;
    private readonly ListItem _powerItem;
    private readonly ProjectionPage _projectionPage;
    private readonly SystemMenuPage _systemMenu;
    private readonly ListItem _accessibilityItem;
    private readonly ListItem _trayItem;
    private readonly ListItem _volumeItem;
    private readonly Func<ProviderGroup> _enabledGroups;
    private readonly Lock _desktopIconsGate = new();
    private ListItem? _desktopIconsItem;
    private bool? _desktopIconsVisible;

    internal ListItem ReportProblemItem { get; }

    public SystemCenterExtensionPage(
        SystemCenterService service,
        NetworkPage networkPage,
        BluetoothPage bluetoothPage,
        AudioPage audioPage,
        PowerPage powerPage,
        ProjectionPage projectionPage,
        InputLanguagePage inputLanguagePage,
        SystemMenuPage systemMenu,
        AccessibilityPage accessibilityPage,
        Page trayManagement,
        ListItem volumeItem,
        Func<ProviderGroup> enabledGroups)
        : base(service)
    {
        this.Icon = Icons.SystemCenter;
        this.Title = "System Center";
        this.Name = "Open";
        this.PlaceholderText = "Search system controls";
        this.Id = CommandIds.Pages.Home;
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolderOption.DoNotVerify);
        var reportProblem = new ReportProblemPage(DiagnosticLog.Current, service.OpenUri, desktop);
        this.ReportProblemItem = NavigationItem(reportProblem, reportProblem.Title, "Save diagnostic logs and open GitHub Issues", "Help");

        this._networkItem = NavigationItem(networkPage, "Wi-Fi & network", string.Empty, "System");
        this._networkItem.MoreCommands = networkPage.RadioActions;
        this._bluetoothItem = NavigationItem(bluetoothPage, "Bluetooth devices", string.Empty, "System");
        this._audioItem = NavigationItem(audioPage, "Volume & mixer", string.Empty, "System");
        this._powerItem = NavigationItem(powerPage, "Battery & power", string.Empty, "System");
        this._projectionPage = projectionPage;
        this._inputLanguageItem = NavigationItem(inputLanguagePage, "Input language", string.Empty, "System");
        this._systemMenu = systemMenu;
        this._accessibilityItem = NavigationItem(accessibilityPage, "Accessibility", string.Empty, "System");
        this._trayItem = NavigationItem(trayManagement, "Manage tray icons for the Dock...", string.Empty, "System");
        this._volumeItem = volumeItem;
        this._enabledGroups = enabledGroups;
    }

    public override IListItem[] GetItems()
    {
        var enabled = this._enabledGroups();
        List<IListItem> items = [];
        if (enabled != ProviderGroup.None)
        {
            items.Add(SeparatorItem("System Controls"));
        }

        if (enabled.HasFlag(ProviderGroup.SystemTools))
        {
            items.Add(NavigationItem(this._systemMenu, this._systemMenu.Title, SystemMenuPage.Summary, "System", Icons.SystemMenu));
        }

        if (enabled.HasFlag(ProviderGroup.Connectivity))
        {
            var network = this.Service.GetNetworkStatus();
            var bluetooth = this.Service.GetBluetoothStatus();
            UpdateSummary(this._networkItem, network.Summary, Icons.Wifi(network));
            UpdateSummary(this._bluetoothItem, FormatBluetoothSubtitle(bluetooth), Icons.BluetoothStatus(bluetooth));
            items.Add(this._networkItem);
            items.Add(this._bluetoothItem);
        }

        if (enabled.HasFlag(ProviderGroup.Audio))
        {
            var audio = this.Service.GetAudioStatus(includeDevices: false);
            this.UpdateAudioSummary(audio, Icons.Volume(audio));
            items.Add(this._audioItem);
        }

        if (enabled.HasFlag(ProviderGroup.Volume))
        {
            items.Add(this._volumeItem);
        }

        if (enabled.HasFlag(ProviderGroup.Power))
        {
            var power = this.Service.GetPowerStatus();
            UpdateSummary(this._powerItem, power.Summary, Icons.Battery(power));
            items.Add(this._powerItem);
        }

        if (enabled.HasFlag(ProviderGroup.Display))
        {
            items.Add(
                NavigationItem(
                    this._projectionPage, "Cast & projection", "Cast, project, HDR, presentation mode, and monitor power", "System"));
        }

        if (enabled.HasFlag(ProviderGroup.SystemTools))
        {
            this.UpdateInputLanguageSummary(this.Service.GetInputLanguageStatus());
            items.Add(this._inputLanguageItem);
        }

        if (enabled.HasFlag(ProviderGroup.Accessibility))
        {
            items.Add(this._accessibilityItem);
        }

        if (enabled.HasFlag(ProviderGroup.TrayNotifications))
        {
            items.Add(this._trayItem);
        }

        items.Add(SeparatorItem("Quick Actions"));
        if (enabled.HasFlag(ProviderGroup.Display))
        {
            items.Add(this._projectionPage.ShowDesktopCommand("Quick Actions"));
            items.Add(this._projectionPage.OpenTaskViewCommand("Quick Actions"));
            lock (this._desktopIconsGate)
            {
                this.ApplyDesktopIcons(this.Service.GetDesktopIconsVisible());
                items.Add(this._desktopIconsItem!);
            }
        }

        items.Add(
            ActionItem(
                "Refresh", string.Empty, "Quick Actions", "Refresh", () =>
                {
                    this.Refresh();
                    return CommandResult.KeepOpen();
                }, Icons.Refresh));
        items.Add(SeparatorItem("Help"));
        items.Add(this.ReportProblemItem);
        return [.. items];
    }

    internal void UpdateDesktopIcons(bool? visible)
    {
        lock (this._desktopIconsGate)
        {
            if (this._desktopIconsItem is not null)
            {
                this.ApplyDesktopIcons(visible);
            }
        }
    }

    private void ApplyDesktopIcons(bool? visible)
    {
        if (this._desktopIconsItem is null)
        {
            this._desktopIconsItem = this.DesktopIconsItem("Quick Actions", visible);
        }
        else if (this._desktopIconsVisible != visible)
        {
            LiveListItems.UpdateItem(this._desktopIconsItem, this.DesktopIconsItem("Quick Actions", visible));
        }

        this._desktopIconsVisible = visible;
    }

    internal void UpdateAudioSummary(AudioStatusSnapshot audio, IconInfo icon)
    {
        UpdateSummary(this._audioItem, FormatAudioSubtitle(audio), icon);
    }

    internal void UpdateSummaries(NetworkStatusSnapshot network, BluetoothStatusSnapshot bluetooth, PowerStatusSnapshot power)
    {
        UpdateSummary(this._networkItem, network.Summary, Icons.Wifi(network));
        UpdateSummary(this._bluetoothItem, FormatBluetoothSubtitle(bluetooth), Icons.BluetoothStatus(bluetooth));
        UpdateSummary(this._powerItem, power.Summary, Icons.Battery(power));
    }

    internal void UpdateInputLanguageSummary(InputLanguageStatusSnapshot inputLanguage)
    {
        UpdateSummary(this._inputLanguageItem, FormatInputLanguageSubtitle(inputLanguage), Icons.InputLanguage(inputLanguage));
    }

    private static void UpdateSummary(ListItem item, string subtitle, IconInfo icon)
    {
        if (item.Subtitle != subtitle)
        {
            item.Subtitle = subtitle;
        }

        if (!LiveListItems.SameIcon(item.Icon, icon))
        {
            item.Icon = icon;
        }
    }

    private static string FormatBluetoothSubtitle(BluetoothStatusSnapshot bluetooth)
    {
        if (bluetooth.CheckingRadio)
        {
            return "Checking Bluetooth radio...";
        }

        if (bluetooth.RadioReadFailed)
        {
            return "Could not check the Bluetooth radio";
        }

        if (!bluetooth.HasBluetoothRadio)
        {
            return "No Bluetooth radio detected";
        }

        var connectedCount = bluetooth.ConnectedCount;
        if (!bluetooth.IsOn)
        {
            return "Bluetooth off";
        }

        return connectedCount switch
        {
            0 => "Bluetooth on",
            1 => "Bluetooth on - 1 device connected",
            _ => $"Bluetooth on - {connectedCount} devices connected",
        };
    }

    private static string FormatAudioSubtitle(AudioStatusSnapshot audio)
    {
        if (!audio.IsAvailable)
        {
            return "Audio status unavailable";
        }

        var deviceName = string.IsNullOrWhiteSpace(audio.DefaultOutputName) ? "Default output" : audio.DefaultOutputName;
        return audio.IsMuted ? $"{audio.VolumePercent}% volume, muted on {deviceName}" : $"{audio.VolumePercent}% volume on {deviceName}";
    }

    private static string FormatInputLanguageSubtitle(InputLanguageStatusSnapshot inputLanguage)
    {
        return $"{inputLanguage.Indicator} - {inputLanguage.CurrentDisplayName}";
    }
}
