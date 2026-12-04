// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Security.Cryptography;
using System.Text;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class EjectUsbPage : SystemCenterListPage
{
    internal EjectUsbPage(SystemCenterService service, Action changed)
        : base(service, changed)
    {
        this.Id = CommandIds.Pages.EjectUsb;
        this.Title = "Eject USB drive...";
        this.Name = "Choose drive";
        this.PlaceholderText = "Search USB drives";
        this.Icon = Icons.Eject;
    }

    public override IListItem[] GetItems()
    {
        try
        {
            var drives = UsbDrives.Read();
            return drives.Length == 0
                ? [StatusItem("No mounted USB drives available to eject", string.Empty, "Drives", this.Icon)]
                : drives.Select(drive => this.DriveItem(drive, forHome: false)).ToArray();
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            ExtensionErrors.Log("List USB drives", ex);
            return [StatusItem("USB drive status unavailable", "Windows could not list removable storage.", "Drives", this.Icon)];
        }
    }

    internal ListItem[] HomeCommands(UsbDrive[] drives)
    {
        return drives.Select(drive => this.DriveItem(drive, forHome: true)).ToArray();
    }

    private ListItem DriveItem(UsbDrive drive, bool forHome)
    {
        var id = string.Empty;
        if (forHome)
        {
            var identity = string.Join('\0', drive.Path, drive.DiskId, drive.EjectId).ToUpperInvariant();
            id = CommandIds.Actions.UsbDriveEjectPrefix + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        }

        return ActionItem(
            forHome ? $"Eject USB drive - {drive.Volumes}" : drive.Volumes, forHome ? string.Empty : drive.Name, "Drives", "Eject drive",
            () =>
            {
                try
                {
                    return KeepOpenToast(UsbDrives.Eject(drive));
                }
                finally
                {
                    this.NotifyStateChanged();
                }
            }, this.Icon, id);
    }
}
