// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal abstract partial class SystemCenterListPage : ListPage
{
    protected SystemCenterService Service { get; }

    protected Action? StateChanged { get; }

    protected SystemCenterListPage(SystemCenterService service, Action? stateChanged = null)
    {
        this.Service = service;
        this.StateChanged = stateChanged;
        this.Icon = Icons.SystemCenter;
        this.ShowDetails = false;
    }

    public void Refresh()
    {
        this.RaiseItemsChanged(0);
    }

    public void RefreshSoft()
    {
        this.RaiseItemsChanged(-2);
    }

    protected ListItem DesktopIconsItem(string section, bool? isVisible)
    {
        var icon = Icons.DesktopIcons(isVisible);
        if (isVisible is not bool visible)
        {
            return StatusItem("Desktop icons", "Windows Explorer could not report desktop icon visibility.", section, icon);
        }

        var title = visible ? "Hide desktop icons" : "Show desktop icons";
        var subtitle = visible ? "Visible. Hide shortcuts and files from the desktop." : "Hidden. Show shortcuts and files on the desktop.";
        return ActionItem(title, subtitle, section, title, () => KeepOpenToast(this.Service.SetDesktopIconsVisible(!visible)), icon);
    }

    protected void NotifyStateChanged(int delayMs = 0)
    {
        if (this.StateChanged is null)
        {
            return;
        }

        if (delayMs <= 0)
        {
            this.StateChanged();
            return;
        }

        _ = Task.Run(async () =>
        {
            await Task.Delay(delayMs).ConfigureAwait(false);
            this.StateChanged();
        });
    }

    internal static ListItem ActionItem(
        string title,
        string subtitle,
        string section,
        string commandName,
        Func<CommandResult> action,
        IconInfo? icon = null,
        string id = "")
    {
        var command = new ResultCommand(commandName, action);
        command.Id = id;
        if (icon is not null)
        {
            command.Icon = icon;
        }

        var item = new ListItem(command) { Title = title, Subtitle = subtitle, Section = section, };

        if (icon is not null)
        {
            item.Icon = icon;
        }

        return DockPinning.ForCommand(item);
    }

    protected static CommandContextItem ContextCommand(
        string title,
        string subtitle,
        string section,
        string commandName,
        Func<CommandResult> action,
        IconInfo? icon = null,
        Windows.System.VirtualKey? shortcut = null)
    {
        var command = new ResultCommand(commandName, action);

        if (icon is not null)
        {
            command.Icon = icon;
        }

        var item = new CommandContextItem(command) { Title = title, Subtitle = subtitle, };
        if (shortcut is { } key)
        {
            item.RequestedShortcut = KeyChordHelpers.FromModifiers(ctrl: true, shift: true, vkey: key);
        }

        if (icon is not null)
        {
            item.Icon = icon;
        }

        return item;
    }

    protected static CommandContextItem ContextCommand(ICommandItem item, string? title = null)
    {
        return new(item.Command!) { Title = title ?? item.Title };
    }

    protected CommandContextItem SettingsContextItem(string title, string uri)
    {
        return ContextCommand(
            title, string.Empty, "Actions", title,
            () => this.Service.OpenUri(uri) ? CommandResult.Hide() : KeepOpenToast($"Windows could not open {title}."), Icons.Settings);
    }

    protected static CommandResult KeepOpenToast(string message)
    {
        return SystemCenterToast.Create(message, CommandResult.KeepOpen());
    }

    protected CommandResult OpenWifiSettings()
    {
        return this.Service.OpenUri("ms-settings:network-wifi")
            ? CommandResult.Hide()
            : KeepOpenToast("Windows could not open Wi-Fi settings.");
    }

    protected CommandResult ConfirmForget(WifiNetworkOption network, Action changed)
    {
        return CommandResult.Confirm(
            new ConfirmationArgs
            {
                Title = $"Forget {network.Ssid}?",
                Description = $"Windows will remove the saved profile '{network.ProfileName}' from this Wi-Fi adapter.",
                IsPrimaryCommandCritical = true,
                PrimaryCommand = new ResultCommand(
                    "Forget", () =>
                    {
                        var message = this.Service.ForgetWifiNetwork(network);
                        changed();
                        return KeepOpenToast(message);
                    }),
            });
    }

    protected static CommandResult GoBackToast(string message)
    {
        return SystemCenterToast.Create(message, CommandResult.GoBack());
    }

    protected static ListItem NavigationItem(Page page, string title, string subtitle, string section, IconInfo? icon = null)
    {
        var item = new ListItem(page) { Title = title, Subtitle = subtitle, Section = section, };

        var resolvedIcon = icon ?? page.Icon;
        if (resolvedIcon is not null)
        {
            page.Icon = resolvedIcon;
            item.Icon = resolvedIcon;
        }

        return DockPinning.ForCommand(item);
    }

    internal static ListItem StatusItem(string title, string subtitle, string section, IconInfo? icon = null)
    {
        var item = new ListItem(new NoOpCommand()) { Title = title, Subtitle = subtitle, Section = section, };

        if (icon is not null)
        {
            item.Icon = icon;
        }

        return item;
    }

    protected static Separator SeparatorItem(string title)
    {
        return new Separator(title);
    }

    protected static Separator ContextSeparator()
    {
        return new Separator(string.Empty);
    }

    protected static Tag TagItem(string text, IconInfo? icon = null, string? toolTip = null)
    {
        var tag = new Tag(text);
        if (icon is not null)
        {
            tag.Icon = icon;
        }

        if (!string.IsNullOrWhiteSpace(toolTip))
        {
            tag.ToolTip = toolTip;
        }

        return tag;
    }

    protected static void UpdatePercentageMeter(ListItem item, int? percent)
    {
        var meter = percent is int level ? FormatPercentageMeter(level) : null;
        if (item.Tags.FirstOrDefault()?.Text != meter)
        {
            item.Tags = meter is null ? [] : [TagItem(meter)];
        }
    }

    private static string FormatPercentageMeter(int percent)
    {
        const int Segments = 10;
        var filled = ((Math.Clamp(percent, 0, 100) * Segments) + 50) / 100;
        return string.Create(
            Segments * 2, filled, static (text, filledSquares) =>
            {
                for (var index = 0; index < text.Length; index += 2)
                {
                    text[index] = index / 2 < filledSquares ? '\u25FC' : '\u25FB';
                    text[index + 1] = '\uFE0E'; // Use text presentation.
                }
            });
    }
}
