// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.Management.Deployment;
using Windows.Win32;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class SystemMenuPage
{
    internal IContextItem[] GetDockActions(ListItem showDesktop)
    {
        var rows = this.GetItems();
        var terminal = GetTerminalTarget();
        var mobile = PInvoke.GetPwrCapabilities(out var caps)
                     && (caps.LidPresent || (caps.SystemBatteriesPresent && !caps.BatteriesAreShortTerm));

        CommandContextItem Settings(string title, string uri, IconInfo icon)
        {
            return Open(title, icon, () => this.Service.OpenUri(uri));
        }

        CommandContextItem Tool(string title, string file, IconInfo icon)
        {
            return Open(title, icon, () => this.Service.LaunchProcess(Path.Combine(Environment.SystemDirectory, file), null));
        }

        // These Explorer targets come from the corresponding Windows Win+X shortcuts.
        CommandContextItem Shell(string title, string target, IconInfo icon)
        {
            return Open(title, icon, () => this.Service.OpenInExplorer(target));
        }

        return
        [
            Settings("Installed apps", "ms-settings:appsfeatures", Icons.Apps),
            .. mobile ? new[] { Tool("Mobility Center", "mblctr.exe", Icons.Computer) } : [],
            Settings("Power Options", "ms-settings:powersleep", Icons.Power),
            Tool("Event Viewer", "eventvwr.msc", Icons.Documents),
            Settings("System", "ms-settings:about", Icons.Computer),
            Tool("Device Manager", "devmgmt.msc", Icons.Devices),
            Settings("Network Connections", "ms-settings:network-status", Icons.NetworkWired),
            Tool("Disk Management", "diskmgmt.msc", Icons.Drive),
            Tool("Computer Management", "compmgmt.msc", Icons.SystemMenu),
            Open(terminal.Title, Icons.Terminal, () => this.Service.LaunchProcess(terminal.Target, null)),
            Open(terminal.Title + " (Admin)", Icons.Shield, () => this.Service.LaunchProcess(terminal.Target, null, verb: "runas")),
            ContextSeparator(),
            AsContextItem(rows.First(static item => item.Command?.Id == CommandIds.SystemMenu.TaskManager)),
            AsContextItem(rows.First(static item => item.Command?.Id == CommandIds.SystemMenu.Settings), "Settings"),
            Shell("File Explorer", "shell:::{52205FD8-5DFB-447D-801A-D0B52F2E83E1}", Icons.Folder),
            Shell("Search", "shell:::{2559A1F8-21D7-11D4-BDAF-00C04F60B9F0}", Icons.Search),
            Shell("Run", "shell:::{2559A1F3-21D7-11D4-BDAF-00C04F60B9F0}", Icons.Run),
            ContextSeparator(),
            this._shutDownMenu,
            AsContextItem(showDesktop, "Desktop"),
        ];
    }

    private CommandContextItem CreateShutDownMenu()
    {
        const string title = "Shut down or sign out";
        var page = new CommandPickerPage(
            string.Empty, title, "Open power actions", "Search power and sign-out actions", Icons.Power,
            () => ShutDownItems(this.GetItems()));
        return new CommandContextItem(page) { Title = title, Icon = page.Icon };
    }

    private static IListItem[] ShutDownItems(IListItem[] rows)
    {
        return
        [
            rows.First(static item => item.Command?.Id == CommandIds.SystemMenu.SignOut),
            .. rows.Where(static item => item.Section == "Power" && item.Command is not (null or NoOpCommand)),
        ];
    }

    private static CommandContextItem AsContextItem(IListItem item, string? title = null)
    {
        return new(item.Command!) { Title = title ?? item.Title, Icon = item.Icon };
    }

    private static CommandContextItem Open(string title, IconInfo icon, Func<bool> open)
    {
        return ContextCommand(title, string.Empty, string.Empty, title, () => OpenResult(title, open), icon);
    }

    private static (string Title, string Target) GetTerminalTarget()
    {
        try
        {
            var packages = new PackageManager();
            string[] families =
            [
                "Microsoft.WindowsTerminal_8wekyb3d8bbwe",
                "Microsoft.WindowsTerminalPreview_8wekyb3d8bbwe",
                "Microsoft.WindowsTerminalCanary_8wekyb3d8bbwe",
            ];
            foreach (var family in families)
            {
                if (packages.FindPackagesForUser(string.Empty, family).Any())
                {
                    return ("Terminal", $@"shell:AppsFolder\{family}!App");
                }
            }
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            ExtensionErrors.Log("Find Windows Terminal", ex);
        }

        return ("Windows PowerShell", Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"));
    }
}
