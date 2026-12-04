// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal static class MaintenanceCommands
{
    internal const string Section = "Maintenance";
    private static int _running;

    internal static ListItem[] CreateItems()
    {
        return
        [
            CreateItem(
                CommandIds.Maintenance.RestartExplorer, "Restart Windows Explorer", "Restart the desktop and taskbar", Icons.Restart,
                SystemMaintenance.RestartExplorer,
                "The taskbar and desktop will briefly disappear. Explorer windows and active file operations may close."),
            .. CreateHomeItems(),
        ];
    }

    internal static ListItem[] CreateHomeItems()
    {
        return
        [
            CreateItem(CommandIds.Maintenance.FlushDns, "Flush DNS cache", string.Empty, Icons.Network, SystemMaintenance.FlushDnsCache),
            CreateItem(
                CommandIds.Maintenance.CleanTemp, "Clean temporary files", "Delete old files in your local Temp folder", Icons.Delete,
                TemporaryFiles.Clean,
                "Files in your local Temp folder that were last modified more than seven days ago will be permanently deleted if available."),
            CreateItem(
                CommandIds.Maintenance.RebuildShellCaches, "Rebuild icon and thumbnail caches", string.Empty, Icons.Refresh,
                SystemMaintenance.RebuildShellCaches),
            CreateItem(
                CommandIds.Maintenance.ReduceMemory, "Reduce memory usage", "Trim the working sets of your apps", Icons.TaskManager,
                SystemMaintenance.TrimWorkingSets,
                "Windows may need to reload memory pages when you return to your apps, which can temporarily slow them down."),
            CreateItem(
                CommandIds.Maintenance.ResetGraphics, "Reset graphics driver", "Send the Windows graphics recovery shortcut",
                Icons.DisplaySettings, SystemMaintenance.ResetGraphics,
                "Windows will receive the Win+Ctrl+Shift+B shortcut. Your screens may briefly flicker.", hide: true),
        ];
    }

    private static ListItem CreateItem(
        string id,
        string title,
        string subtitle,
        IconInfo icon,
        Func<string> action,
        string? confirmation = null,
        bool hide = false)
    {
        CommandResult Run()
        {
            return RunInBackground(title, action, hide);
        }

        return SystemCenterListPage.ActionItem(
            title, subtitle, Section, title,
            () => confirmation is null
                ? Run()
                : CommandResult.Confirm(
                    new ConfirmationArgs
                    {
                        Title = title + "?",
                        Description = confirmation,
                        IsPrimaryCommandCritical = true,
                        PrimaryCommand = new ResultCommand(title, Run) { Icon = icon },
                    }), icon, id);
    }

    private static CommandResult RunInBackground(string title, Func<string> action, bool hide)
    {
        if (Interlocked.Exchange(ref _running, 1) != 0)
        {
            return SystemCenterToast.Create("A maintenance command is already running.", CommandResult.KeepOpen());
        }

        _ = Task.Run(() =>
        {
            string message;
            try
            {
                message = action();
            }
            catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
            {
                ExtensionErrors.Log(title, ex);
                message = $"Windows could not complete '{title}'.";
            }
            finally
            {
                Volatile.Write(ref _running, 0);
            }

            ExtensionErrors.RunCallback(title, () => SystemCenterToast.ShowStatus(message));
        });

        return hide ? CommandResult.Hide() : CommandResult.KeepOpen();
    }
}
