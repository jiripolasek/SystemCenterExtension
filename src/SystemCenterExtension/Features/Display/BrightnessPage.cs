// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Globalization;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class BrightnessPage : DynamicListPage
{
    internal const string PercentageHint = "Enter a whole number from 0 to 100.";
    private const string LevelPlaceholder = "Choose a preset or type a percentage (0-100)";
    private static readonly int[] Presets = [0, 25, 50, 75, 100];

    private readonly Func<BrightnessTarget[]?> _getTargets;
    private readonly Func<string, int, CommandResult> _setBrightness;
    private readonly string? _instance;

    internal BrightnessPage(Func<BrightnessTarget[]?> getTargets, Func<string, int, CommandResult> setBrightness, string? instance = null)
    {
        this._getTargets = getTargets;
        this._setBrightness = setBrightness;
        this._instance = instance;
        this.Title = "Set display brightness...";
        this.Name = "Set brightness";
        this.Icon = Icons.Brightness;
        this.PlaceholderText = LevelPlaceholder;
    }

    public override void UpdateSearchText(string oldSearch, string newSearch)
    {
        this.RaiseItemsChanged();
    }

    public override IListItem[] GetItems()
    {
        var targets = this._getTargets();
        var query = this.SearchText.Trim();
        if (targets is not { Length: > 0 })
        {
            return [Status(DisplayBrightness.Summary(targets))];
        }

        if (this._instance is not null)
        {
            var selected = targets.FirstOrDefault(t => string.Equals(t.Instance, this._instance, StringComparison.OrdinalIgnoreCase));
            return selected is null
                ? [Status("This display is no longer available for brightness control.")]
                : this.LevelItems(selected, query);
        }

        if (targets is [var target])
        {
            this.PlaceholderText = LevelPlaceholder;
            return this.LevelItems(target, query);
        }

        this.PlaceholderText = "Choose a display";
        var displays = targets.Select((display, index) =>
        {
            var model = display.Instance.Split('\\').ElementAtOrDefault(1);
            var name = string.IsNullOrEmpty(model) ? $"Display {index + 1}" : $"Display {index + 1} ({model})";
            var page = new BrightnessPage(this._getTargets, this.SetBrightness, display.Instance) { Title = name };
            return new ListItem(page) { Title = name, Subtitle = $"Current brightness {display.Current}%" };
        });
        return [.. ListHelpers.FilterList(displays, query)];
    }

    private IListItem[] LevelItems(BrightnessTarget target, string query)
    {
        if (query.Length > 0)
        {
            return TryParsePercentage(query, out var level) ? [LevelItem(level)] : [Status(PercentageHint)];
        }

        var current = $"Current brightness {target.Current}%";
        var custom = new CustomBrightnessPage(current, level => this.SetBrightness(target.Instance, level));
        return [.. Presets.Select(LevelItem), new ListItem(custom) { Title = custom.Title, Subtitle = current }];

        ListItem LevelItem(int level)
        {
            return SystemCenterListPage.ActionItem(
                $"{level}%", level == target.Current ? "Current brightness" : string.Empty, string.Empty, "Set brightness",
                () => this.SetBrightness(target.Instance, level), Icons.RadioButton(level == target.Current));
        }
    }

    private CommandResult SetBrightness(string instance, int level)
    {
        var result = this._setBrightness(instance, level);
        this.RaiseItemsChanged(-2);
        return result;
    }

    private static ListItem Status(string message)
    {
        return SystemCenterListPage.StatusItem(message, string.Empty, string.Empty, Icons.Brightness);
    }

    internal static bool TryParsePercentage(string text, out int level)
    {
        var value = text.AsSpan().Trim();
        if (value.EndsWith("%", StringComparison.Ordinal))
        {
            value = value[..^1].TrimEnd();
        }

        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out level) && level is >= 0 and <= 100;
    }
}

internal sealed partial class CustomBrightnessPage : ParametersPage
{
    public override IParameterRun[] Parameters { get; }

    public override IListItem Command { get; }

    internal CustomBrightnessPage(string currentBrightness, Func<int, CommandResult> apply)
    {
        this.Title = "Custom brightness...";
        this.Name = "Enter percentage";
        this.Icon = Icons.Brightness;

        var percentage = new PercentageRun { PlaceholderText = "0-100%" };
        this.Parameters = [new LabelRun("Brightness"), percentage];
        this.Command = new ListItem(
            new ResultCommand(
                "Set brightness",
                () => BrightnessPage.TryParsePercentage(percentage.Text, out var level)
                    ? apply(level)
                    : SystemCenterToast.Create(BrightnessPage.PercentageHint, CommandResult.KeepOpen())))
        {
            Title = "Set brightness", Subtitle = currentBrightness, Icon = this.Icon
        };
    }

    private sealed partial class PercentageRun : StringParameterRun
    {
        public override bool NeedsValue => !BrightnessPage.TryParsePercentage(this.Text, out _);
    }
}
