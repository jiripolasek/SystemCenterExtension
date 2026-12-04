// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using Windows.System;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.RestartManager;

namespace JPSoftworks.SystemCenterExtension;

internal static partial class SystemMaintenance
{
    private const uint ProcessSetQuota = 0x0100;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint TokenQuery = 0x0008;
    private const int TokenElevation = 20;
    private static readonly Lock ExplorerRestartGate = new();

    internal static string RestartExplorer()
    {
        if (!ExplorerRestartGate.TryEnter())
        {
            return "A Windows Explorer restart is already in progress.";
        }

        try
        {
            return RestartExplorerCore();
        }
        finally
        {
            ExplorerRestartGate.Exit();
        }
    }

    private static string RestartExplorerCore()
    {
        var explorer = Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        var shell = ShellAutomation.GetShellWindow();
        var restartRequested = false;
        if (shell != 0)
        {
            var pid = GetShellProcessId(shell);
            using var process = OpenProcess(ProcessQueryLimitedInformation, false, pid);
            if (process.IsInvalid || !PInvoke.GetProcessTimes(process, out var created, out _, out _, out _))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            if (!string.Equals(explorer, ProcessImage.GetPath(pid), StringComparison.OrdinalIgnoreCase))
            {
                return "Windows Explorer is no longer the active desktop shell.";
            }

            try
            {
                restartRequested = RestartShellProcess(shell, new RM_UNIQUE_PROCESS { dwProcessId = pid, ProcessStartTime = created });
            }
            catch (Win32Exception ex) when (ShellAutomation.GetShellWindow() == 0)
            {
                ExtensionErrors.Log("Restart Windows Explorer", ex);
            }

            if (ShellAutomation.GetShellWindow() == shell && GetShellProcessId(shell) == pid)
            {
                return "Windows Explorer did not exit.";
            }
        }

        static bool ShellIsRunning()
        {
            return ShellAutomation.GetShellWindow() != 0;
        }

        var running = EnsureShellRunning(
            restartRequested, ShellIsRunning, () => SpinWait.SpinUntil(ShellIsRunning, 5000),
            () => StartProcess(explorer, string.Empty).Dispose());
        return running
            ? "The Windows Explorer desktop shell is running."
            : "Windows Explorer was started, but the desktop shell did not reappear in time.";
    }

    private static unsafe bool RestartShellProcess(nint shell, RM_UNIQUE_PROCESS process)
    {
        Span<char> key = stackalloc char[(int)PInvoke.CCH_RM_SESSION_KEY + 1];
        CheckRestartManagerResult(PInvoke.RmStartSession(out var session, key));
        try
        {
            CheckRestartManagerResult(PInvoke.RmRegisterResources(session, [], [process], []));
            if (ShellAutomation.GetShellWindow() != shell || GetShellProcessId(shell) != process.dwProcessId)
            {
                return false;
            }

            var flags = RM_SHUTDOWN_TYPE.RmForceShutdown | RM_SHUTDOWN_TYPE.RmShutdownOnlyRegistered;
            var stopped = PInvoke.RmShutdown(session, (uint)flags, null);
            if (ShellAutomation.GetShellWindow() != 0)
            {
                CheckRestartManagerResult(stopped);
                return false;
            }

            CheckRestartManagerResult(PInvoke.RmRestart(session, null));
            return true;
        }
        finally
        {
            _ = PInvoke.RmEndSession(session);
        }
    }

    private static void CheckRestartManagerResult(WIN32_ERROR result)
    {
        if (result != WIN32_ERROR.ERROR_SUCCESS)
        {
            throw new Win32Exception((int)result);
        }
    }

    private static bool EnsureShellRunning(bool restartRequested, Func<bool> isRunning, Func<bool> waitForShell, Action startShell)
    {
        if ((restartRequested && waitForShell()) || isRunning())
        {
            return true;
        }

        startShell();
        return waitForShell();
    }

    internal static string FlushDnsCache()
    {
        using var process = StartProcess(Path.Join(Environment.SystemDirectory, "ipconfig.exe"), "/flushdns");
        if (!process.WaitForExit(10000))
        {
            return "Windows did not finish flushing the DNS cache in time.";
        }

        return process.ExitCode == 0 ? "DNS cache flushed." : $"Windows could not flush the DNS cache (exit code {process.ExitCode}).";
    }

    internal static string RebuildShellCaches()
    {
        // SHCNE_ASSOCCHANGED with SHCNF_IDLIST invalidates both Shell caches.
        NotifyShell(0x08000000, 0, 0, 0);
        return "Windows was asked to refresh its icon and thumbnail caches.";
    }

    internal static string TrimWorkingSets()
    {
        using var currentProcess = Process.GetCurrentProcess();
        using var identity = WindowsIdentity.GetCurrent();
        var session = currentProcess.SessionId;
        if (identity.User is not { } user)
        {
            return "Windows could not identify your user account.";
        }

        var trimmed = 0;
        var processes = Process.GetProcesses();
        try
        {
            foreach (var process in processes)
            {
                try
                {
                    if (process.Id != currentProcess.Id && process.SessionId == session && TryTrimWorkingSet(process.Id, user))
                    {
                        trimmed++;
                    }
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or UnauthorizedAccessException)
                {
                    // A process can exit or become inaccessible after enumeration.
                }
            }
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }

        return trimmed == 0
            ? "No app working sets were trimmed."
            : $"Trimmed working sets for {trimmed} {(trimmed == 1 ? "app" : "apps")}.";
    }

    internal static string ResetGraphics()
    {
        // Let Command Palette close and the invoking input finish.
        Thread.Sleep(500);
        return NativeMethods.SendChord(
            (ushort)VirtualKey.LeftWindows, (ushort)VirtualKey.Control, (ushort)VirtualKey.Shift, (ushort)VirtualKey.B)
            ? "Windows graphics recovery shortcut sent."
            : "Windows did not accept the graphics recovery shortcut. Press Win+Ctrl+Shift+B to send it manually.";
    }

    private static bool TryTrimWorkingSet(int pid, SecurityIdentifier user)
    {
        using var process = OpenProcess(ProcessQueryLimitedInformation | ProcessSetQuota, false, (uint)pid);
        if (process.IsInvalid || !OpenProcessToken(process, TokenQuery, out var token))
        {
            return false;
        }

        using (token)
        {
            if (!GetTokenInformation(token, TokenElevation, out var elevated, sizeof(uint), out _) || elevated != 0)
            {
                return false;
            }

            using var identity = new WindowsIdentity(token.DangerousGetHandle());
            return identity.User is { } owner && owner.Equals(user) && EmptyWorkingSet(process);
        }
    }

    private static unsafe uint GetShellProcessId(nint window)
    {
        uint pid;
        return NativeMethods.GetWindowThreadProcessId(window, (nint)(&pid)) != 0
            ? pid
            : throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    private static Process StartProcess(string file, string arguments)
    {
        return Process.Start(new ProcessStartInfo(file, arguments) { CreateNoWindow = true, UseShellExecute = false })
               ?? throw new InvalidOperationException("Windows did not start the process.");
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);

    [LibraryImport("advapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);

    [LibraryImport("advapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetTokenInformation(
        SafeAccessTokenHandle token,
        int informationClass,
        out uint value,
        uint size,
        out uint returnedLength);

    [LibraryImport("kernel32.dll", EntryPoint = "K32EmptyWorkingSet")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EmptyWorkingSet(SafeProcessHandle process);

    [LibraryImport("shell32.dll", EntryPoint = "SHChangeNotify")]
    private static partial void NotifyShell(int eventId, uint flags, nint firstItem, nint secondItem);
}
