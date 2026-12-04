// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Diagnostics;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Networking.ActiveDirectory;
using Windows.Win32.System.RemoteDesktop;
using Windows.Win32.UI.WindowsAndMessaging;

namespace JPSoftworks.SystemCenterExtension;

internal sealed record SignedInSession(uint Id, string? Domain, string Name, bool Current, bool Disconnected)
{
    internal bool IsLocal => string.Equals(this.Domain, Environment.MachineName, StringComparison.OrdinalIgnoreCase) || this.Domain == ".";

    internal string Title => this.IsLocal || string.IsNullOrEmpty(this.Domain) ? this.Name : $"{this.Domain}\\{this.Name}";
}

internal sealed record SystemSessions(string? SwitchUnavailable, SignedInSession[]? Sessions, LocalUser[]? LocalUsers)
{
    private static readonly uint? CurrentId = GetCurrentId();

    internal static bool OnLocalConsole => CurrentId is uint id && PInvoke.WTSGetActiveConsoleSessionId() == id;

    internal SignedInSession? CurrentSession { get; } = Sessions?.FirstOrDefault(x => x.Current);

    internal bool AllowNamedSwitch { get; init; } = true;

    internal bool AllowSessionSwitch { get; init; } = true;

    internal bool AllowLocalTile { get; init; } = true;

    private static uint? GetCurrentId()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            return (uint)process.SessionId;
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            ExtensionErrors.Log("Identify current session", ex);
            return null;
        }
    }

    internal static string? GetLockRestriction()
    {
        try
        {
            return Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Policies\System", "DisableLockWorkstation", null) is 1
                ? "Locking this session is disabled by Windows policy."
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return "Windows could not check whether locking is available.";
        }
    }

    internal static string? GetSwitchRestriction()
    {
        try
        {
            if (!OnLocalConsole)
            {
                return "Choose another user from the sign-in screen on the local PC.";
            }

            if (Registry.GetValue(
                    @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "HideFastUserSwitching", null) is 1)
            {
                return "Switching users is disabled by Windows policy.";
            }

            if (PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_REMOTECONTROL) != 0
                || !PInvoke.IsOS(Windows.Win32.UI.Shell.OS.OS_FASTUSERSWITCHING))
            {
                return "Fast user switching is unavailable in this Windows session.";
            }

            return GetLockRestriction();
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            return "Windows could not check whether switching users is available.";
        }
    }

    internal static SystemSessions Read()
    {
        DSROLE_MACHINE_ROLE? role = null;
        LocalUser[]? accounts = null;
        try
        {
            role = LocalUserAccounts.ReadMachineRole();
            accounts = LocalUserAccounts.Read(role);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
        }

        SignedInSession[]? sessions = null;
        try
        {
            sessions = ReadSessions();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
        }

        var state = new SystemSessions(GetSwitchRestriction(), sessions, accounts);
        try
        {
            var showNames = Registry.GetValue(
                @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "DontDisplayLastUserName", null) is not 1;
            var standalone = role is DSROLE_MACHINE_ROLE.DsRole_RoleStandaloneWorkstation
                or DSROLE_MACHINE_ROLE.DsRole_RoleStandaloneServer;
            var showConnected = standalone
                                || Registry.GetValue(
                                    @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\System", "DontEnumerateConnectedUsers",
                                    null) is not 1;
            return state with
            {
                AllowNamedSwitch = showNames,
                AllowSessionSwitch = showConnected,
                AllowLocalTile = LocalUserAccounts.CanSelectSignedOutUser(role)
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return state with { AllowNamedSwitch = false, AllowLocalTile = false };
        }
    }

    private static unsafe SignedInSession[]? ReadSessions()
    {
        uint level = 1;
        WTS_SESSION_INFO_1W* sessions = null;
        uint count = 0;
        if (!PInvoke.WTSEnumerateSessionsEx(default, &level, 0, &sessions, &count))
        {
            return null;
        }

        try
        {
            var users = new List<SignedInSession>();
            for (var index = 0; index < count; index++)
            {
                var session = sessions[index];
                if (session.SessionId == 0 || session.pUserName.Value == null)
                {
                    continue;
                }

                var user = session.pUserName.ToString();
                if (string.IsNullOrWhiteSpace(user))
                {
                    continue;
                }

                var domain = session.pDomainName.Value == null ? null : session.pDomainName.ToString();
                users.Add(
                    new(
                        session.SessionId, domain, user, session.SessionId == CurrentId,
                        session.State == WTS_CONNECTSTATE_CLASS.WTSDisconnected));
            }

            return users.OrderByDescending(x => x.Current).ThenBy(x => x.Title, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Id)
                .ToArray();
        }
        finally
        {
            if (sessions != null)
            {
                _ = PInvoke.WTSFreeMemoryEx(WTS_TYPE_CLASS.WTSTypeSessionInfoLevel1, sessions, count);
            }
        }
    }

    internal bool SameAs(SystemSessions other)
    {
        return this.SwitchUnavailable == other.SwitchUnavailable
               && this.AllowNamedSwitch == other.AllowNamedSwitch
               && this.AllowSessionSwitch == other.AllowSessionSwitch
               && this.AllowLocalTile == other.AllowLocalTile
               && EqualLists(this.Sessions, other.Sessions)
               && EqualLists(this.LocalUsers, other.LocalUsers);
    }

    private static bool EqualLists<T>(T[]? left, T[]? right)
    {
        return left is null ? right is null : right is not null && left.SequenceEqual(right);
    }
}
