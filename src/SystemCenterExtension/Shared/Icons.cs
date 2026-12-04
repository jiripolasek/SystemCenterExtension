// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal static class Icons
{
    private const char MobBattery0 = '\uEBA0';
    private const char MobBatteryCharging0 = '\uEBAB';
    private const char MobBatterySaver0 = '\uEBB6';

    public static IconInfo SystemCenter { get; } = LoadSvgIcon("SystemCenter", "SystemCenter");

    public static IconInfo ActionCenter => Glyph("\uE7E7");

    public static IconInfo ActionCenterQuiet => Glyph("\uEE79");

    public static IconInfo Network => Glyph("\uE701");

    public static IconInfo PublicIpAddress => Glyph("\uE774");

    public static IconInfo NetworkWired => Glyph("\uEDA3");

    public static IconInfo NetworkOffline => Glyph("\uF384");

    public static IconInfo NetworkSecure => Glyph("\uE72E");

    public static IconInfo SpeedTest => Glyph("\uF42F");

    public static IconInfo Vpn => Glyph("\uE705");

    public static IconInfo Menu => Glyph("\uE712");

    public static IconInfo SystemMenu => Glyph("\uE770");

    public static IconInfo Computer => Glyph("\uE7F8");

    public static IconInfo TaskManager => Glyph("\uE9D9");

    public static IconInfo Apps => Glyph("\uE71D");

    public static IconInfo Devices => Glyph("\uE772");

    public static IconInfo Terminal => Glyph("\uE756");

    public static IconInfo Shield => Glyph("\uEA18");

    public static IconInfo Folder => Glyph("\uE8B7");

    public static IconInfo Search => Glyph("\uE721");

    public static IconInfo Run => Glyph("\uE768");

    public static IconInfo Delete => Glyph("\uE74D");

    public static IconInfo Home => Glyph("\uEC25");

    public static IconInfo Drive => Glyph("\uEDA2");

    public static IconInfo Eject => Glyph("\uF847");

    public static IconInfo Documents => Glyph("\uE8A5");

    public static IconInfo Pictures => Glyph("\uE91B");

    public static IconInfo Sleep => Glyph("\uE708");

    public static IconInfo Hibernate => Glyph("\uE823");

    public static IconInfo Restart => Glyph("\uE777");

    public static IconInfo Lock => Glyph("\uE72E");

    public static IconInfo SignOut => Glyph("\uF3B1");

    public static IconInfo Users => Glyph("\uE716");

    public static IconInfo User => Glyph("\uE77B");

    public static IconInfo Location => Glyph("\uE707");

    public static IconInfo Bluetooth => Glyph("\uEC41");

    public static IconInfo Power => Glyph("\uE7E8");

    public static IconInfo Cast => Glyph("\uF117");

    public static IconInfo Projection => Glyph("\uEBC6");

    public static IconInfo ShowDesktop => Glyph("\uE90E");

    public static IconInfo TaskView => Glyph("\uE7C4");

    public static IconInfo DisplaySettings => DisplayAssets.Settings;

    public static IconInfo HdrUnavailable => DisplayAssets.HdrUnavailable;

    public static IconInfo DisplayOff => Glyph("\uEA14");

    public static IconInfo Brightness => Glyph("\uE706");

    public static IconInfo Accessibility => Glyph("\uE776");

    public static IconInfo AccessibilitySettings => AccessibilityAssets.Settings;

    public static IconInfo MonoAudioSettings => AccessibilityAssets.MonoAudio;

    public static IconInfo Language => Glyph("\uE909");

    public static IconInfo Keyboard => Glyph("\uE92E");

    public static IconInfo KeyboardSettings => Glyph("\uF210");

    public static IconInfo Notification => Glyph("\uEC42");

    public static IconInfo NotificationPresent => ActionCenter;

    public static IconInfo TrayOverflow => Glyph("\uF0E2");

    public static IconInfo Refresh => Glyph("\uE72C");

    public static IconInfo Settings => Glyph("\uE713");

    public static IconInfo Troubleshooting => Glyph("\uE90F");

    public static IconInfo Feedback => Glyph("\uED15");

    public static IconInfo Save => Glyph("\uE74E");

    public static IconInfo OpenInNewWindow => Glyph("\uE8A7");

    public static IconInfo Copy => Glyph("\uE8C8");

    public static IconInfo Connect => RadioButtonOn;

    public static IconInfo Disconnect => RadioButtonOff;

    public static IconInfo Speaker => Glyph("\uE767");

    public static IconInfo VolumeUp => Glyph("\uE995");

    public static IconInfo VolumeDown => Glyph("\uE993");

    public static IconInfo VolumeMute => Glyph("\uE74F");

    public static IconInfo Mixer => Glyph("\uF4C3");

    public static IconInfo OutputDevice => Glyph("\uE7F5");

    public static IconInfo Microphone => Glyph("\uE720");

    public static IconInfo Camera => Glyph("\uE722");

    public static IconInfo MicrophoneListening => Glyph("\uF12E");

    public static IconInfo MicrophoneOff => Glyph("\uEC54");

    public static IconInfo MicrophoneUnavailable => Glyph("\uEC56");

    public static IconInfo Ringer => Glyph("\uEA8F");

    public static IconInfo RingerOff => Glyph("\uE7ED");

    public static IconInfo RadioButtonOff => Glyph("\uECCA");

    public static IconInfo RadioButtonOn => Glyph("\uECCB");

    public static IconInfo CheckboxEmpty => Glyph("\uE739");

    public static IconInfo CheckboxChecked => Glyph("\uE73A");

    public static IconInfo EmojiPanel => Glyph("\uED54");

    public static IconInfo BatteryOutline => Glyph(MobBattery0.ToString());

    public static IconInfo BatteryUnknown => Glyph("\uEC02");

    public static IconInfo BluetoothRadio(bool? enabled)
    {
        return ToggleAssets.Bluetooth.ForState(enabled);
    }

    public static IconInfo WifiRadio(bool? enabled)
    {
        return ToggleAssets.Wifi.ForState(enabled);
    }

    public static IconInfo AirplaneMode(bool? enabled)
    {
        return ToggleAssets.AirplaneMode.ForState(enabled);
    }

    public static IconInfo MobileHotspot(bool? enabled)
    {
        return ToggleAssets.MobileHotspot.ForState(enabled);
    }

    public static IconInfo AutomaticPublicIpRefresh(bool enabled)
    {
        return ToggleAssets.PublicIpRefresh.ForState(enabled);
    }

    public static IconInfo NightLight(bool? enabled)
    {
        return ToggleAssets.NightLight.ForState(enabled);
    }

    public static IconInfo EnergySaver(bool? enabled = null)
    {
        return ToggleAssets.EnergySaver.ForState(enabled);
    }

    public static IconInfo ProjectionMode(DisplayTopology mode, bool current)
    {
        var icons = mode switch
        {
            DisplayTopology.Internal => ProjectionAssets.PCScreenOnly,
            DisplayTopology.Duplicate => ProjectionAssets.Duplicate,
            DisplayTopology.Extend => ProjectionAssets.Extend,
            DisplayTopology.External => ProjectionAssets.SecondScreenOnly,
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };
        return current ? icons.Current : icons.Normal;
    }

    public static IconInfo DesktopIcons(bool? visible = null)
    {
        return ToggleAssets.DesktopIcons.ForState(visible);
    }

    public static IconInfo Presentation(bool? enabled = null)
    {
        return ToggleAssets.Presentation.ForState(enabled);
    }

    public static IconInfo Hdr(bool active = false)
    {
        return active ? DisplayAssets.Hdr.Current : DisplayAssets.Hdr.Normal;
    }

    public static IconInfo Magnifier(bool enabled)
    {
        return AccessibilityAssets.Magnifier.ForState(enabled);
    }

    public static IconInfo Narrator(bool enabled)
    {
        return AccessibilityAssets.Narrator.ForState(enabled);
    }

    public static IconInfo ColorFilters(bool? enabled)
    {
        return AccessibilityAssets.ColorFilters.ForState(enabled);
    }

    public static IconInfo ScreenTint(bool enabled)
    {
        return AccessibilityAssets.ScreenTint.ForState(enabled);
    }

    public static IconInfo LiveCaptions(bool? enabled)
    {
        return AccessibilityAssets.LiveCaptions.ForState(enabled);
    }

    public static IconInfo VoiceAccess(bool enabled)
    {
        return AccessibilityAssets.VoiceAccess.ForState(enabled);
    }

    public static IconInfo StickyKeys(bool enabled)
    {
        return AccessibilityAssets.StickyKeys.ForState(enabled);
    }

    public static IconInfo Battery(PowerStatusSnapshot power)
    {
        if (power.HasBattery == false)
        {
            return Power;
        }

        var externalPower = power.IsPluggedIn == true || power.IsCharging;
        if (power.HasBattery is null || power.BatteryPercent is not int percent)
        {
            return externalPower ? Glyph("\uE945") : BatteryUnknown;
        }

        var emptyGlyph = externalPower ? MobBatteryCharging0 : power.IsBatterySaverOn == true ? MobBatterySaver0 : MobBattery0;
        return BatteryGlyph(percent, emptyGlyph);
    }

    public static IconInfo BatteryLevel(int percent)
    {
        return BatteryGlyph(percent, MobBattery0);
    }

    private static IconInfo BatteryGlyph(int percent, char emptyGlyph)
    {
        return Glyph(((char)(emptyGlyph + Math.Clamp(percent, 0, 100) / 10)).ToString());
    }

    public static IconInfo Volume(AudioStatusSnapshot audio)
    {
        if (!audio.IsAvailable || audio.IsMuted)
        {
            return VolumeMute;
        }

        return VolumeLevel(audio.VolumePercent);
    }

    public static IconInfo VolumeLevel(int percent)
    {
        return percent switch
        {
            <= 0 => Glyph("\uE992"),
            < 34 => Glyph("\uE993"), // volume 1
            < 67 => Glyph("\uE994"), // volume 2
            _ => Glyph("\uE995"), // volume 3
        };
    }

    public static IconInfo Wifi(WifiNetworkOption network)
    {
        if (!network.IsConnected)
        {
            return WifiSignal(network.SignalPercent);
        }

        return network.SignalPercent switch
        {
            < 30 => NetworkAssets.ConnectedWifi0,
            < 60 => NetworkAssets.ConnectedWifi1,
            < 85 => NetworkAssets.ConnectedWifi2,
            _ => NetworkAssets.ConnectedWifi3,
        };
    }

    public static IconInfo Wifi(NetworkStatusSnapshot networkStatus)
    {
        if (!networkStatus.IsConnected)
        {
            return NetworkOffline;
        }

        if (!networkStatus.IsWifiConnection)
        {
            return NetworkWired;
        }

        return networkStatus.SignalPercent is int signalPercent ? WifiSignal(signalPercent) : Network;
    }

    public static IconInfo BluetoothStatus(BluetoothStatusSnapshot bluetooth)
    {
        return bluetooth is { HasBluetoothRadio: true, CheckingRadio: false, RadioReadFailed: false, IsOn: false }
            ? ToggleAssets.BluetoothOff
            : BluetoothRadio(null);
    }

    internal static IconInfo BluetoothDevice(BluetoothDeviceKind kind)
    {
        return kind switch
        {
            BluetoothDeviceKind.Computer => Computer,
            BluetoothDeviceKind.Phone => Glyph("\uE8EA"),
            BluetoothDeviceKind.Headset => Glyph("\uE95B"),
            BluetoothDeviceKind.Headphones => Glyph("\uE7F6"),
            BluetoothDeviceKind.Earbuds => Glyph("\uF27C"),
            BluetoothDeviceKind.HearingAid => Glyph("\uF27F"),
            BluetoothDeviceKind.Speaker => OutputDevice,
            BluetoothDeviceKind.Microphone => Microphone,
            BluetoothDeviceKind.Camera => Camera,
            BluetoothDeviceKind.Display => Glyph("\uE7F4"),
            BluetoothDeviceKind.Keyboard => Keyboard,
            BluetoothDeviceKind.Mouse => Glyph("\uE962"),
            BluetoothDeviceKind.GameController => Glyph("\uE7FC"),
            BluetoothDeviceKind.Printer => Glyph("\uE749"),
            BluetoothDeviceKind.Watch => Glyph("\uE916"),
            _ => Bluetooth,
        };
    }

    public static IconInfo InputLanguage(InputLanguageLayout layout)
    {
        return LanguageIconFactory.GetIcon(layout.Indicator, layout.IsCurrent);
    }

    public static IconInfo InputLanguage(InputLanguageStatusSnapshot status)
    {
        return InputLanguage(status.Indicator);
    }

    public static IconInfo InputLanguage(string indicator)
    {
        return LanguageIconFactory.GetIcon(indicator);
    }

    public static IconInfo InputDevice(string? deviceName)
    {
        return string.IsNullOrWhiteSpace(deviceName) ? MicrophoneOff : Microphone;
    }

    public static IconInfo PowerMode(string modeName, bool current = false)
    {
        var name = modeName.ToLowerInvariant();
        if (name.Contains("performance", StringComparison.Ordinal)
            || name.Contains("ultimate", StringComparison.Ordinal)
            || name.Contains("max", StringComparison.Ordinal))
        {
            return current ? PowerModeAssets.HighPerformance.Current : PowerModeAssets.HighPerformance.Normal;
        }

        if (name.Contains("balanced", StringComparison.Ordinal)
            || name.Contains("optimized", StringComparison.Ordinal)
            || name.Contains("recommended", StringComparison.Ordinal))
        {
            return current ? PowerModeAssets.Balanced.Current : PowerModeAssets.Balanced.Normal;
        }

        if (name.Contains("battery", StringComparison.Ordinal)
            || name.Contains("saver", StringComparison.Ordinal)
            || name.Contains("efficiency", StringComparison.Ordinal)
            || name.Contains("eco", StringComparison.Ordinal))
        {
            return current ? PowerModeAssets.Efficient.Current : PowerModeAssets.Efficient.Normal;
        }

        return current ? CheckboxChecked : Power;
    }

    public static IconInfo PowerPlan(PowerPlanSnapshot plan)
    {
        return PowerMode(plan.Name, plan.IsActive);
    }

    public static IconInfo NetworkAdapter(ActiveNetworkAdapterSnapshot adapter)
    {
        return adapter.IsWireless ? Network : NetworkWired;
    }

    public static IconInfo RadioButton(bool enabled)
    {
        return enabled ? RadioButtonOn : RadioButtonOff;
    }

    public static IconInfo Checkbox(bool enabled)
    {
        return enabled ? CheckboxChecked : CheckboxEmpty;
    }

    private static IconInfo WifiSignal(int signalPercent)
    {
        var strength = Math.Clamp(signalPercent, 0, 100);
        return strength switch
        {
            <= 0 => NetworkOffline,
            < 30 => Glyph("\uE872"),
            < 60 => Glyph("\uE873"),
            < 85 => Glyph("\uE874"),
            _ => Network,
        };
    }

    public static IconInfo AudioDevice(bool output, bool isHeadphones = false, bool current = false)
    {
        var icons = (output, isHeadphones) switch
        {
            (false, _) => AudioDeviceAssets.Microphone,
            (true, true) => AudioDeviceAssets.Headphones,
            _ => AudioDeviceAssets.Speakers,
        };
        return current ? icons.Current : icons.Normal;
    }

    private static IconInfo Glyph(string glyph)
    {
        return new(glyph);
    }

    private static (IconInfo Normal, IconInfo Current) LoadIconPair(string folder, string name)
    {
        return (LoadSvgIcon(folder, name), LoadSvgIcon(folder, $"{name}-Current"));
    }

    private static IconInfo LoadSvgIcon(string folder, string name)
    {
        var path = Path.Combine("Assets", folder, name);
        return IconHelpers.FromRelativePaths($"{path}-Light.svg", $"{path}-Dark.svg");
    }

    private static class AccessibilityAssets
    {
        private const string Folder = "Accessibility";

        internal static readonly IconInfo Settings = LoadSvgIcon(Folder, "Accessibility-Settings");
        internal static readonly IconInfo MonoAudio = LoadSvgIcon(Folder, "MonoAudio-Settings");
        internal static readonly ToggleIconSet Magnifier = new(Folder, "Magnifier", Accessibility);
        internal static readonly ToggleIconSet Narrator = new(Folder, "Narrator", Accessibility);
        internal static readonly ToggleIconSet ColorFilters = new(Folder, "ColorFilters", LoadSvgIcon(Folder, "ColorFilters-Settings"));
        internal static readonly ToggleIconSet ScreenTint = new(Folder, "ScreenTint", Brightness);
        internal static readonly ToggleIconSet LiveCaptions = new(Folder, "LiveCaptions", Accessibility);
        internal static readonly ToggleIconSet VoiceAccess = new(Folder, "VoiceAccess", Accessibility);
        internal static readonly ToggleIconSet StickyKeys = new(Folder, "StickyKeys", Accessibility);
    }

    private static class AudioDeviceAssets
    {
        internal static readonly (IconInfo Normal, IconInfo Current) Headphones = LoadIconPair("AudioDevices", "Audio-Headphones");
        internal static readonly (IconInfo Normal, IconInfo Current) Microphone = LoadIconPair("AudioDevices", "Audio-Mic");
        internal static readonly (IconInfo Normal, IconInfo Current) Speakers = LoadIconPair("AudioDevices", "Audio-Speakers");
    }

    private static class DisplayAssets
    {
        internal static readonly IconInfo Settings = LoadSvgIcon("Display", "DisplaySettings");
        internal static readonly (IconInfo Normal, IconInfo Current) Hdr = LoadIconPair("Display", "HDR");
        internal static readonly IconInfo HdrUnavailable = LoadSvgIcon("Display", "HDR-Unavailable");
    }

    private static class NetworkAssets
    {
        internal static readonly IconInfo ConnectedWifi0 = LoadSvgIcon("Network", "Wifi-Connected-0");
        internal static readonly IconInfo ConnectedWifi1 = LoadSvgIcon("Network", "Wifi-Connected-1");
        internal static readonly IconInfo ConnectedWifi2 = LoadSvgIcon("Network", "Wifi-Connected-2");
        internal static readonly IconInfo ConnectedWifi3 = LoadSvgIcon("Network", "Wifi-Connected-3");
    }

    private static class ProjectionAssets
    {
        internal static readonly (IconInfo Normal, IconInfo Current) PCScreenOnly = LoadIconPair("Projection", "Project-PCScreenOnly");
        internal static readonly (IconInfo Normal, IconInfo Current) Duplicate = LoadIconPair("Projection", "Project-Duplicate");
        internal static readonly (IconInfo Normal, IconInfo Current) Extend = LoadIconPair("Projection", "Project-Extend");

        internal static readonly (IconInfo Normal, IconInfo Current) SecondScreenOnly = LoadIconPair(
            "Projection", "Project-SecondScreenOnly");
    }

    private sealed class ToggleIconSet(string folder, string name, IconInfo? normal = null)
    {
        private readonly IconInfo _normal = normal ?? LoadSvgIcon(folder, name);
        private readonly IconInfo _checked = LoadSvgIcon(folder, $"{name}-Checked");
        private readonly IconInfo _unchecked = LoadSvgIcon(folder, $"{name}-Unchecked");

        internal IconInfo ForState(bool? enabled)
        {
            return enabled switch { true => this._checked, false => this._unchecked, null => this._normal };
        }
    }

    private static class ToggleAssets
    {
        private const string Folder = "Toggles";

        internal static readonly ToggleIconSet DesktopIcons = new(Folder, "DesktopIcons", Glyph("\uF232"));
        internal static readonly ToggleIconSet EnergySaver = new(Folder, "EnergySaver");
        internal static readonly ToggleIconSet Presentation = new(Folder, "Projector");
        internal static readonly IconInfo BluetoothOff = LoadSvgIcon(Folder, "Bluetooth-Off");
        internal static readonly ToggleIconSet Bluetooth = new(Folder, "Bluetooth", Icons.Bluetooth);
        internal static readonly ToggleIconSet Wifi = new(Folder, "Wifi", Network);
        internal static readonly ToggleIconSet NightLight = new(Folder, "NightLight", Sleep);
        internal static readonly ToggleIconSet AirplaneMode = new(Folder, "AirplaneMode", Glyph("\uEC40"));
        internal static readonly ToggleIconSet MobileHotspot = new(Folder, "MobileHotspot", Glyph("\uEC44"));
        internal static readonly ToggleIconSet PublicIpRefresh = new(Folder, "PublicIpRefresh", Refresh);
    }

    private static class PowerModeAssets
    {
        internal static readonly (IconInfo Normal, IconInfo Current) Balanced = LoadIconPair("PowerModes", "PowerMode-Balanced");
        internal static readonly (IconInfo Normal, IconInfo Current) Efficient = LoadIconPair("PowerModes", "PowerMode-Efficient");

        internal static readonly (IconInfo Normal, IconInfo Current) HighPerformance = LoadIconPair(
            "PowerModes", "PowerMode-HighPerformance");
    }
}
