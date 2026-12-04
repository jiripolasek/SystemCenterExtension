// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.ApplicationModel;
using Windows.Storage.Streams;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class MixerAppIcons
{
    private Dictionary<(string App, uint Pid), IconInfo?> _previous = [];

    internal MixerSnapshot Apply(MixerSnapshot snapshot)
    {
        var current = new Dictionary<(string App, uint Pid), IconInfo?>();
        var sessions = snapshot.Sessions;
        for (var index = 0; index < sessions.Length; index++)
        {
            var session = sessions[index];
            var key = (session.AppKey, session.ProcessId);
            if (!current.TryGetValue(key, out var icon))
            {
                if (!this._previous.TryGetValue(key, out icon))
                {
                    icon = Resolve(session.AppKey, session.ProcessId);
                }

                current.Add(key, icon);
            }

            sessions[index] = session with { Icon = icon };
        }

        this._previous = current;
        return snapshot;
    }

    private static IconInfo? Resolve(string key, uint pid)
    {
        var packaged = key.StartsWith("app:", StringComparison.Ordinal);
        if (packaged)
        {
            try
            {
                var logo = AppInfo.GetFromAppUserModelId(key[4..])?.DisplayInfo.GetLogo(new Windows.Foundation.Size(64, 64));
                if (logo is not null)
                {
                    return new IconInfo(new IconData(logo));
                }
            }
            catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
            {
                ExtensionErrors.Trace("Load packaged app icon", ex);
            }
        }
        else if (!key.StartsWith("exe:", StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            if (pid != 0)
            {
                using var process = Process.GetProcessById(checked((int)pid));
                var window = process.MainWindowHandle;
                if (window != 0 && WindowIcon(window) is { } icon)
                {
                    return icon;
                }
            }
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            ExtensionErrors.Trace("Load audio session window icon", ex);
        }

        var path = packaged ? ProcessImage.GetPath(pid) : key[4..];
        return path is not null && !ProcessImage.IsSharedHost(path) ? new IconInfo(path) : null;
    }

    private static IconInfo? WindowIcon(nint window)
    {
        const uint wmGetIcon = 0x7F;
        const uint abortIfHung = 2;
        SendMessageTimeoutW(window, wmGetIcon, 1, 0, abortIfHung, 75, out var handle);
        if (handle == 0)
        {
            handle = GetClassLongPtrW(window, -14);
        }

        if (handle == 0)
        {
            handle = GetClassLongPtrW(window, -34);
        }

        if (handle == 0)
        {
            return null;
        }

        // The window owns the icon handle.
        using var borrowed = Icon.FromHandle(handle);
        using var bitmap = borrowed.ToBitmap();
        var stream = new InMemoryRandomAccessStream();
        try
        {
            using (var output = stream.GetOutputStreamAt(0).AsStreamForWrite())
            {
                bitmap.Save(output, ImageFormat.Png);
            }

            stream.Seek(0);
            return IconInfo.FromStream(stream);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    [LibraryImport("user32.dll")]
    private static partial nint SendMessageTimeoutW(
        nint window,
        uint message,
        nuint wParam,
        nint lParam,
        uint flags,
        uint timeout,
        out nint result);

    [LibraryImport("user32.dll")]
    private static partial nint GetClassLongPtrW(nint window, int index);
}
