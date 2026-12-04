// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class ReportProblemPage : ListPage
{
    private const string IssuesUrl = "https://github.com/jiripolasek/SystemCenterExtension/issues";
    private readonly DiagnosticLog _log;
    private readonly ResultCommand _toggle;
    private readonly ListItem _toggleItem;
    private readonly IListItem[] _items;

    internal ReportProblemPage(DiagnosticLog log, Func<string, bool> openUri, string desktopDirectory)
    {
        this._log = log;
        this.Id = CommandIds.Pages.ReportProblem;
        this.Name = this.Title = "Report a problem";
        this.Icon = Icons.Feedback;
        this.ShowDetails = true;

        var instructions = new Details
        {
            Title = this.Title,
            Body = """
                1. Enable detailed logging and reproduce the problem.
                2. Save the diagnostic logs to your Desktop and review the ZIP.
                3. Open GitHub Issues, describe what happened and what you expected, and attach the ZIP.
                """,
        };

        var save = new ResultCommand("Save logs", () =>
        {
            _ = Task.Run(() => this.SaveLogsToDesktop(desktopDirectory));
            return CommandResult.KeepOpen();
        }) { Icon = Icons.Save };
        var issues = new ResultCommand("Open GitHub Issues", () =>
        {
            if (openUri(IssuesUrl))
            {
                return CommandResult.KeepOpen();
            }

            this._log.Logger.Warning("Windows could not open the System Center issue tracker");
            return SystemCenterToast.Create("Could not open GitHub Issues", CommandResult.KeepOpen());
        }) { Icon = Icons.OpenInNewWindow };

        this._toggle = new ResultCommand(string.Empty, () =>
        {
            this._log.ToggleDetailedLogging();
            this.UpdateToggle();
            return CommandResult.KeepOpen();
        });
        this._toggleItem = new ListItem(this._toggle) { Title = "Detailed logging", Details = instructions };
        this._items =
        [
            new ListItem(save) { Title = "Save diagnostic logs to Desktop", Subtitle = "Create a ZIP to attach to your report", Details = instructions },
            new ListItem(issues) { Title = issues.Name, Subtitle = "Report an issue with System Center", Details = instructions },
            new Separator(),
            this._toggleItem,
        ];
        this.UpdateToggle();
    }

    public override IListItem[] GetItems()
    {
        this.UpdateToggle();
        return this._items;
    }

    private void UpdateToggle()
    {
        var enabled = this._log.DetailedLogging;
        var action = enabled ? "Disable" : "Enable";
        if (this._toggle.Name == action)
        {
            return;
        }

        var icon = Icons.Checkbox(enabled);
        this._toggle.Name = action;
        this._toggle.Icon = icon;
        this._toggleItem.Icon = icon;
        this._toggleItem.Tags = [new Tag(enabled ? "Enabled" : "Disabled") { Icon = icon }];
        this._toggleItem.Subtitle = enabled
            ? "Recording extra diagnostic details until disabled or the extension restarts"
            : "Record extra diagnostic details for this session";
    }

    private void SaveLogsToDesktop(string desktopDirectory)
    {
        string message;
        try
        {
            var path = this._log.SaveArchive(desktopDirectory);
            message = $"Saved {Path.GetFileName(path)} to your Desktop";
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            ExtensionErrors.Log("Save diagnostic logs to Desktop", ex);
            message = "Could not save diagnostic logs to your Desktop";
        }

        ExtensionErrors.RunCallback("Show diagnostic archive result", () => SystemCenterToast.ShowStatus(message));
    }
}
