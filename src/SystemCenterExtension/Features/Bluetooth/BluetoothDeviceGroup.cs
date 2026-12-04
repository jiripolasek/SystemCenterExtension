// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

namespace JPSoftworks.SystemCenterExtension;

internal sealed class BluetoothDeviceGroup
{
    internal string Id { get; }

    internal string Name { get; }

    internal BluetoothDeviceKind Kind { get; }

    internal BluetoothDeviceSnapshot[] Endpoints { get; }

    internal bool IsConnected { get; }

    internal bool IsPaired { get; }

    internal string Technology { get; }

    internal string Status { get; }

    internal int? ContainerBattery => BluetoothBattery.SelectLevel(
        [],
        this.Endpoints.Where(endpoint => endpoint.ContainerBatteryPercent.HasValue)
            .Select(endpoint => endpoint.ContainerBatteryPercent!.Value));

    internal BluetoothDeviceGroup(IGrouping<string, BluetoothDeviceSnapshot> group)
    {
        this.Id = group.Key;
        this.Endpoints = group.OrderBy(endpoint => endpoint.Technology, StringComparer.Ordinal)
            .ThenBy(endpoint => endpoint.Id, StringComparer.OrdinalIgnoreCase).ToArray();
        this.Name = this.Endpoints.OrderBy(endpoint => endpoint.Name == "Unnamed Bluetooth device")
            .ThenByDescending(endpoint => endpoint.IsPaired).First().Name;
        this.Kind = this.Endpoints.Select(endpoint => endpoint.Kind).FirstOrDefault(kind => kind != BluetoothDeviceKind.Unknown);
        this.IsConnected = this.Endpoints.Any(endpoint => endpoint.IsConnected);
        this.IsPaired = this.Endpoints.Any(endpoint => endpoint.IsPaired);
        this.Technology = string.Join(" + ", this.Endpoints.Select(endpoint => endpoint.Technology).Distinct());
        var nearby = this.Endpoints.Any(endpoint => endpoint.Subtitle is "Paired, nearby" or "Detected");
        this.Status = this.IsConnected ? "Connected" : !this.IsPaired ? "Detected" : nearby ? "Paired, nearby" : "Paired";
    }

    internal BatteryTag? GetBatteryTag()
    {
        var reports = this.Endpoints.Where(endpoint => endpoint.IsConnected && endpoint.BatteryPercent.HasValue).ToArray();
        if (reports.Length == 0)
        {
            return null;
        }

        var levels = reports.Select(endpoint => endpoint.BatteryPercent!.Value).ToArray();
        var low = levels.Min();
        var high = levels.Max();
        var text = low == high ? $"{low}%" : $"{low}\u2013{high}%";
        var toolTip = string.Join("\n", reports.Select(endpoint => $"{endpoint.Technology} - {endpoint.BatteryPercent}%").Distinct());
        return new BatteryTag(text, toolTip, low);
    }

    internal sealed record BatteryTag(string Text, string ToolTip, int IconPercent);
}
