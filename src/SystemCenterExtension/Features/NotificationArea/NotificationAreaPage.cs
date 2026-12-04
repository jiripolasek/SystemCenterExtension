// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Drawing;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class NotificationAreaPage : ListPage, IDisposable
{
    private readonly object _gate = new();
    private readonly TrayLayoutStore _store;
    private readonly Dictionary<string, bool> _sessionChoices = [];
    private readonly Dictionary<string, string> _pendingPromotions = [];
    private readonly Dictionary<string, string> _liveNames = new();
    private TrayLayout _layout = new();
    private IListItem[] _overflowItems = [];
    private string[] _overflowKeys = [];
    private IListItem[] _manageItems = [];
    private Timer? _timer;
    private List<TrayIconEntry> _entries = [];
    private List<TrayIconEntry> _overflowExtras = [];
    private bool _initialized;
    private bool _canShowOverflow;
    private IListItem[] _items = [new ListItem(new NoOpCommand()) { Title = "Loading notification icons", Icon = Icons.Notification }];
    private bool _disposed;
    private int _reading;

    internal CommandPickerPage Overflow { get; }

    internal CommandPickerPage Manage { get; }

    public NotificationAreaPage()
        : this(new TrayLayoutStore(TrayLayoutStore.UserPath))
    {
    }

    internal NotificationAreaPage(TrayLayoutStore store)
    {
        this._store = store;
        this.Overflow = new CommandPickerPage(
            CommandIds.Pages.TrayOverflow, "Tray overflow", "Show overflow", "Search tray icons", Icons.TrayOverflow,
            () => this.ReadItems(Surface.Overflow));
        this.Manage = new CommandPickerPage(
            CommandIds.Pages.TrayManage, "Manage tray icons", "Manage tray icons", "Search tray icons", Icons.Settings,
            () => this.ReadItems(Surface.Manage));
        this.Id = CommandIds.Dock.NotificationArea;
        this.Name = this.Title = "Notification area";
        this.Icon = Icons.Notification;
    }

    public void Dispose()
    {
        lock (this._gate)
        {
            this._disposed = true;
            this._timer?.Dispose();
        }
    }

    public override IListItem[] GetItems()
    {
        return this.ReadItems(Surface.Dock);
    }

    private IListItem[] ReadItems(Surface surface)
    {
        lock (this._gate)
        {
            if (!this._disposed)
            {
                this._timer ??= new Timer(
                    _ => ExtensionErrors.RunCallback("Refresh notification area", this.RefreshIcons), null, TimeSpan.Zero,
                    TimeSpan.FromSeconds(15));
            }

            if (!this._initialized)
            {
                return this._items;
            }

            return surface switch { Surface.Overflow => this._overflowItems, Surface.Manage => this._manageItems, _ => this._items };
        }
    }

    internal ICommandItem? Restore(string id)
    {
        if (id == this.Overflow.Id)
        {
            return DockPinning.ForCommand(new CommandItem(this.Overflow) { Title = this.Overflow.Title });
        }

        if (id == this.Manage.Id)
        {
            return DockPinning.ForCommand(new CommandItem(this.Manage));
        }

        if (!id.StartsWith(CommandIds.TrayItemPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var key = id[CommandIds.TrayItemPrefix.Length..];
        if (!ulong.TryParse(key, out _) && !TrayPlacementId.IsRegistered(key))
        {
            return null;
        }

        lock (this._gate)
        {
            if (!this._initialized)
            {
                this._layout = this.ReadLayout();
            }

            var cached = this._entries.Find(entry => (entry.Button is null && entry.Key == key) || entry.PlacementId == key);
            if (cached is not null)
            {
                return this.CreateItem(cached, this.InOverflow(cached), requestedId: id);
            }
        }

        var entry = TrayIconCatalog.Read().Find(icon => icon.Key == key || icon.PlacementId == key);
        lock (this._gate)
        {
            return entry is null ? null : this.CreateItem(entry, this.InOverflow(entry), requestedId: id);
        }
    }

    private void RefreshIcons()
    {
        if (Interlocked.Exchange(ref this._reading, 1) != 0)
        {
            return;
        }

        try
        {
            var entries = TrayIconCatalog.Read();
            var locations = new List<(Point Center, TrayIconEntry Entry)>();
            foreach (var entry in entries)
            {
                if (TrayIconCatalog.TryLocate(entry.Identity, out var center))
                {
                    locations.Add((center, entry));
                }
            }

            var byCenter = locations.ToLookup(location => location.Center, location => location.Entry);
            var centers = byCenter.Select(group => group.Key).ToHashSet();
            var accessible = TrayIconActions.ReadButtons(centers);
            var canShowOverflow = accessible.OverflowOpen || accessible.Items.Any(button => button.Chevron);
            var extras = new List<TrayIconEntry>();
            var observed = new Dictionary<string, TrayButton>();
            var buttons = accessible.Items.Where(button => !button.Chevron).Distinct().ToLookup(button => button.Center);
            foreach (var key in this._liveNames.Keys.Except(entries.Select(entry => entry.Key)).ToArray())
            {
                this._liveNames.Remove(key);
            }

            foreach (var button in accessible.Items.Where(button => !button.Chevron).Distinct())
            {
                var group = byCenter[button.Center].ToArray();
                if (group.Length == 1 && buttons[button.Center].Count() == 1)
                {
                    observed[group[0].Key] = button;
                    this._liveNames[group[0].Key] = FirstLine(button.Name);
                }
                else
                {
                    var key = (button.Overflow ? "hidden." : "visible.") + (button.RuntimeId.Length > 0 ? button.RuntimeId : button.Name);
                    var image = TrayIconArtwork.Capture(button) ?? this._entries.Find(entry => entry.Key == key)?.Image;
                    var unique = accessible.Items.Count(candidate =>
                                     !candidate.Chevron && candidate.Overflow == button.Overflow && candidate.Name == button.Name)
                                 == 1;
                    extras.Add(new TrayIconEntry(key, FirstLine(button.Name), image, default, button with { OriginalNameUnique = unique }));
                }
            }

            entries = entries.Select(entry => entry with
            {
                Title = this._liveNames.GetValueOrDefault(entry.Key, entry.Title),
                RegisteredButton = observed.GetValueOrDefault(entry.Key),
            }).ToList();
            if (accessible.OverflowOpen)
            {
                this._overflowExtras = extras.Where(entry => entry.Button!.Overflow).ToList();
            }

            entries.AddRange(extras.Where(entry => !entry.Button!.Overflow));
            entries.AddRange(this._overflowExtras);
            var promotions = AssignAccessiblePlacementIds(entries, this._entries);
            var repairedArtwork = TrayIconArtwork.MaintainCache(entries);
            entries.Sort((left, right) => StringComparer.CurrentCultureIgnoreCase.Compare(left.Title, right.Title));
            Surface changed;
            lock (this._gate)
            {
                if (this._disposed)
                {
                    return;
                }

                var layout = this.ReadLayout();
                this.ApplyPromotions(promotions, layout);
                if (this._initialized
                    && this._layout.SameAs(layout)
                    && !repairedArtwork
                    && this._canShowOverflow == canShowOverflow
                    && this._entries.Count == entries.Count
                    && this._entries.Zip(entries).All(pair =>
                        pair.First.Key == pair.Second.Key
                        && pair.First.PlacementId == pair.Second.PlacementId
                        && pair.First.Title == pair.Second.Title
                        && pair.First.Identity.Equals(pair.Second.Identity)
                        && pair.First.LiveButton == pair.Second.LiveButton
                        && pair.First.Image.AsSpan().SequenceEqual(pair.Second.Image)))
                {
                    return;
                }

                var liveSessionIds = entries.Select(entry => entry.PlacementId).ToHashSet(StringComparer.Ordinal);
                foreach (var expired in this._sessionChoices.Keys.Where(id => !liveSessionIds.Contains(id)).ToArray())
                {
                    this._sessionChoices.Remove(expired);
                }

                this._entries = entries;
                this._initialized = true;
                this._canShowOverflow = canShowOverflow;
                this._layout = layout;
                changed = this.RebuildItems(repairedArtwork);
            }

            this.NotifyPages(changed);
        }
        catch (Exception ex)
        {
            ExtensionErrors.Trace("Refresh notification area icons", ex);
            Surface changed;
            lock (this._gate)
            {
                if (this._disposed || this._items is not [{ Title: "Loading notification icons" }])
                {
                    return;
                }

                this._layout = this.ReadLayout();
                this._initialized = true;
                changed = this.RebuildItems();
            }

            this.NotifyPages(changed);
        }
        finally
        {
            Volatile.Write(ref this._reading, 0);
        }
    }

    internal static Dictionary<string, string> AssignAccessiblePlacementIds(List<TrayIconEntry> entries, List<TrayIconEntry> previous)
    {
        var titles = entries.ToLookup(entry => entry.Title.Trim(), StringComparer.OrdinalIgnoreCase);
        var priorButtons = previous.Where(entry => entry.LiveButton is { RuntimeId.Length: > 0 } && entry.PlacementId is not null)
            .ToLookup(entry => (entry.LiveButton!.Window, entry.LiveButton.RuntimeId));
        var claimed = entries.Where(entry => entry.Button is null && entry.PlacementId is not null).Select(entry => entry.PlacementId!)
            .ToHashSet(StringComparer.Ordinal);
        var promotions = new Dictionary<string, string>(StringComparer.Ordinal);
        var assigned = new HashSet<int>();

        // Keep a live element's placement when its tooltip changes or a same-name sibling appears.
        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            if (entry.LiveButton is not { RuntimeId.Length: > 0 } button)
            {
                continue;
            }

            var prior = priorButtons[(button.Window, button.RuntimeId)].Take(2).ToArray();
            if (prior.Length != 1 || prior[0].PlacementId is not { } oldId || !claimed.Add(oldId))
            {
                continue;
            }

            if (entry.RegisteredButton is not null && entry.PlacementId is { } registered)
            {
                if (oldId.StartsWith("name.", StringComparison.Ordinal) || oldId.StartsWith("session.", StringComparison.Ordinal))
                {
                    promotions[oldId] = registered;
                }

                continue;
            }

            entries[index] = entry with { PlacementId = oldId };
            assigned.Add(index);
        }

        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            if (assigned.Contains(index) || entry.Button is not { } button)
            {
                continue;
            }

            var name = TrayPlacementId.ByName(entry.Title);
            var unique = button.OriginalNameUnique && titles[entry.Title.Trim()].Count() == 1 && claimed.Add(name);
            var id = unique ? name : button.RuntimeId.Length > 0 ? $"session.{button.Window:X}.{button.RuntimeId}" : null;
            entries[index] = entry with { PlacementId = id };
        }

        return promotions;
    }

    internal void ApplyPromotions(Dictionary<string, string> promotions, TrayLayout layout)
    {
        foreach (var (oldId, registered) in promotions)
        {
            this._pendingPromotions[oldId] = registered;
        }

        foreach (var (oldId, registered) in this._pendingPromotions.ToArray())
        {
            if (layout.Choices.TryGetValue(oldId, out var choice))
            {
                try
                {
                    if (!layout.Choices.ContainsKey(registered))
                    {
                        this._store.Set(registered, choice.Title, choice.InOverflow);
                        layout.Choices[registered] = choice;
                    }

                    this._store.Set(oldId, choice.Title, null);
                    layout.Choices.Remove(oldId);
                }
                catch (Exception ex) when (IsStorageError(ex))
                {
                    if (!layout.Choices.ContainsKey(registered))
                    {
                        this._sessionChoices[registered] = choice.InOverflow;
                    }

                    continue;
                }
            }

            if (this._sessionChoices.Remove(oldId, out var temporary) && !layout.Choices.ContainsKey(registered))
            {
                this._sessionChoices[registered] = temporary;
            }

            this._pendingPromotions.Remove(oldId);
        }
    }

    private TrayLayout ReadLayout()
    {
        try
        {
            return this._store.Read();
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            return this._layout;
        }
    }

    private static bool IsStorageError(Exception ex)
    {
        return ex is IOException or UnauthorizedAccessException or System.Security.SecurityException;
    }

    private bool InOverflow(TrayIconEntry entry)
    {
        if (entry.PlacementId is not { } id)
        {
            return this._layout.DefaultOverflow;
        }

        if (this._layout.Choices.TryGetValue(id, out var saved))
        {
            return saved.InOverflow;
        }

        return this._sessionChoices.GetValueOrDefault(id, this._layout.DefaultOverflow);
    }

    private Surface RebuildItems(bool force = false)
    {
        var dock = new List<IListItem>();
        var overflow = new List<IListItem>();
        var overflowKeys = new List<string>();
        var manageDock = new List<IListItem>();
        var manageOverflow = new List<IListItem>();
        var manage = new List<IListItem>();
        foreach (var entry in this._entries)
        {
            var hidden = this.InOverflow(entry);
            var row = this.CreateItem(entry, hidden, requestedId: hidden ? string.Empty : null);
            (hidden ? overflow : dock).Add(row);
            if (hidden)
            {
                overflowKeys.Add(entry.PlacementId ?? entry.Key);
            }

            var group = hidden ? "In tray overflow" : "On dock";
            (hidden ? manageOverflow : manageDock).Add(this.PlacementRow(entry.PlacementId, entry.Title, hidden, row.Icon ?? Icons.Notification, group));
        }

        dock.Insert(
            0,
            DockPinning.ForCommand(
                new ListItem(this.Overflow)
                {
                    Title = "Tray overflow",
                    Subtitle = overflow.Count == 1 ? "1 hidden icon" : $"{overflow.Count} hidden icons",
                    Icon = Icons.TrayOverflow,
                    MoreCommands = [new CommandContextItem(this.Manage)],
                }));
        if (overflow.Count == 0)
        {
            overflow.Add(new ListItem(new NoOpCommand()) { Title = "No running icons in overflow", Section = "Tray icons" });
        }

        overflow.Insert(0, new Separator("Tray icons"));
        overflow.Add(new Separator("Actions"));
        overflow.Add(
            DockPinning.ForCommand(new ListItem(this.Manage) { Title = this.Manage.Title, Icon = this.Manage.Icon, Section = "Actions" }));
        overflow.Add(this._canShowOverflow ? this.ShowHiddenItem() : FocusTrayItem());

        if (manageDock.Count > 0)
        {
            manage.Add(new Separator("On dock"));
            manage.AddRange(manageDock);
        }

        if (manageOverflow.Count > 0)
        {
            manage.Add(new Separator("In tray overflow"));
            manage.AddRange(manageOverflow);
        }

        var liveIds = this._entries.Select(entry => entry.PlacementId).ToHashSet(StringComparer.Ordinal);
        var unavailable = this._layout.Choices.Where(pair => !liveIds.Contains(pair.Key))
            .OrderBy(pair => pair.Value.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
        if (unavailable.Length > 0)
        {
            manage.Add(new Separator("Saved choices for unavailable icons"));
        }

        foreach (var (id, choice) in unavailable)
        {
            manage.Add(this.PlacementRow(id, choice.Title, choice.InOverflow, Icons.Notification, "Saved choices for unavailable icons"));
        }

        var defaultOverflow = this._layout.DefaultOverflow;
        var changeDefault = new ResultCommand(
            defaultOverflow ? "Default to dock" : "Default to overflow", () => this.ChangeLayout(null, string.Empty, !defaultOverflow));
        manage.Add(new Separator("Actions"));
        manage.Add(
            new ListItem(changeDefault)
            {
                Title = "Default placement",
                Subtitle = defaultOverflow ? "Unconfigured icons go to tray overflow" : "Unconfigured icons appear on the dock",
                Section = "Actions",
                Icon = Icons.Settings,
            });
        manage.Add(this.BulkPlacementItem(inOverflow: false));
        manage.Add(this.BulkPlacementItem(inOverflow: true));
        manage.Add(this._canShowOverflow ? this.ShowHiddenItem() : FocusTrayItem());
        var overflowChanged = !this._overflowKeys.SequenceEqual(overflowKeys);
        this._overflowKeys = [.. overflowKeys];
        return UpdateSurface(ref this._items, [.. dock], Surface.Dock, force)
               | UpdateSurface(ref this._overflowItems, [.. overflow], Surface.Overflow, force || overflowChanged)
               | UpdateSurface(ref this._manageItems, [.. manage], Surface.Manage, force);
    }

    private static Surface UpdateSurface(ref IListItem[] items, IListItem[] updated, Surface surface, bool force)
    {
        if (!force && LiveListItems.TryUpdate(items, updated))
        {
            return Surface.None;
        }

        items = updated;
        return surface;
    }

    private void NotifyPages(Surface changed)
    {
        if (changed.HasFlag(Surface.Dock))
        {
            this.RaiseItemsChanged();
        }

        if (changed.HasFlag(Surface.Overflow))
        {
            this.Overflow.Refresh();
        }

        if (changed.HasFlag(Surface.Manage))
        {
            this.Manage.Refresh();
        }
    }

    private static string FirstLine(string value)
    {
        return value.Split(['\r', '\n'], 2)[0].Trim();
    }

    private ListItem ShowHiddenItem()
    {
        return new(
            new ResultCommand(
                "Show hidden icons", () =>
                {
                    var centers = new HashSet<Point>();
                    foreach (var entry in TrayIconCatalog.Read())
                    {
                        if (TrayIconCatalog.TryLocate(entry.Identity, out var center))
                        {
                            centers.Add(center);
                        }
                    }

                    if (TrayIconActions.ShowOverflow(centers))
                    {
                        lock (this._gate)
                        {
                            if (!this._disposed)
                            {
                                this._timer?.Change(TimeSpan.FromMilliseconds(350), TimeSpan.FromSeconds(15));
                            }
                        }

                        return CommandResult.Hide();
                    }

                    return SystemCenterToast.Create("The hidden-icons button is no longer available.");
                })) { Title = "Open Windows hidden icons", Icon = Icons.Notification, Section = "Actions" };
    }

    private ListItem CreateItem(TrayIconEntry entry, bool hidden, string? requestedId = null)
    {
        var icon = TrayIconArtwork.ImageUri(entry.Image) is { } uri ? new IconInfo(uri) : LanguageIconFactory.GetIcon(entry.Title);
        var command = new ResultCommand(
            "Open tray icon",
            () => TrayIconActions.Open(entry)
                ? CommandResult.Hide()
                : SystemCenterToast.Create("Windows could not activate this tray icon."))
        {
            Id = requestedId
                 ?? (entry.PlacementId is { } placement && TrayPlacementId.IsRegistered(placement)
                     ? CommandIds.TrayItemPrefix + placement
                     : string.Empty),
            Icon = icon,
        };
        var menu = new ResultCommand(
            "Open icon menu",
            () => TrayIconActions.Open(entry, contextMenu: true)
                ? CommandResult.Hide()
                : SystemCenterToast.Create("Windows could not open this icon's menu.")) { Icon = Icons.Menu };
        var actions = new List<IContextItem>
        {
            new CommandContextItem(menu)
            {
                Title = "Open tray icon menu",
                RequestedShortcut = KeyChordHelpers.FromModifiers(ctrl: true, shift: true, vkey: Windows.System.VirtualKey.O)
            },
        };
        if (entry.PlacementId is { } id)
        {
            var title = (hidden ? "Show on dock" : "Move to tray overflow") + (TrayPlacementId.IsPersistent(id) ? "" : " for this session");
            actions.Add(new CommandContextItem(this.MoveCommand(id, entry.Title, hidden)) { Title = title });
        }

        actions.Add(new CommandContextItem(this.Manage));
        return new ListItem(command)
        {
            Title = entry.Title, Icon = icon, Section = hidden ? "Tray icons" : string.Empty, MoreCommands = [.. actions],
        };
    }

    private ListItem PlacementRow(string? id, string title, bool hidden, IIconInfo icon, string section)
    {
        if (id is null)
        {
            return new ListItem(new NoOpCommand())
            {
                Title = title, Subtitle = "Windows did not identify this icon separately", Icon = icon, Section = section
            };
        }

        var session = !TrayPlacementId.IsPersistent(id);
        var temporary = this._sessionChoices.ContainsKey(id) && !this._layout.Choices.ContainsKey(id);
        var hasChoice = temporary || this._layout.Choices.ContainsKey(id);
        var row = new ListItem(this.MoveCommand(id, title, hidden))
        {
            Title = title,
            Icon = icon,
            Section = section,
            Subtitle = (hidden ? "In tray overflow" : "On dock")
                       + (hasChoice ? "" : " (default)")
                       + (session || temporary ? " - this session only" :
                           id.StartsWith("name.", StringComparison.Ordinal) ? " - matched by name" : ""),
        };
        if (hasChoice)
        {
            row.MoreCommands =
            [
                new CommandContextItem(
                    new ResultCommand("Reset placement", () => this.ChangeLayout(id, title, null)) { Icon = Icons.Refresh })
                {
                    Title = "Use default placement"
                }
            ];
        }

        return row;
    }

    private ResultCommand MoveCommand(string id, string title, bool hidden)
    {
        return new(hidden ? "Show on dock" : "Move to overflow", () => this.ChangeLayout(id, title, !hidden))
        {
            Icon = hidden ? Icons.Notification : Icons.TrayOverflow
        };
    }

    private ListItem BulkPlacementItem(bool inOverflow)
    {
        var title = inOverflow ? "Hide all in overflow" : "Show all on dock";
        var icon = inOverflow ? Icons.TrayOverflow : Icons.Notification;
        return new ListItem(new ResultCommand(title, () => this.ChangeLayout(null, string.Empty, inOverflow, resetChoices: true)))
        {
            Title = title, Subtitle = "Clear individual placements and set the default", Section = "Actions", Icon = icon,
        };
    }

    private CommandResult ChangeLayout(string? id, string title, bool? inOverflow, bool resetChoices = false)
    {
        Surface changed;
        lock (this._gate)
        {
            if (this._disposed)
            {
                return CommandResult.KeepOpen();
            }

            var previousLayout = this._layout;
            var sessionChoicesChanged = false;
            try
            {
                if (id is null || TrayPlacementId.IsPersistent(id))
                {
                    if (id is null)
                    {
                        this._store.SetDefault(inOverflow!.Value, resetChoices);
                        if (resetChoices)
                        {
                            sessionChoicesChanged = this._sessionChoices.Count != 0;
                            this._sessionChoices.Clear();
                            this._pendingPromotions.Clear();
                        }
                    }
                    else
                    {
                        foreach (var (source, target) in this._pendingPromotions.ToArray())
                        {
                            if (target != id || !TrayPlacementId.IsPersistent(source))
                            {
                                continue;
                            }

                            this._store.Set(source, title, null);
                            this._pendingPromotions.Remove(source);
                        }

                        this._store.Set(id, title, inOverflow);
                        sessionChoicesChanged = this._sessionChoices.Remove(id);
                    }

                    this._layout = this._store.Read();
                }
                else if (inOverflow is bool hidden)
                {
                    sessionChoicesChanged = !this._sessionChoices.TryGetValue(id, out var previous) || previous != hidden;
                    this._sessionChoices[id] = hidden;
                }
                else
                {
                    sessionChoicesChanged = this._sessionChoices.Remove(id);
                }
            }
            catch (Exception ex) when (IsStorageError(ex))
            {
                return SystemCenterToast.Create("Windows could not save the tray layout.");
            }

            if (!sessionChoicesChanged && previousLayout.SameAs(this._layout))
            {
                return CommandResult.KeepOpen();
            }

            changed = this.RebuildItems();
        }

        this.NotifyPages(changed);
        return CommandResult.KeepOpen();
    }

    private static ListItem FocusTrayItem()
    {
        return new(
            new ResultCommand(
                "Focus tray",
                () => NativeMethods.SendChord(NativeMethods.VirtualKeyLeftWindows, 0x42)
                    ? CommandResult.Hide()
                    : SystemCenterToast.Create("Windows could not focus the notification area.")))
        {
            Title = "Focus Windows notification area", Section = "Actions", Icon = Icons.Notification,
        };
    }

    [Flags]
    private enum Surface { None = 0, Dock = 1, Overflow = 2, Manage = 4 }
}
