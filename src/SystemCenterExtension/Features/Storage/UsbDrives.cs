// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Windows.Win32;
using Windows.Win32.Devices.DeviceAndDriverInstallation;
using Windows.Win32.Devices.Properties;
using WmiLight;

namespace JPSoftworks.SystemCenterExtension;

internal sealed record UsbDrive(string Path, string DiskId, string EjectId, string Name, string Volumes);

internal static unsafe class UsbDrives
{
    private const int MaxDeviceId = 200;

    internal static UsbDrive[] Read()
    {
        using var storage = new WmiConnection(@"ROOT\Microsoft\Windows\Storage");
        var drives = new List<UsbDrive>();
        const string query
            = "SELECT Path, UniqueId, FriendlyName, Number FROM MSFT_Disk WHERE BusType = 7 AND IsBoot = FALSE AND IsSystem = FALSE AND IsOffline = FALSE";
        foreach (var disk in storage.CreateQuery(query))
        {
            using (disk)
            {
                if (disk["Path"] is not string path || disk["Number"] is not uint number || EjectNode(path) is not { } target)
                {
                    continue;
                }

                var volumes = MountedVolumes(storage, number);
                if (volumes.Length > 0)
                {
                    drives.Add(
                        new(
                            path, disk["UniqueId"] as string ?? string.Empty, target.Id, disk["FriendlyName"] as string ?? "USB drive",
                            volumes));
                }
            }
        }

        return drives.OrderBy(drive => drive.Volumes, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private static string MountedVolumes(WmiConnection storage, uint number)
    {
        var volumes = new List<string>();
        foreach (var partition in storage.CreateQuery($"SELECT DriveLetter FROM MSFT_Partition WHERE DiskNumber = {number}"))
        {
            using (partition)
            {
                var letter = partition["DriveLetter"] switch { char c => c, ushort n => (char)n, _ => '\0' };
                if (!char.IsAsciiLetter(letter))
                {
                    continue;
                }

                var root = $"{letter}:";
                string? label = null;
                try
                {
                    label = new DriveInfo(root).VolumeLabel;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }

                volumes.Add(string.IsNullOrWhiteSpace(label) ? root : $"{label} ({root})");
            }
        }

        volumes.Sort(StringComparer.OrdinalIgnoreCase);
        return string.Join(", ", volumes);
    }

    private static (uint Node, string Id)? EjectNode(string path)
    {
        char* buffer = stackalloc char[MaxDeviceId];
        uint bytes = MaxDeviceId * sizeof(char);
        if (PInvoke.CM_Get_Device_Interface_Property(path, PInvoke.DEVPKEY_Device_InstanceId, out var type, (byte*)buffer, ref bytes, 0)
            != 0
            || type != DEVPROPTYPE.DEVPROP_TYPE_STRING
            || bytes < 2 * sizeof(char)
            || buffer[0] == '\0'
            || PInvoke.CM_Locate_DevNode(out var node, buffer, 0) != 0)
        {
            return null;
        }

        Span<char> id = stackalloc char[MaxDeviceId];
        var diskNode = node;
        while (PInvoke.CM_Get_Device_IDW(node, id, 0) == 0 && PInvoke.CM_Get_DevNode_Status(out var status, out _, node, 0) == 0)
        {
            var end = id.IndexOf('\0');
            if (end <= 0)
            {
                break;
            }

            var name = id[..end].ToString();
            if (status.HasFlag(CM_DEVNODE_STATUS_FLAGS.DN_REMOVABLE) && (node == diskNode || IsUsbStorageNode(node)))
            {
                return (node, name);
            }

            // Stop at the USB device or a shared parent so we never eject a hub or another disk.
            if (name.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase)
                || PInvoke.CM_Get_Parent(out var parent, node, 0) != 0
                || PInvoke.CM_Get_Child(out var child, parent, 0) != 0
                || child != node
                || PInvoke.CM_Get_Sibling(out _, node, 0) != CONFIGRET.CR_NO_SUCH_DEVNODE)
            {
                break;
            }

            node = parent;
        }

        return null;
    }

    private static bool IsUsbStorageNode(uint node)
    {
        char* service = stackalloc char[MaxDeviceId];
        uint bytes = MaxDeviceId * sizeof(char);
        if (PInvoke.CM_Get_DevNode_Property(node, PInvoke.DEVPKEY_Device_Service, out var type, (byte*)service, ref bytes, 0) != 0
            || type != DEVPROPTYPE.DEVPROP_TYPE_STRING)
        {
            return false;
        }

        var name = new string(service);
        return name.Equals("USBSTOR", StringComparison.OrdinalIgnoreCase) || name.Equals("UASPStor", StringComparison.OrdinalIgnoreCase);
    }

    internal static string Eject(UsbDrive selected)
    {
        if (!Read().Contains(selected)
            || EjectNode(selected.Path) is not { } target
            || !string.Equals(target.Id, selected.EjectId, StringComparison.OrdinalIgnoreCase))
        {
            return "The selected USB drive changed or was removed. Select the drive again.";
        }

        Span<char> vetoName = stackalloc char[260];
        PNP_VETO_TYPE veto = default;
        var result = PInvoke.CM_Request_Device_Eject(target.Node, &veto, vetoName, 0);
        if (result == 0)
        {
            return $"Windows ejected {selected.Volumes}.";
        }

        if (result != CONFIGRET.CR_REMOVE_VETOED)
        {
            return $"Windows could not eject {selected.Volumes} ({result}).";
        }

        var end = vetoName.IndexOf('\0');
        return VetoMessage(veto, end > 0 ? vetoName[..end].ToString() : string.Empty);
    }

    internal static string VetoMessage(PNP_VETO_TYPE veto, string name)
    {
        return veto switch
        {
            PNP_VETO_TYPE.PNP_VetoWindowsApp or PNP_VETO_TYPE.PNP_VetoWindowsService or PNP_VETO_TYPE.PNP_VetoOutstandingOpen
                or PNP_VETO_TYPE.PNP_VetoPendingClose => name.Length > 0
                    ? $"{name} is using the drive."
                    : "The drive is in use. Close open files and try again.",
            PNP_VETO_TYPE.PNP_VetoInsufficientRights => "Windows denied permission to eject the drive.",
            _ => name.Length > 0 ? $"Windows blocked ejection: {name}." : $"Windows blocked ejection ({veto}).",
        };
    }
}
