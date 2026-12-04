// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class CommandPickerPage : ListPage
{
    private readonly Func<IListItem[]> _items;

    internal CommandPickerPage(string id, string title, string name, string placeholder, IconInfo icon, Func<IListItem[]> items)
    {
        this.Id = id;
        this.Title = title;
        this.Name = name;
        this.Icon = icon;
        this.PlaceholderText = placeholder;
        this._items = items;
    }

    public override IListItem[] GetItems()
    {
        return this._items();
    }

    internal void Refresh()
    {
        this.RaiseItemsChanged(-2);
    }
}
