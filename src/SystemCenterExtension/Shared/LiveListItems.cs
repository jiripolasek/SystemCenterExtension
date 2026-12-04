// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed class LiveListItems
{
    internal IListItem[]? Items { get; private set; }

    internal bool Update(IListItem[] updated, bool sameOrder = true)
    {
        var current = this.Items;
        if (current is null || !sameOrder || !TryUpdate(current, updated))
        {
            this.Items = updated;
            return current is not null;
        }

        return false;
    }

    internal static bool TryUpdate(IListItem[] current, IListItem[] updated)
    {
        if (current.Length != updated.Length || !current.Zip(updated).All(pair => SameRow(pair.First, pair.Second)))
        {
            return false;
        }

        for (var index = 0; index < current.Length; index++)
        {
            if (current[index] is ListItem item && updated[index] is ListItem replacement && !ReferenceEquals(item, replacement))
            {
                UpdateItem(item, replacement);
            }
        }

        return true;
    }

    internal static void UpdateItem(ListItem item, ListItem updated)
    {
        UpdateCommandItem(item, updated);
        if (!item.Tags.SequenceEqual(updated.Tags, TagComparer.Instance))
        {
            item.Tags = updated.Tags;
        }
    }

    private static bool SameRow(IListItem current, IListItem updated)
    {
        if (current.Section != updated.Section)
        {
            return false;
        }

        if (current is ListItem && updated is ListItem)
        {
            var id = current.Command?.Id;
            return id == updated.Command?.Id && (!string.IsNullOrEmpty(id) || current.Title == updated.Title);
        }

        return current is Separator && updated is Separator && current.Title == updated.Title;
    }

    private static void UpdateCommandItem(CommandItem item, CommandItem updated)
    {
        if (item.Command is ResultCommand command && updated.Command is ResultCommand replacement && command.Id == replacement.Id)
        {
            command.UpdateAction(replacement);
            if (command.Name != replacement.Name)
            {
                command.Name = replacement.Name;
            }

            if (!SameIcon(command.Icon, replacement.Icon))
            {
                command.Icon = replacement.Icon;
            }
        }
        else if (!ReferenceEquals(item.Command, updated.Command)
                 && !(item.Command is NoOpCommand current && updated.Command is NoOpCommand next && current.Name == next.Name))
        {
            item.Command = updated.Command;
        }

        if (item.Subtitle != updated.Subtitle)
        {
            item.Subtitle = updated.Subtitle;
        }

        if (item.Title != updated.Title)
        {
            item.Title = updated.Title;
        }

        if (!SameIcon(item.Icon, updated.Icon))
        {
            item.Icon = updated.Icon;
        }

        var commands = item.MoreCommands;
        var replacements = updated.MoreCommands;
        if (commands.Length != replacements.Length || !commands.Zip(replacements).All(pair => SameContextItem(pair.First, pair.Second)))
        {
            item.MoreCommands = replacements;
            return;
        }

        for (var index = 0; index < commands.Length; index++)
        {
            if (commands[index] is CommandContextItem context
                && replacements[index] is CommandContextItem updatedContext
                && !ReferenceEquals(context, updatedContext))
            {
                UpdateCommandItem(context, updatedContext);
            }
        }
    }

    private static bool SameContextItem(IContextItem current, IContextItem updated)
    {
        if (current is CommandContextItem item && updated is CommandContextItem next)
        {
            var shortcut = item.RequestedShortcut;
            var updatedShortcut = next.RequestedShortcut;
            return item.Title == next.Title
                   && item.Command?.Id == next.Command?.Id
                   && item.IsCritical == next.IsCritical
                   && shortcut.Modifiers == updatedShortcut.Modifiers
                   && shortcut.Vkey == updatedShortcut.Vkey
                   && shortcut.ScanCode == updatedShortcut.ScanCode;
        }

        return current is Separator && updated is Separator;
    }

    internal static bool SameIcon(IIconInfo? current, IIconInfo? updated)
    {
        return ReferenceEquals(current, updated)
               || (current is not null
                   && updated is not null
                   && SameIconData(current.Dark, updated.Dark)
                   && SameIconData(current.Light, updated.Light));
    }

    private static bool SameIconData(IIconData? current, IIconData? updated)
    {
        return current?.Icon == updated?.Icon && ReferenceEquals(current?.Data, updated?.Data);
    }

    private sealed class TagComparer : IEqualityComparer<ITag>
    {
        internal static readonly TagComparer Instance = new();

        public bool Equals(ITag? current, ITag? updated)
        {
            return ReferenceEquals(current, updated)
                   || (current is not null
                       && updated is not null
                       && current.Text == updated.Text
                       && current.ToolTip == updated.ToolTip
                       && current.Foreground.Equals(updated.Foreground)
                       && current.Background.Equals(updated.Background)
                       && SameIcon(current.Icon, updated.Icon));
        }

        public int GetHashCode(ITag item)
        {
            return item.Text.GetHashCode(StringComparison.Ordinal);
        }
    }
}
