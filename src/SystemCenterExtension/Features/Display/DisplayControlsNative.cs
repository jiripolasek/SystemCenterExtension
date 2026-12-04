// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Runtime.InteropServices;

namespace JPSoftworks.SystemCenterExtension;

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct DisplayAdapterId(uint LowPart, int HighPart);

internal enum DisplayTopology : uint
{
    Internal = 1,
    Duplicate = 2,
    Extend = 4,
    External = 8,
}

internal static unsafe partial class DisplayControls
{
    private const uint OnlyActivePaths = 2;
    private const uint DatabaseCurrent = 4;
    private const int InsufficientBuffer = 122;
    private const uint SourceDeviceName = 1;
    private const uint TargetDeviceName = 2;
    private const uint GetAdvancedColor = 9;
    private const uint SetAdvancedColor = 10;
    private const uint GetAdvancedColor2 = 15;
    private const uint SetHdr = 16;

    [LibraryImport("user32.dll")]
    private static partial int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

    [LibraryImport("user32.dll")]
    private static partial int QueryDisplayConfig(
        uint flags,
        ref uint pathCount,
        DisplayPath* paths,
        ref uint modeCount,
        DisplayMode* modes,
        DisplayTopology* topologyId);

    [LibraryImport("user32.dll")]
    private static partial int DisplayConfigGetDeviceInfo(DeviceHeader* header);

    [LibraryImport("user32.dll")]
    private static partial int DisplayConfigSetDeviceInfo(DeviceHeader* header);

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromPoint(DisplayPoint point, uint flags);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("shell32.dll")]
    private static partial int SHQueryUserNotificationState(out int state);

    [LibraryImport("powrprof.dll")]
    private static partial int PowerDeterminePlatformRole();

    [LibraryImport("powrprof.dll")]
    private static partial byte GetPwrCapabilities(out PowerCapabilities capabilities);

    [LibraryImport("slc.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SLGetWindowsInformationDWORD(string name, out uint value);

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayPoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayPath
    {
        public DisplayAdapterId SourceAdapter;
        public uint SourceId;
        public uint SourceModeIndex;
        public uint SourceStatus;
        public DisplayAdapterId TargetAdapter;
        public uint TargetId;
        public uint TargetModeIndex;
        public uint OutputTechnology;
        public uint Rotation;
        public uint Scaling;
        public uint RefreshNumerator;
        public uint RefreshDenominator;
        public uint ScanLineOrdering;
        public int TargetAvailable;
        public uint TargetStatus;
        public uint Flags;
    }

    // DISPLAYCONFIG_MODE_INFO includes a 48-byte union starting at offset 16.
    [StructLayout(LayoutKind.Explicit, Size = 64)]
    private struct DisplayMode
    {
        [FieldOffset(0)]
        public uint Type;

        [FieldOffset(4)]
        public uint Id;

        [FieldOffset(8)]
        public DisplayAdapterId Adapter;

        [FieldOffset(28)]
        public DisplayPoint SourcePosition;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceHeader
    {
        public uint Type;
        public uint Size;
        public DisplayAdapterId Adapter;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SourceName
    {
        public DeviceHeader Header;
        public fixed char GdiDeviceName[32];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TargetName
    {
        public DeviceHeader Header;
        public uint Flags;
        public uint OutputTechnology;
        public ushort ManufacturerId;
        public ushort ProductId;
        public uint ConnectorInstance;
        public fixed char FriendlyName[64];
        public fixed char DevicePath[128];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AdvancedColor
    {
        public DeviceHeader Header;
        public uint Flags;
        public uint ColorEncoding;
        public uint BitsPerChannel;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AdvancedColor2
    {
        public AdvancedColor Color;
        public uint ActiveColorMode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ColorSetting
    {
        public DeviceHeader Header;
        public uint Enabled;
    }

    // Only the two battery fields of SYSTEM_POWER_CAPABILITIES are needed.
    [StructLayout(LayoutKind.Explicit, Size = 76)]
    private struct PowerCapabilities
    {
        [FieldOffset(30)]
        public byte BatteriesPresent;

        [FieldOffset(31)]
        public byte BatteriesAreShortTerm;
    }
}
