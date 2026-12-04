// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------


namespace JPSoftworks.SystemCenterExtension;

internal abstract partial class LiveSystemMenuPage<T>(SystemCenterService service) : SystemCenterListPage(service), IDisposable
    where T : class
{
    private readonly TaskCompletionSource _firstRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _refreshGate = new();
    private T? _snapshot;
    private T? _presented;
    private int _opened;
    private bool _reading;
    private bool _refreshPending;
    private volatile bool _disposed;

    protected T? Snapshot
    {
        get
        {
            if (Interlocked.Exchange(ref this._opened, 1) == 0)
            {
                this.QueueRefresh();
                this._firstRead.Task.Wait(TimeSpan.FromMilliseconds(100));
            }

            var snapshot = Volatile.Read(ref this._snapshot);
            Volatile.Write(ref this._presented, snapshot);
            return snapshot;
        }
    }

    protected abstract T UnavailableSnapshot { get; }

    public void Dispose()
    {
        this._disposed = true;
        this._firstRead.TrySetResult();
    }

    protected abstract T ReadSnapshot();

    protected abstract bool IsSame(T current, T previous);

    protected virtual bool TryUpdateItems(T current)
    {
        return false;
    }

    internal void QueueRefresh()
    {
        lock (this._refreshGate)
        {
            if (this._disposed || Volatile.Read(ref this._opened) == 0)
            {
                return;
            }

            this._refreshPending = true;
            if (this._reading)
            {
                return;
            }

            this._reading = true;
        }

        _ = Task.Run(this.ReadSnapshots);
    }

    private void ReadSnapshots()
    {
        while (true)
        {
            lock (this._refreshGate)
            {
                if (!this._refreshPending || this._disposed)
                {
                    this._reading = false;
                    return;
                }

                this._refreshPending = false;
            }

            try
            {
                T current;
                try
                {
                    current = this.ReadSnapshot();
                }
                catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
                {
                    current = this.UnavailableSnapshot;
                    if (this._snapshot is null || !this.IsSame(current, this._snapshot))
                    {
                        ExtensionErrors.Log("Read system menu", ex);
                    }
                }

                var previous = Volatile.Read(ref this._snapshot);
                if (previous is null || !this.IsSame(current, previous))
                {
                    Volatile.Write(ref this._snapshot, current);
                }

                this._firstRead.TrySetResult();

                // The host can subscribe after our first notification.
                var presented = Volatile.Read(ref this._presented);
                var snapshot = Volatile.Read(ref this._snapshot)!;
                if (!this._disposed && !ReferenceEquals(presented, snapshot))
                {
                    if (this.TryUpdateItems(snapshot))
                    {
                        Interlocked.CompareExchange(ref this._presented, snapshot, presented);
                    }
                    else
                    {
                        this.RefreshSoft();
                    }
                }
            }
            catch (Exception ex)
            {
                ExtensionErrors.Trace("Refresh system menu items", ex);
            }
            finally
            {
                this._firstRead.TrySetResult();
            }
        }
    }
}
