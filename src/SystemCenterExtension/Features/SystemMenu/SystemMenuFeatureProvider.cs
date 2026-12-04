// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions.Toolkit;
using static JPSoftworks.SystemCenterExtension.FeatureCommandItems;

namespace JPSoftworks.SystemCenterExtension;

internal sealed class SystemMenuFeatureProvider
{
    internal SystemMenuPage Page { get; }

    internal ListItem MenuItem { get; }

    internal WrappedDockItem DockBand { get; }

    internal CommandItem[] HomeCommands { get; }

    internal SystemMenuFeatureProvider(SystemCenterService service, ListItem showDesktop)
    {
        this.Page = new SystemMenuPage(service);
        this.MenuItem = CreatePageItem(this.Page, this.Page.Title, SystemMenuPage.Summary, Icons.SystemMenu);
        this.MenuItem.MoreCommands = this.Page.GetDockActions(showDesktop);
        this.DockBand = CreateSingleItemDockBand(CommandIds.Dock.SystemMenu, "System menu", this.MenuItem);
        this.HomeCommands = MaintenanceCommands.CreateHomeItems().Select(item => new CommandItem(item)).ToArray();
    }
}
