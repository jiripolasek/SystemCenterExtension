// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Text;

namespace JPSoftworks.SystemCenterExtension;

internal sealed record PeripheralBatteryReading(string Name, int? Percent, string? Level, string? ChargeStatus);

internal sealed class LogitechBattery(Func<byte[], CancellationToken, Task<byte[]?>> exchange)
{
    internal const byte ShortReportId = 0x10;
    internal const byte LongReportId = 0x11;
    internal const int ShortReportLength = 7;
    internal const int LongReportLength = 20;

    private const byte ReceiverAddress = 0xFF;
    private const byte ReadLongRegister = 0x83;
    private const byte PairingInformation = 0xB5;
    private const ushort UnifiedBattery = 0x1004;
    private const ushort BatteryLevelStatus = 0x1000;
    private byte _softwareId = (byte)Random.Shared.Next(1, 16);

    internal async Task ReadAsync(List<PeripheralBatteryReading> readings, CancellationToken cancellation)
    {
        for (byte slot = 1; slot <= 6; slot++)
        {
            // Read the stored name first so empty slots receive no peripheral requests.
            var name = await exchange(
            [
                ShortReportId, ReceiverAddress, ReadLongRegister, PairingInformation,
                (byte)(0x40 + slot - 1), 0, 0
            ], cancellation).ConfigureAwait(false);
            if (name is null)
            {
                continue;
            }

            var feature = await this.GetFeatureAsync(slot, UnifiedBattery, cancellation).ConfigureAwait(false);
            var unified = feature is > 0;
            if (feature == 0)
            {
                feature = await this.GetFeatureAsync(slot, BatteryLevelStatus, cancellation).ConfigureAwait(false);
            }

            if (feature is not (> 0 and < 0x80))
            {
                continue;
            }

            var capabilities = await this.RequestAsync(slot, feature.Value, unified ? 0 : 1, 0, 0, cancellation).ConfigureAwait(false);
            if (capabilities is null)
            {
                continue;
            }

            var status = await this.RequestAsync(slot, feature.Value, unified ? 1 : 0, 0, 0, cancellation).ConfigureAwait(false);
            if (status is not null && DecodeBattery(DeviceName(name, slot), unified, capabilities, status) is { } reading)
            {
                readings.Add(reading);
            }
        }
    }

    private async Task<byte?> GetFeatureAsync(byte slot, ushort feature, CancellationToken cancellation)
    {
        var response = await this.RequestAsync(slot, 0, 0, (byte)(feature >> 8), (byte)feature, cancellation).ConfigureAwait(false);
        return response?[4];
    }

    private Task<byte[]?> RequestAsync(byte slot, byte feature, int function, byte first, byte second, CancellationToken cancellation)
    {
        this._softwareId = (byte)((this._softwareId % 15) + 1);
        return exchange([ShortReportId, slot, feature, (byte)((function << 4) | this._softwareId), first, second, 0], cancellation);
    }

    internal static bool MatchesResponse(byte[] request, byte[] response)
    {
        if (response.Length is not (ShortReportLength or LongReportLength)
            || response[0] != (response.Length == ShortReportLength ? ShortReportId : LongReportId)
            || response[1] != request[1])
        {
            return false;
        }

        if (IsErrorResponse(response))
        {
            return response[3] == request[2] && response[4] == request[3];
        }

        return response[2] == request[2]
               && response[3] == request[3]
               && (request[1] != ReceiverAddress || (response.Length == LongReportLength && response[4] == request[4]));
    }

    internal static bool IsErrorResponse(byte[] response)
    {
        return response[2] is 0x8F or 0xFF;
    }

    private static string DeviceName(byte[] response, byte slot)
    {
        var name = response[5] is > 0 and <= 14 ? Encoding.UTF8.GetString(response, 6, response[5]).Trim() : string.Empty;
        return name.Length == 0 || name.Any(char.IsControl) ? $"Logitech device (slot {slot})" : name;
    }

    private static PeripheralBatteryReading? DecodeBattery(string name, bool unified, byte[] capabilities, byte[] status)
    {
        var charge = status[6] switch
        {
            1 or 2 => "Charging",
            3 => "Fully charged",
            4 when !unified => "Charging",
            4 when unified => "Charging error",
            5 or 6 or 7 when !unified => "Charging error",
            _ => null,
        };

        if (status[6] > (unified ? 4 : 7))
        {
            return null;
        }

        if (unified)
        {
            var percent = (capabilities[5] & 0x02) != 0 && status[4] <= 100 ? (int?)status[4] : null;
            var level = (status[5] & capabilities[4] & 0x0F) switch
            {
                1 => "Critical",
                2 => "Low",
                4 => "Good",
                8 => "Full",
                _ => null,
            };
            return ToReading(name, percent, level, charge);
        }

        var supportsPercentage = capabilities[4] is >= 10 and <= 100 && (capabilities[5] & 0x02) != 0;
        int? reported = status[4] is > 0 and <= 100 ? status[4] : null;
        var batteryLevel = reported switch
        {
            <= 10 => "Critical",
            <= 30 => "Low",
            <= 80 => "Good",
            <= 100 => "Full",
            _ => null,
        };
        return ToReading(name, supportsPercentage ? reported : null, batteryLevel, charge);
    }

    private static PeripheralBatteryReading? ToReading(string name, int? percent, string? level, string? charge)
    {
        return percent is null && level is null && charge is null ? null : new(name, percent, level, charge);
    }
}
