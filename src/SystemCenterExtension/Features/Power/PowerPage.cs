// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class PowerPage : SystemCenterListPage
{
    private readonly Lock _statusGate = new();
    private readonly LiveListItems _overviewItems = new();
    private readonly LiveListItems _modeItems = new();
    private readonly ListItem _batteryItem;
    private readonly IContextItem[] _dockSettings;
    private readonly IContextItem[] _dockSettingsWithBatterySaver;
    private (bool HasBattery, bool HasModes, bool? SaverOn)? _dockOptions;
    private IContextItem[] _dockActions = [];
    private PowerStatusSnapshot? _power;
    private PowerStatusSnapshot? _modePower;
    private (Guid Scheme, uint Percent, bool CanChange)? _threshold;

    internal CommandPickerPage Modes { get; }

    internal BatteryHealthPage BatteryHealth { get; }

    internal PeripheralBatteriesPage PeripheralBatteries { get; }

    internal ListItem PeripheralBatteriesItem { get; }

    public PowerPage(SystemCenterService service, Action? stateChanged = null)
        : base(service, stateChanged)
    {
        this.Icon = Icons.Power;
        this.Title = "Battery & power";
        this.Name = "Open";
        this.PlaceholderText = "Search battery and power controls";
        this.BatteryHealth = new BatteryHealthPage(service);
        this._batteryItem = NavigationItem(this.BatteryHealth, "Battery", string.Empty, "Overview");
        this.PeripheralBatteries = new PeripheralBatteriesPage(service);
        this.PeripheralBatteriesItem = NavigationItem(
            this.PeripheralBatteries, this.PeripheralBatteries.Title, "Check Logitech Unifying devices", "Overview");
        this.Modes = new CommandPickerPage(
            CommandIds.Pages.PowerMode, "Set power mode...", "Choose mode", "Search power modes", Icons.Power, this.GetModeItems);

        var usesPowerAndBatterySettings = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);
        var settingsTitle = usesPowerAndBatterySettings ? "Power & battery settings" : "Power & sleep settings";
        var powerSettings = ContextCommand(settingsTitle, string.Empty, "Actions", settingsTitle, this.OpenPowerSettings, Icons.Settings);
        this._dockSettings = [powerSettings];
        this._dockSettingsWithBatterySaver = usesPowerAndBatterySettings
            ? this._dockSettings
            :
            [
                powerSettings,
                ContextCommand(
                    "Battery saver settings", string.Empty, "Actions", "Battery saver settings", this.OpenEnergySaverSettings,
                    Icons.EnergySaver()),
            ];
    }

    internal IContextItem[] GetDockActions(PowerStatusSnapshot? power = null)
    {
        var hasBattery = power?.HasBattery == true;
        var hasModes = power is { AvailableModes.Count: > 0 } && !ModesLocked(power);
        var saverOn = power is { CanToggleEnergySaver: true } ? power.IsBatterySaverOn : null;
        var options = (hasBattery, hasModes, saverOn);
        if (this._dockOptions == options)
        {
            return this._dockActions;
        }

        var actions = new List<IContextItem>(hasBattery ? this._dockSettingsWithBatterySaver : this._dockSettings);
        if (hasBattery || hasModes || saverOn.HasValue)
        {
            actions.Add(ContextSeparator());
        }

        if (hasBattery)
        {
            actions.Add(new CommandContextItem(this.BatteryHealth) { Title = this.BatteryHealth.Name });
        }

        if (hasModes)
        {
            actions.Add(new CommandContextItem(this.Modes) { Title = this.Modes.Title });
        }

        if (saverOn is bool enabled)
        {
            var title = $"Turn {EnergySaverMonitor.FeatureName.ToLowerInvariant()} {(enabled ? "off" : "on")}";
            actions.Add(ContextCommand(this.EnergySaverItem(power!, null), title));
        }

        this._dockOptions = options;
        this._dockActions = [.. actions];
        return this._dockActions;
    }

    private IListItem[] GetModeItems()
    {
        lock (this._statusGate)
        {
            this.ApplyModeStatus(this.Service.GetPowerStatus());
            return this._modeItems.Items!;
        }
    }

    internal static string ModeSubtitle(PowerStatusSnapshot power)
    {
        if (power.AvailableModes.Count == 0)
        {
            return "Power modes unavailable";
        }

        var source = power.IsPluggedIn switch { true => "Plugged in", false => "On battery", null => string.Empty };
        return string.Join(" - ", new[] { power.CurrentPowerModeName, source }.Where(value => value.Length > 0));
    }

    private List<IListItem> PowerOptions(PowerStatusSnapshot power, bool includePlans)
    {
        var items = new List<IListItem>();
        if (includePlans)
        {
            items.Add(SeparatorItem("Power Modes"));
        }

        if (power.AvailableModes.Count == 0)
        {
            items.Add(
                StatusItem(
                    "Power modes", "Windows power mode selection is unavailable for this configuration", "Power Modes", Icons.Power));
        }

        if (includePlans && power.AvailableModes.Count == 0 && power.AvailablePlans.Count > 0)
        {
            items.Add(SeparatorItem("Power Plans"));
            foreach (var plan in power.AvailablePlans)
            {
                items.Add(
                    ActionItem(
                        plan.Name, plan.IsActive ? "Current" : string.Empty, "Power Plans", "Switch plan", () =>
                        {
                            var message = this.Service.SetPowerPlan(plan.Guid);
                            this.NotifyStateChanged(250);
                            return KeepOpenToast(message);
                        }, Icons.PowerPlan(plan)));
            }
        }

        if (ModesLocked(power) && power.AvailableModes.Count > 0)
        {
            items.Add(
                StatusItem("Power mode", $"{power.CurrentPowerModeName}. Turn off Energy saver to change it.", "Power Modes", Icons.Power));
        }
        else
        {
            items.AddRange(power.AvailableModes.Select(mode => this.ModeItem(mode, power.IsPluggedIn == true, forHome: false)));
        }

        return items;
    }

    private static bool ModesLocked(PowerStatusSnapshot power)
    {
        return EnergySaverMonitor.SupportsAcPower && power.IsBatterySaverOn == true;
    }

    internal ListItem[] HomeCommands(PowerStatusSnapshot power)
    {
        return power.IsPluggedIn is bool pluggedIn && !ModesLocked(power)
            ? power.AvailableModes.Select(mode => this.ModeItem(mode, pluggedIn, forHome: true)).ToArray()
            : [];
    }

    private ListItem ModeItem(PowerModeSnapshot mode, bool pluggedIn, bool forHome)
    {
        var source = pluggedIn ? "Plugged in" : "On battery";
        var subtitle = mode.IsActive ? $"Current - {source}" : source;
        return ActionItem(
            forHome ? $"Set power mode - {mode.Name}" : mode.Name, subtitle, "Power Modes", "Set mode", () =>
            {
                var message = this.Service.SetPowerMode(mode.Guid, pluggedIn);
                this.NotifyStateChanged(250);
                return KeepOpenToast(message);
            }, Icons.PowerMode(mode.Name, mode.IsActive), forHome ? CommandIds.Actions.PowerModePrefix + mode.Guid : string.Empty);
    }

    public override IListItem[] GetItems()
    {
        lock (this._statusGate)
        {
            this.ApplyPowerStatus(this.Service.GetPowerStatus());
            return this._overviewItems.Items!;
        }
    }

    private IListItem[] BuildPowerItems(PowerStatusSnapshot power, (Guid Scheme, uint Percent, bool CanChange)? threshold)
    {
        var items = this.PowerOptions(power, includePlans: true);
        items.Add(SeparatorItem("Overview"));
        items.Add(StatusItem("Active power plan", power.ActivePlanName, "Overview", Icons.PowerMode(power.ActivePlanName)));
        items.Add(this._batteryItem);
        items.Add(this.PeripheralBatteriesItem);

        if (power.HasBattery == true || EnergySaverMonitor.SupportsAcPower)
        {
            items.Add(this.EnergySaverItem(power, threshold));
        }

        items.Add(SeparatorItem("Actions"));
        items.Add(this.CreateSettingsItem());
        return [.. items];
    }

    internal ListItem CreateSettingsItem()
    {
        return ActionItem(
            "Open power & sleep settings", string.Empty, "Actions", "Power settings", this.OpenPowerSettings, Icons.Settings,
            CommandIds.Actions.PowerSettings);
    }

    private CommandResult OpenPowerSettings()
    {
        return this.Service.OpenUri("ms-settings:powersleep")
            ? CommandResult.Hide()
            : KeepOpenToast("Windows could not open power settings.");
    }

    internal void UpdateStatus(PowerStatusSnapshot power)
    {
        bool changed;
        bool modesChanged;
        lock (this._statusGate)
        {
            modesChanged = this._modePower is not null && this.ApplyModeStatus(power);
            changed = this._power is not null && this.ApplyPowerStatus(power);
        }

        if (modesChanged)
        {
            this.Modes.Refresh();
        }

        if (changed)
        {
            this.RefreshSoft();
        }
    }

    private bool ApplyModeStatus(PowerStatusSnapshot power)
    {
        var previous = this._modePower;
        this._modePower = power;
        return (previous is null || this._modeItems.Items is null || !SameModeOptions(power, previous))
               && this._modeItems.Update(this.PowerOptions(power, includePlans: false).ToArray());
    }

    private bool ApplyPowerStatus(PowerStatusSnapshot power)
    {
        var previous = this._power;
        var threshold = this.Service.GetEnergySaverBatteryThreshold(power.HasBattery);
        var thresholdChanged = this._threshold != threshold;
        this._power = power;
        this._threshold = threshold;
        this.UpdateBattery(power);
        return (previous is null || this._overviewItems.Items is null || !SameOverviewOptions(power, previous) || thresholdChanged)
               && this._overviewItems.Update(this.BuildPowerItems(power, threshold));
    }

    internal static bool SameModeOptions(PowerStatusSnapshot current, PowerStatusSnapshot previous)
    {
        return current.IsPluggedIn == previous.IsPluggedIn
               && current.IsBatterySaverOn == previous.IsBatterySaverOn
               && current.CurrentPowerModeName == previous.CurrentPowerModeName
               && current.AvailableModes.SequenceEqual(previous.AvailableModes);
    }

    private static bool SameOverviewOptions(PowerStatusSnapshot current, PowerStatusSnapshot previous)
    {
        return current.HasBattery == previous.HasBattery
               && current.ActivePlanName == previous.ActivePlanName
               && current.CanToggleEnergySaver == previous.CanToggleEnergySaver
               && SameModeOptions(current, previous)
               && (current.AvailableModes.Count > 0 || current.AvailablePlans.SequenceEqual(previous.AvailablePlans));
    }

    private void UpdateBattery(PowerStatusSnapshot power)
    {
        var subtitle = power.HasBattery switch
        {
            true when power.BatteryPercent is int percent => $"{percent}% - {power.BatteryStatus}",
            true => power.BatteryStatus,
            false => "No battery detected on this device",
            null => "Battery status unavailable",
        };
        if (power.HasBattery == true && power.EstimatedBatteryTimeRemaining is { } remaining)
        {
            subtitle += $" - {FormatBatteryTimeRemaining(remaining)}";
        }

        if (this._batteryItem.Subtitle != subtitle)
        {
            this._batteryItem.Subtitle = subtitle;
        }

        UpdatePercentageMeter(this._batteryItem, power.HasBattery == true ? power.BatteryPercent : null);

        var icon = Icons.Battery(power);
        if (this._batteryItem.Icon?.Dark?.Icon != icon.Dark?.Icon)
        {
            this._batteryItem.Icon = icon;
        }
    }

    private static string FormatBatteryTimeRemaining(TimeSpan remaining)
    {
        var hours = (int)remaining.TotalHours;
        return (hours, remaining.Minutes) switch
        {
            (0, 0) => "Less than 1 min remaining",
            (0, var minutes) => $"About {minutes} min remaining",
            (_, 0) => $"About {hours} h remaining",
            (_, var minutes) => $"About {hours} h {minutes} min remaining",
        };
    }

    internal ListItem CreateEnergySaverSettingsCommand()
    {
        var name = EnergySaverMonitor.FeatureName;
        return ActionItem(
            name, string.Empty, "Power", $"Open {name} settings", this.OpenEnergySaverSettings, Icons.EnergySaver(),
            CommandIds.Actions.PowerSaverSettings);
    }

    internal static string EnergySaverStatus(PowerStatusSnapshot power)
    {
        return power.IsBatterySaverOn switch
        {
            true => "On",
            _ when !EnergySaverMonitor.SupportsAcPower && power.HasBattery == false => "No battery detected",
            false when !EnergySaverMonitor.SupportsAcPower && power.IsPluggedIn == true => "Off while plugged in",
            false => "Off",
            null => "Windows has not reported the current state",
        };
    }

    internal static IconInfo EnergySaverIcon(PowerStatusSnapshot power)
    {
        return Icons.EnergySaver(!EnergySaverMonitor.SupportsAcPower && power.HasBattery == false ? null : power.IsBatterySaverOn);
    }

    private CommandResult OpenEnergySaverSettings()
    {
        return this.Service.OpenEnergySaverSettings()
            ? CommandResult.Hide()
            : KeepOpenToast($"Windows could not open {EnergySaverMonitor.FeatureName} settings.");
    }

    private ListItem EnergySaverItem(PowerStatusSnapshot power, (Guid Scheme, uint Percent, bool CanChange)? setting)
    {
        var name = EnergySaverMonitor.FeatureName;
        var status = EnergySaverStatus(power);
        var settings = $"Open {name} settings";
        var icon = EnergySaverIcon(power);
        var commands = new List<IContextItem>();
        ListItem item;
        if (power.CanToggleEnergySaver && power.IsBatterySaverOn is bool enabled)
        {
            var toggle = enabled ? "Turn off" : "Turn on";
            item = ActionItem(
                name, status, "Overview", toggle, () =>
                {
                    var message = EnergySaverMonitor.SetEnabled(!enabled);
                    this.NotifyStateChanged();
                    return KeepOpenToast(message);
                }, icon);
            commands.Add(ContextCommand(settings, string.Empty, "Overview", "Settings", this.OpenEnergySaverSettings, Icons.Settings));
        }
        else
        {
            item = ActionItem(name, status, "Overview", "Settings", this.OpenEnergySaverSettings, icon);
        }

        if (setting is { } threshold)
        {
            var value = threshold.Percent == 0 ? "off" : $"{threshold.Percent}%";
            item.Subtitle = $"{status}. Automatic battery threshold is {value}.";
            if (threshold.CanChange)
            {
                commands.Add(ContextSeparator());
                uint[] presets = [0, 10, 20, 30, 40, 50, 100];
                foreach (var percent in presets.Append(threshold.Percent).Distinct().Order())
                {
                    var (title, commandName) = percent switch
                    {
                        0 => ("Never activate automatically", "Never activate"),
                        100 => ("Always activate on battery", "Always on battery"),
                        _ => ($"Activate at {percent}%", $"Activate at {percent}%"),
                    };
                    commands.Add(
                        ContextCommand(
                            title, $"Automatic threshold for {power.ActivePlanName}", "Overview", commandName, () =>
                            {
                                var message = this.Service.SetEnergySaverBatteryThreshold(threshold.Scheme, percent);
                                this.NotifyStateChanged(250);
                                return KeepOpenToast(message);
                            }, Icons.RadioButton(percent == threshold.Percent)));
                }
            }
        }

        item.MoreCommands = [.. commands];
        return item;
    }
}
