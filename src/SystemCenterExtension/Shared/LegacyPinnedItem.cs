// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.Foundation;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class LegacyPinnedItem : IListItem, IExtendedAttributesProvider
{
    private readonly IListItem? _listItem;
    private readonly Lock _commandLock = new();
    private readonly ICommandItem _item;
    private readonly string? _id;
    private LegacyCommand? _command;

    public LegacyPinnedItem(ICommandItem item, string? id = null)
    {
        this._item = item;
        this._id = id;
        this._listItem = item as IListItem;
    }

    public IDictionary<string, object> GetProperties()
    {
        var attributes = this._item is IExtendedAttributesProvider source
            ? source.GetProperties()
            : (this._item as CommandItem)?.GetProperties();
        if (attributes?.TryGetValue(DockPinning.DockCommandIdAttribute, out var value) == true && value is string dockId)
        {
            return new Dictionary<string, object>(attributes) { [DockPinning.DockCommandIdAttribute] = CommandIds.GetLegacyId(dockId) };
        }

        return attributes ?? new Dictionary<string, object>();
    }

    public ICommand? Command
    {
        get
        {
            if (this._id is null)
            {
                return this._item.Command;
            }

            lock (this._commandLock)
            {
                var source = this._item.Command;
                if (!ReferenceEquals(this._command?.Source, source))
                {
                    this._command = source switch
                    {
                        IDynamicListPage page => new LegacyDynamicListPage(page, this._id),
                        IListPage page => new LegacyListPage(page, this._id),
                        IContentPage page => new LegacyContentPage(page, this._id),
                        IInvokableCommand command => new LegacyInvokableCommand(command, this._id),
                        IPage page => new LegacyPage(page, this._id),
                        ICommand command => new LegacyCommand(command, this._id),
                        _ => null,
                    };
                }

                return this._command;
            }
        }
    }

    public IContextItem?[] MoreCommands => this._item.MoreCommands;

    public IIconInfo? Icon => this._item.Icon;

    public string Title => this._item.Title;

    public string Subtitle => this._item.Subtitle;

    public ITag[] Tags => this._listItem?.Tags ?? [];

    public IDetails? Details => this._listItem?.Details;

    public string Section => this._listItem?.Section ?? string.Empty;

    public string TextToSuggest => this._listItem?.TextToSuggest ?? string.Empty;

    public event TypedEventHandler<object, IPropChangedEventArgs>? PropChanged
    {
        add => this._item.PropChanged += value;
        remove => this._item.PropChanged -= value;
    }

    private partial class LegacyCommand(ICommand command, string id) : ICommand
    {
        internal ICommand Source { get; } = command;

        public string Id => id;

        public string Name => this.Source.Name;

        public IIconInfo? Icon => this.Source.Icon;

        public event TypedEventHandler<object, IPropChangedEventArgs>? PropChanged
        {
            add => this.Source.PropChanged += value;
            remove => this.Source.PropChanged -= value;
        }
    }

    private sealed partial class LegacyInvokableCommand(IInvokableCommand command, string id)
        : LegacyCommand(command, id), IInvokableCommand
    {
        public ICommandResult Invoke(object? sender)
        {
            return ((IInvokableCommand)this.Source).Invoke(sender);
        }
    }

    private partial class LegacyPage(IPage page, string id) : LegacyCommand(page, id), IPage
    {
        private IPage Page => (IPage)this.Source;

        public string Title => this.Page.Title;

        public bool IsLoading => this.Page.IsLoading;

        public OptionalColor AccentColor => this.Page.AccentColor;
    }

    private partial class LegacyListPage(IListPage page, string id) : LegacyPage(page, id), IListPage
    {
        private IListPage Page => (IListPage)this.Source;

        public string SearchText => this.Page.SearchText;

        public string PlaceholderText => this.Page.PlaceholderText;

        public bool ShowDetails => this.Page.ShowDetails;

        public IFilters? Filters => this.Page.Filters;

        public IGridProperties? GridProperties => this.Page.GridProperties;

        public bool HasMoreItems => this.Page.HasMoreItems;

        public ICommandItem? EmptyContent => this.Page.EmptyContent;

        public event TypedEventHandler<object, IItemsChangedEventArgs>? ItemsChanged
        {
            add => this.Page.ItemsChanged += value;
            remove => this.Page.ItemsChanged -= value;
        }

        public IListItem[] GetItems()
        {
            return this.Page.GetItems();
        }

        public void LoadMore()
        {
            this.Page.LoadMore();
        }
    }

    private sealed partial class LegacyDynamicListPage(IDynamicListPage page, string id) : LegacyListPage(page, id), IDynamicListPage
    {
        string IDynamicListPage.SearchText
        {
            get => this.SearchText;
            set => ((IDynamicListPage)this.Source).SearchText = value;
        }
    }

    private sealed partial class LegacyContentPage(IContentPage page, string id) : LegacyPage(page, id), IContentPage
    {
        private IContentPage Page => (IContentPage)this.Source;

        public IDetails? Details => this.Page.Details;

        public IContextItem[] Commands => this.Page.Commands;

        public event TypedEventHandler<object, IItemsChangedEventArgs>? ItemsChanged
        {
            add => this.Page.ItemsChanged += value;
            remove => this.Page.ItemsChanged -= value;
        }

        public IContent[] GetContent()
        {
            return this.Page.GetContent();
        }
    }
}
