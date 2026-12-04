// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class SystemDrivesPage : LiveSystemMenuPage<string[]>
{
    protected override string[] UnavailableSnapshot => [];

    internal SystemDrivesPage(SystemCenterService service)
        : base(service)
    {
        this.Id = CommandIds.Pages.SystemDrives;
        this.Title = "Drives";
        this.Name = "Browse drives";
        this.Icon = Icons.Drive;
        this.PlaceholderText = "Search drives and mount points";
    }

    public override IListItem[] GetItems()
    {
        var drives = this.Snapshot ?? SystemDrives.Letters();
        return drives.Length == 0
            ? [StatusItem("No drives available", string.Empty, "Drives", Icons.Drive)]
            : drives.Select(this.DriveItem).ToArray();
    }

    protected override string[] ReadSnapshot()
    {
        return SystemDrives.Read();
    }

    protected override bool IsSame(string[] current, string[] previous)
    {
        return current.SequenceEqual(previous, StringComparer.OrdinalIgnoreCase);
    }

    internal ListItem? Restore(string id)
    {
        return SystemDrives.Read().FirstOrDefault(root => DriveId(root) == id) is { } drive ? this.DriveItem(drive) : null;
    }

    private ListItem DriveItem(string root)
    {
        return ActionItem(
            root, "Open in File Explorer", "Drives", "Open drive",
            () => SystemDrives.Read().Contains(root, StringComparer.OrdinalIgnoreCase) && this.Service.OpenInExplorer(root)
                ? CommandResult.Hide()
                : KeepOpenToast($"Drive {root} is unavailable."), Icons.Drive, DriveId(root));
    }

    private static string DriveId(string root)
    {
        return root.Length == 3
            ? CommandIds.SystemMenu.DrivePrefix + char.ToLowerInvariant(root[0])
            : CommandIds.SystemMenu.DrivePrefix + Uri.EscapeDataString(root.TrimEnd('\\').ToLowerInvariant());
    }
}
