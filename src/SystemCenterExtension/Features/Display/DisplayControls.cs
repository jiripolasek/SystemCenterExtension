// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;
using Windows.Graphics.Display;

namespace JPSoftworks.SystemCenterExtension;

internal enum HdrAvailability
{
    Unknown,
    Unsupported,
    LimitedByPolicy,
    Supported,
}

internal sealed record DisplayHdrTarget(DisplayAdapterId Adapter, uint Id, string DevicePath, string Name, HdrState Hdr);

internal readonly record struct HdrState(HdrAvailability Availability, bool Enabled = false, bool Active = false);

internal readonly record struct PresentationState(bool? Enabled, string? UnavailableReason = null);

internal static unsafe partial class DisplayControls
{
    private const uint AdvancedColorSupported = 1u << 0;
    private const uint AdvancedColorEnabled = 1u << 1;
    private const uint WideColorEnforced = 1u << 2;
    private const uint ColorLimitedByPolicy = 1u << 3;
    private const uint HdrSupported = 1u << 4;
    private const uint HdrUserEnabled = 1u << 5;
    private const uint HdrColorMode = 2;
    private const string PresentationPolicy = @"Software\Microsoft\Windows\CurrentVersion\Policies\PresentationSettings";
    private static readonly string PresentationSettings = Path.Combine(Environment.SystemDirectory, "PresentationSettings.exe");

    public static bool CanTurnOffDisplays => GetSystemMetrics(0x1000) == 0;

    public static DisplayTopology? GetDisplayTopology()
    {
        var topology = default(DisplayTopology);
        if (!TryQueryActiveDisplayConfig(DatabaseCurrent, &topology, out var paths, out _) || paths.IsEmpty)
        {
            return null;
        }

        return topology switch
        {
            DisplayTopology.Internal or DisplayTopology.Duplicate or DisplayTopology.Extend or DisplayTopology.External => topology,
            _ => null,
        };
    }

    public static List<DisplayHdrTarget>? GetActiveTargets()
    {
        if (!TryQueryActiveDisplayConfig(OnlyActivePaths, null, out var activePaths, out var modes))
        {
            return null;
        }

        var targets = new List<DisplayHdrTarget>();
        foreach (var path in activePaths)
        {
            if (path.TargetAvailable == 0 || targets.Any(target => target.Adapter == path.TargetAdapter && target.Id == path.TargetId))
            {
                continue;
            }

            var name = new TargetName { Header = Header<TargetName>(TargetDeviceName, path.TargetAdapter, path.TargetId) };
            var named = DisplayConfigGetDeviceInfo(&name.Header) == 0;
            var friendlyName = named ? ReadName(name.FriendlyName, 64) : string.Empty;
            var devicePath = named ? ReadName(name.DevicePath, 128) : string.Empty;
            var display = GetSourceLabel(path) ?? $"Display {targets.Count + 1}";
            if (name.ConnectorInstance != 0 && !HasSingleTarget(path, activePaths))
            {
                display += $", connector {name.ConnectorInstance}";
            }

            var label = string.IsNullOrWhiteSpace(friendlyName) ? display : $"{friendlyName} ({display})";
            var color = GetHdrState(path, modes, activePaths);
            targets.Add(new(path.TargetAdapter, path.TargetId, devicePath, label, color));
        }

        var duplicates = targets.GroupBy(target => target.Name, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1);
        foreach (var group in duplicates.ToArray())
        {
            var index = 0;
            foreach (var target in group)
            {
                targets[targets.IndexOf(target)] = target with { Name = $"{target.Name} ({++index} of {group.Count()})" };
            }
        }

        return targets;
    }

    private static bool TryQueryActiveDisplayConfig(
        uint flags,
        DisplayTopology* topology,
        out ReadOnlySpan<DisplayPath> paths,
        out ReadOnlySpan<DisplayMode> modes)
    {
        paths = [];
        modes = [];
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (GetDisplayConfigBufferSizes(flags, out var pathCount, out var modeCount) != 0)
            {
                return false;
            }

            if (pathCount == 0)
            {
                return true;
            }

            var pathArray = new DisplayPath[pathCount];
            var modeArray = new DisplayMode[Math.Max(modeCount, 1u)];
            int result;
            fixed (DisplayPath* pathBuffer = pathArray)
            fixed (DisplayMode* modeBuffer = modeArray)
            {
                result = QueryDisplayConfig(flags, ref pathCount, pathBuffer, ref modeCount, modeBuffer, topology);
            }

            if (result == InsufficientBuffer)
            {
                continue;
            }

            if (result != 0)
            {
                return false;
            }

            paths = pathArray.AsSpan(0, (int)pathCount);
            modes = modeArray.AsSpan(0, (int)modeCount);
            return true;
        }

