// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

namespace JPSoftworks.SystemCenterExtension;

internal static class CommandIds
{
    internal const string Provider = "com.jpsoftworks.cmdpal.systemcenter";
    internal const string NamespacePrefix = Provider + ".";
    internal const string LegacyHome = NamespacePrefix + "command.home";
    internal const string TrayItemPrefix = NamespacePrefix + "tray.";
    private const string LegacyNamespacePrefix = "com.wizard.systemcenter.";

    internal static string GetCurrentId(string id)
    {
        return ReplacePrefix(id, LegacyNamespacePrefix, NamespacePrefix);
    }

    internal static string GetLegacyId(string id)
    {
        return ReplacePrefix(id, NamespacePrefix, LegacyNamespacePrefix);
    }

    private static string ReplacePrefix(string id, string from, string to)
    {
        return id.StartsWith(from, StringComparison.Ordinal) ? to + id[from.Length..] : id;
    }

    internal static string LegacyGeneratedTopLevelPrefix(string packageFamilyName)
    {
        return $"{packageFamilyName}!App!ID";
    }

    internal static class Pages
    {
        private const string Prefix = NamespacePrefix + "page.";

        internal const string Accessibility = Prefix + "accessibility";
        internal const string Audio = Prefix + "audio";
        internal const string AudioInput = Prefix + "audio.input";
        internal const string AudioMixer = Prefix + "audio.mixer";
        internal const string AudioOutput = Prefix + "audio.output";
        internal const string BatteryHealth = Prefix + "battery.health";
        internal const string Bluetooth = Prefix + "bluetooth";
        internal const string Brightness = Prefix + "display.brightness";
        internal const string DisplayRefreshRate = Prefix + "display.refresh.rate";
        internal const string EjectUsb = Prefix + "usb.eject";
        internal const string Home = Prefix + "home";
        internal const string InputLanguage = Prefix + "input.language";
        internal const string Network = Prefix + "network";
        internal const string PeripheralBatteries = Prefix + "peripheral.batteries";
        internal const string Power = Prefix + "power";
        internal const string PowerMode = Prefix + "power.mode";
        internal const string Projection = Prefix + "projection";
        internal const string PublicIpRefreshSetup = Prefix + "public.ip.refresh.setup";
        internal const string PublicIpSettings = Prefix + "public.ip.settings";
        internal const string PublicIpSetup = Prefix + "public.ip.setup";
        internal const string PublicIpv6Setup = Prefix + "public.ipv6.setup";
        internal const string QuickControls = Prefix + "quick.controls";
        internal const string ReportProblem = Prefix + "report.problem";
        internal const string SystemMenu = Prefix + "system";
        internal const string SystemDrives = SystemMenu + ".drives";
        internal const string SwitchUser = SystemMenu + ".users";
        internal const string TrayManage = Prefix + "tray.manage";
        internal const string TrayOverflow = Prefix + "tray.overflow";
        internal const string Volume = Prefix + "volume";
        internal const string VolumeApp = Prefix + "volume.app";
        internal const string VolumeLevel = Prefix + "volume.level";
        internal const string VpnConnect = Prefix + "vpn.connect";
        internal const string VpnDisconnect = Prefix + "vpn.disconnect";

        internal static string MixerRoute(string direction, uint processId)
        {
            return $"{AudioMixer}.route.{direction}.{processId}";
        }
    }

    internal static class Actions
    {
        private const string Prefix = NamespacePrefix + "actions.";

