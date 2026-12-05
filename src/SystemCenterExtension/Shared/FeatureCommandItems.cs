// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal delegate void QuickControlStatusChanged(ICommandItem band, string? text, string toolTip = "");

internal static class FeatureCommandItems
{
    internal const string DockBandTitlePrefix = "System Center - ";

    internal static WrappedDockItem CreateSingleItemDockBand(string id, string title, IListItem item)
    {
        return new WrappedDockItem([item], id, DockBandTitlePrefix + title) { Icon = item.Icon, Subtitle = item.Subtitle, };
    }

    internal static void SetDockLabelHints(ListItem item, string titleSample, string subtitleSample, bool tabularDigits = false)
    {
        const string prefix = "Microsoft.CommandPalette.Dock.";
        var attributes = item.GetProperties();
        attributes[prefix + "MinLabelWidth"] = $"text:{titleSample}";
        attributes[prefix + "SubtitleWidth"] = $"text:{subtitleSample}";
        if (tabularDigits)
        {
            attributes[prefix + "TabularDigits"] = true;
        }
    }

    internal static ListItem CreatePageItem(Page page, string title, string subtitle, IconInfo icon)
    {
        page.Icon = icon;
        return new ListItem(page)
        {
            Title = title, Subtitle = subtitle, Section = "Pages", Icon = icon,
        };
    }

    internal static void UpdateActionIcon(ListItem item, IconInfo icon)
    {
        if (ReferenceEquals(item.Icon, icon))
        {
            return;
        }

        if (item.Command is ResultCommand command)
        {
            command.Icon = icon;
        }

        item.Icon = icon;
    }
}
