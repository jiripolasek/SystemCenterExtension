// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Diagnostics;
using System.Globalization;
using WmiLight;

namespace JPSoftworks.SystemCenterExtension;

internal sealed record BrightnessTarget(string Instance, int Current, byte[] Levels);

internal static class DisplayBrightness
{
    private const string Namespace = @"ROOT\WMI";
    private const string ReadQuery = "SELECT InstanceName, CurrentBrightness, Level FROM WmiMonitorBrightness WHERE Active = TRUE";
    private const string MethodsQuery = "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active = TRUE";

    internal static BrightnessTarget[]? Read()
    {
        try
        {
            using var connection = new WmiConnection(Namespace);
            var targets = new List<BrightnessTarget>();
            foreach (var panel in connection.CreateQuery(ReadQuery))
            {
                using (panel)
                {
                    if (panel["InstanceName"] is string id
                        && panel["CurrentBrightness"] is byte current
                        && current <= 100
                        && panel["Level"] is byte[] levels
                        && levels.Any(level => level <= 100))
                    {
                        targets.Add(new(id, current, levels.Where(level => level <= 100).ToArray()));
                    }
                }
            }

            if (targets.Count == 0)
            {
                return [];
            }

            var writable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var method in connection.CreateQuery(MethodsQuery))
            {
                using (method)
                {
                    if (method["InstanceName"] is string id)
                    {
                        writable.Add(id);
                    }
                }
            }

            return targets.Where(t => writable.Contains(t.Instance)).OrderBy(t => t.Instance, StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (WmiException ex) when (ex.HResult is unchecked((int)0x80041010) or unchecked((int)0x8004100C))
        {
            return [];
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            return null;
        }
    }

    internal static string Summary(BrightnessTarget[]? targets)
    {
        return targets switch
        {
            null => "Brightness status unavailable",
            [] => "No adjustable displays",
            [var target] => $"{target.Current}%",
            _ => $"{targets.Length} adjustable displays",
        };
    }

    internal static (bool Success, string Message) Set(string instance, int percent)
    {
        if (percent is < 0 or > 100)
        {
            return (false, "Enter a whole number from 0 to 100.");
        }

        var target = Read()?.FirstOrDefault(t => string.Equals(t.Instance, instance, StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            return (false, "This display is no longer available for brightness control.");
        }

        var level = target.Levels.MinBy(value => Math.Abs(value - percent));
        if (level != target.Current)
        {
            using var connection = new WmiConnection(Namespace);
            var applied = false;
            foreach (var device in connection.CreateQuery(MethodsQuery))
            {
                using (device)
                {
                    if (!string.Equals(device["InstanceName"] as string, instance, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    using var method = device.GetMethod("WmiSetBrightness");
                    using var input = method.CreateInParameters();
                    input.SetPropertyValue("Timeout", "0");
                    input.SetPropertyValue("Brightness", level.ToString(CultureInfo.InvariantCulture));
                    var result = device.ExecuteMethod<uint>(method, input, out var output);
                    using (output)
                    {
                        applied = result == 0;
                    }

                    break;
                }
            }

            if (!applied)
            {
                return (false, "Windows could not set the brightness of this display.");
            }

            var timer = Stopwatch.StartNew();
            while (Read()?.Any(t => string.Equals(t.Instance, instance, StringComparison.OrdinalIgnoreCase) && t.Current == level) != true)
            {
                if (timer.Elapsed >= TimeSpan.FromSeconds(2))
                {
                    return (false, "Windows did not confirm the brightness change.");
                }

                Thread.Sleep(150);
            }
        }

        return (true, level == percent ? $"Brightness is {level}%." : $"Brightness is {level}%, the nearest supported level.");
    }
}
