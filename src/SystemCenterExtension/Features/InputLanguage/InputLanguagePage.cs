// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class InputLanguagePage : SystemCenterListPage
{
    private const string LanguageSettingsTitle = "Open language settings";
    private const string LayoutsSection = "Installed layouts";

    private readonly Lock _statusGate = new();
    private InputLanguageStatusSnapshot? _status;
    private ListItem[] _layoutItems = [];
    private ListItem? _layoutNotice;

    internal ListItem NextLanguage { get; }

    public InputLanguagePage(SystemCenterService service, Action? stateChanged = null)
        : base(service, stateChanged)
    {
        this.Icon = Icons.Keyboard;
        this.Title = "Input language";
        this.Name = "Choose layout";
        this.PlaceholderText = "Search input languages";
        this.NextLanguage = this.NextLanguageCommand();
    }

    public override IListItem[] GetItems()
    {
        ListItem[] layouts;
        ListItem? layoutNotice;
        lock (this._statusGate)
        {
            this.ApplyStatus(this.Service.GetInputLanguageStatus());
            layouts = this._layoutItems;
            layoutNotice = this._layoutNotice;
        }

        return
        [
            SeparatorItem(LayoutsSection),
            .. layouts,
            .. (layoutNotice is null ? [] : new[] { layoutNotice }),
            SeparatorItem("Actions"),
            this.NextLanguage,
            this.CreateSettingsItem(),
        ];
    }

    internal ListItem CreateSettingsItem()
    {
        return ActionItem(
            LanguageSettingsTitle, string.Empty, "Actions", "Language settings", this.OpenLanguageSettings, Icons.KeyboardSettings,
            CommandIds.Actions.LanguageSettings);
    }

    internal IContextItem[] GetDockActions()
    {
        return [ContextCommand(this.CreateSettingsItem()), ContextSeparator(), ContextCommand(this.NextLanguage)];
    }

    internal IContextItem[] GetTouchKeyboardDockActions()
    {
        return
        [
            this.SettingsContextItem("Typing settings", "ms-settings:typing"),
            ContextSeparator(),
            new CommandContextItem(this) { Title = "Switch input language...", Icon = Icons.Keyboard },
            ContextCommand(this.NextLanguage),
        ];
    }

    internal void UpdateStatus(InputLanguageStatusSnapshot status)
    {
        bool itemsChanged;
        lock (this._statusGate)
        {
            itemsChanged = this._status is not null && this.ApplyStatus(status);
        }

        if (itemsChanged)
        {
            this.RefreshSoft();
        }
    }

    private bool ApplyStatus(InputLanguageStatusSnapshot status)
    {
        var old = this._status;
        var layouts = status.AvailableLayouts;
        var layoutsChanged = old is null
                             || layouts.Count != old.AvailableLayouts.Count
                             || !layouts.Zip(old.AvailableLayouts)
                                 .All(pair => pair.First == (pair.Second with { IsCurrent = pair.First.IsCurrent }));
        if (layoutsChanged)
        {
            this._layoutItems = layouts.Select(this.CreateLayoutItem).ToArray();
        }
        else
        {
            for (var index = 0; index < layouts.Count; index++)
            {
                var layout = layouts[index];
                if (layout.IsCurrent != old!.AvailableLayouts[index].IsCurrent)
                {
                    var item = this._layoutItems[index];
                    var icon = Icons.InputLanguage(layout);
                    item.Subtitle = LayoutSubtitle(layout);
                    item.Icon = icon;
                    ((ResultCommand)item.Command!).Icon = icon;
                }
            }
        }

        var noticeTitle = layouts switch
        {
            { Count: 0 } => "No installed layouts available",
            _ when !layouts.Any(static layout => layout.IsCurrent) => "Current layout unknown",
            _ => null,
        };
        var noticeChanged = this._layoutNotice?.Title != noticeTitle;
        if (noticeChanged)
        {
            this._layoutNotice = noticeTitle is null ? null : StatusItem(noticeTitle, string.Empty, LayoutsSection, Icons.Keyboard);
        }

        this._status = status;
        return layoutsChanged || noticeChanged;
    }

    private ListItem CreateLayoutItem(InputLanguageLayout option)
    {
        return ActionItem(
            option.DisplayName, LayoutSubtitle(option), LayoutsSection, "Switch layout", () =>
            {
                var window = this.Service.ForegroundApp.GetInputWindow();
                if (window == 0)
                {
                    return KeepOpenToast("The previously active window is unavailable.");
                }

                if (option.LayoutId == SystemCenterService.GetKeyboardLayoutId(window))
                {
                    return KeepOpenToast($"{option.DisplayName} is already active.");
                }

                var switched = SystemCenterService.SetInputLanguage(window, option.LayoutId);
                if (switched)
                {
                    this.NotifyStateChanged(250);
                }

                return switched
                    ? KeepOpenToast($"Requested {option.DisplayName} for the selected window.")
                    : KeepOpenToast($"Windows could not switch to {option.DisplayName}.");
            }, Icons.InputLanguage(option));
    }

    private static string LayoutSubtitle(InputLanguageLayout option)
    {
        return option.IsCurrent ? $"Current - {option.Subtitle}" : option.Subtitle;
    }

    private ListItem NextLanguageCommand()
    {
        return ActionItem(
            "Next input language", "Win+Space", "Actions", "Next input language", () =>
            {
                if (!this.Service.CycleInputLanguage())
                {
                    return KeepOpenToast("Windows could not switch the input language.");
                }

                this.NotifyStateChanged(250);
                return CommandResult.Hide();
            }, Icons.Keyboard, CommandIds.Actions.LanguageNext);
    }

    private CommandResult OpenLanguageSettings()
    {
        return this.Service.OpenUri("ms-settings:regionlanguage")
            ? CommandResult.Hide()
            : KeepOpenToast("Windows could not open language settings.");
    }
}
