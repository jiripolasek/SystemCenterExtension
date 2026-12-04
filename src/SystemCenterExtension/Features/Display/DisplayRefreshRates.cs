// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Windows.Win32;
using Windows.Win32.Graphics.Gdi;

namespace JPSoftworks.SystemCenterExtension;

internal sealed record DisplayRefreshTarget(DisplayAdapterId Adapter, uint Id, string DevicePath, string SourceName, string Name);

internal readonly record struct DisplayRefreshMode(uint Width, uint Height, uint Depth, uint Orientation, uint Flags, uint Rate);

internal static unsafe partial class DisplayControls
{
    internal static DisplayRefreshTarget[] GetRefreshTargets()
    {
        if (!TryQueryActiveDisplayConfig(OnlyActivePaths, null, out var paths, out _))
        {
            return [];
        }

        var targets = new List<DisplayRefreshTarget>();
        foreach (var path in paths)
        {
            if (path.TargetAvailable == 0 || !HasSingleTarget(path, paths) || GetSourceName(path) is not { Length: > 0 } source)
            {
                continue;
            }

            var name = new TargetName { Header = Header<TargetName>(TargetDeviceName, path.TargetAdapter, path.TargetId) };
            if (DisplayConfigGetDeviceInfo(&name.Header) != 0 || ReadName(name.DevicePath, 128) is not { Length: > 0 } devicePath)
            {
                continue;
            }

            var label = GetSourceLabel(path) ?? source;
            var friendlyName = ReadName(name.FriendlyName, 64);
            targets.Add(
                new(
                    path.TargetAdapter, path.TargetId, devicePath, source,
                    string.IsNullOrWhiteSpace(friendlyName) ? label : $"{friendlyName} ({label})"));
        }

        return [.. targets.Distinct()];
    }

    internal static DisplayRefreshMode? GetCurrentRefreshMode(DisplayRefreshTarget target)
    {
        return ReadDisplayMode(target.SourceName, ENUM_DISPLAY_SETTINGS_MODE.ENUM_CURRENT_SETTINGS, out var mode)
            ? RefreshMode(mode)
            : null;
    }

    internal static uint[] GetRefreshRates(DisplayRefreshTarget target, DisplayRefreshMode current)
    {
        var rates = new SortedSet<uint>();
        for (var index = 0u; ReadDisplayMode(target.SourceName, (ENUM_DISPLAY_SETTINGS_MODE)index, out var mode); index++)
        {
            var candidate = RefreshMode(mode);
            if (candidate.Rate > 1 && (candidate with { Rate = current.Rate }) == current)
            {
                rates.Add(candidate.Rate);
            }
        }

        return [.. rates];
    }

    internal static bool SetRefreshRate(DisplayRefreshTarget target, DisplayRefreshMode expected, uint rate, bool save = false)
    {
        if (!GetRefreshTargets().Any(candidate =>
                candidate.Adapter == target.Adapter
                && candidate.Id == target.Id
                && string.Equals(candidate.DevicePath, target.DevicePath, StringComparison.OrdinalIgnoreCase)
                && string.Equals(candidate.SourceName, target.SourceName, StringComparison.OrdinalIgnoreCase))
            || !ReadDisplayMode(target.SourceName, ENUM_DISPLAY_SETTINGS_MODE.ENUM_CURRENT_SETTINGS, out var mode)
            || RefreshMode(mode) != expected)
        {
            return false;
        }

        mode.dmDisplayFrequency = rate;
        mode.dmFields = DEVMODE_FIELD_FLAGS.DM_DISPLAYFREQUENCY;
        fixed (char* name = target.SourceName)
        {
            if (PInvoke.ChangeDisplaySettingsEx(name, &mode, default, CDS_TYPE.CDS_TEST, null) != 0)
            {
                return false;
            }

            var flags = save ? CDS_TYPE.CDS_UPDATEREGISTRY : 0;
            return PInvoke.ChangeDisplaySettingsEx(name, &mode, default, flags, null) == 0;
        }
    }

    private static DisplayRefreshMode RefreshMode(DEVMODEW mode)
    {
        return new(
            mode.dmPelsWidth, mode.dmPelsHeight, mode.dmBitsPerPel, (uint)mode.Anonymous1.Anonymous2.dmDisplayOrientation,
            mode.Anonymous2.dmDisplayFlags, mode.dmDisplayFrequency);
    }

    private static bool ReadDisplayMode(string source, ENUM_DISPLAY_SETTINGS_MODE index, out DEVMODEW mode)
    {
        var settings = new DEVMODEW { dmSize = (ushort)sizeof(DEVMODEW) };
        bool success;
        fixed (char* name = source)
        {
            success = PInvoke.EnumDisplaySettingsEx(name, index, &settings, 0);
        }

        mode = settings;
        return success;
    }
}