        internal const string AccessibilityPrefix = Prefix + "accessibility.";
        internal const string AccessibilitySettings = AccessibilityPrefix + "settings";
        internal const string AirplaneToggle = Prefix + "airplane.toggle";
        internal const string AppMute = Prefix + "app.mute";
        internal const string AudioInputDevicePrefix = Prefix + "audio.microphone.";
        internal const string AudioOutputDevicePrefix = Prefix + "audio.output.";
        internal const string AudioSettings = Prefix + "audio.settings";
        internal const string BatteryReport = Prefix + "battery.report";
        internal const string BluetoothSettings = Prefix + "bluetooth.settings";
        internal const string BluetoothToggle = Prefix + "bluetooth.toggle";
        internal const string CameraAccessToggle = Prefix + "camera.access.toggle";
        internal const string CaptionsToggle = Prefix + "captions.toggle";
        internal const string ColorFilters = AccessibilityPrefix + "color.filters";
        internal const string CopyLocalIp = Prefix + "copy.local.ip";
        internal const string CopyLocalIpFromDock = Prefix + "copy.local.ip.dock";
        internal const string CopyPublicIp = Prefix + "copy.public.ip";
        internal const string CopyPublicIpFromDock = Prefix + "copy.public.ip.dock";
        internal const string DesktopIconsToggle = Prefix + "desktop.icons.toggle";
        internal const string DisplaySettings = Prefix + "display.settings";
        internal const string DisplaysOff = Prefix + "displays.off";
        internal const string HdrToggle = Prefix + "hdr.toggle";
        internal const string HotspotToggle = Prefix + "hotspot.toggle";
        internal const string LanguageNext = Prefix + "language.next";
        internal const string LanguageSettings = Prefix + "language.settings";
        internal const string LowerVolume = Prefix + "lower.volume";
        internal const string Magnifier = AccessibilityPrefix + "magnifier";
        internal const string MasterVolume = Prefix + "volume.master";
        internal const string MicrophoneActivity = Prefix + "microphone.activity";
        internal const string MicrophoneMute = Prefix + "microphone.mute";
        internal const string MicrophoneTest = Prefix + "microphone.test";
        internal const string MonoAudio = AccessibilityPrefix + "mono.audio";
        internal const string Narrator = AccessibilityPrefix + "narrator";
        internal const string NetworkSpeedTest = Prefix + "network.speed.test";
        internal const string NightLightToggle = Prefix + "nightlight.toggle";
        internal const string OpenCast = Prefix + "cast";
        internal const string OpenProject = Prefix + "project";
        internal const string OpenTaskView = Prefix + "taskview.open";
        internal const string OpenTouchKeyboard = Prefix + "touch.keyboard.open";
        internal const string OpenWindowsVolumeMixer = Prefix + "volume.mixer";
        internal const string PowerModePrefix = Prefix + "power.mode.";
        internal const string PowerSaverSettings = Prefix + "power.saver.settings";
        internal const string PowerSettings = Prefix + "power.settings";
        internal const string PresentationToggle = Prefix + "presentation.toggle";
        internal const string ProjectionDuplicate = OpenProject + ".duplicate";
        internal const string ProjectionExtend = OpenProject + ".extend";
        internal const string ProjectionExternal = OpenProject + ".external";
        internal const string ProjectionInternal = OpenProject + ".internal";
        internal const string ProjectionSettings = Prefix + "projection.settings";
        internal const string RaiseVolume = Prefix + "raise.volume";
        internal const string ShowDesktop = Prefix + "desktop.show";
        internal const string SpeakerMute = Prefix + "speaker.mute";
        internal const string ScreenTint = AccessibilityPrefix + "screen.tint";
        internal const string StickyKeys = AccessibilityPrefix + "sticky.keys";
        internal const string UsbDriveEjectPrefix = Prefix + "usb.eject.";
        internal const string UserCameraAccessToggle = Prefix + "camera.user.access.toggle";
        internal const string UserMicrophoneAccessToggle = Prefix + "microphone.user.access.toggle";
        internal const string VoiceAccess = AccessibilityPrefix + "voice.access";
        internal const string VpnConnectProfilePrefix = Prefix + "vpn.connect.";
        internal const string VpnReconnect = Prefix + "vpn.reconnect";
        internal const string VpnSettings = Prefix + "vpn.settings";
        internal const string WifiKnownNetworks = Prefix + "wifi.known.networks";
        internal const string WifiSettings = Prefix + "wifi.settings";
        internal const string WifiShare = Prefix + "wifi.share";
        internal const string WifiToggle = Prefix + "wifi.toggle";
    }

    internal static class Dock
    {
        private const string Prefix = NamespacePrefix + "dock.shortcut.";

        internal const string PinPrefix = NamespacePrefix + "dock.pin.";
        internal const string NotificationsPage = NamespacePrefix + "dock.pages.notifications";

        internal const string Accessibility = Prefix + "accessibility";
        internal const string Audio = Prefix + "audio";
        internal const string Bluetooth = Prefix + "bluetooth";
        internal const string InputLanguage = Prefix + "input.language";
        internal const string LocalIp = Prefix + "local.ip";
        internal const string Microphone = Prefix + "microphone";
        internal const string Network = Prefix + "network";
        internal const string NotificationArea = Prefix + "notification-area";
        internal const string Notifications = Prefix + "notifications";
        internal const string Power = Prefix + "power";
        internal const string Projection = Prefix + "projection";
        internal const string PublicIp = Prefix + "public.ip";
        internal const string QuickControls = Prefix + "quick.controls";
        internal const string ShowDesktop = Prefix + "desktop.show";
        internal const string ReportProblem = Prefix + "report.problem";
        internal const string SystemMenu = Prefix + "system";
        internal const string TaskView = Prefix + "taskview";
        internal const string TouchKeyboard = Prefix + "touch.keyboard";
    }

    internal static class SystemMenu
    {
        internal const string Prefix = NamespacePrefix + "system.";

        internal const string ChooseUser = Prefix + "choose-user";
        internal const string Documents = Prefix + "documents";
        internal const string DrivePrefix = Prefix + "drive.";
        internal const string Hibernate = Prefix + "hibernate";
        internal const string HomeFolder = Prefix + "home";
        internal const string Lock = Prefix + "lock";
        internal const string Pictures = Prefix + "pictures";
        internal const string Restart = Prefix + "restart";
        internal const string Settings = Prefix + "settings";
        internal const string ShutDown = Prefix + "shutdown";
        internal const string SignOut = Prefix + "signout";
        internal const string Sleep = Prefix + "sleep";
        internal const string TaskManager = Prefix + "taskmanager";
        internal const string ThisPc = Prefix + "computer";
    }

    internal static class Maintenance
    {
        private const string Prefix = SystemMenu.Prefix + "maintenance.";

        internal const string CleanTemp = Prefix + "clean.temp";
        internal const string FlushDns = Prefix + "flush.dns";
        internal const string RebuildShellCaches = Prefix + "rebuild.cache";
        internal const string ReduceMemory = Prefix + "reduce.memory";
        internal const string ResetGraphics = Prefix + "reset.graphics";
        internal const string RestartExplorer = Prefix + "restart.explorer";
    }
}
