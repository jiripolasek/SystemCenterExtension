// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Windows.Devices.Enumeration;

namespace JPSoftworks.SystemCenterExtension;

internal static class BluetoothBattery
{
    internal const string BatteryLife = "System.Devices.BatteryLife";
    private const string DriverLevel = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    private const string Container = "System.Devices.ContainerId";
    private const string Parent = "System.Devices.Parent";
    private static readonly string[] NodeProperties = [Container, DriverLevel, BatteryLife, Parent];
    private static readonly Guid SystemContainer = new("00000000-0000-0000-ffff-ffffffffffff");

    internal static bool HasContainer(Guid id)
    {
        return id != Guid.Empty && id != SystemContainer;
    }

    internal static int? Percent(object? value)
    {
        return value is byte level and <= 100 ? level : null;
    }

    internal static async Task<BluetoothDeviceSnapshot[]> ReadAsync(
        BluetoothDeviceSnapshot[] devices,
        bool le,
        CancellationToken cancellation)
    {
        var ids = devices.Where(device => device.BatteryPercent is null).Select(device => device.ContainerId).Where(HasContainer).Distinct()
            .ToArray();
        if (ids.Length == 0)
        {
            return devices;
        }

        var reports = new List<(Guid Id, bool? LowEnergy, int Percent)>();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        foreach (var batch in ids.Chunk(16))
        {
            var containers = string.Join(" OR ", batch.Select(id => $"{Container}:=\"{id:B}\""));
            var selector = $"System.Devices.Present:=System.StructuredQueryType.Boolean#True AND ({containers})";
            var nodes = await DeviceInformation.FindAllAsync(selector, NodeProperties, DeviceInformationKind.Device).AsTask(timeout.Token)
                .WaitAsync(timeout.Token).ConfigureAwait(false);
            foreach (var node in nodes)
            {
                var level = Percent(node.Properties.GetValueOrDefault(DriverLevel))
                            ?? Percent(node.Properties.GetValueOrDefault(BatteryLife));
                if (level is not int percent || node.Properties.GetValueOrDefault(Container) is not Guid id)
                {
                    continue;
                }

                var source = IsLowEnergyNode(node.Id) ?? IsLowEnergyNode(node.Properties.GetValueOrDefault(Parent) as string);
                reports.Add((id, source, percent));
            }
        }

        if (reports.Count == 0)
        {
            return devices;
        }

        var byContainer = reports.ToLookup(report => report.Id);
        return devices.Select(device =>
        {
            if (device.BatteryPercent.HasValue)
            {
                return device;
            }

            var candidates = byContainer[device.ContainerId];
            // A report from the other transport alone does not establish this endpoint's level.
            var matching = candidates.Where(report => report.LowEnergy == le).Select(report => report.Percent).ToArray();
            var percent = SelectLevel(
                matching, candidates.Any(report => report.LowEnergy is null) ? candidates.Select(report => report.Percent) : []);
            if (percent is null)
            {
                return device;
            }

            return matching.Length == 0 ? device with { ContainerBatteryPercent = percent } : device with { BatteryPercent = percent };
        }).ToArray();
    }

    private static bool? IsLowEnergyNode(string? id)
    {
        if (id is null)
        {
            return null;
        }

        if (id.StartsWith(@"BTHLE\", StringComparison.OrdinalIgnoreCase)
            || id.StartsWith(@"BTHLEDEVICE\", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (id.StartsWith(@"BTHENUM\", StringComparison.OrdinalIgnoreCase)
            || id.StartsWith(@"BTHHFENUM\", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return null;
    }

    internal static int? SelectLevel(IEnumerable<int> transport, IEnumerable<int> container)
    {
        // Several components can share a container. Show a level only when the reports agree.
        var levels = transport.Distinct().Take(2).ToArray();
        if (levels.Length == 0)
        {
            levels = container.Distinct().Take(2).ToArray();
        }

        return levels.Length == 1 ? levels[0] : null;
    }
}
