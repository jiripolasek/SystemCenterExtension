// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class ProjectionPage : SystemCenterListPage
{
    private readonly Lock _statusGate = new();
    private readonly LiveListItems _items = new();
    private ListItem? _desktopIconsItem;
    private ListItem? _presentationItem;
    private ProjectionStatus? _status;

    public ProjectionPage(SystemCenterService service, Action? stateChanged = null)
        : base(service, stateChanged)
    {
        this.Icon = Icons.Projection;
        this.Title = "Cast & projection";
        this.Name = "Open";
        this.PlaceholderText = "Search displays, projection, and presentation";
    }

    public override IListItem[] GetItems()
    {
        lock (this._statusGate)
        {
            this.ApplyStatus(
                new(
                    DisplayControls.GetActiveTargets(), DisplayControls.GetPresentationState(), this.Service.GetDesktopIconsVisible(),
                    DisplayControls.CanTurnOffDisplays, DisplayControls.GetDisplayTopology()));
            return this._items.Items!;
        }
    }

    private IListItem[] BuildItems(ProjectionStatus status)
    {
        return
        [
            SeparatorItem("Panels"),
            this.OpenCastCommand(),
            this.OpenProjectCommand(),
            SeparatorItem("Display Switch"),
            .. this.DisplayModeCommands(current: status.Topology),
            SeparatorItem("HDR"),
            .. this.GetHdrItems(status.Targets),
            SeparatorItem("Presentation"),
            .. this.GetPresentationItems(status.Presentation),
            SeparatorItem("Monitor power"),
            status.CanTurnOffDisplays
                ? DisplayPowerCommand()
                : StatusItem("Turn off monitors", "Monitor power is unavailable in a remote session.", "Monitor power", Icons.DisplayOff),
            SeparatorItem("Desktop"),
            this._desktopIconsItem!,
            this.ShowDesktopCommand("Desktop"),
            this.OpenTaskViewCommand("Desktop"),
            SeparatorItem("Tools"),
            this.CreateDisplaySettingsItem(),
            this.CreateReceiverSettingsItem(),
        ];
    }

    internal ListItem CreateDisplaySettingsItem()
    {
        return ActionItem(
            "Display settings", string.Empty, "Tools", "Display settings",
            () => this.Service.OpenUri("ms-settings:display")
                ? CommandResult.Hide()
                : KeepOpenToast("Windows could not open display settings."), Icons.DisplaySettings, CommandIds.Actions.DisplaySettings);
    }

    internal ListItem CreateReceiverSettingsItem()
    {
        return ActionItem(
            "Projecting to this PC settings", string.Empty, "Actions", "Projection settings",
            () => this.Service.OpenUri("ms-settings:project")
                ? CommandResult.Hide()
                : KeepOpenToast("Windows could not open projection settings."), Icons.Settings, CommandIds.Actions.ProjectionSettings);
    }

    internal IContextItem[] GetDockActions(ListItem cast, ListItem project, HdrHomeItem hdr, ListItem presentation)
    {
        return
        [
            ContextCommand(this.CreateDisplaySettingsItem()),
            ContextCommand(this.CreateReceiverSettingsItem()),
            ContextSeparator(),
            ContextCommand(cast),
            ContextCommand(project),
            ContextSeparator(),
            hdr.DockAction,
            ContextCommand(presentation),
        ];
    }

    internal IContextItem[] GetDesktopDockActions(ListItem desktopIcons)
    {
        return [this.SettingsContextItem("Taskbar settings", "ms-settings:taskbar"), ContextSeparator(), ContextCommand(desktopIcons)];
    }

    internal IContextItem[] GetTaskViewDockActions(ListItem showDesktop)
    {
        return
        [
            this.SettingsContextItem("Multitasking settings", "ms-settings:multitasking"), ContextSeparator(), ContextCommand(showDesktop)
        ];
    }

    internal void UpdateStatus(
        List<DisplayHdrTarget>? targets,
        PresentationState presentation,
        bool? desktopIcons,
        DisplayTopology? topology)
    {
        lock (this._statusGate)
        {
            if (this._status is null
                || !this.ApplyStatus(new(targets, presentation, desktopIcons, DisplayControls.CanTurnOffDisplays, topology)))
            {
                return;
            }
        }

        this.RefreshSoft();
    }

    private bool ApplyStatus(ProjectionStatus status)
    {
        var previous = this._status;
        if (previous is not null
            && status.Presentation == previous.Presentation
            && status.DesktopIcons == previous.DesktopIcons
            && status.CanTurnOffDisplays == previous.CanTurnOffDisplays
            && status.Topology == previous.Topology
            && SameTargets(previous.Targets, status.Targets))
        {
            return false;
        }

        if (this._desktopIconsItem is null)
        {
            this._desktopIconsItem = this.DesktopIconsItem("Desktop", status.DesktopIcons);
        }
        else if (previous?.DesktopIcons != status.DesktopIcons)
        {
            LiveListItems.UpdateItem(this._desktopIconsItem, this.DesktopIconsItem("Desktop", status.DesktopIcons));
        }

        this._status = status;
        return this._items.Update(this.BuildItems(status));
    }

    private static bool SameTargets(IReadOnlyList<DisplayHdrTarget>? first, IReadOnlyList<DisplayHdrTarget>? second)
    {
        return ReferenceEquals(first, second) || (first is not null && second is not null && first.SequenceEqual(second));
    }

    internal ListItem OpenCastCommand()
    {
        return ActionItem(
            "Open Cast", string.Empty, "Panels", "Open Cast",
            () => this.Service.OpenCastPanel() ? CommandResult.Hide() : KeepOpenToast("Windows could not open the cast panel."), Icons.Cast,
            CommandIds.Actions.OpenCast);
    }

    internal ListItem OpenProjectCommand()
    {
        return ActionItem(
            "Open Project", string.Empty, "Panels", "Open Project",
            () => this.Service.OpenProjectPanel() ? CommandResult.Hide() : KeepOpenToast("Windows could not open the projection panel."),
            Icons.Projection, CommandIds.Actions.OpenProject);
    }

    internal ListItem[] DisplayModeCommands(bool forHome = false, DisplayTopology? current = null)
    {
        ListItem Mode(DisplayTopology topology, string id, string mode, Func<bool> apply)
        {
            var title = forHome ? "Set projection mode - " + mode : mode;
            return ActionItem(
                title, string.Empty, "Display Switch", mode, () => this.RunDisplayTopology(apply, mode),
                Icons.ProjectionMode(topology, current == topology), id);
        }

        return
        [
            Mode(DisplayTopology.Internal, CommandIds.Actions.ProjectionInternal, "PC screen only", this.Service.SwitchToInternalDisplay),
            Mode(
                DisplayTopology.Duplicate, CommandIds.Actions.ProjectionDuplicate, "Duplicate displays",
                this.Service.SwitchToClonedDisplays),
            Mode(DisplayTopology.Extend, CommandIds.Actions.ProjectionExtend, "Extend displays", this.Service.SwitchToExtendedDisplays),
            Mode(
                DisplayTopology.External, CommandIds.Actions.ProjectionExternal, "Second screen only",
                this.Service.SwitchToExternalDisplay),
        ];
    }

    internal static ListItem DisplayPowerCommand(bool forHome = false)
    {
        return ActionItem(
            forHome ? "Turn off displays" : "Turn off monitors", "Move the mouse or press a key to wake.", "Monitor power",
            "Turn off displays", TurnOffMonitors, Icons.DisplayOff, CommandIds.Actions.DisplaysOff);
    }

    internal ListItem ShowDesktopCommand(string section)
    {
        return ActionItem(
            "Show desktop", "Select again to restore windows", section, "Show desktop",
            () => this.Service.ShowDesktop() ? CommandResult.Hide() : KeepOpenToast("Windows could not show the desktop."),
            Icons.ShowDesktop, CommandIds.Actions.ShowDesktop);
    }

    internal ListItem OpenTaskViewCommand(string section)
    {
        return ActionItem(
            "Open Task View", string.Empty, section, "Open Task View",
            () => this.Service.OpenTaskView() ? CommandResult.Hide() : KeepOpenToast("Windows could not open Task View."), Icons.TaskView,
            CommandIds.Actions.OpenTaskView);
    }

    internal ListItem DesktopIconsCommand()
    {
        return ActionItem(
            "Toggle desktop icons", string.Empty, "Desktop", "Toggle desktop icons",
            () => KeepOpenToast(
                this.Service.GetDesktopIconsVisible() is bool visible
                    ? this.Service.SetDesktopIconsVisible(!visible)
                    : "Windows Explorer could not report desktop icon visibility."), Icons.DesktopIcons(),
            CommandIds.Actions.DesktopIconsToggle);
    }

    private CommandResult ToggleHdr()
    {
        return this.ToggleHdr(DisplayControls.GetActiveTargets());
    }

    private CommandResult ToggleHdr(List<DisplayHdrTarget>? targets)
    {
        var choices = targets?.Where(CanChangeHdr).ToArray();
        if (choices is null || choices.Length == 0)
        {
            return KeepOpenToast(HdrSummary(choices));
        }

        if (choices.Length == 1)
        {
            return this.ChangeHdr(choices[0]);
        }

        return CommandResult.Confirm(
            new ConfirmationArgs
            {
                Title = "Choose an HDR display",
                Description = "Select the display whose HDR setting you want to change.",
                PrimaryCommand = new HdrPicker(this),
            });
    }

    private static string HdrSummary(DisplayHdrTarget[]? choices)
    {
        if (choices is null)
        {
            return "HDR status unavailable";
        }

        return choices.Length switch
        {
            0 => "No adjustable HDR displays",
            1 => $"{HdrStatus(choices[0].Hdr)} - {choices[0].Name}",
            _ => $"{choices.Count(target => target.Hdr.Enabled)} of {choices.Length} HDR displays enabled",
        };
    }

    private static bool CanChangeHdr(DisplayHdrTarget target)
    {
        return target.Hdr.Availability == HdrAvailability.Supported && target.DevicePath.Length > 0;
    }

    private static string HdrStatus(HdrState hdr)
    {
        return hdr.Enabled == hdr.Active ? hdr.Active ? "On" : "Off" :
            hdr.Enabled ? "Enabled, currently inactive" : "Active, user setting is off";
    }

    private CommandResult ChangeHdr(DisplayHdrTarget target)
    {
        var result = DisplayControls.SetHdrEnabled(target, !target.Hdr.Enabled);
        this.NotifyStateChanged();
        return KeepOpenToast(result);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1859:Use concrete types when possible", Justification = "The page supplies a list and the HDR picker supplies an array.")]
    private IEnumerable<IListItem> GetHdrItems(IReadOnlyList<DisplayHdrTarget>? targets, Action? refreshPicker = null)
    {
        if (refreshPicker is not null && targets is not null)
        {
            if (targets.Count == 0)
            {
                yield return StatusItem("No adjustable HDR displays", string.Empty, "HDR", Icons.HdrUnavailable);
                yield break;
            }
        }

        if (targets is null || targets.Count == 0)
        {
            yield return StatusItem(
                "HDR", targets is null ? "Windows could not read the active display configuration." : "No active displays.", "HDR",
                Icons.HdrUnavailable);
            yield break;
        }

        foreach (var target in targets)
        {
            var title = $"HDR for {target.Name}";
            var hdr = target.Hdr;
            if (hdr.Availability is HdrAvailability.Unknown or HdrAvailability.Unsupported)
            {
                var subtitle = hdr.Availability == HdrAvailability.Unknown ? "Availability unknown" : "Unsupported in this configuration";
                yield return StatusItem(title, subtitle, "HDR", Icons.HdrUnavailable);
                continue;
            }

            var status = HdrStatus(hdr);
            if (!CanChangeHdr(target))
            {
                var reason = hdr.Availability == HdrAvailability.LimitedByPolicy
                    ? "Windows is limiting color changes."
                    : "Windows did not provide a monitor device path.";
                yield return StatusItem(title, $"{status}. {reason}", "HDR", Icons.HdrUnavailable);
                continue;
            }

            var action = hdr.Enabled ? "Turn off HDR" : "Turn on HDR";
            yield return ActionItem(
                title, status, "HDR", action, () =>
                {
                    var result = this.ChangeHdr(target);
                    refreshPicker?.Invoke();
                    return result;
                }, Icons.Hdr(hdr.Active));
        }
    }

    private IEnumerable<IListItem> GetPresentationItems(PresentationState state)
    {
        if (state.UnavailableReason is { } reason)
        {
            yield return StatusItem("Presentation mode", reason, "Presentation", Icons.Presentation());
            yield break;
        }

        if (state.Enabled is bool enabled)
        {
            var item = this.PresentationItem(start: !enabled, enabled);
            if (this._presentationItem is null)
            {
                this._presentationItem = item;
            }
            else
            {
                LiveListItems.UpdateItem(this._presentationItem, item);
            }

            yield return this._presentationItem;
            yield break;
        }

        yield return StatusItem(
            "Presentation mode", "Windows could not determine whether presentation mode is active.", "Presentation", Icons.Presentation());
        yield return this.PresentationItem(start: true);
        yield return this.PresentationItem(start: false);
    }

    private ListItem PresentationItem(bool start, bool? enabled = null)
    {
        var status = enabled switch { true => "On. ", false => "Off. ", null => string.Empty };
        var icon = Icons.Presentation(enabled);
        if (start)
        {
            return ActionItem(
                "Start presentation mode", status + "Apply your Windows presentation settings and keep the PC awake.", "Presentation",
                "Start presentation", () => this.ChangePresentationMode(true), icon);
        }

        return ActionItem(
            "Stop presentation mode", status + "Restore the Windows settings used before the presentation.", "Presentation",
            "Stop presentation", () => this.ChangePresentationMode(false), icon);
    }

    internal ListItem PresentationCommand()
    {
        return ActionItem(
            "Toggle presentation mode", string.Empty, "Presentation", "Toggle presentation", () =>
            {
                var state = DisplayControls.GetPresentationState();
                return state.Enabled is bool enabled
                    ? this.ChangePresentationMode(!enabled)
                    : KeepOpenToast(state.UnavailableReason ?? "Windows could not determine the current presentation mode.");
            }, Icons.Presentation(), CommandIds.Actions.PresentationToggle);
    }

    private CommandResult ChangePresentationMode(bool enabled)
    {
        var message = DisplayControls.SetPresentationMode(enabled);
        _ = this.RefreshPresentationAsync();
        return KeepOpenToast(message);
    }

    private async Task RefreshPresentationAsync()
    {
        await Task.Delay(750).ConfigureAwait(false);
        this.NotifyStateChanged();
    }

    private static CommandResult TurnOffMonitors()
    {
        if (!DisplayControls.CanTurnOffDisplays)
        {
            return KeepOpenToast("Monitor power is unavailable in a remote session.");
        }

        _ = TurnOffMonitorsAsync();
        return CommandResult.Hide();
    }

    private static async Task TurnOffMonitorsAsync()
    {
        // Let the palette hide and the invoking input finish before powering down.
        await Task.Delay(650).ConfigureAwait(false);
        if (!DisplayControls.TurnOffDisplays())
        {
            SystemCenterToast.ShowStatus("Windows could not turn off the monitors.");
        }
    }

    private CommandResult RunDisplayTopology(Func<bool> action, string mode)
    {
        if (!action())
        {
            return KeepOpenToast($"Windows could not apply the projection mode '{mode}'.");
        }

        this.NotifyStateChanged();
        return CommandResult.Hide();
    }

    internal sealed partial class HdrHomeItem : ListItem
    {
        private readonly ResultCommand _toggle;
        private readonly HdrPicker _picker;

        internal CommandContextItem DockAction { get; }

        internal HdrHomeItem(ProjectionPage projection)
        {
            this.Title = "Toggle HDR";
            var icon = Icons.HdrUnavailable;
            this.Icon = icon;
            this._toggle = new ResultCommand(this.Title, projection.ToggleHdr) { Id = CommandIds.Actions.HdrToggle, Icon = icon };
            this._picker = new HdrPicker(projection) { Id = CommandIds.Actions.HdrToggle };
            this.Command = this._toggle;
            this.DockAction = new CommandContextItem(this._toggle) { Title = this.Title, Icon = icon };
        }

        internal void Refresh(List<DisplayHdrTarget>? targets)
        {
            var choices = targets?.Where(CanChangeHdr).ToArray();
            var icon = choices is { Length: > 0 } ? Icons.Hdr(choices is [{ Hdr.Active: true }]) : Icons.HdrUnavailable;
            if (!ReferenceEquals(this.Icon, icon))
            {
                this._toggle.Icon = icon;
                this.Icon = icon;
                this.DockAction.Icon = icon;
            }

            ICommand command = choices is { Length: > 1 } ? this._picker : this._toggle;
            if (!ReferenceEquals(this.Command, command))
            {
                this.Command = command;
                this.DockAction.Command = command;
            }

            var subtitle = HdrSummary(choices);
            if (this.Subtitle != subtitle)
            {
                this.Subtitle = subtitle;
            }

            this._picker.UpdateTargets(choices);
        }
    }

    private sealed partial class HdrPicker : ListPage
    {
        private readonly ProjectionPage _projection;
        private readonly Lock _targetsGate = new();
        private readonly LiveListItems _items = new();
        private DisplayHdrTarget[]? _targets;

        internal HdrPicker(ProjectionPage projection)
        {
            this._projection = projection;
            this.Title = "Toggle HDR";
            this.Name = "Choose display";
            this.Icon = Icons.Hdr();
            this.PlaceholderText = "Search HDR displays";
        }

        public override IListItem[] GetItems()
        {
            lock (this._targetsGate)
            {
                this.ApplyTargets(DisplayControls.GetActiveTargets()?.Where(CanChangeHdr).ToArray());
                return this._items.Items!;
            }
        }

        internal void UpdateTargets(DisplayHdrTarget[]? targets)
        {
            lock (this._targetsGate)
            {
                if (this._items.Items is null || !this.ApplyTargets(targets))
                {
                    return;
                }
            }

            this.RaiseItemsChanged(-2);
        }

        private bool ApplyTargets(DisplayHdrTarget[]? targets)
        {
            if (this._items.Items is not null && SameTargets(this._targets, targets))
            {
                return false;
            }

            this._targets = targets;
            this.Icon = targets is { Length: > 0 } ? Icons.Hdr() : Icons.HdrUnavailable;
            return this._items.Update(
                this._projection.GetHdrItems(
                    targets, () => this.UpdateTargets(DisplayControls.GetActiveTargets()?.Where(CanChangeHdr).ToArray())).ToArray());
        }
    }

    private sealed record ProjectionStatus(
        List<DisplayHdrTarget>? Targets,
        PresentationState Presentation,
        bool? DesktopIcons,
        bool CanTurnOffDisplays,
        DisplayTopology? Topology);
}
