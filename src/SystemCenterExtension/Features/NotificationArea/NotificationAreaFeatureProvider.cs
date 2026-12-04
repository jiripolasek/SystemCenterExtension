// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Globalization;
using Microsoft.CommandPalette.Extensions.Toolkit;
using static JPSoftworks.SystemCenterExtension.FeatureCommandItems;

namespace JPSoftworks.SystemCenterExtension;

internal sealed class NotificationAreaFeatureProvider
{
    private readonly ListItem _dockNotificationItem;
    private readonly CommandItem _openNotificationCenterItem;

    private readonly SystemCenterService _service;
    private readonly Func<bool> _isDisposed;
    private uint? _notificationCount;

    internal NotificationAreaPage TrayIcons { get; } = new();

    internal CommandItem[] HomeCommands { get; }

    internal WrappedDockItem NotificationsBand { get; }

    internal CommandItem TrayIconsBand { get; }

    internal NotificationAreaFeatureProvider(SystemCenterService service, Func<bool> isDisposed)
    {
        this._service = service;
        this._isDisposed = isDisposed;
        this._dockNotificationItem = this.CreateNotificationListItem(CommandIds.Dock.NotificationsPage);
        this._openNotificationCenterItem = new CommandItem(this._dockNotificationItem) { Title = "Open notification center" };
        this._dockNotificationItem.MoreCommands =
        [
            new CommandContextItem(
                new ResultCommand(
                    "Notification settings",
                    () => this._service.OpenUri("ms-settings:notifications")
                        ? CommandResult.Hide()
                        : SystemCenterToast.Create("Windows could not open notification settings.", CommandResult.KeepOpen()))
                {
                    Icon = Icons.Settings
                }),
        ];

        SetDockLabelHints(this._dockNotificationItem, "000", "000 notifications", tabularDigits: true);
        this.NotificationsBand = CreateSingleItemDockBand(CommandIds.Dock.Notifications, "Notification center", this._dockNotificationItem);
        this.TrayIconsBand = new CommandItem(this.TrayIcons) { Title = DockBandTitlePrefix + "Tray icons", Icon = this.TrayIcons.Icon };
        this.HomeCommands =
        [
            this._openNotificationCenterItem,
            new CommandItem(this.TrayIcons.Manage) { Title = "Manage tray icons for the Dock...", Icon = Icons.TrayOverflow },
        ];
    }

    internal void UpdateNotificationVisuals(uint? notificationCount)
    {
        if (this._isDisposed() || this._notificationCount == notificationCount)
        {
            return;
        }

        this._notificationCount = notificationCount;
        var icon = notificationCount > 0 ? Icons.NotificationPresent : Icons.Notification;
        var subtitle = notificationCount switch
        {
            1 => "1 notification",
            uint count when count > 1 => $"{count} notifications",
            0 => "No notifications",
            _ => string.Empty,
        };
        this._openNotificationCenterItem.Icon = icon;
        this._dockNotificationItem.Icon = icon;
        this._dockNotificationItem.Title = notificationCount switch
        {
            0 => "-",
            uint count => count.ToString(CultureInfo.CurrentCulture),
            null => "Open notifications",
        };
        this._dockNotificationItem.Subtitle = subtitle;
        this.NotificationsBand.Icon = icon;
        this.NotificationsBand.Subtitle = subtitle;
    }

    private ListItem CreateNotificationListItem(string commandId)
    {
        var command = new ResultCommand(
            "Open notifications",
            () => this._service.OpenNotificationPanel()
                ? CommandResult.Hide()
                : SystemCenterToast.Create("Windows could not open the notification center.", CommandResult.KeepOpen()))
        {
            Id = commandId, Icon = Icons.Notification,
        };

        return new ListItem(command) { Title = "Open notifications", Section = "Actions", Icon = Icons.Notification, };
    }
}
