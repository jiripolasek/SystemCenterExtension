// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using static JPSoftworks.SystemCenterExtension.FeatureCommandItems;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class DisplayFeatureProvider : IDisposable
{
    private readonly SystemCenterService _service;
    private readonly ListItem _dockProjectionPageItem;
    private readonly DisplayRefreshRatePage _displayRefreshRatePage;
    private readonly ListItem _homeDesktopIconsItem;
    private readonly ProjectionPage.HdrHomeItem _homeHdrItem;
    private readonly ListItem _homePresentationItem;
    private readonly CommandItem _homeBrightnessItem;
    private readonly ListItem[] _homeDisplayModes;
    private readonly RegistryChangeWatcher _nightLightWatcher;

    private readonly Action _refresh;
    private long _nextBrightnessRead;
    private volatile Lazy<BrightnessTarget[]?> _brightnessTargets = new(DisplayBrightness.Read);
    private DisplayTopology? _displayTopology;

    internal ProjectionPage Page { get; }

    internal ListItem ShowDesktop { get; }

    internal ListItem NightLightItem { get; }

    internal CommandItem[] HomeCommands { get; }

    internal WrappedDockItem DockBand { get; }

    internal WrappedDockItem ShowDesktopBand { get; }

    internal WrappedDockItem TaskViewBand { get; }

    internal DisplayFeatureProvider(SystemCenterService service, Action refresh, Action refreshNightLight)
    {
        this._service = service;
        this._refresh = refresh;
        this.Page = new ProjectionPage(service, refresh) { Id = CommandIds.Pages.Projection };
        this._displayRefreshRatePage = new DisplayRefreshRatePage(service);

        this.ShowDesktop = this.Page.ShowDesktopCommand("Desktop");
        this._homeDesktopIconsItem = this.Page.DesktopIconsCommand();
        this.ShowDesktop.MoreCommands = this.Page.GetDesktopDockActions(this._homeDesktopIconsItem);
        this.ShowDesktopBand = CreateSingleItemDockBand(CommandIds.Dock.ShowDesktop, this.ShowDesktop.Title, this.ShowDesktop);

        var taskView = this.Page.OpenTaskViewCommand("Desktop");
        taskView.MoreCommands = this.Page.GetTaskViewDockActions(this.ShowDesktop);
        this.TaskViewBand = CreateSingleItemDockBand(CommandIds.Dock.TaskView, "Task View", taskView);

        this._dockProjectionPageItem = CreatePageItem(
            this.Page, "Cast & projection", "Cast, project, HDR, presentation mode, and monitor power", Icons.Projection);
        var cast = this.Page.OpenCastCommand();
        var project = this.Page.OpenProjectCommand();
        this._homePresentationItem = this.Page.PresentationCommand();
        this._homeHdrItem = new ProjectionPage.HdrHomeItem(this.Page);
        this._dockProjectionPageItem.MoreCommands = this.Page.GetDockActions(cast, project, this._homeHdrItem, this._homePresentationItem);
        this.DockBand = CreateSingleItemDockBand(CommandIds.Dock.Projection, this.Page.Title, this._dockProjectionPageItem);
        this.NightLightItem = WindowsToggleCommands.CreateNightLight(service, refreshNightLight);
        this._nightLightWatcher = NightLightWatcher.Create(refreshNightLight);
        this.UpdateNightLight();

        this._homeDisplayModes = this.Page.DisplayModeCommands(forHome: true);
        var brightness = new BrightnessPage(() => this._brightnessTargets.Value, this.SetBrightness) { Id = CommandIds.Pages.Brightness };
        this._homeBrightnessItem = new CommandItem(brightness) { Title = brightness.Title, Icon = Icons.Brightness };

        this.HomeCommands =
        [
            cast,
            project,
            .. this._homeDisplayModes,
            this._homeHdrItem,
            this._homeBrightnessItem,
            new CommandItem(this._displayRefreshRatePage)
            {
                Title = this._displayRefreshRatePage.Title, Icon = this._displayRefreshRatePage.Icon
            },
            this._homePresentationItem,
            ProjectionPage.DisplayPowerCommand(forHome: true),
            new CommandItem(this.ShowDesktop),
            new CommandItem(taskView),
            this._homeDesktopIconsItem,
        ];
    }

    public void Dispose()
    {
        ExtensionErrors.TryMonitor(this._nightLightWatcher.Dispose);
        ExtensionErrors.TryMonitor(this._displayRefreshRatePage.Dispose);
    }

    internal void StartMonitoring()
    {
        this._nightLightWatcher.Start();
    }

    internal void UpdateNightLight()
    {
        var enabled = NightLightWatcher.ReadState();
        var subtitle = enabled switch { true => "On", false => "Off", null => string.Empty };
        if (this.NightLightItem.Subtitle != subtitle)
        {
            this.NightLightItem.Subtitle = subtitle;
        }

        UpdateActionIcon(this.NightLightItem, Icons.NightLight(enabled));
    }

    internal void UpdateVisuals(bool refreshDisplays, Action<bool?> updateDesktopIcons)
    {
        var state = DisplayControls.GetPresentationState();
        var desktopIcons = this._service.GetDesktopIconsVisible();
        this._homePresentationItem.Subtitle = state.Enabled switch { true => "On", false => "Off", null => "Unavailable" };
        UpdateActionIcon(this._homePresentationItem, Icons.Presentation(state.Enabled));
        this._homeDesktopIconsItem.Subtitle = desktopIcons switch { true => "Visible", false => "Hidden", null => string.Empty };
        UpdateActionIcon(this._homeDesktopIconsItem, Icons.DesktopIcons(desktopIcons));
        updateDesktopIcons(desktopIcons);
        if (refreshDisplays)
        {
            var targets = DisplayControls.GetActiveTargets();
            var topology = DisplayControls.GetDisplayTopology();
            this.UpdateDisplayModeCommands(topology);
            this._homeHdrItem.Refresh(targets);
            this.Page.UpdateStatus(targets, state, desktopIcons, topology);
        }

        if (refreshDisplays || Environment.TickCount64 >= this._nextBrightnessRead)
        {
            var brightnessTargets = new Lazy<BrightnessTarget[]?>(DisplayBrightness.Read);
            this._brightnessTargets = brightnessTargets;
            this._homeBrightnessItem.Subtitle = DisplayBrightness.Summary(brightnessTargets.Value);
            this._nextBrightnessRead = Environment.TickCount64 + 15000;
        }
    }

    internal void UpdateDockBand()
    {
        this.DockBand.Subtitle = this._dockProjectionPageItem.Subtitle;
        this.DockBand.Icon = this._dockProjectionPageItem.Icon;
    }

    internal ICommandItem? FindStaticCommandItem(string id)
    {
        return id switch
        {
            CommandIds.Actions.DisplaySettings => this.Page.CreateDisplaySettingsItem(),
            CommandIds.Actions.ProjectionSettings => this.Page.CreateReceiverSettingsItem(),
            CommandIds.Pages.Projection => this._dockProjectionPageItem,
            CommandIds.Dock.Projection => this.DockBand,
            CommandIds.Dock.ShowDesktop => this.ShowDesktopBand,
            CommandIds.Dock.TaskView => this.TaskViewBand,
            _ => null,
        };
    }

    private CommandResult SetBrightness(string instance, int percentage)
    {
        var (success, message) = DisplayBrightness.Set(instance, percentage);
        this._brightnessTargets = new(DisplayBrightness.Read);
        this._refresh();
        return SystemCenterToast.Create(message, success ? CommandResult.GoBack() : CommandResult.KeepOpen());
    }

    private void UpdateDisplayModeCommands(DisplayTopology? topology)
    {
        if (this._displayTopology == topology)
        {
            return;
        }

        this._displayTopology = topology;
        LiveListItems.TryUpdate(this._homeDisplayModes, this.Page.DisplayModeCommands(forHome: true, current: topology));
    }
}
