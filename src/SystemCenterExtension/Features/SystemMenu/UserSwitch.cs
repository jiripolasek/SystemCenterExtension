// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;

namespace JPSoftworks.SystemCenterExtension;

internal static partial class UserSwitch
{
    private const string HintKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\LogonUI\UserSwitch";
    private const string Stale = "This account or session changed. Choose it again from the refreshed list.";
    private const string ChooseManually = "Windows could not select this account. Use Choose a user at sign-in.";
    private const string CleanupFailure = "Windows could not clear the previous account selection. Open Switch user from Start.";
    private static readonly object SwitchGate = new();

    private static PendingHint? _pending;

    internal static bool CanOffer(SystemSessions state, LocalUser? local, SignedInSession? session)
    {
        if (!state.AllowNamedSwitch || state.SwitchUnavailable is not null || state.CurrentSession is not { } current)
        {
            return false;
        }

        if (local is not null && (current.IsLocal || string.IsNullOrWhiteSpace(current.Domain)) && Same(local.Name, current.Name))
        {
            return false;
        }

        if (session is null)
        {
            return local is not null && state.AllowLocalTile;
        }

        return state.AllowSessionSwitch
               && !session.Current
               && session.Disconnected
               && !string.IsNullOrWhiteSpace(session.Domain)
               && (!session.IsLocal || local is not null)
               && !(Same(session.Name, current.Name)
                    && (string.IsNullOrWhiteSpace(current.Domain) || Same(session.Domain, current.Domain)));
    }

    internal static string? TargetUnavailable(SystemSessions state, LocalUser? local, SignedInSession? session)
    {
        if (state.SwitchUnavailable is { } restriction)
        {
            return restriction;
        }

        if (!CanOffer(state, local, session))
        {
            return ChooseManually;
        }

        if (local is not null && state.LocalUsers?.Any(x => x.Rid == local.Rid && Same(x.Name, local.Name)) != true)
        {
            return Stale;
        }

        if (session is not null)
        {
            if (session.IsLocal != (local is not null) || (local is not null && !Same(session.Name, local.Name)))
            {
                return Stale;
            }

            return state.Sessions!.Any(x =>
                x.Id == session.Id && !x.Current && x.Disconnected && Same(x.Domain, session.Domain) && Same(x.Name, session.Name))
                ? null
                : Stale;
        }

        return state.Sessions!.Any(x => x.IsLocal && Same(x.Name, local!.Name)) ? Stale : null;
    }

    private static bool Same(string? left, string? right)
    {
        return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }

    internal static string? Run(LocalUser? local, SignedInSession? session)
    {
        lock (SwitchGate)
        {
            try
            {
                var state = SystemSessions.Read();
                if (TargetUnavailable(state, local, session) is { } reason)
                {
                    return reason;
                }

                if (RestorePendingHint() is { } cleanupError)
                {
                    return cleanupError;
                }

                if (session is not null)
                {
                    try
                    {
                        if (WinStationConnectAndLockDesktop(0, session.Id))
                        {
                            return null;
                        }

                        var error = Marshal.GetLastPInvokeError();
                        if (error != 0)
                        {
                            ExtensionErrors.Log("Open session lock screen", new Win32Exception(error));
                        }

                        return ChooseManually;
                    }
                    catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
                    {
                        ExtensionErrors.Log("Find session lock screen API", ex);
                        return "Named session switching is unavailable on this version of Windows. Use Choose a user at sign-in.";
                    }
                }

                var account = new NTAccount(Environment.MachineName, local!.Name);
                var identity = (SecurityIdentifier)account.Translate(typeof(SecurityIdentifier));
                using var caller = WindowsIdentity.GetCurrent();
                if (identity == caller.User)
                {
                    return Stale;
                }

                var sid = identity.Value;
                if (!sid.EndsWith("-" + local.Rid.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal))
                {
                    return Stale;
                }

                using var key = OpenHintKey();
                if (key is null)
                {
                    return ChooseManually;
                }

                return WithSignInHint(key, sid, SystemMenuActions.DisconnectCurrent, out _pending);
            }
            catch (IdentityNotMappedException)
            {
                return Stale;
            }
            catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
            {
                ExtensionErrors.Log("Select sign-in account", ex);
                return ChooseManually;
            }
        }
    }

    private static RegistryKey? OpenHintKey()
    {
        return Registry.LocalMachine.OpenSubKey(
            HintKey, RegistryKeyPermissionCheck.ReadWriteSubTree, RegistryRights.QueryValues | RegistryRights.SetValue);
    }

    internal static string? OpenChooser()
    {
        lock (SwitchGate)
        {
            return SystemSessions.GetSwitchRestriction() ?? RestorePendingHint() ?? SystemMenuActions.DisconnectCurrent();
        }
    }

    internal static string? RestorePendingHint()
    {
        lock (SwitchGate)
        {
            try
            {
                if (_pending is null || !SystemSessions.OnLocalConsole)
                {
                    return null;
                }

                using var key = OpenHintKey();
                if (key is not null)
                {
                    _pending.RestoreIfOwned(key);
                }

                _pending = null;
                return null;
            }
            catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
            {
                ExtensionErrors.Log("Restore sign-in selection", ex);
                return CleanupFailure;
            }
        }
    }

    private static string? WithSignInHint(RegistryKey key, string sid, Func<string?> disconnect, out PendingHint? pending)
    {
        pending = null;
        var oldSid = key.GetValue("UserSID", null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        var oldEnabled = key.GetValue("Enabled");
        if ((oldSid is not null && key.GetValueKind("UserSID") != RegistryValueKind.String)
            || (oldEnabled is not null && key.GetValueKind("Enabled") != RegistryValueKind.DWord))
        {
            return ChooseManually;
        }

        var hint = new PendingHint(sid, oldSid, oldEnabled);
        key.SetValue("UserSID", sid, RegistryValueKind.String);
        pending = hint;
        string? error;
        try
        {
            key.SetValue("Enabled", 1, RegistryValueKind.DWord);
            hint.EnabledWritten = true;
            error = disconnect();
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            ExtensionErrors.Log("Request Windows sign-in", ex);
            error = ChooseManually;
        }

        // Leave an accepted hint for Windows until the original session returns.
        if (error is null)
        {
            return null;
        }

        try
        {
            hint.RestoreIfOwned(key);
            pending = null;
            return error;
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            ExtensionErrors.Log("Roll back sign-in selection", ex);
            return CleanupFailure;
        }
    }

    private static void Restore(RegistryKey key, string name, object? previous, RegistryValueKind kind)
    {
        if (previous is null)
        {
            key.DeleteValue(name, false);
        }
        else
        {
            key.SetValue(name, previous, kind);
        }
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("winsta.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool WinStationConnectAndLockDesktop(nint server, uint sessionId);

    private sealed class PendingHint(string sid, object? previousSid, object? previousEnabled)
    {
        internal bool EnabledWritten { get; set; }

        internal void RestoreIfOwned(RegistryKey key)
        {
            if (!Equals(key.GetValue("UserSID", null, RegistryValueOptions.DoNotExpandEnvironmentNames), sid))
            {
                return;
            }

            if (this.EnabledWritten)
            {
                if (key.GetValue("Enabled") is not 1)
                {
                    return;
                }

                Restore(key, "Enabled", previousEnabled, RegistryValueKind.DWord);
                this.EnabledWritten = false;
            }

            if (Equals(key.GetValue("Enabled"), previousEnabled) && Equals(key.GetValue("UserSID"), sid))
            {
                Restore(key, "UserSID", previousSid, RegistryValueKind.String);
            }
        }
    }
}
