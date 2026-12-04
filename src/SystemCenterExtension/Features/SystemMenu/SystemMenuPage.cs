// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class SystemMenuPage : SystemCenterListPage
{
    internal const string Summary = "Windows tools, folders, power and sign-in options";
    private readonly Func<SystemAction, string?> _execute;
    private readonly Lock _sleepSupportGate = new();
    private readonly LiveListItems _items = new();
    private readonly CommandContextItem _shutDownMenu;
    private (bool Sleep, bool Hibernate)? _sleepSupport;

    internal SystemDrivesPage Drives { get; }

    internal SwitchUserPage Users { get; }

    internal SystemMenuPage(SystemCenterService service)
        : this(service, SystemMenuActions.Run)
    {
    }

    internal SystemMenuPage(SystemCenterService service, Func<SystemAction, string?> execute)
        : base(service)
    {
        this._execute = execute;
        this.Id = CommandIds.Pages.SystemMenu;
        this.Title = "System";
        this.Name = "Open";
        this.PlaceholderText = "Search system tools, folders and actions";
        this.Icon = Icons.SystemMenu;
        this.Drives = new(service);
        this.Users = new(service, () => this.RunAction(SystemAction.SwitchUser), UserSwitch.Run);
        this._shutDownMenu = this.CreateShutDownMenu();
    }

    public override IListItem[] GetItems()
    {
        lock (this._sleepSupportGate)
        {
            this.UpdateItems(SystemMenuActions.GetSleepSupport());
            return this._items.Items!;
        }
    }

    private IListItem[] BuildItems((bool Sleep, bool Hibernate)? support)
    {
        return
        [
            SeparatorItem("Tools"),
            OpenItem(
                CommandIds.SystemMenu.Settings, "Windows Settings", string.Empty, "Tools", Icons.Settings,
                () => this.Service.OpenUri("ms-settings:")),
            OpenItem(
                CommandIds.SystemMenu.TaskManager, "Task Manager", string.Empty, "Tools", Icons.TaskManager,
                () => this.Service.LaunchProcess(Path.Combine(Environment.SystemDirectory, "Taskmgr.exe"), null)),
            SeparatorItem("Power"),
            this.PowerItem(CommandIds.SystemMenu.Sleep, "Sleep", string.Empty, Icons.Sleep, SystemAction.Sleep, support?.Sleep),
            this.PowerItem(
                CommandIds.SystemMenu.Hibernate, "Hibernate", string.Empty, Icons.Hibernate, SystemAction.Hibernate, support?.Hibernate),
            this.SessionAction(
                CommandIds.SystemMenu.ShutDown, "Shut down", string.Empty, "Power", Icons.Power, SystemAction.ShutDown,
                confirmation: "Close apps and turn off this PC"),
            this.SessionAction(
                CommandIds.SystemMenu.Restart, "Restart", string.Empty, "Power", Icons.Restart, SystemAction.Restart,
                confirmation: "Close apps and reboot this PC"),
            SeparatorItem("Session"),
            SystemSessions.GetLockRestriction() is { } restriction
                ? Unavailable(CommandIds.SystemMenu.Lock, "Lock", restriction, "Session", Icons.Lock)
                : this.SessionAction(CommandIds.SystemMenu.Lock, "Lock", string.Empty, "Session", Icons.Lock, SystemAction.Lock),
            NavigationItem(this.Users, this.Users.Title, string.Empty, "Session", this.Users.Icon),
            this.SessionAction(
                CommandIds.SystemMenu.SignOut, "Sign out", string.Empty, "Session", Icons.SignOut, SystemAction.SignOut,
                confirmation: "Close your apps and log off this account"),
            SeparatorItem("Folders"),
            this.Folder(CommandIds.SystemMenu.ThisPc, "This PC", string.Empty, "shell:MyComputerFolder", Icons.Computer),
            this.Folder(CommandIds.SystemMenu.HomeFolder, "Home folder", string.Empty, "shell:Profile", Icons.Home),
            NavigationItem(this.Drives, this.Drives.Title, string.Empty, "Folders", this.Drives.Icon),
            this.Folder(CommandIds.SystemMenu.Documents, "Documents", string.Empty, "shell:Personal", Icons.Documents),
            this.Folder(CommandIds.SystemMenu.Pictures, "Pictures", string.Empty, "shell:My Pictures", Icons.Pictures),
            SeparatorItem(MaintenanceCommands.Section),
            .. MaintenanceCommands.CreateItems(),
        ];
    }

    internal void RefreshSleepSupport()
    {
        lock (this._sleepSupportGate)
        {
            if (this._items.Items is null)
            {
                return;
            }

            var support = SystemMenuActions.GetSleepSupport();
            if (this._sleepSupport == support || !this.UpdateItems(support))
            {
                return;
            }
        }

        this.RefreshSoft();
    }

    private bool UpdateItems((bool Sleep, bool Hibernate)? support)
    {
        var updatePowerMenu = this._items.Items is null || this._sleepSupport != support;
        this._sleepSupport = support;
        var changed = this._items.Update(this.BuildItems(support));
        if (updatePowerMenu || changed)
        {
            this._shutDownMenu.MoreCommands = [.. ShutDownItems(this._items.Items!).Select(static item => AsContextItem(item))];
        }

        return changed;
    }

    internal ICommandItem? Restore(string id)
    {
        if (id == CommandIds.SystemMenu.ChooseUser)
        {
            return this.Users.ChooseUserItem(SystemSessions.GetSwitchRestriction());
        }

        if (id.StartsWith(CommandIds.SystemMenu.DrivePrefix, StringComparison.Ordinal))
        {
            return this.Drives.Restore(id);
        }

        return id is CommandIds.Pages.SystemDrives or CommandIds.Pages.SwitchUser
               || id.StartsWith(CommandIds.SystemMenu.Prefix, StringComparison.Ordinal)
            ? this.GetItems().FirstOrDefault(item => item.Command?.Id == id)
            : null;
    }

    private ListItem Folder(string id, string title, string subtitle, string target, IconInfo icon)
    {
        return OpenItem(id, title, subtitle, "Folders", icon, () => this.Service.OpenInExplorer(target));
    }

    private static ListItem OpenItem(string id, string title, string subtitle, string section, IconInfo icon, Func<bool> open)
    {
        return ActionItem(title, subtitle, section, "Open", () => OpenResult(title, open), icon, id);
    }

    private static CommandResult OpenResult(string title, Func<bool> open)
    {
        return open() ? CommandResult.Hide() : KeepOpenToast($"Windows could not open {title}.");
    }

    private ListItem PowerItem(string id, string title, string subtitle, IconInfo icon, SystemAction action, bool? supported)
    {
        if (supported == true)
        {
            return this.SessionAction(id, title, subtitle, "Power", icon, action);
        }

        var reason = supported is null
            ? "Windows could not read sleep capabilities."
            : $"{title} is unavailable with this PC's current configuration.";
        return Unavailable(id, title, reason, "Power", icon);
    }

    private static ListItem Unavailable(string id, string title, string reason, string section, IconInfo icon)
    {
        return new(new NoOpCommand { Id = id }) { Title = title, Subtitle = reason, Section = section, Icon = icon };
    }

    private ListItem SessionAction(
        string id,
        string title,
        string subtitle,
        string section,
        IconInfo icon,
        SystemAction action,
        string? confirmation = null)
    {
        CommandResult Run()
        {
            return this.RunAction(action);
        }

        CommandResult Invoke()
        {
            return confirmation is not null
                ? CommandResult.Confirm(
                    new ConfirmationArgs
                    {
                        Title = title + "?",
                        Description = confirmation + ". Save your work before continuing.",
                        IsPrimaryCommandCritical = true,
                        PrimaryCommand = new ResultCommand(title, Run) { Icon = icon },
                    })
                : Run();
        }

        return ActionItem(title, subtitle, section, title, Invoke, icon, id);
    }

    private CommandResult RunAction(SystemAction action)
    {
        return this._execute(action) is { } error ? KeepOpenToast(error) : CommandResult.Hide();
    }
}
