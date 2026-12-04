// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class SwitchUserPage : LiveSystemMenuPage<SystemSessions>
{
    private readonly Func<CommandResult> _openSignIn;
    private readonly Func<LocalUser?, SignedInSession?, string?> _switchTo;

    protected override SystemSessions UnavailableSnapshot => new("Windows could not check this session.", null, null);

    internal SwitchUserPage(
        SystemCenterService service,
        Func<CommandResult> openSignIn,
        Func<LocalUser?, SignedInSession?, string?> switchTo)
        : base(service)
    {
        this._openSignIn = openSignIn;
        this._switchTo = switchTo;
        this.Id = CommandIds.Pages.SwitchUser;
        this.Title = "Switch user";
        this.Name = "Choose user";
        this.Icon = Icons.Users;
        this.PlaceholderText = "Search users";
    }

    public override IListItem[] GetItems()
    {
        return this.BuildItems(this.Snapshot);
    }

    internal IListItem[] BuildItems(SystemSessions? state)
    {
        var localUsers = state?.LocalUsers?.ToDictionary(user => user.Name, StringComparer.OrdinalIgnoreCase);
        var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<IListItem>
        {
            this.ChooseUserItem(state is null ? SystemSessions.GetSwitchRestriction() : state.SwitchUnavailable),
            SeparatorItem("Signed-in users")
        };

        if (state?.Sessions is not { Length: > 0 } sessions)
        {
            var title = state is null ? "Reading signed-in users..." :
                state.Sessions is null ? "Windows could not list signed-in users" : "No visible signed-in users";
            items.Add(StatusItem(title, string.Empty, "Signed-in users", Icons.Users));
        }
        else
        {
            foreach (var session in sessions)
            {
                var status = session.Current ? "Your current session" : session.Disconnected ? "Disconnected session" : "Signed in";
                var local = session.IsLocal ? localUsers?.GetValueOrDefault(session.Name) : null;
                var row = this.UserItem(
                    local?.Name ?? session.Title, local?.FullName is { } fullName ? $"{status} - {fullName}" : status, "Signed-in users",
                    state!, local, session);
                if (session.IsLocal)
                {
                    listed.Add(session.Name);
                    row.Tags = [TagItem("Local account")];
                }

                items.Add(row);
            }
        }

        items.Add(SeparatorItem("Local users"));
        if (state?.LocalUsers is not { } accounts)
        {
            items.Add(
                StatusItem(
                    state is null ? "Reading local users..." : "Windows could not list local users", string.Empty, "Local users",
                    Icons.Users));
        }
        else
        {
            var unlisted = accounts.Where(account => !listed.Contains(account.Name)).ToArray();
            foreach (var account in unlisted)
            {
                items.Add(this.UserItem(account.Name, account.FullName ?? "Local account", "Local users", state!, account, null));
            }

            if (unlisted.Length == 0)
            {
                items.Add(
                    StatusItem(
                        accounts.Length == 0 ? "No local users to show" : "All local users are listed above", string.Empty, "Local users",
                        Icons.Users));
            }
        }

        return [.. items];
    }

    private ListItem UserItem(
        string title,
        string subtitle,
        string section,
        SystemSessions state,
        LocalUser? local,
        SignedInSession? session)
    {
        if (!UserSwitch.CanOffer(state, local, session))
        {
            return StatusItem(title, subtitle, section, Icons.User);
        }

        return ActionItem(
            title, subtitle, section, "Go to sign-in",
            () => this._switchTo(local, session) is { } error ? KeepOpenToast(error) : CommandResult.Hide(), Icons.User);
    }

    internal ListItem ChooseUserItem(string? restriction)
    {
        const string title = "Choose a user at sign-in";
        if (restriction is not null)
        {
            return new ListItem(new NoOpCommand { Id = CommandIds.SystemMenu.ChooseUser })
            {
                Title = title, Subtitle = restriction, Icon = Icons.Users,
            };
        }

        return ActionItem(
            title, "Your apps stay open", "Session", "Go to sign-in",
            () => SystemSessions.GetSwitchRestriction() is { } reason ? KeepOpenToast(reason) : this._openSignIn(), Icons.Users,
            CommandIds.SystemMenu.ChooseUser);
    }

    protected override SystemSessions ReadSnapshot()
    {
        return SystemSessions.Read();
    }

    protected override bool IsSame(SystemSessions current, SystemSessions previous)
    {
        return current.SameAs(previous);
    }
}
