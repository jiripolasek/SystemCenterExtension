// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace JPSoftworks.SystemCenterExtension;

internal sealed record ForegroundApp(nint Window, uint Pid, string Path, string? AppId)
{
    internal bool IsPalette => string.Equals(
        System.IO.Path.GetFileName(this.Path), "Microsoft.CmdPal.UI.exe", StringComparison.OrdinalIgnoreCase);

    internal string Name => ProcessImage.GetDisplayName(this.Path, this.AppId) ?? System.IO.Path.GetFileNameWithoutExtension(this.Path);

    internal bool OwnsSession(uint pid, string? path, string? appId)
    {
        if (pid == this.Pid)
        {
            return true;
        }

        if (this.AppId is not null && appId is not null)
        {
            return string.Equals(this.AppId, appId, StringComparison.OrdinalIgnoreCase);
        }

        return string.Equals(this.Path, path, StringComparison.OrdinalIgnoreCase) && !ProcessImage.IsSharedHost(this.Path);
    }
}

internal sealed partial class ForegroundAppTracker : IDisposable
{
    internal event Action<string>? PaletteTargetChanged;

    private const uint ForegroundEvent = 3;
    private readonly WinEventProc _callback;
    private ForegroundApp? _lastExternal;
    private ForegroundApp? _paletteTarget;
    private nint _hook;
    private volatile bool _disposed;

    internal ForegroundAppTracker()
    {
        this._callback = (_, _, window, _, _, _, _) => ExtensionErrors.RunCallback("Track foreground app", () => this.Observe(window));
    }

    public void Dispose()
    {
        this._disposed = true;
        SystemEvents.InvokeOnEventsThread(
            (Action)(() =>
            {
                if (this._hook != 0)
                {
                    _ = UnhookWinEvent(this._hook);
                }

                this._hook = 0;
            }));
    }

    internal void Start()
    {
        SystemEvents.InvokeOnEventsThread(
            (Action)(() =>
            {
                if (this._disposed)
                {
                    return;
                }

                // Out-of-context foreground events are delivered on the installing thread's message loop.
                this._hook = SetWinEventHook(ForegroundEvent, ForegroundEvent, 0, this._callback, 0, 0, 0);
                if (this._hook != 0)
                {
                    this.Observe(NativeMethods.GetForegroundWindow());
                }
            }));
    }

    private void Observe(nint window)
    {
        if (this._disposed || window == 0)
        {
            return;
        }

        this.RecordFocus(ReadWindow(window));
    }

    private void RecordFocus(ForegroundApp? app)
    {
        if (app?.IsPalette == true)
        {
            Volatile.Write(ref this._paletteTarget, this._lastExternal);
            this.PaletteTargetChanged?.Invoke(this._lastExternal?.Name ?? string.Empty);
            return;
        }

        Volatile.Write(ref this._lastExternal, app);
        if (app != Volatile.Read(ref this._paletteTarget))
        {
            Volatile.Write(ref this._paletteTarget, null);
        }
    }

    internal ForegroundApp? Target()
    {
        var target = Volatile.Read(ref this._paletteTarget);
        return target is not null && IsAvailable(target) ? target : null;
    }

    internal nint GetInputWindow()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == 0 || foreground == Volatile.Read(ref this._lastExternal)?.Window)
        {
            return foreground;
        }

        return ReadWindow(foreground)?.IsPalette == true ? this.Target()?.Window ?? 0 : foreground;
    }

    internal static bool IsAvailable(ForegroundApp app)
    {
        return app == ReadWindow(app.Window);
    }

    private static ForegroundApp? ReadWindow(nint window)
    {
        if (window == 0)
        {
            return null;
        }

        var app = ReadOwner(window);
        if (app is null)
        {
            return null;
        }

        if (string.Equals(Path.GetFileName(app.Path), "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
        {
            var child = FindWindowExW(window, 0, "Windows.UI.Core.CoreWindow", null);
            if (child == 0)
            {
                return null;
            }

            app = ReadOwner(child);
        }

        return app is not null && (app.AppId is not null || !ProcessImage.IsSharedHost(app.Path)) ? app : null;
    }

    private static unsafe ForegroundApp? ReadOwner(nint window)
    {
        uint pid = 0;
        _ = NativeMethods.GetWindowThreadProcessId(window, (nint)(&pid));
        if (pid == 0)
        {
            return null;
        }

        var path = ProcessImage.GetPath(pid, true, out var appId);
        return path is not null ? new(window, pid, path, appId) : null;
    }

    [LibraryImport("user32.dll")]
    private static partial nint SetWinEventHook(
        uint first,
        uint last,
        nint module,
        WinEventProc callback,
        uint process,
        uint thread,
        uint flags);

    [LibraryImport("user32.dll")]
    private static partial int UnhookWinEvent(nint hook);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowExW(nint parent, nint after, string? className, string? title);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void WinEventProc(nint hook, uint eventType, nint window, int objectId, int childId, uint threadId, uint time);
}
