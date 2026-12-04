// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Runtime.CompilerServices;
using Windows.Devices.Radios;
using Windows.Security.Authorization.AppCapabilityAccess;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class BluetoothDiscovery : IDisposable
{
    internal event Action? Changed;

    private readonly object _gate = new();
    private readonly ConditionalWeakTable<object, Action> _listeners = new();
    private readonly Group _known = new(true);
    private readonly Group _nearby = new(false);
    private RadioState? _radioState;
    private BluetoothAccessState _access;
    private string _radioName = "Bluetooth";
    private DateTimeOffset _nextRadioCheck;
    private bool _readingRadio;
    private bool _radioRefreshPending;
    private bool _radioReadFailed;
    private bool _forceKnown;
    private bool _disposed;

    public void Dispose()
    {
        lock (this._gate)
        {
            this._disposed = true;
            this._known.Clear();
            this._nearby.Clear();
            this._listeners.Clear();
        }
    }

    internal BluetoothStatusSnapshot GetStatus(Action? updated, bool forceRefresh)
    {
        lock (this._gate)
        {
            if (!this._disposed)
            {
                if (updated is not null)
                {
                    // Keep page updates alive between scans without retaining closed device pages.
                    this._listeners.AddOrUpdate(updated.Target ?? updated, updated);
                }

                if (!this._readingRadio && (forceRefresh || DateTimeOffset.UtcNow >= this._nextRadioCheck))
                {
                    this.StartRadioRead();
                }

                if (this._readingRadio)
                {
                    this._forceKnown |= forceRefresh;
                }
                else if (this._radioState.HasValue)
                {
                    this.Start(this._known, force: false);
                }
            }

            var known = this.KnownDevices();
            var nearby = this._nearby.Devices();
            if (nearby.Length > 0 && known.Length > 0)
            {
                nearby = nearby.ExceptBy(
                    known.Select(device => device.Id), device => device.Id, StringComparer.OrdinalIgnoreCase).ToArray();
            }

            return new BluetoothStatusSnapshot(
                this._radioState.HasValue, this._radioState == RadioState.On,
                !this._radioReadFailed
                && this._radioState is (RadioState.On or RadioState.Off)
                && this._access is (BluetoothAccessState.Allowed or BluetoothAccessState.Unknown), this._radioName, this._access, known,
                nearby, this._known.State, this._nearby.State, this._readingRadio && this._nextRadioCheck == default,
                this._radioReadFailed);
        }
    }

    internal bool ScanNearby()
    {
        lock (this._gate)
        {
            return !this._disposed && this._radioState == RadioState.On && this.Start(this._nearby, force: true);
        }
    }

    internal void ClearNearby()
    {
        lock (this._gate)
        {
            this._nearby.Clear();
        }
    }

    internal void RefreshRadio()
    {
        lock (this._gate)
        {
            if (this._disposed)
            {
                return;
            }

            if (this._readingRadio)
            {
                this._radioRefreshPending = true;
            }
            else
            {
                this.StartRadioRead();
            }
        }
    }

    private void StartRadioRead()
    {
        this._readingRadio = true;
        _ = Task.Run(this.ReadRadioAsync);
    }

    private BluetoothDeviceSnapshot[] KnownDevices()
    {
        var devices = this._known.Devices();
        if (this._radioState == RadioState.On)
        {
            return devices;
        }

        return DisconnectedDevices(devices);
    }

    private static BluetoothDeviceSnapshot[] DisconnectedDevices(BluetoothDeviceSnapshot[] devices)
    {
        return devices.Select(device => device with { IsConnected = false, Subtitle = "Paired" }).ToArray();
    }

    private async Task ReadRadioAsync()
    {
        Radio? radio = null;
        RadioState? state = null;
        var failed = false;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var radios = await Radio.GetRadiosAsync().AsTask(timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(false);
            radio = radios.FirstOrDefault(candidate => candidate.Kind == RadioKind.Bluetooth);
            state = radio?.State;
        }
        catch (Exception ex)
        {
            ExtensionErrors.Trace("Read Bluetooth radio state", ex);
            failed = true;
        }

        var access = radio is null ? BluetoothAccessState.Unavailable : CheckRadioAccess();
        Action[] listeners;
        bool changed;
        lock (this._gate)
        {
            if (this._disposed)
            {
                return;
            }

            this._readingRadio = false;
            changed = this._nextRadioCheck == default || this._radioReadFailed != failed || this._access != access;
            this._access = access;
            this._radioReadFailed = failed;
            if (!failed)
            {
                changed |= this.ApplyRadio(radio, state);
            }

            this._nextRadioCheck = DateTimeOffset.UtcNow.AddSeconds(5);
            if (this._radioState.HasValue)
            {
                changed |= this.Start(this._known, this._forceKnown);
            }

            this._forceKnown = false;
            listeners = this.GetListeners();
            if (this._radioRefreshPending)
            {
                this._radioRefreshPending = false;
                this.StartRadioRead();
            }
        }

        if (changed)
        {
            this.Notify(listeners, true);
        }
    }

    private static BluetoothAccessState CheckRadioAccess()
    {
        try
        {
            return AppCapability.Create("radios").CheckAccess() switch
            {
                AppCapabilityAccessStatus.DeniedBySystem => BluetoothAccessState.DeniedBySystem,
                AppCapabilityAccessStatus.DeniedByUser => BluetoothAccessState.DeniedByUser,
                AppCapabilityAccessStatus.Allowed => BluetoothAccessState.Allowed,
                _ => BluetoothAccessState.Unknown,
            };
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            return BluetoothAccessState.Unknown;
        }
    }

    private bool ApplyRadio(Radio? radio, RadioState? state)
    {
        var name = radio?.Name ?? "Bluetooth";
        var wasOn = this._radioState == RadioState.On;
        var changed = this._radioState != state || this._radioName != name;
        this._radioName = name;
        this._radioState = state;
        if (changed)
        {
            this._known.Clear(keepRows: state.HasValue);
            if (!wasOn && state == RadioState.On)
            {
                for (var index = 0; index < this._known.Rows.Length; index++)
                {
                    this._known.Rows[index] = DisconnectedDevices(this._known.Rows[index]);
                }
            }
        }

        if (state != RadioState.On)
        {
            this._nearby.Clear();
        }

        return changed;
    }

    private bool Start(Group group, bool force)
    {
        if (group.Run is not null || (!force && DateTimeOffset.UtcNow < group.NextScan))
        {
            return false;
        }

        var run = new CancellationTokenSource();
        group.Run = run;
        Array.Fill(group.States, BluetoothLoadState.Loading);
        _ = Task.Run(() => this.ReadGroupAsync(group, run));
        return true;
    }

    private async Task ReadGroupAsync(Group group, CancellationTokenSource run)
    {
        using (run)
        {
            try
            {
                await Task.WhenAll(this.ReadTransportAsync(group, 0, run), this.ReadTransportAsync(group, 1, run)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
            {
                ExtensionErrors.Log("Read Bluetooth devices", ex);
            }
            finally
            {
                Action[]? listeners = null;
                lock (this._gate)
                {
                    if (group.Run == run)
                    {
                        group.Run = null;
                        group.NextScan = DateTimeOffset.UtcNow.AddSeconds(30);
                        if (group.State == BluetoothLoadState.Loading)
                        {
                            group.States.AsSpan().Replace(BluetoothLoadState.Loading, BluetoothLoadState.Failed);
                            listeners = this.GetListeners();
                        }
                    }
                }

                if (listeners is not null)
                {
                    this.Notify(listeners, group.Paired);
                }
            }
        }
    }

    private async Task ReadTransportAsync(Group group, int index, CancellationTokenSource run)
    {
        var le = index == 1;
        Dictionary<string, BluetoothDeviceSnapshot> unconfirmed;
        lock (this._gate)
        {
            if (group.Run != run)
            {
                return;
            }

            unconfirmed = new(StringComparer.OrdinalIgnoreCase);
            if (!group.Paired)
            {
                foreach (var device in group.Rows[index])
                {
                    unconfirmed.TryAdd(device.Id, device);
                }
            }
        }

        BluetoothDeviceSnapshot[] latestNearby = [];

        void ReportNearby(BluetoothDeviceSnapshot[] observed)
        {
            latestNearby = observed;
            this.PublishNearby(group, index, run, IncludeUnconfirmed(unconfirmed, observed));
        }

        BluetoothDeviceSnapshot[]? rows = null;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(run.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(group.Paired ? 8 : 35));
            rows = await BluetoothDevices.ReadAsync(group.Paired, le, ReportNearby, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            ExtensionErrors.Trace("Discover Bluetooth devices", ex);
        }

        Action[] listeners;
        bool changed;
        lock (this._gate)
        {
            if (group.Run != run)
            {
                return;
            }

            var previousState = group.State;
            var previousRows = group.Rows[index];
            group.States[index] = rows is null ? BluetoothLoadState.Failed : BluetoothLoadState.Ready;
            if (!group.Paired)
            {
                group.Rows[index] = rows ?? latestNearby;
            }
            else if (rows is not null)
            {
                group.Rows[index] = KeepPreviousLevels(rows, previousRows, pending: true);
            }

            changed = previousState != group.State || !previousRows.SequenceEqual(group.Rows[index]);
            listeners = changed ? this.GetListeners() : [];
        }

        if (changed)
        {
            this.Notify(listeners, group.Paired);
        }

        if (!group.Paired || rows is null || rows.Length == 0)
        {
            return;
        }

        var enriched = rows;
        try
        {
            enriched = await BluetoothBattery.ReadAsync(rows, le, run.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            ExtensionErrors.Trace("Read Bluetooth battery levels", ex);
        }

        lock (this._gate)
        {
            if (group.Run != run)
            {
                return;
            }

            var resolved = KeepPreviousLevels(enriched, group.Rows[index], pending: false);
            if (group.Rows[index].SequenceEqual(resolved))
            {
                return;
            }

            group.Rows[index] = resolved;
            listeners = this.GetListeners();
        }

        this.Notify(listeners, false);
    }

    private static BluetoothDeviceSnapshot[] KeepPreviousLevels(
        BluetoothDeviceSnapshot[] rows,
        BluetoothDeviceSnapshot[] previous,
        bool pending)
    {
        var levels = new Dictionary<(string, Guid), BluetoothDeviceSnapshot>();
        foreach (var device in previous)
        {
            if (device.BatteryPercent.HasValue || device.ContainerBatteryPercent.HasValue)
            {
                levels.TryAdd((device.Id, device.ContainerId), device);
            }
        }

        if (levels.Count == 0)
        {
            return rows;
        }

        return rows.Select(device =>
        {
            if (!levels.TryGetValue((device.Id, device.ContainerId), out var prior))
            {
                return device;
            }

            var keepTransport = !device.IsConnected || (pending && prior.IsConnected);
            return device with
            {
                BatteryPercent = device.BatteryPercent ?? (keepTransport ? prior.BatteryPercent : null),
                ContainerBatteryPercent = device.ContainerBatteryPercent ?? prior.ContainerBatteryPercent,
            };
        }).ToArray();
    }

    private static BluetoothDeviceSnapshot[] IncludeUnconfirmed(
        Dictionary<string, BluetoothDeviceSnapshot> unconfirmed,
        BluetoothDeviceSnapshot[] observed)
    {
        // Keep previous results visible until this scan has checked them.
        foreach (var device in observed)
        {
            unconfirmed.Remove(device.Id);
        }

        return unconfirmed.Count == 0
            ? observed
            : unconfirmed.Values.Concat(observed).OrderBy(device => device.Id, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private void PublishNearby(Group group, int index, CancellationTokenSource run, BluetoothDeviceSnapshot[] rows)
    {
        Action[] listeners;
        lock (this._gate)
        {
            if (group.Run != run || group.Rows[index].SequenceEqual(rows))
            {
                return;
            }

            group.Rows[index] = rows;
            listeners = this.GetListeners();
        }

        this.Notify(listeners, false);
    }

    private Action[] GetListeners()
    {
        return this._listeners.Select(pair => pair.Value).ToArray();
    }

    private void Notify(Action[] listeners, bool statusChanged)
    {
        foreach (var listener in listeners)
        {
            try
            {
                listener();
            }
            catch (Exception ex)
            {
                ExtensionErrors.Trace("Notify Bluetooth device listener", ex);
            }
        }

        if (statusChanged)
        {
            try
            {
                this.Changed?.Invoke();
            }
            catch (Exception ex)
            {
                ExtensionErrors.Trace("Notify Bluetooth status listeners", ex);
            }
        }
    }

    private sealed class Group(bool paired)
    {
        internal readonly bool Paired = paired;
        internal readonly BluetoothDeviceSnapshot[][] Rows = [[], []];
        internal readonly BluetoothLoadState[] States = new BluetoothLoadState[2];
        internal CancellationTokenSource? Run;
        internal DateTimeOffset NextScan;

        internal BluetoothLoadState State => this.States.Contains(BluetoothLoadState.Loading) ? BluetoothLoadState.Loading :
            this.States.Contains(BluetoothLoadState.Failed) ? BluetoothLoadState.Failed : BluetoothLoadState.Ready;

        internal BluetoothDeviceSnapshot[] Devices()
        {
            return this.Rows.SelectMany(rows => rows).OrderByDescending(device => device.IsConnected)
                .ThenBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }

        internal void Clear(bool keepRows = false)
        {
            var previous = this.Run;
            this.Run = null;
            previous?.Cancel();
            this.NextScan = default;
            Array.Clear(this.States);
            if (!keepRows)
            {
                this.Rows[0] = this.Rows[1] = [];
            }
        }
    }
}
