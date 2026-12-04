// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using static JPSoftworks.SystemCenterExtension.FeatureCommandItems;

namespace JPSoftworks.SystemCenterExtension;

internal sealed class PowerFeatureProvider
{
    private readonly ListItem _dockPowerPageItem;
    private readonly CommandItem _powerModePickerItem;
    private readonly ListItem _homeEnergySaverItem;

    private readonly SystemCenterService _service;
    private readonly Action _raiseItemsChanged;
    private readonly QuickControlStatusChanged _updateQuickControlStatus;
    private volatile ListItem[]? _homePowerModes;
    private PowerStatusSnapshot? _lastModePower;

    internal PowerPage Page { get; }

    internal WrappedDockItem DockBand { get; }

    internal CommandItem[] HomeCommands { get; }

    internal ListItem[] HomeModes => this._homePowerModes ?? [];

    internal PowerFeatureProvider(
        SystemCenterService service,
        Action refresh,
        Action raiseItemsChanged,
        QuickControlStatusChanged updateQuickControlStatus)
    {
        this._service = service;
        this._raiseItemsChanged = raiseItemsChanged;
        this._updateQuickControlStatus = updateQuickControlStatus;
        this.Page = new PowerPage(service, refresh) { Id = CommandIds.Pages.Power };
        this._dockPowerPageItem = CreatePageItem(this.Page, this.Page.Title, string.Empty, Icons.BatteryUnknown);
        this._dockPowerPageItem.MoreCommands = this.Page.GetDockActions();
        SetDockLabelHints(this._dockPowerPageItem, "100%", "Battery - Plugged in", tabularDigits: true);
        this.DockBand = CreateSingleItemDockBand(CommandIds.Dock.Power, this.Page.Title, this._dockPowerPageItem);

        this._powerModePickerItem = new CommandItem(this.Page.Modes) { Title = this.Page.Modes.Title, Icon = Icons.Power };
        this._homeEnergySaverItem = this.Page.CreateEnergySaverSettingsCommand();
        var batteryHealth = this.Page.BatteryHealth;
        this.HomeCommands =
            [this._homeEnergySaverItem, new CommandItem(batteryHealth) { Title = batteryHealth.Name, Icon = batteryHealth.Icon }];
    }

    internal void InitializeHomeStatus()
    {
        this._homeEnergySaverItem.Subtitle = "Checking state...";
    }

    internal ICommandItem? FindModeCommand(string id)
    {
        var modes = this._homePowerModes ?? this.Page.HomeCommands(this._service.GetPowerStatus());
        return modes.FirstOrDefault(item => item.Command?.Id == id);
    }

    internal void UpdatePage(PowerStatusSnapshot power)
    {
        this.Page.UpdateStatus(power);
        this._dockPowerPageItem.MoreCommands = this.Page.GetDockActions(power);
    }

    internal void UpdateVisuals(PowerStatusSnapshot power)
    {
        this._dockPowerPageItem.Title = power is { HasBattery: true, BatteryPercent: int percent } ? $"{percent}%" : this.Page.Title;
        this._dockPowerPageItem.Subtitle = power.HasBattery == true
            ? $"Battery - {power.FormatSummary(includeBatteryPercent: false)}"
            : power.Summary;
        this._powerModePickerItem.Subtitle = PowerPage.ModeSubtitle(power);
        this._homeEnergySaverItem.Subtitle = PowerPage.EnergySaverStatus(power);
        UpdateActionIcon(this._homeEnergySaverItem, PowerPage.EnergySaverIcon(power));
        this._dockPowerPageItem.Icon = Icons.Battery(power);
        this.Page.Icon = Icons.Battery(power);
        var powerStatus = power switch
        {
            { HasBattery: true, BatteryPercent: int charge } => $"{charge}%",
            { HasBattery: true } => power.BatteryStatus,
            { CurrentPowerModeName.Length: > 0 } => power.CurrentPowerModeName,
            _ => power.ActivePlanName,
        };
        this._updateQuickControlStatus(this.DockBand, powerStatus, power.Summary);

        this.DockBand.Subtitle = this._dockPowerPageItem.Subtitle;
        this.DockBand.Icon = this._dockPowerPageItem.Icon;
    }

    internal ICommandItem? FindStaticCommandItem(string id)
    {
        return id switch
        {
            CommandIds.Pages.Power => this._dockPowerPageItem,
            CommandIds.Pages.PowerMode => this._powerModePickerItem,
            CommandIds.Actions.PowerSettings => this.Page.CreateSettingsItem(),
            CommandIds.Actions.BatteryReport => this.Page.BatteryHealth.CreateReportItem(),
            CommandIds.Pages.PeripheralBatteries => this.Page.PeripheralBatteriesItem,
            CommandIds.Dock.Power => this.DockBand,
            _ => null,
        };
    }

    internal void UpdatePowerModeCommands(PowerStatusSnapshot power)
    {
        if (this._lastModePower is { } last && PowerPage.SameModeOptions(power, last))
        {
            return;
        }

        var previous = this._homePowerModes;
        this._lastModePower = power;
        var modes = this.Page.HomeCommands(power);
        if (previous is not null && LiveListItems.TryUpdate(previous, modes))
        {
            return;
        }

        this._homePowerModes = modes;
        if (previous is { Length: > 0 } || modes.Length > 0)
        {
            this._raiseItemsChanged();
        }
    }
}
