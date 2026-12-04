// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Windows.Devices.Enumeration;
using Windows.Devices.Radios;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class RadioWatcher : IDisposable
{
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(500);
    private readonly Lock _gate = new();
    private readonly Action<RadioKind?> _refresh;
    private readonly Timer _settled;
    private DeviceWatcher? _watcher;
    private Radio[] _radios = [];
    private bool _loading;
    private bool _reloadPending;
    private bool _disposed;

    internal RadioWatcher(Action<RadioKind?> refresh)
    {
        this._refresh = refresh;
        this._settled = new Timer(state => { _ = this.ReloadAsync(); });
    }

    public void Dispose()
    {
        lock (this._gate)
        {
            if (this._disposed)
            {
                return;
            }

            this._disposed = true;
            this._settled.Dispose();
            this.ReplaceRadios([]);
            if (this._watcher is { } watcher)
            {
                watcher.Added -= this.OnAdapterAdded;
                watcher.Removed -= this.OnAdapterChanged;
                watcher.Updated -= this.OnAdapterChanged;
                if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
                {
                    watcher.Stop();
                }
            }
        }
    }

    internal void Start()
    {
        lock (this._gate)
        {
            if (this._disposed || this._watcher is not null)
            {
                return;
            }

            try
            {
                var watcher = DeviceInformation.CreateWatcher(Radio.GetDeviceSelector());
                watcher.Added += this.OnAdapterAdded;
                watcher.Removed += this.OnAdapterChanged;
                watcher.Updated += this.OnAdapterChanged;
                this._watcher = watcher;
                watcher.Start();
            }
            finally
            {
                this.ScheduleReload();
            }
        }
    }

    private void OnAdapterAdded(DeviceWatcher sender, DeviceInformation args)
    {
        this.ScheduleReload();
    }

    private void OnAdapterChanged(DeviceWatcher sender, DeviceInformationUpdate args)
    {
        this.ScheduleReload();
    }

    private void ScheduleReload()
    {
        lock (this._gate)
        {
            if (this._disposed)
            {
                return;
            }

            this._reloadPending = true;
            if (!this._loading)
            {
                this._settled.Change(SettleTime, Timeout.InfiniteTimeSpan);
            }
        }
    }

    private async Task ReloadAsync()
    {
        lock (this._gate)
        {
            if (this._disposed || this._loading || !this._reloadPending)
            {
                return;
            }

            this._loading = true;
            this._reloadPending = false;
        }

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var radios = await Radio.GetRadiosAsync().AsTask(timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(false);
            var observed = radios.Where(radio => radio.Kind is RadioKind.WiFi or RadioKind.Bluetooth).ToArray();
            lock (this._gate)
            {
                if (this._disposed)
                {
                    return;
                }

                this.ReplaceRadios(observed);
            }

            this._refresh(null);
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            ExtensionErrors.Log("Watch Wi-Fi and Bluetooth radios", ex);
        }
        finally
        {
            lock (this._gate)
            {
                this._loading = false;
                if (!this._disposed && this._reloadPending)
                {
                    this._settled.Change(SettleTime, Timeout.InfiniteTimeSpan);
                }
            }
        }
    }

    private void ReplaceRadios(Radio[] radios)
    {
        foreach (var radio in this._radios)
        {
            ExtensionErrors.RunCallback("Unsubscribe from radio state", () => radio.StateChanged -= this.OnStateChanged);
        }

        this._radios = radios;
        foreach (var radio in radios)
        {
            ExtensionErrors.RunCallback("Subscribe to radio state", () => radio.StateChanged += this.OnStateChanged);
        }
    }

    private void OnStateChanged(Radio sender, object args)
    {
        _ = Task.Run(() => ExtensionErrors.RunCallback("Refresh radio state", () => this._refresh(sender.Kind)));
    }
}
