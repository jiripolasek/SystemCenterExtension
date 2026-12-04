// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Diagnostics;
using System.Runtime.InteropServices;

namespace JPSoftworks.SystemCenterExtension;

internal static partial class ProcessImage
{
    internal static string? GetDisplayName(string? path, string? appId)
    {
        if (appId is not null)
        {
            try
            {
                var app = Windows.ApplicationModel.AppInfo.GetFromAppUserModelId(appId);
                if (ReadableName(app?.DisplayInfo.DisplayName) is { } displayName)
                {
                    return displayName;
                }
            }
            catch (Exception ex)
            {
                ExtensionErrors.Trace("Read packaged app display name", ex);
            }
        }

        if (path is null)
        {
            return null;
        }

        var fileName = Path.GetFileNameWithoutExtension(path);
        if (IsSharedHost(path))
        {
            return null;
        }

        try
        {
            if (Path.GetPathRoot(path) is { Length: 3 } root && new DriveInfo(root).DriveType == DriveType.Fixed)
            {
                var info = FileVersionInfo.GetVersionInfo(path);
                if (ReadableName(info.FileDescription) is { } description)
                {
                    return description;
                }
            }
        }
        catch (Exception ex)
        {
            ExtensionErrors.Trace("Read process image description", ex);
        }

        return fileName;
    }

    private static string? ReadableName(string? value)
    {
        var name = value?.Trim();
        return string.IsNullOrEmpty(name)
               || name.StartsWith('@')
               || name.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)
               || name.Any(char.IsControl)
            ? null
            : name;
    }

    internal static string? GetPath(uint pid)
    {
        return GetPath(pid, false, out _);
    }

    internal static bool HasExited(uint pid)
    {
        try
        {
            using var process = Process.GetProcessById(checked((int)pid));
            return process.HasExited;
        }
        catch (ArgumentException)
        {
            return true;
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            return false;
        }
    }

    internal static bool IsSharedHost(string path)
    {
        return Path.GetFileNameWithoutExtension(path).ToLowerInvariant() is "audiodg" or "svchost" or "dllhost" or "runtimebroker"
            or "applicationframehost" or "backgroundtaskhost" or "wudfhost" or "msedgewebview2" or "cefsharp.browsersubprocess";
    }

    internal static unsafe string? GetPath(uint pid, bool includeAppId, out string? appId)
    {
        appId = null;
        const uint queryLimitedInformation = 0x1000;
        var process = OpenProcess(queryLimitedInformation, false, pid);
        if (process == 0)
        {
            return null;
        }

        try
        {
            if (includeAppId)
            {
                uint capacity = 256;
                char* id = stackalloc char[(int)capacity];
                if (GetApplicationUserModelId(process, ref capacity, id) == 0 && capacity > 1)
                {
                    appId = new string(id);
                }
            }

            uint length = 32768;
            var buffer = System.Buffers.ArrayPool<char>.Shared.Rent((int)length);
            try
            {
                fixed (char* path = buffer)
                {
                    return QueryFullProcessImageNameW(process, 0, path, ref length) ? new string(path, 0, (int)length) : null;
                }
            }
            finally
            {
                System.Buffers.ArrayPool<char>.Shared.Return(buffer);
            }
        }
        finally
        {
            _ = CloseHandle(process);
        }
    }

    [LibraryImport("kernel32.dll")]
    private static unsafe partial int GetApplicationUserModelId(nint process, ref uint length, char* id);

    [LibraryImport("kernel32.dll")]
    private static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool QueryFullProcessImageNameW(nint process, uint flags, char* path, ref uint length);

    [LibraryImport("kernel32.dll")]
    private static partial int CloseHandle(nint handle);
}
