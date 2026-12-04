// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

namespace JPSoftworks.SystemCenterExtension;

internal static partial class NativeMethods
{
    [Flags]
    public enum SetDisplayConfigFlags : uint
    {
        SDC_TOPOLOGY_INTERNAL = 0x00000001,
        SDC_TOPOLOGY_CLONE = 0x00000002,
        SDC_TOPOLOGY_EXTEND = 0x00000004,
        SDC_TOPOLOGY_EXTERNAL = 0x00000008,
        SDC_APPLY = 0x00000080,
    }

    public const uint WmSettingChange = 0x001A;
    public const ushort VirtualKeyLeftWindows = 0x5B;
    public const ushort VirtualKeyLeftControl = 0xA2;
    public const ushort VirtualKeyC = 0x43;
    public const ushort VirtualKeyEnter = 0x0D;
    public const ushort VirtualKeyEscape = 0x1B;
    public const ushort VirtualKeyN = 0x4E;
    public const ushort VirtualKeySpace = 0x20;
    public const ushort VirtualKeyTab = 0x09;
    public const uint WmInputLangChangeRequest = 0x0050;

    private const uint InputKeyboard = 1;
    private const uint KeyEventFKeyUp = 0x0002;
    private const uint SmtoAbortIfHung = 0x0002;
    private const uint SpiGetStickyKeys = 0x003A;
    private const uint SpiSetStickyKeys = 0x003B;
    private const uint SpifUpdateIniFile = 0x0001;
    private const uint SpifSendChange = 0x0002;
    private const uint SkfStickyKeysOn = 0x00000001;
    private static readonly Guid PowerModeBestEfficiencyGuid = new("961cc777-2547-4f9d-8174-7d86181b8a7a");
    private static readonly Guid PowerModeBestPerformanceGuid = new("ded574b5-45a0-4f42-8737-46345c09c238");
    private static readonly Guid NoPowerSubgroup = new("fea3413e-7e05-4911-9a71-700331f1c294");
    private static readonly Guid PowerPlanPersonality = new("245d8541-3943-4422-b025-13a784f679b7");
    private static readonly Guid BalancedPlan = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    private static readonly Guid SubEnergySaverGuid = new("de830923-a562-41af-a086-e3a2c6bad2da");
    private static readonly Guid EnergySaverBatteryThresholdGuid = new("e69653ca-cf7f-4f05-aa73-cb833fa90ad4");
    private static readonly IntPtr HwndBroadcast = new(0xffff);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetSystemPowerStatus(out SystemPowerStatus systemPowerStatus);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerReadDCValueIndex(
        IntPtr rootPowerKey,
        ref Guid schemeGuid,
        ref Guid subGroupOfPowerSettingsGuid,
        ref Guid powerSettingGuid,
        out uint dcValueIndex);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerReadACValueIndex(
        IntPtr rootPowerKey,
        ref Guid schemeGuid,
        ref Guid subGroupOfPowerSettingsGuid,
        ref Guid powerSettingGuid,
        out uint acValueIndex);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerSetActiveScheme(IntPtr userRootPowerKey, ref Guid schemeGuid);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerWriteDCValueIndex(
        IntPtr rootPowerKey,
        ref Guid schemeGuid,
        ref Guid subGroupOfPowerSettingsGuid,
        ref Guid powerSettingGuid,
        uint dcValueIndex);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerSettingAccessCheck(uint access, in Guid setting);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerGetUserConfiguredACPowerMode(out Guid powerModeGuid);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerGetUserConfiguredDCPowerMode(out Guid powerModeGuid);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerSetUserConfiguredACPowerMode(ref Guid powerModeGuid);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerSetUserConfiguredDCPowerMode(ref Guid powerModeGuid);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern IntPtr GetKeyboardLayout(uint threadId);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr processId);

    [LibraryImport("user32.dll")]
    private static unsafe partial int GetKeyboardLayoutList(int count, nint* handles);

    public static unsafe nint[] GetInstalledKeyboardLayouts()
    {
        var count = GetKeyboardLayoutList(0, null);
        var handles = new nint[count];
        fixed (nint* pointer = handles)
        {
            var read = GetKeyboardLayoutList(count, pointer);
            return handles[..Math.Min(count, read)];
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetDisplayConfig(
        uint numPathArrayElements,
        IntPtr pathArray,
        uint numModeArrayElements,
        IntPtr modeArray,
        SetDisplayConfigFlags flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(
        IntPtr hWnd,
        uint msg,
        IntPtr wParam,
        string? lParam,
        uint flags,
        uint timeout,
        out IntPtr result);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, ref StickyKeys pvParam, uint fWinIni);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(
        uint numberOfInputs,
        [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] Input[] inputs,
        int sizeOfInputStructure);

    public static bool SetDisplayTopology(SetDisplayConfigFlags topologyFlag)
    {
        return SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, topologyFlag | SetDisplayConfigFlags.SDC_APPLY) == 0;
    }

    public static bool BroadcastSettingChange(string settingName)
    {
        return SendMessageTimeout(HwndBroadcast, WmSettingChange, IntPtr.Zero, settingName, SmtoAbortIfHung, 200, out _) != IntPtr.Zero;
    }

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerEnumerate(
        nint root,
        nint scheme,
        nint subgroup,
        uint access,
        uint index,
        out Guid buffer,
        ref uint size);

    [LibraryImport("powrprof.dll")]
    private static unsafe partial uint PowerReadFriendlyName(
        nint root,
        in Guid scheme,
        nint subgroup,
        nint setting,
        char* buffer,
        ref uint size);

    public static unsafe List<PowerPlanSnapshot> GetPowerPlans(out Guid active)
    {
        const uint accessScheme = 16;
        var plans = new List<PowerPlanSnapshot>();
        TryGetActivePowerSchemeGuid(out active);
        for (uint index = 0;; index++)
        {
            uint size = 16;
            if (PowerEnumerate(0, 0, 0, accessScheme, index, out var guid, ref size) != 0)
            {
                break;
            }

            var name = guid.ToString("D");
            size = 0;
            if (PowerReadFriendlyName(0, in guid, 0, 0, null, ref size) == 0 && size >= 2)
            {
                var buffer = new char[size / 2];
                fixed (char* pointer = buffer)
                {
                    if (PowerReadFriendlyName(0, in guid, 0, 0, pointer, ref size) == 0)
                    {
                        name = new string(buffer).TrimEnd('\0');
                    }
                }
            }

            plans.Add(new PowerPlanSnapshot(guid.ToString("D"), name, guid == active));
        }

        return plans;
    }

    public static bool SupportsPowerModes(Guid scheme, bool onAcPower)
    {
        const uint balancedPersonality = 2;
        var subgroup = NoPowerSubgroup;
        var setting = PowerPlanPersonality;
        var result = onAcPower
            ? PowerReadACValueIndex(0, ref scheme, ref subgroup, ref setting, out var personality)
            : PowerReadDCValueIndex(0, ref scheme, ref subgroup, ref setting, out personality);
        return result == 0 ? personality == balancedPersonality : scheme == BalancedPlan;
    }

    public static bool TrySetPowerPlan(Guid scheme)
    {
        return PowerSetActiveScheme(0, ref scheme) == 0;
    }

    public static bool TryGetActivePowerSchemeGuid(out Guid schemeGuid)
    {
        schemeGuid = Guid.Empty;
        var activeSchemePtr = IntPtr.Zero;

        try
        {
            if (PowerGetActiveScheme(IntPtr.Zero, out activeSchemePtr) != 0 || activeSchemePtr == IntPtr.Zero)
            {
                return false;
            }

            schemeGuid = Marshal.PtrToStructure<Guid>(activeSchemePtr);
            return schemeGuid != Guid.Empty;
        }
        finally
        {
            if (activeSchemePtr != IntPtr.Zero)
            {
                LocalFree(activeSchemePtr);
            }
        }
    }

    public static bool TryGetEnergySaverBatteryThreshold(Guid schemeGuid, out uint thresholdPercent)
    {
        var subgroupGuid = SubEnergySaverGuid;
        var settingGuid = EnergySaverBatteryThresholdGuid;
        return PowerReadDCValueIndex(0, ref schemeGuid, ref subgroupGuid, ref settingGuid, out thresholdPercent) == 0
               && thresholdPercent <= 100;
    }

    public static bool CanSetEnergySaverBatteryThreshold()
    {
        const uint accessDcPowerSettingIndex = 1;
        return PowerSettingAccessCheck(accessDcPowerSettingIndex, in EnergySaverBatteryThresholdGuid) == 0;
    }

    public static bool TrySetEnergySaverBatteryThreshold(Guid schemeGuid, uint thresholdPercent)
    {
        if (thresholdPercent > 100
            || !CanSetEnergySaverBatteryThreshold()
            || !TryGetActivePowerSchemeGuid(out var active)
            || active != schemeGuid)
        {
            return false;
        }

        var subgroupGuid = SubEnergySaverGuid;
        var settingGuid = EnergySaverBatteryThresholdGuid;
        return PowerWriteDCValueIndex(0, ref schemeGuid, ref subgroupGuid, ref settingGuid, thresholdPercent) == 0
               && TryGetActivePowerSchemeGuid(out active)
               && active == schemeGuid
               && PowerSetActiveScheme(0, ref schemeGuid) == 0
               && TryGetEnergySaverBatteryThreshold(schemeGuid, out var saved)
               && saved == thresholdPercent;
    }

    public static PowerModeSnapshot[] GetKnownPowerModes(Guid activeModeGuid)
    {
        return
        [
            new PowerModeSnapshot(
                PowerModeBestEfficiencyGuid.ToString("D"), "Best power efficiency", activeModeGuid == PowerModeBestEfficiencyGuid),
            new PowerModeSnapshot(Guid.Empty.ToString("D"), "Balanced", activeModeGuid == Guid.Empty),
            new PowerModeSnapshot(
                PowerModeBestPerformanceGuid.ToString("D"), "Best performance", activeModeGuid == PowerModeBestPerformanceGuid),
        ];
    }

    public static bool TryGetUserConfiguredPowerMode(bool onAcPower, out Guid powerModeGuid)
    {
        powerModeGuid = Guid.Empty;

        try
        {
            return (onAcPower ? PowerGetUserConfiguredACPowerMode(out powerModeGuid) : PowerGetUserConfiguredDCPowerMode(out powerModeGuid))
                   == 0;
        }
        catch
        {
            powerModeGuid = Guid.Empty;
            return false;
        }
    }

    public static bool TrySetUserConfiguredPowerMode(bool onAcPower, Guid powerModeGuid)
    {
        try
        {
            return (onAcPower ? PowerSetUserConfiguredACPowerMode(ref powerModeGuid) : PowerSetUserConfiguredDCPowerMode(ref powerModeGuid))
                   == 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryGetStickyKeysEnabled(out bool enabled)
    {
        var stickyKeys = new StickyKeys { cbSize = (uint)Marshal.SizeOf<StickyKeys>(), };

        enabled = false;
        if (!SystemParametersInfo(SpiGetStickyKeys, stickyKeys.cbSize, ref stickyKeys, 0))
        {
            return false;
        }

        enabled = (stickyKeys.dwFlags & SkfStickyKeysOn) != 0;
        return true;
    }

    public static bool TrySetStickyKeysEnabled(bool enabled)
    {
        var stickyKeys = new StickyKeys { cbSize = (uint)Marshal.SizeOf<StickyKeys>(), };

        if (!SystemParametersInfo(SpiGetStickyKeys, stickyKeys.cbSize, ref stickyKeys, 0))
        {
            return false;
        }

        if (enabled)
        {
            stickyKeys.dwFlags |= SkfStickyKeysOn;
        }
        else
        {
            stickyKeys.dwFlags &= ~SkfStickyKeysOn;
        }

        return SystemParametersInfo(SpiSetStickyKeys, stickyKeys.cbSize, ref stickyKeys, SpifUpdateIniFile | SpifSendChange);
    }

    public static bool SendChord(params ushort[] virtualKeys)
    {
        var inputs = new List<Input>(virtualKeys.Length * 2);

        foreach (var virtualKey in virtualKeys)
        {
            inputs.Add(
                new Input { Type = InputKeyboard, Data = new InputUnion { Keyboard = new KeyboardInput { VirtualKey = virtualKey, }, }, });
        }

        for (var i = virtualKeys.Length - 1; i >= 0; i--)
        {
            inputs.Add(
                new Input
                {
                    Type = InputKeyboard,
                    Data = new InputUnion { Keyboard = new KeyboardInput { VirtualKey = virtualKeys[i], Flags = KeyEventFKeyUp, }, },
                });
        }

        return SendInput((uint)inputs.Count, [.. inputs], Marshal.SizeOf<Input>()) == inputs.Count;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StickyKeys
    {
        public uint cbSize;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public KeyboardInput Keyboard;

        [FieldOffset(0)]
        public MouseInput Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X;
        public int Y;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }
}
