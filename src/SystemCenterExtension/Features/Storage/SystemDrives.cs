// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace JPSoftworks.SystemCenterExtension;

internal static class SystemDrives
{
    internal static string[] Letters()
    {
        try
        {
            return Directory.GetLogicalDrives();
        }
        catch (IOException)
        {
            return [];
        }
    }

    internal static string[] Read()
    {
        var paths = new SortedSet<string>(Letters(), StringComparer.OrdinalIgnoreCase);
        Span<char> volumeName = stackalloc char[64];
        using var search = PInvoke.FindFirstVolume(volumeName);
        if (!search.IsInvalid)
        {
            do
            {
                var end = volumeName.IndexOf('\0');
                if (end > 0)
                {
                    AddMountPaths(new string(volumeName[..end]), paths);
                }
            } while (PInvoke.FindNextVolume(new HANDLE(search.DangerousGetHandle()), volumeName));
        }

        return [.. paths];
    }

    private static unsafe void AddMountPaths(string volumeName, SortedSet<string> paths)
    {
        var buffer = new char[260];
        while (true)
        {
            uint required;
            fixed (char* pointer = buffer)
            {
                if (PInvoke.GetVolumePathNamesForVolumeName(volumeName, new PZZWSTR(pointer), (uint)buffer.Length, out required))
                {
                    foreach (var path in new string(buffer, 0, (int)required).Split('\0', StringSplitOptions.RemoveEmptyEntries))
                    {
                        paths.Add(path);
                    }

                    return;
                }
            }

            if (Marshal.GetLastPInvokeError() != 234 || required <= buffer.Length)
            {
                return;
            }

            buffer = new char[required];
        }
    }
}
