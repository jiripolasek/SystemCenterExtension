// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Runtime.InteropServices;

namespace JPSoftworks.SystemCenterExtension;

internal static partial class ScreenTint
{
    internal const string SettingsUri = "ms-settings:easeofaccess-screentint";

    private const string SettingId = "SystemSettings_Accessibility_ScreenTint_IsEnabled";
    private static readonly Lock ChangeGate = new();

    internal static bool? ReadState()
    {
        using var setting = Open();
        using var valueName = new WinRtString("Value");
        return setting.Read(valueName.Handle);
    }

    internal static string SetEnabled(bool enabled)
    {
        lock (ChangeGate)
        {
            return SetEnabledCore(enabled);
        }
    }

    private static string SetEnabledCore(bool enabled)
    {
        using var setting = Open();
        using var valueName = new WinRtString("Value");
        var name = valueName.Handle;
        if (setting.WaitForState(name, TimeSpan.FromSeconds(1)) is not bool current)
        {
            return "Screen tint is unavailable on this Windows build.";
        }

        var message = enabled ? "Screen tint is on." : "Screen tint is off.";
        if (current == enabled)
        {
            return message;
        }

        var result = setting.Write(name, enabled);
        if (setting.WaitForState(name, TimeSpan.FromSeconds(2), enabled).HasValue)
        {
            return message;
        }

        return result < 0 ? $"Windows could not change Screen tint (0x{result:X8})." : "Windows did not confirm the change to Screen tint.";
    }

    private static WindowsBooleanSetting Open()
    {
        return OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100)
            ? WindowsBooleanSetting.Open(SettingId, GetSetting, "Screen tint")
            : default;
    }

    [LibraryImport("SettingsHandlers_nt.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetSetting(nint settingId, out nint setting);
}
