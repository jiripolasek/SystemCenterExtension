// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.System.Power;
using Windows.Win32.System.Shutdown;

namespace JPSoftworks.SystemCenterExtension;

internal enum SystemAction { Sleep, Hibernate, ShutDown, Restart, Lock, SwitchUser, SignOut }

internal static partial class SystemMenuActions
{
    private static readonly object PowerGate = new();

    internal static (bool Sleep, bool Hibernate)? GetSleepSupport()
    {
        if (!PInvoke.GetPwrCapabilities(out var caps))
        {
            return null;
        }

        return SupportedSleepStates(caps);
    }

    internal static (bool Sleep, bool Hibernate) SupportedSleepStates(SYSTEM_POWER_CAPABILITIES caps)
    {
        const byte fullHibernationFile = 2;
        return (caps.AoAc || caps.SystemS1 || caps.SystemS2 || caps.SystemS3,
            caps.SystemS4 && caps.HiberFilePresent && caps.HiberFileType == fullHibernationFile);
    }

    internal static string? Run(SystemAction action)
    {
        try
        {
            if (action == SystemAction.Lock)
            {
                return SystemSessions.GetLockRestriction() ?? Result(PInvoke.LockWorkStation());
            }

            if (action == SystemAction.SwitchUser)
            {
                return UserSwitch.OpenChooser();
            }

            if (action == SystemAction.SignOut)
            {
                return Result(PInvoke.ExitWindowsEx(EXIT_WINDOWS_FLAGS.EWX_LOGOFF, 0));
            }

            if (action is SystemAction.Sleep or SystemAction.Hibernate)
            {
                var support = GetSleepSupport();
                if (support is null || !(action == SystemAction.Sleep ? support.Value.Sleep : support.Value.Hibernate))
                {
                    return "This sleep state is currently unavailable.";
                }
            }

            lock (PowerGate)
            {
                using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query | TokenAccessLevels.AdjustPrivileges);
                if (!LookupPrivilegeValueW(null, "SeShutdownPrivilege", out var luid))
                {
                    return LastError();
                }

                var enabled = new TokenPrivilege { Count = 1, Luid = luid, Attributes = 2 };
                if (!AdjustTokenPrivileges(
                        identity.AccessToken, false, in enabled, (uint)Marshal.SizeOf<TokenPrivilege>(), out var previous, out _)
                    || Marshal.GetLastPInvokeError() != 0)
                {
                    return LastError();
                }

                try
                {
                    return action switch
                    {
                        SystemAction.Sleep or SystemAction.Hibernate => Result(
                            PInvoke.SetSuspendState(action == SystemAction.Hibernate, false, false)),
                        SystemAction.ShutDown => Result(
                            PInvoke.ExitWindowsEx(EXIT_WINDOWS_FLAGS.EWX_POWEROFF, SHUTDOWN_REASON.SHTDN_REASON_FLAG_PLANNED)),
                        SystemAction.Restart => Result(
                            PInvoke.ExitWindowsEx(EXIT_WINDOWS_FLAGS.EWX_REBOOT, SHUTDOWN_REASON.SHTDN_REASON_FLAG_PLANNED)),
                        _ => "Unknown system action.",
                    };
                }
                finally
                {
                    if (previous.Count != 0)
                    {
                        _ = RestoreTokenPrivileges(identity.AccessToken, false, in previous, 0, 0, 0);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or Win32Exception)
        {
            return ex.Message;
        }
    }

    internal static string? DisconnectCurrent()
    {
        return Result(PInvoke.WTSDisconnectSession(default, uint.MaxValue, false));
    }

    private static string? Result(bool accepted)
    {
        return accepted ? null : LastError();
    }

    private static string LastError()
    {
        var error = Marshal.GetLastPInvokeError();
        return error == 0 ? "Windows declined the requested action." : new Win32Exception(error).Message;
    }

    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool LookupPrivilegeValueW(string? system, string name, out Luid luid);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AdjustTokenPrivileges(
        SafeAccessTokenHandle token,
        [MarshalAs(UnmanagedType.Bool)] bool disableAll,
        in TokenPrivilege state,
        uint length,
        out TokenPrivilege previous,
        out uint returnedLength);

    [LibraryImport("advapi32.dll", EntryPoint = "AdjustTokenPrivileges", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RestoreTokenPrivileges(
        SafeAccessTokenHandle token,
        [MarshalAs(UnmanagedType.Bool)] bool disableAll,
        in TokenPrivilege state,
        uint length,
        nint previous,
        nint returnedLength);

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        internal uint Low;
        internal int High;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TokenPrivilege
    {
        internal uint Count;
        internal Luid Luid;
        internal uint Attributes;
    }
}
