// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Runtime.InteropServices;

namespace JPSoftworks.SystemCenterExtension;

internal static partial class NotificationPresence
{
    private const ulong NotificationTotal = 0x0D83063EA3B8D035;
    private const ulong UnseenNotifications = 0x0D83063EA3BC1035;

    internal static uint? ReadCount()
    {
        try
        {
            // Windows 11 publishes the total. Windows 10 publishes the badge count.
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) && ReadCount(NotificationTotal) is uint total)
            {
                return total;
            }

            return ReadCount(UnseenNotifications);
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
    }

    private static uint? ReadCount(ulong stateName)
    {
        var size = (uint)sizeof(uint);
        var status = NtQueryWnfStateData(in stateName, 0, 0, out _, out var count, ref size);
        return status == 0 && size == sizeof(uint) ? count : null;
    }

    [LibraryImport("ntdll.dll")]
    private static partial int NtQueryWnfStateData(
        in ulong stateName,
        nint typeId,
        nint scope,
        out uint changeStamp,
        out uint data,
        ref uint size);
}
