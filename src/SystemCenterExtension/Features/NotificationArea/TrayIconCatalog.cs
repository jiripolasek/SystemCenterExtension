// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace JPSoftworks.SystemCenterExtension;

internal sealed record TrayIconEntry(string Key, string Title, byte[]? Image, TrayIconIdentity Identity, TrayButton? Button = null)
{
    internal string? PlacementId { get; init; }

    internal TrayButton? RegisteredButton { get; init; }

    internal TrayButton? LiveButton => this.Button ?? this.RegisteredButton;
}

[StructLayout(LayoutKind.Sequential)]
internal struct TrayIconIdentity
{
    internal uint Size;
    internal nint Window;
    internal uint Id;
    internal Guid Guid;
}

internal static partial class TrayIconCatalog
{
    private const string SettingsPath = @"Control Panel\NotifyIconSettings";

    public static List<TrayIconEntry> Read()
    {
        try
        {
            return ReadRegisteredIcons();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return [];
        }
    }

    private static List<TrayIconEntry> ReadRegisteredIcons()
    {
        var entries = new List<TrayIconEntry>();
        using var settings = Registry.CurrentUser.OpenSubKey(SettingsPath);
        if (settings is null)
        {
            return entries;
        }

        var owners = new WindowOwners();
        var seen = new HashSet<(Guid, nint, uint)>();
        foreach (var key in settings.GetSubKeyNames())
        {
            using var registration = settings.OpenSubKey(key);
            if (registration is null || registration.GetValue("ExecutablePath") is not string executable)
            {
                continue;
            }

            var identity = new TrayIconIdentity { Size = (uint)Marshal.SizeOf<TrayIconIdentity>() };
            if (Guid.TryParse(registration.GetValue("IconGuid") as string, out var guid) && guid != Guid.Empty)
            {
                identity.Guid = guid;
                if (!TryLocate(identity, out _))
                {
                    continue;
                }
            }
            else
            {
                if (registration.GetValue("UID") is not int uid)
                {
                    continue;
                }

                identity.Id = unchecked((uint)uid);
                identity.Window = owners.Find(executable, identity);
                if (identity.Window == 0)
                {
                    continue;
                }
            }

            if (!seen.Add((identity.Guid, identity.Window, identity.Id)))
            {
                continue;
            }

            var title = (registration.GetValue("InitialTooltip") as string)?.Split(['\r', '\n'], 2)[0].Trim();
            if (string.IsNullOrEmpty(title))
            {
                title = Path.GetFileNameWithoutExtension(executable);
            }

            var image = registration.GetValue("IconSnapshot") as byte[];
            entries.Add(
                new TrayIconEntry(key, title, image, identity)
                {
                    PlacementId = TrayPlacementId.Registered(identity.Guid, owners.ExpandFolder(executable), identity.Id),
                });
        }

        // Concurrent package versions can also share the same family, executable and uID.
        return entries.GroupBy(entry => entry.PlacementId).Where(group => group.Count() == 1).Select(group => group.First())
            .OrderBy(entry => entry.Title, StringComparer.CurrentCultureIgnoreCase).ThenBy(entry => entry.Key).ToList();
    }

    internal static bool TryLocate(TrayIconIdentity identity, out System.Drawing.Point center)
    {
        var previousDpi = TrayIconActions.SetThreadDpiAwarenessContext(-4);
        try
        {
            var result = Shell_NotifyIconGetRect(in identity, out var rect);
            center = new(rect.Left + ((rect.Right - rect.Left) / 2), rect.Top + ((rect.Bottom - rect.Top) / 2));
            return result >= 0 && rect.Right > rect.Left && rect.Bottom > rect.Top;
        }
        finally
        {
            if (previousDpi != 0)
            {
                TrayIconActions.SetThreadDpiAwarenessContext(previousDpi);
            }
        }
    }

    [LibraryImport("shell32.dll")]
    private static partial int Shell_NotifyIconGetRect(in TrayIconIdentity identifier, out Rect rect);

    [LibraryImport("shell32.dll")]
    private static partial int SHGetKnownFolderPath(in Guid folder, uint flags, nint token, out nint path);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowExW(nint parent, nint previous, string? windowClass, string? title);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(nint parent, EnumWindow callback, nint data);

    [LibraryImport("user32.dll")]
    internal static partial uint GetWindowThreadProcessId(nint window, out uint pid);

    private sealed class WindowOwners
    {
        private readonly Dictionary<string, List<nint>> _windows = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<Guid, string?> _folders = [];
        private readonly Dictionary<uint, string?> _paths = [];
        private readonly Dictionary<(string Path, uint Id), nint> _resolved = [];

        internal WindowOwners()
        {
            foreach (var parent in new nint[] { 0, -3 })
            {
                nint window = 0;
                while ((window = FindWindowExW(parent, window, null, null)) != 0)
                {
                    this.Add(window);
                }
            }
        }

        internal nint Find(string path, TrayIconIdentity identity)
        {
            path = this.ExpandFolder(path);
            var key = (path.ToUpperInvariant(), identity.Id);
            if (this._resolved.TryGetValue(key, out var cached))
            {
                return cached;
            }

            return this._resolved[key] = this.FindUniqueOwner(path, identity);
        }

        private nint FindUniqueOwner(string path, TrayIconIdentity identity)
        {
            if (!this._windows.TryGetValue(path, out var windows))
            {
                return 0;
            }

            nint owner = 0;

            bool AddIfRegistered(nint candidate)
            {
                identity.Window = candidate;
                if (!TryLocate(identity, out _) || owner == candidate)
                {
                    return true;
                }

                if (owner != 0)
                {
                    return false;
                }

                owner = candidate;
                return true;
            }

            // An executable and uID are stable only if they identify one live owning window.
            foreach (var window in windows)
            {
                if (!AddIfRegistered(window))
                {
                    return 0;
                }

                GetWindowThreadProcessId(window, out var process);
                var unique = true;
                EnumChildWindows(
                    window, (child, data) =>
                    {
                        GetWindowThreadProcessId(child, out var childProcess);
                        unique = childProcess != process || AddIfRegistered(child);
                        return unique;
                    }, 0);
                if (!unique)
                {
                    return 0;
                }
            }

            return owner;
        }

        internal string ExpandFolder(string path)
        {
            if (path.Length < 39 || path[0] != '{' || path[38] != '\\' || !Guid.TryParse(path.AsSpan(0, 38), out var id))
            {
                return path;
            }

            if (!this._folders.TryGetValue(id, out var folder))
            {
                if (SHGetKnownFolderPath(in id, 0, 0, out var buffer) >= 0)
                {
                    try
                    {
                        folder = Marshal.PtrToStringUni(buffer);
                    }
                    finally
                    {
                        Marshal.FreeCoTaskMem(buffer);
                    }
                }

                this._folders[id] = folder;
            }

            return folder is null ? path : Path.Combine(folder, path[39..]);
        }

        private void Add(nint window)
        {
            GetWindowThreadProcessId(window, out var pid);
            if (!this._paths.TryGetValue(pid, out var path))
            {
                path = ProcessImage.GetPath(pid);

                this._paths[pid] = path;
            }

            if (!string.IsNullOrEmpty(path))
            {
                if (!this._windows.TryGetValue(path, out var windows))
                {
                    this._windows.Add(path, windows = []);
                }

                windows.Add(window);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    private delegate bool EnumWindow(nint window, nint data);
}
