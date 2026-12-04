// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions.Toolkit;
using static JPSoftworks.SystemCenterExtension.FeatureCommandItems;

namespace JPSoftworks.SystemCenterExtension;

internal sealed class AccessibilityFeatureProvider
{
    private readonly ListItem _dockAccessibilityPageItem;
    private readonly ListItem _homeCaptionsItem;

    private AccessibilityStatusSnapshot? _lastStatus;

    internal AccessibilityPage Page { get; }

    internal WrappedDockItem DockBand { get; }

    internal CommandItem[] HomeCommands { get; }

    internal AccessibilityFeatureProvider(SystemCenterService service, Action refresh)
    {
        this.Page = new AccessibilityPage(service, refresh) { Id = CommandIds.Pages.Accessibility };
        this._dockAccessibilityPageItem = CreatePageItem(this.Page, "Accessibility", string.Empty, Icons.Accessibility);
        this._dockAccessibilityPageItem.MoreCommands = this.Page.DockActions;
        this.DockBand = CreateSingleItemDockBand(CommandIds.Dock.Accessibility, this.Page.Title, this._dockAccessibilityPageItem);
        this._homeCaptionsItem = this.Page.LiveCaptionsCommand();
        this.HomeCommands = [this._dockAccessibilityPageItem, this._homeCaptionsItem];
    }

    internal void UpdateVisuals(AccessibilityStatusSnapshot accessibility)
    {
        this.Page.UpdateStatus(accessibility);
        this._dockAccessibilityPageItem.MoreCommands = this.Page.DockActions;
        if (this._lastStatus == accessibility)
        {
            return;
        }

        this._dockAccessibilityPageItem.Subtitle = FormatAccessibilitySubtitle(accessibility);
        this._homeCaptionsItem.Subtitle
            = accessibility.IsLiveCaptionsAvailable ? (accessibility.IsLiveCaptionsOn ? "On" : "Off") : "Unavailable";
        UpdateActionIcon(
            this._homeCaptionsItem, Icons.LiveCaptions(accessibility.IsLiveCaptionsAvailable ? accessibility.IsLiveCaptionsOn : null));
        this._dockAccessibilityPageItem.Icon = Icons.Accessibility;
        this.DockBand.Subtitle = this._dockAccessibilityPageItem.Subtitle;
        this.DockBand.Icon = this._dockAccessibilityPageItem.Icon;
        this._lastStatus = accessibility;
    }

    private static string FormatAccessibilitySubtitle(AccessibilityStatusSnapshot accessibility)
    {
        return accessibility.EnabledFeatureCount switch
        {
            0 when accessibility.HasUnknownState => "Ready",
            0 => "All off",
            1 => "1 feature on",
            _ => $"{accessibility.EnabledFeatureCount} features on",
        };
    }
}
