// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal static class DockPinning
{
    // The SDK referenced here predates the named constant
    internal const string DockCommandIdAttribute = "Microsoft.CommandPalette.DockCommandId";

    internal static T ForBand<T>(T item, string bandId)
        where T : CommandItem
    {
        item.GetProperties()[DockCommandIdAttribute] = bandId;
        return item;
    }

    internal static T ForCommand<T>(T item)
        where T : CommandItem
    {
        return TargetId(item.Command?.Id) is { } target ? ForBand(item, target) : item;
    }

    internal static ICommandItem? ResolveCommandOrBand(string id, Func<string, ICommandItem?> find)
    {
        var currentId = CommandIds.GetCurrentId(id);
        if (ShortcutSourceId(currentId) is { } sourceId && find(sourceId) is { } source)
        {
            var title = source.Title.TrimEnd('.');
            var button = source as ListItem ?? ForBand(new ListItem(source) { Title = title }, currentId);
            return FeatureCommandItems.CreateSingleItemDockBand(id, title, id == currentId ? button : new LegacyPinnedItem(button));
        }

        var item = find(currentId);

        // Command Palette matches saved pins by the ID returned from the provider
        return item is not null && id != currentId ? new LegacyPinnedItem(item, id) : item;
    }

    private static string? ShortcutSourceId(string id)
    {
        if (!id.StartsWith(CommandIds.Dock.PinPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var sourceId = CommandIds.NamespacePrefix + id[CommandIds.Dock.PinPrefix.Length..];
        return TargetId(sourceId) == id ? sourceId : null;
    }

    private static string? TargetId(string? id)
    {
        return id switch
        {
            CommandIds.Pages.Accessibility => CommandIds.Dock.Accessibility,
            CommandIds.Pages.Audio or CommandIds.Actions.MasterVolume => CommandIds.Dock.Audio,
            CommandIds.Pages.Bluetooth => CommandIds.Dock.Bluetooth,
            CommandIds.Pages.InputLanguage => CommandIds.Dock.InputLanguage,
            CommandIds.Pages.Network => CommandIds.Dock.Network,
            CommandIds.Pages.Power => CommandIds.Dock.Power,
            CommandIds.Pages.Projection => CommandIds.Dock.Projection,
            CommandIds.Pages.QuickControls => CommandIds.Dock.QuickControls,
            CommandIds.Pages.SystemMenu => CommandIds.Dock.SystemMenu,
            CommandIds.Actions.MicrophoneMute => CommandIds.Dock.Microphone,
            CommandIds.Actions.ShowDesktop => CommandIds.Dock.ShowDesktop,
            CommandIds.Actions.OpenTaskView => CommandIds.Dock.TaskView,
            CommandIds.Actions.OpenTouchKeyboard => CommandIds.Dock.TouchKeyboard,
            CommandIds.Dock.NotificationsPage => CommandIds.Dock.Notifications,
            CommandIds.Actions.CopyLocalIp => CommandIds.Dock.LocalIp,
            CommandIds.Actions.CopyPublicIp => CommandIds.Dock.PublicIp,
            CommandIds.Pages.Home or CommandIds.Pages.AudioMixer or CommandIds.Pages.AudioInput or CommandIds.Pages.AudioOutput
                or CommandIds.Pages.VolumeLevel or CommandIds.Pages.VolumeApp or CommandIds.Pages.Brightness
                or CommandIds.Pages.DisplayRefreshRate or CommandIds.Pages.PowerMode or CommandIds.Pages.BatteryHealth
                or CommandIds.Pages.VpnConnect or CommandIds.Pages.VpnDisconnect or CommandIds.Pages.EjectUsb or CommandIds.Pages.TrayManage
                or CommandIds.Pages.TrayOverflow or CommandIds.Pages.SystemDrives or CommandIds.Pages.SwitchUser
                or CommandIds.Actions.HdrToggle => CommandIds.Dock.PinPrefix + id[CommandIds.NamespacePrefix.Length..],
            _ => null,
        };
    }
}
