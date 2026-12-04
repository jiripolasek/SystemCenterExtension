// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.Win32;
using Windows.Devices.Enumeration;
using Windows.Devices.WiFi;
using Windows.Networking.Connectivity;
using Windows.Security.Authorization.AppCapabilityAccess;
using Windows.Security.Credentials;
using Windows.System;

namespace JPSoftworks.SystemCenterExtension;

[SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Providers share one service instance for Windows operations and change notifications.")]
internal sealed class SystemCenterService
{
    public event Action? DesktopIconsChanged;

    private const string CastPanelUri = "ms-settings-connectabledevices:devicediscovery";
    private const string ColorFilteringRegistryPath = @"Software\Microsoft\ColorFiltering";
    private const string ColorFilteringActiveValueName = "Active";
    private const string ColorFilteringHotkeyEnabledValueName = "HotkeyEnabled";
    private const string MonoAudioRegistryPath = @"Software\Microsoft\Multimedia\Audio";
    private const string MonoAudioValueName = "AccessibilityMonoMixState";
    private static readonly string LiveCaptionsExePath = Path.Combine(Environment.SystemDirectory, "LiveCaptions.exe");
    private static readonly string MagnifierExePath = Path.Combine(Environment.SystemDirectory, "Magnify.exe");
    private static readonly string NarratorExePath = Path.Combine(Environment.SystemDirectory, "Narrator.exe");
    private static readonly string VoiceAccessExePath = Path.Combine(Environment.SystemDirectory, "voiceaccess.exe");
    private static readonly TimeSpan WifiScanRefreshWindow = TimeSpan.FromSeconds(15);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<uint, string> LayoutNames = new();
    private static readonly int CurrentSession = GetSessionId();
    private readonly HashSet<Action> _wifiScanListeners = [];
    private readonly object _wifiGate = new();
    private DateTimeOffset _lastWifiScan = DateTimeOffset.MinValue;
    private WiFiAdapter? _wifiAdapter;
    private Task<(WiFiAdapter? Adapter, WifiAccessState Access)>? _wifiAdapterOpen;
    private bool _wifiOpenRequestsAccess;
    private WifiAccessState _wifiAccessState = WifiAccessState.Unknown;
    private int _wifiScanGeneration;
    private bool _wifiScanInProgress;
    private bool _wifiScanFailed;

    internal BluetoothDiscovery Bluetooth { get; } = new();

    internal ForegroundAppTracker ForegroundApp { get; } = new();

    public EnergySaverMonitor EnergySaver { get; } = new();

    public string AdjustVolume(int deltaPercent)
    {
        return AudioDeviceManager.AdjustVolume(deltaPercent);
    }

    public BluetoothStatusSnapshot GetBluetoothStatus(Action? onDevicesUpdated = null, bool forceRefresh = false)
    {
        return this.Bluetooth.GetStatus(onDevicesUpdated, forceRefresh);
    }

    public string ConnectToWifi(WifiNetworkOption network, string? password = null)
    {
        try
        {
            var needsAccess = this.CheckWifiAccess() != WifiAccessState.Allowed;
            var (adapter, access) = this.OpenWifiAdapterAsync(requestAccess: true, reset: needsAccess).GetAwaiter().GetResult();
            if (adapter is null)
            {
                return BuildWifiUnavailableMessage(access);
            }

            if (adapter.NetworkAdapter.NetworkAdapterId != network.AdapterId)
            {
                return "The selected Wi-Fi adapter is no longer available.";
            }

            var result = ConnectToWifi(adapter, network, password);

            this.RefreshWifiScan();

            return result.ConnectionStatus == WiFiConnectionStatus.Success
                ? $"Connected to {network.Ssid}"
                : $"Windows could not connect to {network.Ssid} ({result.ConnectionStatus}).";
        }
        catch
        {
            return $"Windows could not connect to {network.Ssid}.";
        }
    }

    public bool CycleInputLanguage()
    {
        return NativeMethods.SendChord(NativeMethods.VirtualKeyLeftWindows, NativeMethods.VirtualKeySpace);
    }

    internal static bool SetInputLanguage(nint window, string layoutId)
    {
        var handle = NativeMethods.GetInstalledKeyboardLayouts().FirstOrDefault(candidate => FormatLayoutHandle(candidate) == layoutId);
        return window != 0 && handle != 0 && NativeMethods.PostMessage(window, NativeMethods.WmInputLangChangeRequest, 0, handle);
    }

    public string DisconnectFromWifi(WifiNetworkOption network)
    {
        try
        {
            var access = this.CheckWifiAccess();
            if (!WifiStatusSnapshot.CanScanWith(access))
            {
                return BuildWifiUnavailableMessage(access);
            }

            var (adapter, openAccess) = this.OpenWifiAdapterAsync(requestAccess: false).GetAwaiter().GetResult();
            if (adapter is null)
            {
                return BuildWifiUnavailableMessage(openAccess);
            }

            if (adapter.NetworkAdapter.NetworkAdapterId != network.AdapterId)
            {
                return "The selected Wi-Fi adapter is no longer available.";
            }

            var groups = GetVisibleWifiGroups(adapter);
            var profiles = WifiProfiles.GetVisible(network.AdapterId);
            var connected = GetConnectedNetwork(adapter);
            if (connected is null || connected.Value.Ssid != network.Ssid)
            {
                return $"You are no longer connected to {network.Ssid}.";
            }

            if (MatchConnectedNetwork(connected, groups.Select(group => group.Key), profiles) != WifiNetworkKey.From(network.NativeNetwork))
            {
                return "Windows could not verify the selected Wi-Fi network. Rescan and try again.";
            }

            adapter.Disconnect();
            this.RefreshWifiScan();
            return $"Disconnected from {network.Ssid}.";
        }
        catch
        {
            return "Windows could not disconnect the Wi-Fi adapter.";
        }
    }

    public string ForgetWifiNetwork(WifiNetworkOption network)
    {
        try
        {
            var profile = WifiProfiles.GetVisible(network.AdapterId).GetValueOrDefault(WifiNetworkKey.From(network.NativeNetwork));
            if (profile is null || profile.Name != network.ProfileName)
            {
                return "The selected Wi-Fi profile is no longer available.";
            }

            var deleted = WifiProfiles.Delete(network.AdapterId, profile.Name);
            this.RefreshWifiScan();
            return deleted ? $"Forgot {network.Ssid}." : "Windows could not forget that Wi-Fi profile.";
        }
        catch
        {
            return "Windows could not forget that Wi-Fi profile.";
        }
    }

    public string CopyTextToClipboard(string label, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return $"No {label} is available to copy.";
        }

        try
        {
            ClipboardHelper.SetText(text);
            return string.Equals(ClipboardHelper.GetText(), text, StringComparison.Ordinal)
                ? $"Copied {label}."
                : $"Windows could not copy {label}.";
        }
        catch
        {
            return $"Windows could not copy {label}.";
        }
    }

    public string RequestWifiAccess()
    {
        var (adapter, access) = this.OpenWifiAdapterAsync(requestAccess: true, reset: true).GetAwaiter().GetResult();
        return adapter is not null ? "Wi-Fi scanning access granted." : BuildWifiUnavailableMessage(access);
    }

    public AudioStatusSnapshot GetAudioStatus(bool includeDevices = true)
    {
        return AudioDeviceManager.GetAudioStatus(includeDevices);
    }

    public AccessibilityStatusSnapshot GetAccessibilityStatus()
    {
        try
        {
            var isMagnifierAvailable = File.Exists(MagnifierExePath);
            var isNarratorAvailable = File.Exists(NarratorExePath);
            var isLiveCaptionsAvailable = File.Exists(LiveCaptionsExePath);
            var isVoiceAccessAvailable = File.Exists(VoiceAccessExePath);

            _ = TryGetColorFiltersEnabled(out var isColorFiltersOn, out var isColorFiltersStateKnown);
            _ = TryGetMonoAudioEnabled(out var isMonoAudioOn, out var isMonoAudioStateKnown);
            _ = NativeMethods.TryGetStickyKeysEnabled(out var isStickyKeysOn);
            var isMagnifierOn = isMagnifierAvailable && IsProcessRunning("Magnify");
            var isNarratorOn = isNarratorAvailable && IsProcessRunning("Narrator");

            return new AccessibilityStatusSnapshot(
                isMagnifierAvailable, isMagnifierAvailable && isMagnifierOn, isNarratorAvailable, isNarratorAvailable && isNarratorOn,
                isColorFiltersStateKnown, isColorFiltersOn, ScreenTint.ReadState(), isLiveCaptionsAvailable,
                isLiveCaptionsAvailable && IsProcessRunning("LiveCaptions"), isMonoAudioStateKnown, isMonoAudioOn, isVoiceAccessAvailable,
                isVoiceAccessAvailable && IsProcessRunning("voiceaccess", "VoiceAccessHost"), isStickyKeysOn);
        }
        catch
        {
            return new AccessibilityStatusSnapshot(
                File.Exists(MagnifierExePath), false, File.Exists(NarratorExePath), false, false, false, null,
                File.Exists(LiveCaptionsExePath), false, false, false, File.Exists(VoiceAccessExePath), false, false);
        }
    }

    public bool? GetDesktopIconsVisible()
    {
        try
        {
            return ShellAutomation.GetDesktopIconsVisible();
        }
        catch
        {
            return null;
        }
    }

    public InputLanguageStatusSnapshot GetInputLanguageStatus()
    {
        var currentLayoutId = GetKeyboardLayoutId(this.ForegroundApp.GetInputWindow());
        var layouts = GetInstalledInputLanguages(currentLayoutId);
        var currentLayout = layouts.FirstOrDefault(layout => layout.IsCurrent);
        var currentDisplayName = currentLayout?.DisplayName ?? "Unknown";
        var indicator = currentLayout?.Indicator ?? BuildLanguageIndicator(currentLayoutId, currentDisplayName);

        return new InputLanguageStatusSnapshot(currentLayoutId, currentDisplayName, indicator, layouts);
    }

    public IReadOnlyList<ActiveNetworkAdapterSnapshot> GetActiveNetworkAdapters()
    {
        return this.GetActiveNetworkAdapters(out _);
    }

    internal IReadOnlyList<ActiveNetworkAdapterSnapshot> GetActiveNetworkAdapters(out bool hasInternetAccess)
    {
        hasInternetAccess = false;
        try
        {
            var (_, internetAdapter, connectivity) = GetPreferredNetwork();
            hasInternetAccess = connectivity == NetworkConnectivityLevel.InternetAccess;
            return ReadActiveAdapters(NetworkInterface.GetAllNetworkInterfaces(), internetAdapter)
                .OrderByDescending(adapter => adapter.IsInternetConnection).ThenByDescending(adapter => adapter.IsWireless)
                .ThenBy(adapter => adapter.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch
        {
            return Array.Empty<ActiveNetworkAdapterSnapshot>();
        }
    }

    private static IEnumerable<ActiveNetworkAdapterSnapshot> ReadActiveAdapters(NetworkInterface[] adapters, Guid? internetAdapter)
    {
        return adapters.Select(adapter => TryReadActiveAdapter(adapter, internetAdapter)).OfType<ActiveNetworkAdapterSnapshot>();
    }

    internal static ActiveNetworkAdapterSnapshot? GetCurrentAdapter(IReadOnlyList<ActiveNetworkAdapterSnapshot> adapters)
    {
        return adapters.FirstOrDefault(adapter => adapter.IsInternetConnection) ?? (adapters.Count == 1 ? adapters[0] : null);
    }

    internal static NetworkStatusSnapshot GetLocalNetworkStatus(bool hasWifi, IReadOnlyList<ActiveNetworkAdapterSnapshot> adapters)
    {
        if (adapters.Count == 0)
        {
            return new(hasWifi, false, false, null, null);
        }

        var current = GetCurrentAdapter(adapters);
        return new(
            hasWifi, true, current?.IsWireless == true, current is null ? "Local connections" : $"Local connection - {current.Name}", null,
            current?.LocalAddress);
    }

    public NetworkStatusSnapshot GetNetworkStatus()
    {
        try
        {
            var (profile, currentId, _) = GetPreferredNetwork();
            var adapters = NetworkInterface.GetAllNetworkInterfaces();
            var hasWifiAdapter = adapters.Any(adapter => adapter.NetworkInterfaceType == NetworkInterfaceType.Wireless80211);

            if (profile is null)
            {
                return GetLocalNetworkStatus(hasWifiAdapter, ReadActiveAdapters(adapters, null).ToArray());
            }

            int? signalPercent = null;
            var signalBars = profile.GetSignalBars();
            if (signalBars.HasValue)
            {
                signalPercent = Math.Clamp(signalBars.Value * 20, 0, 100);
            }

            var current = adapters.FirstOrDefault(adapter => Guid.TryParse(adapter.Id, out var id) && id == currentId);
            var connection = current is null ? null : TryReadActiveAdapter(current, currentId);
            connection ??= GetCurrentAdapter(ReadActiveAdapters(adapters, currentId).ToArray());
            return new NetworkStatusSnapshot(
                hasWifiAdapter, true, profile.IsWlanConnectionProfile,
                string.IsNullOrWhiteSpace(profile.ProfileName) ? null : profile.ProfileName, signalPercent, connection?.LocalAddress);
        }
        catch
        {
            return new NetworkStatusSnapshot(false, false, false, null, null);
        }
    }

    internal bool OpenInExplorer(string location)
    {
        var start = ExplorerStartInfo(location);
        return TryStart(start);
    }

    internal static ProcessStartInfo ExplorerStartInfo(string location)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
        start.ArgumentList.Add(location);
        return start;
    }

    public bool LaunchProcess(string fileName, string? arguments, string verb = "")
    {
        return TryStart(new ProcessStartInfo(fileName, arguments ?? string.Empty) { UseShellExecute = true, Verb = verb });
    }

    public bool OpenCastPanel()
    {
        return this.OpenShellTarget(CastPanelUri);
    }

    public bool OpenClassicBluetoothDevices()
    {
        return this.LaunchProcess("control.exe", "/name Microsoft.DevicesAndPrinters");
    }

    public bool OpenNetworkConnections()
    {
        return this.LaunchProcess("ncpa.cpl", arguments: null);
    }

    public bool OpenNotificationPanel()
    {
        return this.OpenUri("ms-actioncenter:") || NativeMethods.SendChord(NativeMethods.VirtualKeyLeftWindows, NativeMethods.VirtualKeyN);
    }

    public bool OpenProjectPanel()
    {
        return this.LaunchProcess("DisplaySwitch.exe", arguments: null);
    }

    public bool OpenTouchKeyboard()
    {
        var tabTip = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles), "Microsoft Shared", "Ink", "TabTip.exe");
        return ShellAutomation.ShowTouchKeyboard(() =>
            Path.IsPathFullyQualified(tabTip) && File.Exists(tabTip) && this.LaunchProcess(tabTip, arguments: null));
    }

    public bool OpenEnergySaverSettings()
    {
        return OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)
            ? this.OpenUri("ms-settings:powersleep")
            : this.OpenUri("ms-settings:batterysaver") || this.OpenUri("ms-settings:powersleep");
    }

    public bool ShowDesktop()
    {
        return ShellAutomation.ToggleDesktop();
    }

    public bool OpenTaskView()
    {
        return NativeMethods.SendChord(NativeMethods.VirtualKeyLeftWindows, NativeMethods.VirtualKeyTab);
    }

    public bool SwitchToClonedDisplays()
    {
        return NativeMethods.SetDisplayTopology(NativeMethods.SetDisplayConfigFlags.SDC_TOPOLOGY_CLONE);
    }

    public bool SwitchToExtendedDisplays()
    {
        return NativeMethods.SetDisplayTopology(NativeMethods.SetDisplayConfigFlags.SDC_TOPOLOGY_EXTEND);
    }

    public bool SwitchToExternalDisplay()
    {
        return NativeMethods.SetDisplayTopology(NativeMethods.SetDisplayConfigFlags.SDC_TOPOLOGY_EXTERNAL);
    }

    public bool SwitchToInternalDisplay()
    {
        return NativeMethods.SetDisplayTopology(NativeMethods.SetDisplayConfigFlags.SDC_TOPOLOGY_INTERNAL);
    }

    public bool OpenUri(string uri)
    {
        return TryLaunchUri(uri) || this.LaunchProcess(uri, arguments: null);
    }

    public bool OpenTroubleshooter(string getHelpUri)
    {
        return (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) && TryLaunchUri(getHelpUri))
               || this.OpenUri("ms-settings:troubleshoot");
    }

    public string SetDesktopIconsVisible(bool visible)
    {
        try
        {
            var applied = ShellAutomation.SetDesktopIconsVisible(visible);
            this.DesktopIconsChanged?.Invoke();
            return applied
                ? visible ? "Desktop icons shown." : "Desktop icons hidden."
                : "Windows Explorer could not change desktop icon visibility.";
        }
        catch
        {
            return "Windows could not update the desktop icon visibility.";
        }
    }

    public PowerStatusSnapshot GetPowerStatus()
    {
        var hasStatus = NativeMethods.GetSystemPowerStatus(out var powerStatus);

        var availablePlans = NativeMethods.GetPowerPlans(out var scheme);
        var activePlan = availablePlans.FirstOrDefault(plan => plan.IsActive);
        var isOnAcPower = powerStatus.ACLineStatus == 1;
        var availableModes = hasStatus && powerStatus.ACLineStatus is 0 or 1 ? GetPowerModes(scheme, isOnAcPower) : [];
        var currentPowerModeName = availableModes.FirstOrDefault(mode => mode.IsActive)?.Name ?? string.Empty;
        var saver = this.EnergySaver.GetState(hasStatus ? powerStatus : null);

        return new PowerStatusSnapshot(
            hasStatus && powerStatus.BatteryFlag != 255 ? (powerStatus.BatteryFlag & 128) == 0 : null,
            hasStatus && powerStatus.BatteryFlag != 255 && (powerStatus.BatteryFlag & 8) != 0,
            hasStatus && powerStatus.ACLineStatus is 0 or 1 ? isOnAcPower : null,
            hasStatus && powerStatus.BatteryLifePercent <= 100 ? powerStatus.BatteryLifePercent : null, saver.IsOn,
            activePlan?.Name ?? "Power status unavailable", availablePlans, currentPowerModeName, availableModes)
        {
            CanToggleEnergySaver = saver.CanToggle,
            EstimatedBatteryTimeRemaining = hasStatus && !isOnAcPower && powerStatus.BatteryLifeTime != uint.MaxValue
                ? TimeSpan.FromSeconds(powerStatus.BatteryLifeTime)
                : null,
        };
    }

    public bool CanToggleColorFilters()
    {
        using var key = Registry.CurrentUser.OpenSubKey(ColorFilteringRegistryPath);
        return HasValueEnabled(key, ColorFilteringHotkeyEnabledValueName, out var enabled) && enabled;
    }

    public string SetColorFilters(bool enabled)
    {
        if (TryGetColorFiltersEnabled(out var current, out _) && current == enabled)
        {
            return enabled ? "Color filters are on." : "Color filters are off.";
        }

        if (this.CanToggleColorFilters()
            && NativeMethods.SendChord(NativeMethods.VirtualKeyLeftWindows, NativeMethods.VirtualKeyLeftControl, NativeMethods.VirtualKeyC)
            && SpinWait.SpinUntil(() => TryGetColorFiltersEnabled(out var value, out _) && value == enabled, 1500))
        {
            return enabled ? "Color filters turned on." : "Color filters turned off.";
        }

        return "Windows could not confirm the change. Open Color filters settings to change it.";
    }

    public string SetLiveCaptions(bool enabled)
    {
        if (!File.Exists(LiveCaptionsExePath))
        {
            return "Live captions are not available on this Windows build.";
        }

        if (IsProcessRunning("LiveCaptions") == enabled)
        {
            return enabled ? "Live captions is on." : "Live captions is off.";
        }

        if (!enabled)
        {
            return StopProcesses("LiveCaptions") ? "Live captions turned off." : "Windows could not turn off Live captions.";
        }

        return this.LaunchProcess(LiveCaptionsExePath, arguments: null) && SpinWait.SpinUntil(() => IsProcessRunning("LiveCaptions"), 2000)
            ? "Live captions turned on."
            : "Windows could not start Live captions.";
    }

    public string SetMagnifier(bool enabled)
    {
        if (!File.Exists(MagnifierExePath))
        {
            return "Magnifier is not available on this Windows build.";
        }

        if (IsProcessRunning("Magnify") == enabled)
        {
            return enabled ? "Magnifier is on." : "Magnifier is off.";
        }

        if (!enabled)
        {
            if (NativeMethods.SendChord(NativeMethods.VirtualKeyLeftWindows, NativeMethods.VirtualKeyEscape)
                && SpinWait.SpinUntil(() => !IsProcessRunning("Magnify"), 2000))
            {
                return "Magnifier turned off.";
            }

            return StopProcesses("Magnify") ? "Magnifier turned off." : "Windows could not turn off Magnifier.";
        }

        return this.LaunchProcess(MagnifierExePath, arguments: null) && SpinWait.SpinUntil(() => IsProcessRunning("Magnify"), 2000)
            ? "Magnifier turned on."
            : "Windows could not start Magnifier.";
    }

    public string SetNarrator(bool enabled)
    {
        if (!File.Exists(NarratorExePath))
        {
            return "Narrator is not available on this Windows build.";
        }

        if (IsProcessRunning("Narrator") == enabled)
        {
            return enabled ? "Narrator is on." : "Narrator is off.";
        }

        if (!enabled)
        {
            if (NativeMethods.SendChord(
                    NativeMethods.VirtualKeyLeftWindows, NativeMethods.VirtualKeyLeftControl, NativeMethods.VirtualKeyEnter)
                && SpinWait.SpinUntil(() => !IsProcessRunning("Narrator"), 2000))
            {
                return "Narrator turned off.";
            }

            return StopProcesses("Narrator") ? "Narrator turned off." : "Windows could not turn off Narrator.";
        }

        return this.LaunchProcess(NarratorExePath, arguments: null) && SpinWait.SpinUntil(() => IsProcessRunning("Narrator"), 2000)
            ? "Narrator turned on."
            : "Windows could not start Narrator.";
    }

    public string SetStickyKeys(bool enabled)
    {
        if (!NativeMethods.TryGetStickyKeysEnabled(out var isEnabled))
        {
            return "Windows could not read the Sticky Keys state.";
        }

        return (enabled == isEnabled || NativeMethods.TrySetStickyKeysEnabled(enabled))
            ? enabled ? "Sticky Keys turned on." : "Sticky Keys turned off."
            : "Windows could not change the Sticky Keys setting.";
    }

    public string SetVoiceAccess(bool enabled)
    {
        if (!File.Exists(VoiceAccessExePath))
        {
            return "Voice access is not available on this Windows build.";
        }

        if (IsProcessRunning("voiceaccess", "VoiceAccessHost") == enabled)
        {
            return enabled ? "Voice access is on." : "Voice access is off.";
        }

        if (!enabled)
        {
            return StopProcesses("voiceaccess", "VoiceAccessHost")
                ? "Voice access turned off."
                : "Windows could not turn off Voice access.";
        }

        return this.LaunchProcess(VoiceAccessExePath, arguments: null)
               && SpinWait.SpinUntil(() => IsProcessRunning("voiceaccess", "VoiceAccessHost"), 2000)
            ? "Voice access turned on."
            : "Windows could not start Voice access.";
    }

    public string SetDefaultAudioDevice(string deviceId, AudioUsage usage)
    {
        return AudioDeviceManager.SetDefaultDevice(deviceId, usage);
    }

    public string SetAudioEnhancements(string deviceId, bool enabled)
    {
        return AudioDeviceManager.SetEnhancements(deviceId, enabled);
    }

    public string SetListenToThisDevice(string deviceId, bool enabled)
    {
        return AudioDeviceManager.SetListenToThisDevice(deviceId, enabled);
    }

    public string SetVolume(int percent)
    {
        return AudioDeviceManager.SetVolume(percent);
    }

    public string SetPowerPlan(string planGuid)
    {
        return Guid.TryParse(planGuid, out var scheme) && NativeMethods.TrySetPowerPlan(scheme)
            ? "Power plan updated."
            : "Windows could not switch the active power plan.";
    }

    public string SetPowerMode(string modeGuid, bool isOnAcPower)
    {
        if (!Guid.TryParse(modeGuid, out var parsedModeGuid))
        {
            return "Windows could not identify that power mode.";
        }

        try
        {
            if (EnergySaverMonitor.SupportsAcPower && this.EnergySaver.GetState(null).IsOn == true)
            {
                return "Turn off Energy saver to change the power mode.";
            }

            if (!NativeMethods.GetSystemPowerStatus(out var power) || power.ACLineStatus != (isOnAcPower ? 1 : 0))
            {
                return "The power source changed or is unavailable. Select the power mode again.";
            }

            if (!NativeMethods.TryGetActivePowerSchemeGuid(out var scheme) || !NativeMethods.SupportsPowerModes(scheme, isOnAcPower))
            {
                return "The active power plan does not support power modes. Choose a Balanced plan to use them.";
            }

            return NativeMethods.TrySetUserConfiguredPowerMode(isOnAcPower, parsedModeGuid)
                ? $"Power mode preference updated for {(isOnAcPower ? "plugged-in use" : "battery use")}."
                : "Windows could not change this preference. Check the active power plan in Power settings.";
        }
        catch
        {
            return "Windows could not switch the current power mode.";
        }
    }

    public (Guid Scheme, uint Percent, bool CanChange)? GetEnergySaverBatteryThreshold(bool? hasBattery)
    {
        if (hasBattery == true
            && NativeMethods.TryGetActivePowerSchemeGuid(out var scheme)
            && NativeMethods.TryGetEnergySaverBatteryThreshold(scheme, out var threshold))
        {
            return (scheme, threshold, NativeMethods.CanSetEnergySaverBatteryThreshold());
        }

        return null;
    }

    public string SetEnergySaverBatteryThreshold(Guid scheme, uint percent)
    {
        if (!NativeMethods.GetSystemPowerStatus(out var power)
            || power.BatteryFlag == 255
            || (power.BatteryFlag & 128) != 0
            || !NativeMethods.TrySetEnergySaverBatteryThreshold(scheme, percent))
        {
            return "Windows could not apply the automatic battery threshold to the active power plan.";
        }

        return percent == 0 ? "Automatic activation on battery is off." : $"Automatic battery threshold set to {percent}%.";
    }

    public string ToggleMute()
    {
        return AudioDeviceManager.ToggleMute();
    }

    public WifiStatusSnapshot GetWifiStatus()
    {
        var access = this.CheckWifiAccess();
        var adapter = this.GetCachedWifiAdapter();
        try
        {
            if (access == WifiAccessState.Allowed && adapter is not null)
            {
                return this.BuildWifiStatus(adapter, access);
            }
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            ExtensionErrors.Log("Read nearby Wi-Fi networks", ex);
            lock (this._wifiGate)
            {
                if (ReferenceEquals(adapter, this._wifiAdapter))
                {
                    this._wifiAdapter = null;
                    this._wifiScanFailed = true;
                    this._lastWifiScan = DateTimeOffset.UtcNow;
                }
            }
        }

        var hasAdapter = HasWifiAdapter();
        lock (this._wifiGate)
        {
            return new WifiStatusSnapshot(hasAdapter, access, this._wifiScanInProgress, []) { ScanFailed = this._wifiScanFailed };
        }
    }

    public void RefreshWifiScan()
    {
        lock (this._wifiGate)
        {
            this._lastWifiScan = DateTimeOffset.MinValue;
        }
    }

    internal void ResetWifiScan()
    {
        lock (this._wifiGate)
        {
            this._wifiScanGeneration++;
            this._wifiAdapter = null;
            this._wifiAdapterOpen = null;
            this._wifiScanFailed = false;
            this._lastWifiScan = DateTimeOffset.MinValue;
        }
    }

    private static string BuildLanguageIndicator(string layoutId, string displayName)
    {
        var culture = GetCultureFromLayoutId(layoutId);
        var source = culture?.ThreeLetterISOLanguageName ?? displayName;
        var indicator = new string(source.Where(char.IsLetter).Take(3).ToArray()).ToUpperInvariant();
        return string.IsNullOrWhiteSpace(indicator) ? "IME" : indicator;
    }

    private static string BuildWifiUnavailableMessage(WifiAccessState accessState)
    {
        return accessState switch
        {
            WifiAccessState.Allowed => "Windows could not open a Wi-Fi adapter. Try Rescan Wi-Fi.",
            WifiAccessState.DeniedBySystem => "Wi-Fi scanning is blocked by policy or missing location permission.",
            WifiAccessState.DeniedByUser => "Wi-Fi scanning was denied. Check Location privacy settings.",
            _ => "Windows could not verify Wi-Fi access. Check Location privacy settings and try again.",
        };
    }

    private static CultureInfo? GetCultureFromLayoutId(string layoutId)
    {
        if (!uint.TryParse(layoutId, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var layoutValue))
        {
            return null;
        }

        var languageId = (int)(layoutValue & 0xffff);
        try
        {
            return CultureInfo.GetCultureInfo(languageId);
        }
        catch
        {
            return null;
        }
    }

    internal static string GetKeyboardLayoutId(nint window)
    {
        var thread = window == 0 ? 0 : NativeMethods.GetWindowThreadProcessId(window, 0);
        return thread == 0 ? string.Empty : FormatLayoutHandle(NativeMethods.GetKeyboardLayout(thread));
    }

    private static string FormatLayoutHandle(nint handle)
    {
        return unchecked((uint)handle).ToString("X8", CultureInfo.InvariantCulture);
    }

    private static List<InputLanguageLayout> GetInstalledInputLanguages(string currentLayoutId)
    {
        var layouts = new List<InputLanguageLayout>();
        foreach (var handle in NativeMethods.GetInstalledKeyboardLayouts())
        {
            var id = FormatLayoutHandle(handle);
            var culture = GetCultureFromLayoutId(id);
            var name = LayoutNames.GetOrAdd(unchecked((uint)handle), GetKeyboardLayoutDisplayName);
            layouts.Add(
                new InputLanguageLayout(id, BuildLanguageIndicator(id, name), name, culture?.DisplayName ?? id, id == currentLayoutId));
        }

        return layouts;
    }

    private static string GetKeyboardLayoutDisplayName(uint handle)
    {
        var device = handle >> 16;
        var id = (device == 0 || (device & 0xF000) == 0xE000 ? handle : device).ToString("X8", CultureInfo.InvariantCulture);
        var fallback = GetCultureFromLayoutId(FormatLayoutHandle((nint)handle))?.DisplayName ?? id;
        using var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Keyboard Layouts");
        if (root is null)
        {
            return fallback;
        }

        if ((device & 0xF000) == 0xF000)
        {
            var special = (device & 0xFFF).ToString("X4", CultureInfo.InvariantCulture);
            foreach (var name in root.GetSubKeyNames())
            {
                using var key = root.OpenSubKey(name);
                if (string.Equals(key?.GetValue("Layout Id") as string, special, StringComparison.OrdinalIgnoreCase))
                {
                    return key?.GetValue("Layout Text") as string ?? fallback;
                }
            }
        }

        using var layout = root.OpenSubKey(id);
        return layout?.GetValue("Layout Text") as string ?? fallback;
    }

    private static bool HasValueEnabled(RegistryKey? key, string valueName, out bool enabled)
    {
        enabled = false;
        var rawValue = key?.GetValue(valueName);
        switch (rawValue)
        {
            case int intValue:
                enabled = intValue != 0;
                return true;
            case long longValue:
                enabled = longValue != 0;
                return true;
            case string stringValue when int.TryParse(stringValue, out var parsedValue):
                enabled = parsedValue != 0;
                return true;
            default:
                return false;
        }
    }

    private static int GetSessionId()
    {
        using var process = Process.GetCurrentProcess();
        return process.SessionId;
    }

    private static bool IsProcessRunning(params string[] processNames)
    {
        var running = false;
        foreach (var name in processNames)
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                using (process)
                {
                    try
                    {
                        running |= process.SessionId == CurrentSession && !process.HasExited;
                    }
                    catch (InvalidOperationException)
                    {
                        // The process exited during enumeration.
                    }
                }
            }
        }

        return running;
    }

    private static bool StopProcesses(params string[] processNames)
    {
        foreach (var name in processNames)
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                using (process)
                {
                    try
                    {
                        if (process.SessionId == CurrentSession && !process.HasExited)
                        {
                            process.CloseMainWindow();
                        }
                    }
                    catch (InvalidOperationException)
                    {
                        // The process has already exited.
                    }
                }
            }
        }

        return SpinWait.SpinUntil(() => !IsProcessRunning(processNames), 2000);
    }

    private static bool TryGetColorFiltersEnabled(out bool enabled, out bool stateKnown)
    {
        using var key = Registry.CurrentUser.OpenSubKey(ColorFilteringRegistryPath);
        stateKnown = HasValueEnabled(key, ColorFilteringActiveValueName, out enabled);
        return stateKnown;
    }

    private static bool TryGetMonoAudioEnabled(out bool enabled, out bool stateKnown)
    {
        using var key = Registry.CurrentUser.OpenSubKey(MonoAudioRegistryPath);
        stateKnown = HasValueEnabled(key, MonoAudioValueName, out enabled);
        return stateKnown;
    }

    private WifiStatusSnapshot BuildWifiStatus(WiFiAdapter adapter, WifiAccessState access)
    {
        var adapterId = adapter.NetworkAdapter.NetworkAdapterId;
        var knownProfiles = WifiProfiles.GetVisible(adapterId);
        var groups = GetVisibleWifiGroups(adapter);
        var connected = MatchConnectedNetwork(GetConnectedNetwork(adapter), groups.Select(group => group.Key), knownProfiles);

        var networks = groups.Select(group =>
            {
                var strongest = group.OrderByDescending(network => network.SignalBars).First();
                var signalPercent = Math.Clamp(strongest.SignalBars * 20, 0, 100);
                var security = strongest.SecuritySettings;
                var isSecure = security.NetworkEncryptionType != NetworkEncryptionType.None;
                var profile = knownProfiles.GetValueOrDefault(group.Key);

                return new WifiNetworkOption(
                    strongest.Ssid, signalPercent, isSecure, profile?.Name, connected == group.Key, adapterId, strongest);
            }).OrderByDescending(network => network.IsConnected).ThenByDescending(network => network.SignalPercent)
            .ThenBy(network => network.Ssid, StringComparer.OrdinalIgnoreCase).ToArray();

        lock (this._wifiGate)
        {
            return new WifiStatusSnapshot(true, access, this._wifiScanInProgress, networks) { ScanFailed = this._wifiScanFailed, };
        }
    }

    private static (ConnectionProfile? Profile, Guid? AdapterId, NetworkConnectivityLevel Connectivity) GetPreferredNetwork()
    {
        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            var connectivity = profile?.GetNetworkConnectivityLevel() ?? NetworkConnectivityLevel.None;
            if (profile is not null && connectivity != NetworkConnectivityLevel.None)
            {
                return (profile, profile.NetworkAdapter?.NetworkAdapterId, connectivity);
            }
        }
        catch (Exception ex)
        {
            ExtensionErrors.Trace("Read preferred network connection", ex);
        }

        return (null, null, NetworkConnectivityLevel.None);
    }

    private static ActiveNetworkAdapterSnapshot? TryReadActiveAdapter(NetworkInterface networkInterface, Guid? internetAdapter)
    {
        try
        {
            return IsRelevantActiveAdapter(networkInterface) ? CreateActiveNetworkAdapterSnapshot(networkInterface, internetAdapter) : null;
        }
        catch (NetworkInformationException)
        {
            return null;
        }
    }

    private static ActiveNetworkAdapterSnapshot CreateActiveNetworkAdapterSnapshot(NetworkInterface networkInterface, Guid? internetAdapter)
    {
        var properties = networkInterface.GetIPProperties();
        var typeLabel = GetAdapterTypeLabel(networkInterface);
        var ipv4Addresses = GetAdapterAddresses(properties, AddressFamily.InterNetwork);
        var ipv6Addresses = GetAdapterAddresses(properties, AddressFamily.InterNetworkV6);
        var gatewayAddresses = GetGatewayAddresses(properties);
        var dnsServers = GetDnsServers(properties);

        return new ActiveNetworkAdapterSnapshot(
            networkInterface.Id, networkInterface.Name, networkInterface.NetworkInterfaceType == NetworkInterfaceType.Wireless80211,
            Guid.TryParse(networkInterface.Id, out var adapterId) && adapterId == internetAdapter, GetLinkSpeed(networkInterface),
            typeLabel, FormatMacAddress(networkInterface.GetPhysicalAddress()), ipv4Addresses, ipv6Addresses, gatewayAddresses, dnsServers);
    }

    private static long GetLinkSpeed(NetworkInterface adapter)
    {
        try
        {
            return adapter.Speed;
        }
        catch (NetworkInformationException)
        {
            return 0;
        }
    }

    private static string GetAdapterTypeLabel(NetworkInterface networkInterface)
    {
        return networkInterface.NetworkInterfaceType switch
        {
            NetworkInterfaceType.Wireless80211 => "Wi-Fi",
            NetworkInterfaceType.Ethernet => "Ethernet",
            NetworkInterfaceType.GigabitEthernet => "Ethernet",
            NetworkInterfaceType.FastEthernetFx => "Ethernet",
            NetworkInterfaceType.FastEthernetT => "Ethernet",
            NetworkInterfaceType.Ppp => "VPN/PPP",
            _ => networkInterface.NetworkInterfaceType.ToString(),
        };
    }

    private static string[] GetAdapterAddresses(IPInterfaceProperties properties, AddressFamily addressFamily)
    {
        return properties.UnicastAddresses
            .Where(address => address.Address.AddressFamily == addressFamily
                              && address.DuplicateAddressDetectionState is DuplicateAddressDetectionState.Preferred
                                  or DuplicateAddressDetectionState.Deprecated)
            .OrderBy(address => address.DuplicateAddressDetectionState == DuplicateAddressDetectionState.Deprecated)
            .Select(address => address.Address)
            .Where(address => !IPAddress.IsLoopback(address) && !address.Equals(IPAddress.Any) && !address.Equals(IPAddress.IPv6Any))
            .Select(address => address.ToString()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static string[] GetGatewayAddresses(IPInterfaceProperties properties)
    {
        return properties.GatewayAddresses.Select(gateway => gateway.Address).Where(address => address is not null)
            .Where(address => !IPAddress.Any.Equals(address) && !IPAddress.IPv6Any.Equals(address)).Select(address => address!.ToString())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static string[] GetDnsServers(IPInterfaceProperties properties)
    {
        return properties.DnsAddresses.Where(address => !IPAddress.Any.Equals(address) && !IPAddress.IPv6Any.Equals(address))
            .Select(address => address.ToString()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static string? FormatMacAddress(PhysicalAddress? physicalAddress)
    {
        var bytes = physicalAddress?.GetAddressBytes();
        if (bytes is null || bytes.Length == 0)
        {
            return null;
        }

        return string.Join("-", bytes.Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));
    }

    private static bool HasDefaultRoute(IPInterfaceProperties properties)
    {
        return properties.GatewayAddresses.Any(gateway =>
            gateway.Address is not null && !IPAddress.Any.Equals(gateway.Address) && !IPAddress.IPv6Any.Equals(gateway.Address));
    }

    private static bool HasWifiAdapter()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Any(adapter => adapter.NetworkInterfaceType == NetworkInterfaceType.Wireless80211);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsRelevantActiveAdapter(NetworkInterface networkInterface)
    {
        if (networkInterface.OperationalStatus != OperationalStatus.Up)
        {
            return false;
        }

        if (networkInterface.NetworkInterfaceType is NetworkInterfaceType.Loopback)
        {
            return false;
        }

        var properties = networkInterface.GetIPProperties();
        return properties.UnicastAddresses.Any(address => !IPAddress.IsLoopback(address.Address)) || HasDefaultRoute(properties);
    }

    private static WiFiConnectionResult ConnectToWifi(WiFiAdapter adapter, WifiNetworkOption network, string? password)
    {
        if (!string.IsNullOrEmpty(password))
        {
            var credential = new PasswordCredential { Password = password, };

            return adapter.ConnectAsync(network.NativeNetwork, WiFiReconnectionKind.Automatic, credential).AsTask().GetAwaiter()
                .GetResult();
        }

        return adapter.ConnectAsync(network.NativeNetwork, WiFiReconnectionKind.Automatic).AsTask().GetAwaiter().GetResult();
    }

    private static ILookup<WifiNetworkKey, WiFiAvailableNetwork> GetVisibleWifiGroups(WiFiAdapter adapter)
    {
        return adapter.NetworkReport.AvailableNetworks.Where(network => !string.IsNullOrEmpty(network.Ssid)).ToLookup(WifiNetworkKey.From);
    }

    private static WifiNetworkKey? GetConnectedNetwork(WiFiAdapter adapter)
    {
        var profile = adapter.NetworkAdapter.GetConnectedProfileAsync().AsTask().GetAwaiter().GetResult();
        return profile?.IsWlanConnectionProfile == true
            ? new WifiNetworkKey(
                profile.WlanConnectionProfileDetails.GetConnectedSsid(), profile.NetworkSecuritySettings.NetworkAuthenticationType,
                profile.NetworkSecuritySettings.NetworkEncryptionType)
            : null;
    }

    private static WifiNetworkKey? MatchConnectedNetwork(
        WifiNetworkKey? connected,
        IEnumerable<WifiNetworkKey> visible,
        IReadOnlyDictionary<WifiNetworkKey, WifiProfiles.Profile> profiles)
    {
        if (connected is not { } current)
        {
            return null;
        }

        var candidates = visible.Where(key => key.Ssid == current.Ssid).ToArray();
        if (candidates.Length == 1)
        {
            return candidates[0];
        }

        var activeProfiles = profiles
            .Where(pair =>
                pair.Value.Connected && pair.Key.Ssid == current.Ssid && (candidates.Length == 0 || candidates.Contains(pair.Key)))
            .Select(pair => pair.Key).Take(2).ToArray();
        if (activeProfiles.Length == 1)
        {
            return activeProfiles[0];
        }

        // A newly opened adapter can have a connected profile before it has a scan report.
        return candidates.Length == 0 || candidates.Contains(current) ? current : null;
    }

    private WiFiAdapter? GetCachedWifiAdapter()
    {
        lock (this._wifiGate)
        {
            return this._wifiAdapter;
        }
    }

    private WifiAccessState CheckWifiAccess()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100))
        {
            lock (this._wifiGate)
            {
                return this._wifiAccessState;
            }
        }

        try
        {
            return AppCapability.Create("wiFiControl").CheckAccess() switch
            {
                AppCapabilityAccessStatus.Allowed => WifiAccessState.Allowed,
                AppCapabilityAccessStatus.DeniedByUser => WifiAccessState.DeniedByUser,
                AppCapabilityAccessStatus.DeniedBySystem or AppCapabilityAccessStatus.NotDeclaredByApp => WifiAccessState.DeniedBySystem,
                _ => WifiAccessState.Unknown,
            };
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            ExtensionErrors.Log("Check Wi-Fi access", ex);
            return WifiAccessState.Unavailable;
        }
    }

    private Task<(WiFiAdapter? Adapter, WifiAccessState Access)> OpenWifiAdapterAsync(bool requestAccess, bool reset = false)
    {
        lock (this._wifiGate)
        {
            var prompt = requestAccess || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100);
            if (this._wifiAdapterOpen is { } pending && (!prompt || this._wifiOpenRequestsAccess))
            {
                return pending;
            }

            if (reset || this._wifiAdapterOpen is not null)
            {
                this.ResetWifiScan();
            }
            else if (this._wifiAdapter is not null)
            {
                return Task.FromResult<(WiFiAdapter?, WifiAccessState)>((this._wifiAdapter, WifiAccessState.Allowed));
            }

            var generation = this._wifiScanGeneration;
            this._wifiOpenRequestsAccess = prompt;
            // Request consent as the extension, outside Command Palette's incoming COM call.
            this._wifiAdapterOpen = Task.Run(() => this.ReadWifiAdapterAsync(generation, prompt));
            return this._wifiAdapterOpen;
        }
    }

    private async Task<(WiFiAdapter? Adapter, WifiAccessState Access)> ReadWifiAdapterAsync(int generation, bool prompt)
    {
        var access = WifiAccessState.Unavailable;
        WiFiAdapter? adapter = null;
        try
        {
            access = prompt
                ? (await WiFiAdapter.RequestAccessAsync()) switch
                {
                    WiFiAccessStatus.Allowed => WifiAccessState.Allowed,
                    WiFiAccessStatus.DeniedBySystem => WifiAccessState.DeniedBySystem,
                    WiFiAccessStatus.DeniedByUser => WifiAccessState.DeniedByUser,
                    _ => WifiAccessState.Unavailable,
                }
                : this.CheckWifiAccess();

            if (access == WifiAccessState.Allowed)
            {
                var devices = await DeviceInformation.FindAllAsync(WiFiAdapter.GetDeviceSelector());
                if (devices.Count != 0)
                {
                    adapter = await WiFiAdapter.FromIdAsync(devices[0].Id);
                }
            }
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            ExtensionErrors.Log(access == WifiAccessState.Allowed ? "Open a Wi-Fi adapter" : "Request Wi-Fi access", ex);
        }

        lock (this._wifiGate)
        {
            if (generation == this._wifiScanGeneration)
            {
                this._wifiAdapterOpen = null;
                this._wifiAdapter = adapter;
                this._wifiAccessState = access;
                this._wifiScanFailed = adapter is null && access == WifiAccessState.Allowed;
                return (adapter, access);
            }

            return (null, WifiAccessState.Unavailable);
        }
    }

    private static PowerModeSnapshot[] GetPowerModes(Guid scheme, bool isOnAcPower)
    {
        return NativeMethods.SupportsPowerModes(scheme, isOnAcPower)
               && NativeMethods.TryGetUserConfiguredPowerMode(isOnAcPower, out var activeModeGuid)
            ? NativeMethods.GetKnownPowerModes(activeModeGuid)
            : [];
    }

    internal bool IsWifiScanInProgress()
    {
        lock (this._wifiGate)
        {
            return this._wifiScanInProgress;
        }
    }

    private static bool TryStart(ProcessStartInfo startInfo)
    {
        try
        {
            using var process = Process.Start(startInfo);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private bool OpenShellTarget(string target)
    {
        return TryLaunchUri(target) || this.LaunchProcess("explorer.exe", target);
    }

    public bool QueueWifiScan(Action? onUpdated = null, bool forceRefresh = false)
    {
        if (!WifiStatusSnapshot.CanScanWith(this.CheckWifiAccess()))
        {
            return false;
        }

        int generation;
        Task<(WiFiAdapter? Adapter, WifiAccessState Access)> opening;
        lock (this._wifiGate)
        {
            if (this._wifiScanInProgress)
            {
                if (onUpdated is not null)
                {
                    this._wifiScanListeners.Add(onUpdated);
                }

                return false;
            }

            if (!forceRefresh && DateTimeOffset.UtcNow - this._lastWifiScan < WifiScanRefreshWindow)
            {
                return false;
            }

            generation = this._wifiScanGeneration;
            opening = this.OpenWifiAdapterAsync(requestAccess: false);
            this._wifiScanInProgress = true;
            if (onUpdated is not null)
            {
                this._wifiScanListeners.Add(onUpdated);
            }
        }

        _ = Task.Run(async () =>
        {
            var failed = false;
            WiFiAdapter? adapter = null;
            try
            {
                var opened = await opening.ConfigureAwait(false);
                adapter = opened.Adapter;
                if (adapter is not null)
                {
                    await adapter.ScanAsync();
                }
                else
                {
                    failed = opened.Access == WifiAccessState.Allowed;
                }
            }
            catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
            {
                ExtensionErrors.Log("Scan for nearby Wi-Fi networks", ex);
                failed = true;
            }
            finally
            {
                Action[] listeners;
                lock (this._wifiGate)
                {
                    if (generation == this._wifiScanGeneration && ReferenceEquals(adapter, this._wifiAdapter))
                    {
                        this._lastWifiScan = DateTimeOffset.UtcNow;
                        this._wifiScanFailed = failed;
                        if (failed)
                        {
                            this._wifiAdapter = null;
                        }
                    }

                    this._wifiScanInProgress = false;
                    listeners = [.. this._wifiScanListeners];
                    this._wifiScanListeners.Clear();
                }

                foreach (var listener in listeners)
                {
                    ExtensionErrors.RunCallback("Update Wi-Fi scan results", listener);
                }
            }
        });

        return true;
    }

    private static bool TryLaunchUri(string uri)
    {
        try
        {
            return Uri.TryCreate(uri, UriKind.Absolute, out var parsedUri)
                   && Launcher.LaunchUriAsync(parsedUri).AsTask().GetAwaiter().GetResult();
        }
        catch
        {
            return false;
        }
    }
}