        return false;
    }

    public static string SetHdrEnabled(DisplayHdrTarget target, bool enabled)
    {
        var current = GetActiveTargets()?.FirstOrDefault(candidate =>
            candidate.Adapter == target.Adapter
            && candidate.Id == target.Id
            && string.Equals(candidate.DevicePath, target.DevicePath, StringComparison.OrdinalIgnoreCase));
        if (current is null)
        {
            return "The display configuration changed. Choose an active display.";
        }

        if (current.Hdr.Availability != HdrAvailability.Supported || current.DevicePath.Length == 0)
        {
            return $"Windows cannot change HDR on {current.Name} right now.";
        }

        if (current.Hdr.Enabled == enabled)
        {
            return $"HDR is already {(enabled ? "enabled" : "disabled")} for {current.Name}.";
        }

        var type = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100) ? SetHdr : SetAdvancedColor;
        var setting = new ColorSetting { Header = Header<ColorSetting>(type, current.Adapter, current.Id), Enabled = enabled ? 1u : 0u };
        var result = DisplayConfigSetDeviceInfo(&setting.Header);
        return result == 0
            ? $"Requested HDR {(enabled ? "on" : "off")} for {current.Name}."
            : $"Windows could not change HDR on {current.Name}. {new Win32Exception(result).Message}";
    }

    private static HdrState GetHdrState(DisplayPath path, ReadOnlySpan<DisplayMode> modes, ReadOnlySpan<DisplayPath> paths)
    {
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100))
        {
            var info = new AdvancedColor2();
            info.Color.Header = Header<AdvancedColor2>(GetAdvancedColor2, path.TargetAdapter, path.TargetId);
            if (DisplayConfigGetDeviceInfo(&info.Color.Header) != 0)
            {
                return new(HdrAvailability.Unknown);
            }

            return DecodeHdrState(info.Color.Flags, info.ActiveColorMode);
        }

        var legacy = new AdvancedColor { Header = Header<AdvancedColor>(GetAdvancedColor, path.TargetAdapter, path.TargetId) };
        if (DisplayConfigGetDeviceInfo(&legacy.Header) != 0)
        {
            return new(HdrAvailability.Unknown);
        }

        if ((legacy.Flags & AdvancedColorSupported) == 0 || (legacy.Flags & WideColorEnforced) != 0)
        {
            return new(HdrAvailability.Unsupported);
        }

        var active = (legacy.Flags & AdvancedColorEnabled) != 0;
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
        {
            // These releases support both HDR and wide-gamut SDR through the legacy color API.
            if (path.SourceModeIndex >= modes.Length || !HasSingleTarget(path, paths))
            {
                return new(HdrAvailability.Unknown);
            }

            var mode = modes[(int)path.SourceModeIndex];
            var monitor = mode.Type == 1 && mode.Adapter == path.SourceAdapter && mode.Id == path.SourceId
                ? MonitorFromPoint(mode.SourcePosition, 0)
                : 0;
            if (monitor == 0)
            {
                return new(HdrAvailability.Unknown);
            }

            try
            {
                var color = DisplayInformationInterop.GetForMonitor(monitor).GetAdvancedColorInfo();
                if (!color.IsAdvancedColorKindAvailable(AdvancedColorKind.HighDynamicRange))
                {
                    return new(HdrAvailability.Unsupported);
                }

                active = color.CurrentAdvancedColorKind == AdvancedColorKind.HighDynamicRange;
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or UnauthorizedAccessException
                                           or TypeInitializationException or NotSupportedException or InvalidCastException
                                           or ArgumentException)
            {
                return new(HdrAvailability.Unknown);
            }
        }

        return new(
            (legacy.Flags & ColorLimitedByPolicy) != 0 ? HdrAvailability.LimitedByPolicy : HdrAvailability.Supported, active, active);
    }

    internal static HdrState DecodeHdrState(uint flags, uint activeColorMode)
    {
        var availability = (flags & HdrSupported) == 0 ? HdrAvailability.Unsupported :
            (flags & ColorLimitedByPolicy) != 0 ? HdrAvailability.LimitedByPolicy : HdrAvailability.Supported;
        return new(availability, (flags & HdrUserEnabled) != 0, activeColorMode == HdrColorMode);
    }

    private static bool HasSingleTarget(DisplayPath selected, ReadOnlySpan<DisplayPath> paths)
    {
        foreach (var path in paths)
        {
            if (path.TargetAvailable != 0
                && path.SourceAdapter == selected.SourceAdapter
                && path.SourceId == selected.SourceId
                && (path.TargetAdapter != selected.TargetAdapter || path.TargetId != selected.TargetId))
            {
                return false;
            }
        }

        return true;
    }

    private static DeviceHeader Header<T>(uint type, DisplayAdapterId adapter, uint id)
        where T : unmanaged
    {
        return new() { Type = type, Size = (uint)sizeof(T), Adapter = adapter, Id = id };
    }

    private static string ReadName(char* data, int length)
    {
        var chars = new ReadOnlySpan<char>(data, length);
        var end = chars.IndexOf('\0');
        return (end < 0 ? chars : chars[..end]).ToString();
    }

    private static string? GetSourceLabel(DisplayPath path)
    {
        const string prefix = @"\\.\DISPLAY";
        var name = GetSourceName(path);
        return name is not null
               && name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
               && uint.TryParse(name.AsSpan(prefix.Length), out var number)
            ? $"Display {number}"
            : null;
    }

    private static string? GetSourceName(DisplayPath path)
    {
        var source = new SourceName { Header = Header<SourceName>(SourceDeviceName, path.SourceAdapter, path.SourceId) };
        return DisplayConfigGetDeviceInfo(&source.Header) == 0 ? ReadName(source.GdiDeviceName, 32) : null;
    }

    public static bool TurnOffDisplays()
    {
        return CanTurnOffDisplays && NativeMethods.PostMessage(0xffff, 0x0112, 0xf170, 2);
    }

    public static PresentationState GetPresentationState()
    {
        if (!File.Exists(PresentationSettings))
        {
            return new(null, "Windows Presentation Settings is unavailable on this installation.");
        }

        try
        {
            if (Registry.GetValue(@"HKEY_LOCAL_MACHINE\" + PresentationPolicy, "NoPresentationSettings", null) is 1
                || Registry.GetValue(@"HKEY_CURRENT_USER\" + PresentationPolicy, "NoPresentationSettings", null) is 1)
            {
                return new(null, "Windows Presentation Settings is disabled by policy.");
            }

            if (SLGetWindowsInformationDWORD("MobilePCPresentationSettings-EnablePresentationSettings", out var licensed) == 0
                && licensed == 0)
            {
                return new(null, "Windows Presentation Settings is unavailable on this edition.");
            }

            if (PowerDeterminePlatformRole() != 2
                && GetPwrCapabilities(out var power) != 0
                && (power.BatteriesPresent == 0 || power.BatteriesAreShortTerm != 0)
                && Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\MobilePC\AdaptableSettings", "SkipBatteryCheck", null) is not 1)
            {
                return new(null, "Windows Presentation Settings is unavailable on this PC.");
            }
        }
        catch (Exception ex) when (ex is IOException or SecurityException or UnauthorizedAccessException)
        {
            return new(null, "Windows could not read presentation settings.");
        }

        if (SHQueryUserNotificationState(out var state) != 0)
        {
            return new(null);
        }

        return new(state switch { 4 => true, 5 or 6 => false, _ => null });
    }

    public static string SetPresentationMode(bool enabled)
    {
        var state = GetPresentationState();
        if (state.UnavailableReason is { } reason)
        {
            return reason;
        }

        if (state.Enabled == enabled)
        {
            return $"Presentation mode is already {(enabled ? "on" : "off")}.";
        }

        try
        {
            using var process = Process.Start(
                new ProcessStartInfo(PresentationSettings, enabled ? "/start" : "/stop") { UseShellExecute = false });
            if (process is not null)
            {
                return enabled ? "Requested presentation mode." : "Requested the end of presentation mode.";
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return $"Windows could not change presentation mode. {ex.Message}";
        }

        return "Windows could not open Presentation Settings.";
    }
}
