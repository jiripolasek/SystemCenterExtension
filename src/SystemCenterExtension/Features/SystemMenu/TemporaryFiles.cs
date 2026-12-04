// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace JPSoftworks.SystemCenterExtension;

internal static partial class TemporaryFiles
{
    private const uint ReadAttributes = 0x0080;
    private const uint DeleteAccess = 0x00010000;
    private const uint OpenExisting = 3;
    private const uint BackupSemantics = 0x02000000;
    private const uint OpenReparsePoint = 0x00200000;
    private const int BasicInfo = 0;
    private const int DispositionInfo = 4;

    internal static string Clean()
    {
        var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!Path.IsPathFullyQualified(localData))
        {
            return "Windows could not find your local Temp folder.";
        }

        var folder = new DirectoryInfo(Path.Join(localData, "Temp"));
        var (deleted, skipped) = CleanFolder(folder, DateTime.UtcNow.AddDays(-7));
        if (deleted == 0 && skipped == 0)
        {
            return "No temporary files older than seven days were found.";
        }

        return $"Deleted {deleted} temporary {(deleted == 1 ? "file" : "files")}. Skipped {skipped} unavailable or linked entries.";
    }

    internal static (int Deleted, int Skipped) CleanFolder(DirectoryInfo folder, DateTime cutoffUtc)
    {
        var ancestors = new Stack<DirectoryInfo>();
        for (var parent = folder.Parent; parent is not null; parent = parent.Parent)
        {
            ancestors.Push(parent);
        }

        // Keep ancestors open without delete sharing so their paths cannot be replaced during cleanup.
        var handles = new List<SafeFileHandle>();
        try
        {
            foreach (var ancestor in ancestors)
            {
                var handle = OpenDirectory(ancestor);
                handles.Add(handle);
                if (!IsPlainDirectory(handle))
                {
                    return (0, 1);
                }
            }

            var deleted = 0;
            var skipped = 0;
            CleanDirectory(folder, cutoffUtc.ToFileTimeUtc(), ref deleted, ref skipped);
            return (deleted, skipped);
        }
        finally
        {
            for (var i = handles.Count - 1; i >= 0; i--)
            {
                handles[i].Dispose();
            }
        }
    }

    private static void CleanDirectory(DirectoryInfo folder, long cutoff, ref int deleted, ref int skipped)
    {
        using var handle = OpenDirectory(folder);
        if (!IsPlainDirectory(handle))
        {
            skipped++;
            return;
        }

        try
        {
            foreach (var item in folder.EnumerateFileSystemInfos())
            {
                if (item is DirectoryInfo subfolder)
                {
                    CleanDirectory(subfolder, cutoff, ref deleted, ref skipped);
                }
                else if (item.LastWriteTimeUtc.ToFileTimeUtc() < cutoff)
                {
                    DeleteStaleFile(item.FullName, cutoff, ref deleted, ref skipped);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            skipped++;
        }
    }

    private static void DeleteStaleFile(string path, long cutoff, ref int deleted, ref int skipped)
    {
        using var handle = OpenPath(path, DeleteAccess | ReadAttributes, FileShare.None, 0);
        if (!TryReadInfo(handle, out var info) || (info.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
        {
            skipped++;
        }
        else if (info.LastWriteTime < cutoff)
        {
            if (SetFileInformationByHandle(handle, DispositionInfo, 1, sizeof(byte)))
            {
                deleted++;
            }
            else
            {
                skipped++;
            }
        }
    }

    private static SafeFileHandle OpenDirectory(DirectoryInfo directory)
    {
        return OpenPath(directory.FullName, ReadAttributes, FileShare.ReadWrite, BackupSemantics);
    }

    private static SafeFileHandle OpenPath(string path, uint access, FileShare sharing, uint flags)
    {
        return CreateFile(path, access, sharing, 0, OpenExisting, flags | OpenReparsePoint, 0);
    }

    private static bool IsPlainDirectory(SafeFileHandle handle)
    {
        return TryReadInfo(handle, out var info)
               && (info.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == FileAttributes.Directory;
    }

    private static unsafe bool TryReadInfo(SafeFileHandle handle, out FileBasicInfo info)
    {
        info = default;
        fixed (FileBasicInfo* buffer = &info)
        {
            return !handle.IsInvalid && GetFileInformationByHandleEx(handle, BasicInfo, buffer, (uint)sizeof(FileBasicInfo));
        }
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(
        string path,
        uint access,
        FileShare sharing,
        nint security,
        uint creationDisposition,
        uint flags,
        nint template);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetFileInformationByHandleEx(
        SafeFileHandle file,
        int informationClass,
        FileBasicInfo* info,
        uint size);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetFileInformationByHandle(SafeFileHandle file, int informationClass, in byte deleteFile, uint size);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileBasicInfo
    {
        internal long CreationTime;
        internal long LastAccessTime;
        internal long LastWriteTime;
        internal long ChangeTime;
        internal FileAttributes Attributes;
    }
}
