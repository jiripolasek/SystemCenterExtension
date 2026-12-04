// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Runtime.InteropServices;

namespace JPSoftworks.SystemCenterExtension;

internal static partial class NightLight
{
    private const string SettingId = "SystemSettings_Display_BlueLight_ManualToggleQuickAction";

    internal static string Toggle(Func<string> settingsFallback)
    {
        return TryToggle() ?? settingsFallback();
    }

    private static string? TryToggle()
    {
        using var setting = WindowsBooleanSetting.Open(SettingId, GetSetting, "Night light");
        using var valueName = new WinRtString("Value");
        var name = valueName.Handle;
        if (setting.WaitForState(name, TimeSpan.FromSeconds(1)) is not bool current)
        {
            return null;
        }

        var target = !current;
        var result = setting.Write(name, target);
        if (setting.WaitForState(name, TimeSpan.FromSeconds(2), target).HasValue)
        {
            return target ? "Night light is on." : "Night light is off.";
        }

        return result < 0
            ? $"Windows could not confirm the change to Night light (0x{result:X8})."
            : "Windows did not confirm the change to Night light.";
    }

    [LibraryImport("SettingsHandlers_Display.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetSetting(nint settingId, out nint setting);
}
