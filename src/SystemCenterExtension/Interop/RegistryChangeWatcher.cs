// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class RegistryChangeWatcher(RegistryKey root, string[] paths, bool watchSubtree, Action refresh) : IDisposable
{
    private const uint NotifyChanges = 0x10000005; // Thread agnostic, key names, and values.

    private readonly Lock _gate = new();
    private readonly AutoResetEvent _changed = new(false);
    private RegistryKey? _key;
    private RegisteredWaitHandle? _wait;
    private bool _watchingSubtree;
    private bool _disposed;

    public void Dispose()
    {
        lock (this._gate)
        {
            if (this._disposed)
            {
                return;
            }

            this._disposed = true;
            this._wait?.Unregister(null);
            this._key?.Dispose();
            this._changed.Dispose();
        }
    }

    internal void Start()
    {
        lock (this._gate)
        {
            if (!this._disposed && this._wait is null)
            {
                this.Arm();
            }
        }
    }

    private void Arm()
    {
        if (this._key is { } key && this.Register(key) == 0)
        {
            return;
        }

        this._key?.Dispose();
        this._key = null;
        foreach (var path in paths)
        {
            var candidate = root.OpenSubKey(path);
            if (candidate is null)
            {
                continue;
            }

            this._watchingSubtree = watchSubtree || path != paths[0];
            var error = this.Register(candidate);
            if (error == 0)
            {
                this._key = candidate;
                return;
            }

            candidate.Dispose();
            ExtensionErrors.Log("Watch registry changes", new System.ComponentModel.Win32Exception(error));
        }
    }

    private int Register(RegistryKey key)
    {
        var error = RegNotifyChangeKeyValue(key.Handle, this._watchingSubtree, NotifyChanges, this._changed.SafeWaitHandle, true);
        if (error == 0)
        {
            this._wait = ThreadPool.RegisterWaitForSingleObject(this._changed, this.OnChanged, null, Timeout.Infinite, true);
        }

        return error;
    }

    private void OnChanged(object? state, bool timedOut)
    {
        lock (this._gate)
        {
            if (this._disposed)
            {
                return;
            }

            this._wait = null;
            ExtensionErrors.RunCallback("Rearm registry watcher", this.Arm);
        }

        ExtensionErrors.RunCallback("Refresh registry-backed state", refresh);
    }

    [LibraryImport("advapi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int RegNotifyChangeKeyValue(
        SafeRegistryHandle key,
        [MarshalAs(UnmanagedType.Bool)] bool watchSubtree,
        uint filter,
        SafeWaitHandle changeEvent,
        [MarshalAs(UnmanagedType.Bool)] bool asynchronous);
}
