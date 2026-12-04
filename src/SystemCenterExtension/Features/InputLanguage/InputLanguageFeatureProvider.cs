// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using static JPSoftworks.SystemCenterExtension.FeatureCommandItems;

namespace JPSoftworks.SystemCenterExtension;

internal sealed class InputLanguageFeatureProvider
{
    private readonly SystemCenterService _service;
    private readonly ListItem _dockInputLanguagePageItem;
    private readonly CommandItem[] _homeInputLanguageItems;

    private readonly Action _refresh;
    private readonly Func<bool> _isDisposed;
    private readonly QuickControlStatusChanged _updateQuickControlStatus;
    private string _lastLayoutId = string.Empty;

    internal InputLanguagePage Page { get; }

    internal WrappedDockItem DockBand { get; }

    internal WrappedDockItem TouchKeyboardBand { get; }

    internal CommandItem[] HomeCommands { get; }

    internal InputLanguageFeatureProvider(
        SystemCenterService service,
        Action refresh,
        Func<bool> isDisposed,
        QuickControlStatusChanged updateQuickControlStatus)
    {
        this._service = service;
        this._refresh = refresh;
        this._isDisposed = isDisposed;
        this._updateQuickControlStatus = updateQuickControlStatus;
        this.Page = new InputLanguagePage(service, refresh) { Id = CommandIds.Pages.InputLanguage };
        this._dockInputLanguagePageItem = CreatePageItem(this.Page, "Input language", string.Empty, Icons.Keyboard);
        this._dockInputLanguagePageItem.MoreCommands = this.Page.GetDockActions();
        SetDockLabelHints(this._dockInputLanguagePageItem, "WWW", "Keyboard - English");
        this.DockBand = CreateSingleItemDockBand(CommandIds.Dock.InputLanguage, this.Page.Title, this._dockInputLanguagePageItem);

        var touchKeyboard = SystemCenterListPage.ActionItem(
            "Open touch keyboard", string.Empty, "Input", "Open touch keyboard",
            () => this._service.OpenTouchKeyboard()
                ? CommandResult.Hide()
                : SystemCenterToast.Create("Windows could not open the touch keyboard."), Icons.Keyboard,
            CommandIds.Actions.OpenTouchKeyboard);
        touchKeyboard.MoreCommands = this.Page.GetTouchKeyboardDockActions();
        this.TouchKeyboardBand = CreateSingleItemDockBand(CommandIds.Dock.TouchKeyboard, "Touch keyboard", touchKeyboard);
        this._homeInputLanguageItems =
        [
            new ListItem(this.Page.NextLanguage) { Section = this.Page.NextLanguage.Section },
            new CommandItem(this.Page) { Title = "Switch input language...", Icon = Icons.Keyboard },
        ];
        this.HomeCommands = [.. this._homeInputLanguageItems, new CommandItem(touchKeyboard)];
    }

    internal ICommandItem? FindStaticCommandItem(string id)
    {
        return id switch
        {
            CommandIds.Actions.LanguageSettings => this.Page.CreateSettingsItem(),
            CommandIds.Dock.InputLanguage => this.DockBand,
            CommandIds.Dock.TouchKeyboard => this.TouchKeyboardBand,
            _ => null,
        };
    }

    internal void UpdateVisuals(Action<InputLanguageStatusSnapshot> updateHomeSummary)
    {
        var inputLanguage = this._service.GetInputLanguageStatus();
        if (this._isDisposed())
        {
            return;
        }

        this.Page.UpdateStatus(inputLanguage);
        updateHomeSummary(inputLanguage);
        this._dockInputLanguagePageItem.Title = inputLanguage.Indicator;
        var dockSubtitle = $"Keyboard - {inputLanguage.CurrentDisplayName}";
        if (this._dockInputLanguagePageItem.Subtitle != dockSubtitle)
        {
            this._dockInputLanguagePageItem.Subtitle = dockSubtitle;
            this.DockBand.Subtitle = dockSubtitle;
        }

        var homeSubtitle = FormatInputLanguageSubtitle(inputLanguage);
        this._updateQuickControlStatus(this.DockBand, inputLanguage.CurrentDisplayName, homeSubtitle);
        foreach (var item in this._homeInputLanguageItems)
        {
            if (item.Subtitle != homeSubtitle)
            {
                item.Subtitle = homeSubtitle;
            }
        }

        var icon = LanguageIconFactory.GetDockIcon(inputLanguage.Indicator);
        if (!ReferenceEquals(this._dockInputLanguagePageItem.Icon, icon))
        {
            this._dockInputLanguagePageItem.Icon = icon;
            this.DockBand.Icon = icon;
            this.Page.Icon = Icons.InputLanguage(inputLanguage);
        }
    }

    internal void PollActiveWindowInputLanguage()
    {
        if (this._isDisposed())
        {
            return;
        }

        try
        {
            var layout = SystemCenterService.GetKeyboardLayoutId(this._service.ForegroundApp.GetInputWindow());
            if (string.Equals(Interlocked.Exchange(ref this._lastLayoutId, layout), layout, StringComparison.Ordinal))
            {
                return;
            }

            this._refresh();
        }
        catch
        {
        }
    }

    private static string FormatInputLanguageSubtitle(InputLanguageStatusSnapshot inputLanguage)
    {
        return $"{inputLanguage.Indicator} - {inputLanguage.CurrentDisplayName}";
    }
}
