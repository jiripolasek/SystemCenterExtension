// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class PeripheralBatteriesPage : SystemCenterListPage, IDisposable
{
    private const string Results = "Last check";
    private readonly Lock _gate = new();
    private readonly ListItem _check;
    private readonly Func<CancellationToken, Task<PeripheralBatteryScan>> _read;
    private CancellationTokenSource? _pending;
    private PeripheralBatteryScan? _scan;
    private bool _disposed;

    internal PeripheralBatteriesPage(SystemCenterService service)
        : this(service, LogitechReceiver.ReadAsync)
    {
    }

    internal PeripheralBatteriesPage(SystemCenterService service, Func<CancellationToken, Task<PeripheralBatteryScan>> read)
        : base(service)
    {
        this._read = read;
        this.Id = CommandIds.Pages.PeripheralBatteries;
        this.Title = "Peripheral batteries";
        this.Name = "Open";
        this.PlaceholderText = "Search peripheral batteries";
        this.Icon = Icons.BatteryOutline;
        this._check = ActionItem(
            "Check Logitech batteries", "Read from a Logitech Unifying USB receiver (C52B)", "Actions", "Check batteries", this.Check,
            Icons.Refresh);
    }

    public void Dispose()
    {
        lock (this._gate)
        {
            this._disposed = true;
            this._pending?.Cancel();
        }
    }

    public override IListItem[] GetItems()
    {
        lock (this._gate)
        {
            if (this._pending is not null)
            {
                return [this._check, StatusItem("Checking batteries...", string.Empty, Results, Icons.Refresh)];
            }

            if (this._scan is not { } scan)
            {
                return [this._check];
            }

            var items = new List<IListItem> { this._check, SeparatorItem(Results) };
            foreach (var reading in scan.Readings)
            {
                var level = reading.Percent is { } percent ? $"{percent}%" : reading.Level;
                var subtitle = string.Join(" - ", new[] { level, reading.ChargeStatus }.Where(value => value is not null));
                var icon = reading.Percent is { } charge ? Icons.BatteryLevel(charge) : Icons.BatteryOutline;
                var row = StatusItem(reading.Name, subtitle, Results, icon);
                UpdatePercentageMeter(row, reading.Percent);
                items.Add(row);
            }

            if (scan.Message is { } message)
            {
                items.Add(StatusItem("Logitech Unifying", message, Results, Icons.BatteryOutline));
            }

            return [.. items];
        }
    }

    private CommandResult Check()
    {
        CancellationTokenSource pending;
        lock (this._gate)
        {
            if (this._disposed || this._pending is not null)
            {
                return CommandResult.KeepOpen();
            }

            this._pending = pending = new();
        }

        ExtensionErrors.RunCallback("Refresh peripheral batteries", this.RefreshSoft);
        _ = Task.Run(() => this.ReadAsync(pending));
        return CommandResult.KeepOpen();
    }

    private async Task ReadAsync(CancellationTokenSource pending)
    {
        PeripheralBatteryScan? scan = null;
        try
        {
            scan = await this._read(pending.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            ExtensionErrors.Log("Read peripheral batteries", ex);
            scan = new([], "Windows could not read peripheral batteries.");
        }
        finally
        {
            bool refresh;
            lock (this._gate)
            {
                this._pending = null;
                this._scan = scan;
                refresh = !this._disposed;
            }

            pending.Dispose();
            if (refresh)
            {
                ExtensionErrors.RunCallback("Refresh peripheral batteries", this.RefreshSoft);
            }
        }
    }
}
