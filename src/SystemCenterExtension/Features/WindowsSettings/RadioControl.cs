// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Diagnostics;
using Windows.Devices.Radios;

namespace JPSoftworks.SystemCenterExtension;

internal static class RadioControl
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    internal static string Name(RadioKind kind)
    {
        return kind switch
        {
            RadioKind.WiFi => "Wi-Fi",
            RadioKind.Bluetooth => "Bluetooth",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    internal static async Task<Status> ReadStatusAsync(RadioKind kind)
    {
        try
        {
            var radios = await GetRadiosAsync(kind).ConfigureAwait(false);
            var states = radios.Select(radio => radio.State).ToArray();
            var target = ToggleTarget(states);
            return new Status(Describe(Name(kind), states), target)
            {
                IsMixed = target == RadioState.Off && states.Contains(RadioState.Off),
            };
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            return new Status("Status unavailable", null);
        }
    }

    internal static string Describe(string name, RadioState[] states)
    {
        if (states.Length == 0)
        {
            return $"No {name} radio";
        }

        var on = states.Count(state => state == RadioState.On);
        var off = states.Count(state => state == RadioState.Off);
        if (on + off == 0)
        {
            return states.All(state => state == RadioState.Disabled) ? "Disabled" : "Status unavailable";
        }

        var status = on == 0 ? "Off" : off == 0 ? "On" : "Mixed";
        return on + off == states.Length ? status : $"{status} ({on + off} of {states.Length} radios adjustable)";
    }

    internal static RadioState? ToggleTarget(RadioState[] states)
    {
        return states.Contains(RadioState.On) ? RadioState.Off : states.Contains(RadioState.Off) ? RadioState.On : null;
    }

    internal static async Task<string> SetEnabledAsync(RadioKind kind, bool? enabled)
    {
        var name = Name(kind);
        try
        {
            var radios = await GetRadiosAsync(kind).ConfigureAwait(false);
            var states = radios.Select(radio => radio.State).ToArray();
            if (ToggleTarget(states) is not RadioState toggleTarget)
            {
                return Describe(name, states);
            }

            var target = enabled switch { true => RadioState.On, false => RadioState.Off, null => toggleTarget };
            if (!states.Contains(target == RadioState.On ? RadioState.Off : RadioState.On))
            {
                return $"{name}: {Describe(name, states)}.";
            }

            var access = await Radio.RequestAccessAsync().AsTask().ConfigureAwait(false);
            if (access != RadioAccessStatus.Allowed)
            {
                return AccessMessage(name, access);
            }

            var adjustable = radios.Where((_, i) => states[i] is RadioState.On or RadioState.Off).ToArray();
            foreach (var radio in adjustable)
            {
                if (radio.State == target)
                {
                    continue;
                }

                var result = await radio.SetStateAsync(target).AsTask().WaitAsync(Timeout).ConfigureAwait(false);
                if (result != RadioAccessStatus.Allowed)
                {
                    return AccessMessage(name, result);
                }
            }

            // An accepted request can leave the radio in its previous state.
            var elapsed = Stopwatch.StartNew();
            while (!adjustable.All(radio => radio.State == target))
            {
                if (elapsed.Elapsed >= Timeout)
                {
                    return $"Windows did not confirm the {name} change.";
                }

                await Task.Delay(100).ConfigureAwait(false);
            }

            return $"{name}: {Describe(name, radios.Select(radio => radio.State).ToArray())}.";
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            ExtensionErrors.Log($"Change {name} state", ex);
            return $"Windows could not confirm the {name} change.";
        }
    }

    private static async Task<Radio[]> GetRadiosAsync(RadioKind kind)
    {
        using var timeout = new CancellationTokenSource(Timeout);
        var radios = await Radio.GetRadiosAsync().AsTask(timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(false);
        var matches = radios.Where(radio => radio.Kind == kind);
        return kind == RadioKind.Bluetooth ? [.. matches.Take(1)] : [.. matches];
    }

    private static string AccessMessage(string name, RadioAccessStatus access)
    {
        return access switch
        {
            RadioAccessStatus.DeniedByUser => $"Permission to change {name} was denied.",
            RadioAccessStatus.DeniedBySystem => $"Windows policy or hardware blocks the {name} change.",
            _ => $"Windows did not grant access to change {name}.",
        };
    }

    internal readonly record struct Status(string Description, RadioState? ToggleTarget)
    {
        internal bool IsMixed { get; init; }

        internal bool? IsOn => this.ToggleTarget switch
        {
            RadioState.On => false,
            RadioState.Off when !this.IsMixed => true,
            _ => null,
        };
    }
}
