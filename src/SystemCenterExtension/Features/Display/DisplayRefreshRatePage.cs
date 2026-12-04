// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class DisplayRefreshRatePage : SystemCenterListPage, IDisposable
{
    private const int PreviewSeconds = 15;
    private const string Section = "Refresh rate";
    private readonly Lock _previewGate = new();
    private Preview? _preview;
    private Timer? _rollbackTimer;
    private bool _disposed;

    internal DisplayRefreshRatePage(SystemCenterService service)
        : base(service)
    {
        this.Id = CommandIds.Pages.DisplayRefreshRate;
        this.Title = "Set display refresh rate...";
        this.Name = "Set refresh rate";
        this.Icon = Icons.DisplaySettings;
        this.PlaceholderText = "Search displays or refresh rates";
    }

    public void Dispose()
    {
        lock (this._previewGate)
        {
            this._disposed = true;
            if (this._preview is { } preview)
            {
                this.EndPreview(preview, restore: true);
            }
        }
    }

    public override IListItem[] GetItems()
    {
        var targets = DisplayControls.GetRefreshTargets();
        if (targets.Length == 1)
        {
            return this.RateItems(targets[0], this.RefreshSoft);
        }

        var items = new List<IListItem>();
        foreach (var target in targets)
        {
            CommandPickerPage? picker = null;
            picker = new CommandPickerPage(
                string.Empty, target.Name, "Choose refresh rate", "Search refresh rates", this.Icon,
                () => this.RateItems(target, picker!.Refresh));
            var rate = DisplayControls.GetCurrentRefreshMode(target)?.Rate;
            items.Add(NavigationItem(picker, target.Name, rate is > 1 ? $"{rate} Hz" : string.Empty, Section));
        }

        if (items.Count == 0)
        {
            items.Add(StatusItem("No adjustable display found", "Choose a refresh rate in Windows Display settings.", Section, this.Icon));
            items.Add(this.SettingsItem());
        }

        return [.. items];
    }

    private IListItem[] RateItems(DisplayRefreshTarget target, Action refresh)
    {
        var items = new List<IListItem>();
        if (DisplayControls.GetCurrentRefreshMode(target) is { } current)
        {
            foreach (var rate in DisplayControls.GetRefreshRates(target, current))
            {
                var active = rate == current.Rate;
                items.Add(
                    ActionItem(
                        $"{rate} Hz", active ? $"Current - {target.Name}" : target.Name, Section, "Preview refresh rate",
                        () => this.StartPreview(target, current, rate, refresh), Icons.RadioButton(active)));
            }
        }

        if (items.Count == 0)
        {
            items.Add(StatusItem("No refresh rates available", target.Name, Section, this.Icon));
        }

        items.Add(this.SettingsItem());
        return [.. items];
    }

    private ListItem SettingsItem()
    {
        return ActionItem(
            "Open display settings", string.Empty, Section, "Open settings",
            () => this.Service.OpenUri("ms-settings:display-advanced")
                ? CommandResult.Hide()
                : KeepOpenToast("Windows could not open display settings."), Icons.DisplaySettings);
    }

    private CommandResult StartPreview(DisplayRefreshTarget target, DisplayRefreshMode current, uint rate, Action refresh)
    {
        lock (this._previewGate)
        {
            if (this._disposed || this._preview is not null)
            {
                return KeepOpenToast("Finish the current refresh rate preview first.");
            }

            if (rate == current.Rate)
            {
                return KeepOpenToast($"{target.Name} is already set to {rate} Hz.");
            }

            if (!DisplayControls.SetRefreshRate(target, current, rate))
            {
                return KeepOpenToast("Windows could not preview this refresh rate. Reopen the picker to read the current display modes.");
            }

            var applied = DisplayControls.GetCurrentRefreshMode(target) ?? current with { Rate = rate };
            if (applied.Rate == current.Rate)
            {
                return KeepOpenToast("Windows did not change the refresh rate.");
            }

            var preview = new Preview(target, current, applied, refresh);
            this._preview = preview;
            this._rollbackTimer = new Timer(
                _ => this.Rollback(preview), null, TimeSpan.FromSeconds(PreviewSeconds), Timeout.InfiniteTimeSpan);
            return CommandResult.Confirm(
                new ConfirmationArgs
                {
                    Title = $"Keep {applied.Rate} Hz?",
                    Description = $"The previous refresh rate will be restored if you do not confirm within {PreviewSeconds} seconds.",
                    PrimaryCommand = new ResultCommand("Keep refresh rate", () => this.Keep(preview)) { Icon = this.Icon },
                });
        }
    }

    private CommandResult Keep(Preview preview)
    {
        bool saved;
        lock (this._previewGate)
        {
            if (!ReferenceEquals(this._preview, preview) || Environment.TickCount64 >= preview.Deadline)
            {
                return KeepOpenToast("The refresh rate preview has expired.");
            }

            saved = DisplayControls.SetRefreshRate(preview.Target, preview.Applied, preview.Applied.Rate, save: true);
            this.EndPreview(preview, restore: !saved);
        }

        preview.Refresh();
        return KeepOpenToast(
            saved ? $"{preview.Target.Name} is set to {preview.Applied.Rate} Hz." : "Windows could not keep the new refresh rate.");
    }

    private void Rollback(Preview preview)
    {
        try
        {
            lock (this._previewGate)
            {
                if (!ReferenceEquals(this._preview, preview))
                {
                    return;
                }

                this.EndPreview(preview, restore: true);
            }

            preview.Refresh();
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            ExtensionErrors.Log("Restore display refresh rate", ex);
        }
    }

    private void EndPreview(Preview preview, bool restore)
    {
        this._preview = null;
        this._rollbackTimer?.Dispose();
        this._rollbackTimer = null;
        if (restore && !DisplayControls.SetRefreshRate(preview.Target, preview.Applied, preview.Original.Rate))
        {
            ExtensionErrors.Log(
                "Restore display refresh rate", new InvalidOperationException("The display mode changed or was unavailable."));
        }
    }

    private sealed record Preview(DisplayRefreshTarget Target, DisplayRefreshMode Original, DisplayRefreshMode Applied, Action Refresh)
    {
        internal long Deadline { get; } = Environment.TickCount64 + PreviewSeconds * 1000;
    }
}
