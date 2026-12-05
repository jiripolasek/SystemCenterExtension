// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.ComponentModel;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.NetworkManagement.Rras;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class VpnConnectionWatcher : IDisposable
{
    private readonly AutoResetEvent _notification = new(false);
    private readonly RegisteredWaitHandle _wait;
    private int _disposed;

    private VpnConnectionWatcher(Action refresh, Func<SafeWaitHandle, uint> register)
    {
        try
        {
            var error = register(this._notification.SafeWaitHandle);
            if (error != 0)
            {
                throw new Win32Exception((int)error);
            }

            this._wait = ThreadPool.UnsafeRegisterWaitForSingleObject(
                this._notification, (_, _) =>
                {
                    if (Volatile.Read(ref this._disposed) == 0)
                    {
                        ExtensionErrors.RunCallback("Refresh VPN connections", refresh);
                    }
                }, null, Timeout.Infinite, executeOnlyOnce: false);
        }
        catch
        {
            this._notification.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) == 0)
        {
            this._wait.Unregister(null);
            this._notification.Dispose();
        }
    }

    internal static VpnConnectionWatcher Start(Action refresh)
    {
        return new VpnConnectionWatcher(refresh, Register);
    }

    private static uint Register(SafeWaitHandle notification)
    {
        return PInvoke.RasConnectionNotification(
            (HRASCONN)(nint)(-1), notification, PInvoke.RASCN_Connection | PInvoke.RASCN_Disconnection);
    }
}
