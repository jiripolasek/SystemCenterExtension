// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed class StorageFeatureProvider
{
    private readonly EjectUsbPage _ejectUsbPage;

    private readonly Func<bool> _isDisposed;
    private readonly Action _raiseItemsChanged;
    private volatile ListItem[]? _homeUsbDrives;
    private UsbDrive[] _lastUsbDrives = [];
    private long _nextUsbRead;
    private string? _mountedLetters;

    internal CommandItem EjectUsbItem { get; }

    internal ListItem[] HomeCommands => this._homeUsbDrives ?? [];

    internal StorageFeatureProvider(SystemCenterService service, Action refresh, Func<bool> isDisposed, Action raiseItemsChanged)
    {
        this._isDisposed = isDisposed;
        this._raiseItemsChanged = raiseItemsChanged;
        this._ejectUsbPage = new EjectUsbPage(
            service, () =>
            {
                Interlocked.Exchange(ref this._nextUsbRead, 0);
                refresh();
            });
        this.EjectUsbItem = new CommandItem(this._ejectUsbPage) { Title = this._ejectUsbPage.Title, Icon = this._ejectUsbPage.Icon, };
    }

    internal ICommandItem? FindDriveCommand(string id)
    {
        var drives = this._homeUsbDrives ?? this._ejectUsbPage.HomeCommands(ReadUsbDrives());
        return drives.FirstOrDefault(item => item.Command?.Id == id);
    }

    private static UsbDrive[] ReadUsbDrives()
    {
        try
        {
            return UsbDrives.Read();
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            ExtensionErrors.Trace("Read removable drives", ex);
            return [];
        }
    }

    internal void UpdateUsbCommands()
    {
        var letters = string.Join("|", SystemDrives.Letters());
        var now = Environment.TickCount64;
        if (this._mountedLetters == letters && now < Interlocked.Read(ref this._nextUsbRead))
        {
            return;
        }

        this._mountedLetters = letters;
        Interlocked.Exchange(ref this._nextUsbRead, now + 30000);
        var drives = ReadUsbDrives();
        var previous = this._homeUsbDrives;
        if (this._isDisposed() || (previous is not null && this._lastUsbDrives.SequenceEqual(drives)))
        {
            return;
        }

        this._lastUsbDrives = drives;
        this._homeUsbDrives = this._ejectUsbPage.HomeCommands(drives);
        this._ejectUsbPage.RefreshSoft();
        if (previous is { Length: > 0 } || drives.Length > 0)
        {
            this._raiseItemsChanged();
        }
    }
}
