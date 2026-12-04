// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class AccessibilityPage : SystemCenterListPage
{
    private const string TurnOn = "Turn on";
    private const string TurnOff = "Turn off";
    private readonly Lock _statusGate = new();
    private readonly LiveListItems _items = new();
    private readonly ListItem _settingsItem;
    private readonly List<(ResultCommand Toggle, ResultCommand Feature)> _dockToggles = [];
    private (AccessibilityStatusSnapshot Status, bool CanToggleColorFilters)? _status;

    internal IContextItem[] DockActions { get; private set; }

    public AccessibilityPage(SystemCenterService service, Action? stateChanged = null)
        : base(service, stateChanged)
    {
        this.Icon = Icons.Accessibility;
        this.Title = "Accessibility";
        this.Name = "Open";
        this.PlaceholderText = "Search accessibility features";
        this._settingsItem = ActionItem(
            "Open Accessibility settings", string.Empty, "Actions", "Settings",
            () => this.Service.OpenUri("ms-settings:easeofaccess-display")
                ? CommandResult.Hide()
                : KeepOpenToast("Windows could not open Accessibility settings."), Icons.AccessibilitySettings,
            CommandIds.Actions.AccessibilitySettings);
        this.DockActions = [ContextCommand(this._settingsItem)];
    }

    public override IListItem[] GetItems()
    {
        lock (this._statusGate)
        {
            this.ApplyStatus(this.Service.GetAccessibilityStatus());
            return this._items.Items!;
        }
    }

    private IListItem[] BuildItems(AccessibilityStatusSnapshot accessibility, bool canToggleColorFilters)
    {
        List<IListItem> visualItems =
        [
            SeparatorItem("Visual"),
            this.CreateFeatureItem(
                CommandIds.Actions.Magnifier, "Magnifier", "Visual", accessibility.IsMagnifierAvailable, true, accessibility.IsMagnifierOn,
                () => this.Service.SetMagnifier(!accessibility.IsMagnifierOn), "ms-settings:easeofaccess-magnifier",
                Icons.Magnifier(accessibility.IsMagnifierOn)),
            this.CreateFeatureItem(
                CommandIds.Actions.Narrator, "Narrator", "Visual", accessibility.IsNarratorAvailable, true, accessibility.IsNarratorOn,
                () => this.Service.SetNarrator(!accessibility.IsNarratorOn), "ms-settings:easeofaccess-narrator",
                Icons.Narrator(accessibility.IsNarratorOn)),
            this.CreateFeatureItem(
                CommandIds.Actions.ColorFilters, "Color filters", "Visual", true, accessibility.IsColorFiltersStateKnown,
                accessibility.IsColorFiltersOn,
                canToggleColorFilters ? () => this.Service.SetColorFilters(!accessibility.IsColorFiltersOn) : null,
                "ms-settings:easeofaccess-colorfilter", Icons.ColorFilters(canToggleColorFilters ? accessibility.IsColorFiltersOn : null),
                turnsOffWhenEnabled: accessibility.IsScreenTintOn == true ? "Screen tint" : null),
        ];

        if (accessibility.IsScreenTintOn is bool isScreenTintOn)
        {
            visualItems.Add(
                this.CreateFeatureItem(
                    CommandIds.Actions.ScreenTint, "Screen tint", "Visual", true, true, isScreenTintOn,
                    () => ScreenTint.SetEnabled(!isScreenTintOn), ScreenTint.SettingsUri, Icons.ScreenTint(isScreenTintOn),
                    turnsOffWhenEnabled: accessibility.IsColorFiltersStateKnown && accessibility.IsColorFiltersOn
                        ? "Color filters"
                        : null));
        }

        return
        [
            .. visualItems,
            SeparatorItem("Hearing"),
            this.CreateFeatureItem(
                CommandIds.Actions.CaptionsToggle, "Live captions", "Hearing", accessibility.IsLiveCaptionsAvailable, true,
                accessibility.IsLiveCaptionsOn, () => this.Service.SetLiveCaptions(!accessibility.IsLiveCaptionsOn),
                "ms-settings:easeofaccess-closedcaptioning", Icons.LiveCaptions(accessibility.IsLiveCaptionsOn)),
            this.CreateFeatureItem(
                CommandIds.Actions.MonoAudio, "Mono audio", "Hearing", true, accessibility.IsMonoAudioStateKnown,
                accessibility.IsMonoAudioOn, null, "ms-settings:easeofaccess-audio", Icons.MonoAudioSettings),
            SeparatorItem("Motor"),
            this.CreateFeatureItem(
                CommandIds.Actions.VoiceAccess, "Voice access", "Motor", accessibility.IsVoiceAccessAvailable, true,
                accessibility.IsVoiceAccessOn, () => this.Service.SetVoiceAccess(!accessibility.IsVoiceAccessOn),
                "ms-settings:easeofaccess-speechrecognition", Icons.VoiceAccess(accessibility.IsVoiceAccessOn)),
            this.CreateFeatureItem(
                CommandIds.Actions.StickyKeys, "Sticky Keys", "Motor", true, true, accessibility.IsStickyKeysOn,
                () => this.Service.SetStickyKeys(!accessibility.IsStickyKeysOn), "ms-settings:easeofaccess-keyboard",
                Icons.StickyKeys(accessibility.IsStickyKeysOn)),
            SeparatorItem("Actions"),
            this._settingsItem,
        ];
    }

    internal IListItem? Restore(string id)
    {
        return id.StartsWith(CommandIds.Actions.AccessibilityPrefix, StringComparison.Ordinal)
            ? this.GetItems().FirstOrDefault(item => item.Command?.Id == id)
            : null;
    }

    internal void UpdateStatus(AccessibilityStatusSnapshot accessibility)
    {
        lock (this._statusGate)
        {
            if (!this.ApplyStatus(accessibility))
            {
                return;
            }
        }

        this.RefreshSoft();
    }

    private bool ApplyStatus(AccessibilityStatusSnapshot accessibility)
    {
        var canToggleColorFilters = accessibility.IsColorFiltersStateKnown && this.Service.CanToggleColorFilters();
        var status = (accessibility, canToggleColorFilters);
        if (this._status == status)
        {
            return false;
        }

        var rebuildDock = this._status?.CanToggleColorFilters != canToggleColorFilters;
        this._status = status;
        var changed = this._items.Update(this.BuildItems(accessibility, canToggleColorFilters));
        if (changed || rebuildDock)
        {
            this._dockToggles.Clear();
            var actions = new List<IContextItem> { ContextCommand(this._settingsItem), ContextSeparator() };
            foreach (var item in this._items.Items!)
            {
                var title = item.Command?.Id switch
                {
                    CommandIds.Actions.Magnifier => "Toggle Magnifier",
                    CommandIds.Actions.Narrator => "Toggle Narrator",
                    CommandIds.Actions.ColorFilters when canToggleColorFilters => "Toggle color filters",
                    CommandIds.Actions.ScreenTint => "Toggle screen tint",
                    CommandIds.Actions.CaptionsToggle => "Toggle live captions",
                    CommandIds.Actions.VoiceAccess => "Toggle voice access",
                    CommandIds.Actions.StickyKeys => "Toggle Sticky Keys",
                    _ => null,
                };
                if (title is not null && item.Command is ResultCommand feature)
                {
                    var toggle = CreateDockToggle(feature.Id, item.Title, this.GetItems);
                    this._dockToggles.Add((toggle, feature));
                    actions.Add(new CommandContextItem(toggle) { Title = title });
                }
            }

            this.DockActions = [.. actions];
        }

        foreach (var (toggle, feature) in this._dockToggles)
        {
            toggle.Name = feature.Name;
            toggle.Icon = feature.Icon;
        }

        return changed;
    }

    private static ResultCommand CreateDockToggle(string id, string name, Func<IListItem[]> getItems)
    {
        return new ResultCommand(
            name, () =>
            {
                var feature = getItems().FirstOrDefault(item => item.Command?.Id == id);
                return feature?.Command is ResultCommand { Name: TurnOn or TurnOff } command
                    ? command.Invoke()
                    : KeepOpenToast($"{name} cannot be toggled right now.");
            }) { Id = id };
    }

    internal ListItem LiveCaptionsCommand()
    {
        return ActionItem(
            "Toggle live captions", string.Empty, "Hearing", "Toggle live captions", () =>
            {
                var state = this.Service.GetAccessibilityStatus();
                if (!state.IsLiveCaptionsAvailable)
                {
                    return KeepOpenToast("Live captions are unavailable on this Windows build.");
                }

                var result = this.Service.SetLiveCaptions(!state.IsLiveCaptionsOn);
                this.NotifyStateChanged(250);
                return KeepOpenToast(result);
            }, Icons.Accessibility, CommandIds.Actions.CaptionsToggle);
    }

    private ListItem CreateFeatureItem(
        string id,
        string title,
        string section,
        bool isAvailable,
        bool isStateKnown,
        bool isEnabled,
        Func<string>? toggleAction,
        string settingsUri,
        IconInfo icon,
        string? turnsOffWhenEnabled = null)
    {
        if (!isAvailable)
        {
            var unavailableItem = StatusItem(title, "Not available on this Windows build", section, Icons.Accessibility);
            unavailableItem.Tags = [TagItem("Unavailable", Icons.Settings)];
            unavailableItem.MoreCommands =
            [
                ContextCommand(
                    "Settings", string.Empty, section, "Settings",
                    () => this.Service.OpenUri(settingsUri)
                        ? CommandResult.Hide()
                        : KeepOpenToast($"Windows could not open {title} settings."), Icons.Settings),
            ];

            return unavailableItem;
        }

        var subtitle = isStateKnown ? (isEnabled ? "On" : "Off") : "State unavailable";

        if (toggleAction is null)
        {
            return ActionItem(
                title, $"{subtitle} - Change in Windows Settings", section, "Settings",
                () => this.Service.OpenUri(settingsUri) ? CommandResult.Hide() : KeepOpenToast($"Windows could not open {title} settings."),
                icon, id);
        }

        if (!isEnabled && turnsOffWhenEnabled is not null)
        {
            subtitle = $"{subtitle} - Enabling turns off {turnsOffWhenEnabled}";
        }

        var item = ActionItem(
            title, subtitle, section, isEnabled ? TurnOff : TurnOn, () =>
            {
                var message = toggleAction();
                this.NotifyStateChanged(250);
                return KeepOpenToast(message);
            }, icon, id);

        item.MoreCommands =
        [
            ContextCommand(
                "Settings", string.Empty, section, "Settings",
                () => this.Service.OpenUri(settingsUri) ? CommandResult.Hide() : KeepOpenToast($"Windows could not open {title} settings."),
                Icons.Settings),
        ];

        return item;
    }
}
