// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Windows.Devices.WiFi;
using Windows.Networking.Connectivity;

namespace JPSoftworks.SystemCenterExtension;

internal sealed record BluetoothDeviceSnapshot(
    string Id,
    string Name,
    string Technology,
    string Subtitle,
    bool IsConnected,
    bool IsPaired,
    Guid ContainerId = default,
    int? BatteryPercent = null)
{
    internal int? ContainerBatteryPercent { get; init; }

    internal BluetoothDeviceKind Kind { get; init; }

    internal string PhysicalId =>
        BluetoothBattery.HasContainer(this.ContainerId) ? $"container:{this.ContainerId:D}" : $"endpoint:{this.Id}";
}

internal enum BluetoothDeviceKind
{
    Unknown,
    Computer,
    Phone,
    Headset,
    Headphones,
    Earbuds,
    HearingAid,
    Speaker,
    Microphone,
    Camera,
    Display,
    Keyboard,
    Mouse,
    GameController,
    Printer,
    Watch,
}

internal sealed record BluetoothStatusSnapshot(
    bool HasBluetoothRadio,
    bool IsOn,
    bool CanToggle,
    string RadioName,
    BluetoothAccessState AccessState,
    IReadOnlyList<BluetoothDeviceSnapshot> Devices,
    IReadOnlyList<BluetoothDeviceSnapshot> NewDevices,
    BluetoothLoadState KnownState,
    BluetoothLoadState NearbyState,
    bool CheckingRadio,
    bool RadioReadFailed)
{
    internal int ConnectedCount => this.GroupEndpoints().Count(group =>
        group.Any(endpoint => endpoint.IsPaired) && group.Any(endpoint => endpoint.IsConnected));

    private IEnumerable<IGrouping<string, BluetoothDeviceSnapshot>> GroupEndpoints()
    {
        return this.Devices.Concat(this.NewDevices).GroupBy(endpoint => endpoint.PhysicalId, StringComparer.OrdinalIgnoreCase);
    }

    internal IEnumerable<BluetoothDeviceGroup> DeviceGroups()
    {
        return this.GroupEndpoints().Select(group => new BluetoothDeviceGroup(group))
            .OrderBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(device => device.Id, StringComparer.OrdinalIgnoreCase);
    }
}

internal enum BluetoothLoadState { Ready, Loading, Failed }

internal enum AudioUsage
{
    Media,
    Calls,
    MediaAndCalls,
}

internal sealed record AudioDeviceSnapshot(string Id, string Name, bool IsDefault, bool IsCallsDefault)
{
    public bool IsHeadphones { get; init; }

    public bool? EnhancementsEnabled { get; init; }

    public bool? ListenToThisDeviceEnabled { get; init; }
}

internal sealed record MicrophoneStatus(string? Id, string? Name, bool? IsMuted)
{
    internal static readonly MicrophoneStatus Unavailable = new(null, null, null);

    public MicrophoneActivity Activity { get; init; } = MicrophoneActivity.Unavailable;
}

internal sealed record AudioStatusSnapshot(
    bool IsAvailable,
    int VolumePercent,
    bool IsMuted,
    string? DefaultOutputName,
    MicrophoneStatus Microphone,
    IReadOnlyList<AudioDeviceSnapshot> OutputDevices,
    IReadOnlyList<AudioDeviceSnapshot> InputDevices)
{
    public string? DefaultInputName => this.Microphone.Name;
}

internal sealed record AccessibilityStatusSnapshot(
    bool IsMagnifierAvailable,
    bool IsMagnifierOn,
    bool IsNarratorAvailable,
    bool IsNarratorOn,
    bool IsColorFiltersStateKnown,
    bool IsColorFiltersOn,
    bool? IsScreenTintOn,
    bool IsLiveCaptionsAvailable,
    bool IsLiveCaptionsOn,
    bool IsMonoAudioStateKnown,
    bool IsMonoAudioOn,
    bool IsVoiceAccessAvailable,
    bool IsVoiceAccessOn,
    bool IsStickyKeysOn)
{
    public int EnabledFeatureCount =>
        (this.IsMagnifierOn ? 1 : 0)
        + (this.IsNarratorOn ? 1 : 0)
        + (this.IsColorFiltersOn ? 1 : 0)
        + (this.IsScreenTintOn == true ? 1 : 0)
        + (this.IsLiveCaptionsOn ? 1 : 0)
        + (this.IsMonoAudioOn ? 1 : 0)
        + (this.IsVoiceAccessOn ? 1 : 0)
        + (this.IsStickyKeysOn ? 1 : 0);

    public bool HasUnknownState => !this.IsColorFiltersStateKnown || !this.IsMonoAudioStateKnown;
}

internal sealed record InputLanguageLayout(string LayoutId, string Indicator, string DisplayName, string Subtitle, bool IsCurrent);

internal sealed record InputLanguageStatusSnapshot(
    string CurrentLayoutId,
    string CurrentDisplayName,
    string Indicator,
    IReadOnlyList<InputLanguageLayout> AvailableLayouts);

internal sealed record NetworkStatusSnapshot(
    bool HasWifiAdapter,
    bool IsConnected,
    bool IsWifiConnection,
    string? ProfileName,
    int? SignalPercent,
    string? LocalAddress = null)
{
    public string Summary
    {
        get
        {
            if (!this.IsConnected)
            {
                return "Disconnected";
            }

            var connection = this.ProfileName ?? (this.IsWifiConnection ? "Wi-Fi connected" : "Network connected");
            return this.LocalAddress is null ? connection : $"{connection} - {this.LocalAddress}";
        }
    }
}

internal sealed record ActiveNetworkAdapterSnapshot(
    string Id,
    string Name,
    bool IsWireless,
    bool IsInternetConnection,
    long LinkSpeed,
    string TypeLabel,
    string? MacAddress,
    IReadOnlyList<string> IPv4Addresses,
    IReadOnlyList<string> IPv6Addresses,
    IReadOnlyList<string> GatewayAddresses,
    IReadOnlyList<string> DnsServers)
{
    public string Subtitle => this.LocalAddress is string address ? $"{this.TypeLabel}, {address}" : this.TypeLabel;

    public string? LocalAddress =>
        this.IPv4Addresses.FirstOrDefault(address => !address.StartsWith("169.254.", StringComparison.Ordinal))
        ?? this.NonLinkLocalIpv6Address ?? (this.IPv4Addresses.Count > 0 ? this.IPv4Addresses[0] : null) ?? this.FirstIpv6Address;

    public string? LocalIpv6Address => this.NonLinkLocalIpv6Address ?? this.FirstIpv6Address;

    private string? FirstIpv6Address => this.IPv6Addresses.Count > 0 ? this.IPv6Addresses[0] : null;

    private string? NonLinkLocalIpv6Address =>
        this.IPv6Addresses.FirstOrDefault(address => System.Net.IPAddress.TryParse(address, out var ip) && !ip.IsIPv6LinkLocal);

    public string? LinkSpeedText => this.LinkSpeed switch
    {
        >= 1_000_000_000 => $"{this.LinkSpeed / 1_000_000_000d:0.##} Gbps",
        >= 1_000_000 => $"{this.LinkSpeed / 1_000_000d:0.##} Mbps",
        >= 1_000 => $"{this.LinkSpeed / 1_000d:0.##} Kbps",
        > 0 => $"{this.LinkSpeed} bps",
        _ => null,
    };
}

internal sealed record PowerPlanSnapshot(string Guid, string Name, bool IsActive);

internal sealed record PowerModeSnapshot(string Guid, string Name, bool IsActive);

internal sealed record PowerStatusSnapshot(
    bool? HasBattery,
    bool IsCharging,
    bool? IsPluggedIn,
    int? BatteryPercent,
    bool? IsBatterySaverOn,
    string ActivePlanName,
    IReadOnlyList<PowerPlanSnapshot> AvailablePlans,
    string CurrentPowerModeName,
    IReadOnlyList<PowerModeSnapshot> AvailableModes)
{
    public bool CanToggleEnergySaver { get; init; }

    public TimeSpan? EstimatedBatteryTimeRemaining { get; init; }

    public string Summary => this.FormatSummary(includeBatteryPercent: true);

    public string BatteryStatus => this.IsCharging
        ? "Charging"
        : this.IsPluggedIn switch
        {
            true => "Plugged in",
            false => "On battery",
            null => "Power source unknown",
        };

    internal string FormatSummary(bool includeBatteryPercent)
    {
        var preference = string.IsNullOrEmpty(this.CurrentPowerModeName) ? this.ActivePlanName : this.CurrentPowerModeName;
        var saver = this.IsBatterySaverOn == true ? $" - {EnergySaverMonitor.FeatureName} on" : string.Empty;
        if (this.HasBattery != true)
        {
            return preference + saver;
        }

        var charge = includeBatteryPercent && this.BatteryPercent is int percent ? $"{percent}% - " : string.Empty;
        return $"{charge}{this.BatteryStatus} - {preference}{saver}";
    }
}

internal readonly record struct WifiNetworkKey(string Ssid, NetworkAuthenticationType Authentication, NetworkEncryptionType Encryption)
{
    public static WifiNetworkKey From(WiFiAvailableNetwork network)
    {
        return new(network.Ssid, network.SecuritySettings.NetworkAuthenticationType, network.SecuritySettings.NetworkEncryptionType);
    }
}

internal sealed record WifiNetworkOption(
    string Ssid,
    int SignalPercent,
    bool IsSecure,
    string? ProfileName,
    bool IsConnected,
    Guid AdapterId,
    WiFiAvailableNetwork NativeNetwork)
{
    public bool IsKnownProfile => !string.IsNullOrEmpty(this.ProfileName);

    public bool NeedsPassword => this.IsSecure
                                 && !this.IsKnownProfile
                                 && !this.IsConnected
                                 && this.NativeNetwork.SecuritySettings.NetworkAuthenticationType != NetworkAuthenticationType.Owe
                                 && !this.RequiresWindowsSetup;

    public bool RequiresWindowsSetup => !this.IsKnownProfile
                                        && this.IsSecure
                                        && this.NativeNetwork.SecuritySettings.NetworkAuthenticationType is not (
                                            NetworkAuthenticationType.WpaPsk or NetworkAuthenticationType.RsnaPsk
                                            or NetworkAuthenticationType.Wpa3Sae or NetworkAuthenticationType.Owe
                                            or NetworkAuthenticationType.SharedKey80211 or NetworkAuthenticationType.Open80211);

    public bool Matches(WifiNetworkOption other)
    {
        return this.AdapterId == other.AdapterId && WifiNetworkKey.From(this.NativeNetwork) == WifiNetworkKey.From(other.NativeNetwork);
    }
}

internal sealed record WifiStatusSnapshot(
    bool HasWifiAdapter,
    WifiAccessState AccessStatus,
    bool IsScanning,
    IReadOnlyList<WifiNetworkOption> Networks)
{
    public bool ScanFailed { get; init; }

    internal static bool CanScanWith(WifiAccessState access)
    {
        return access == WifiAccessState.Allowed
               || (access == WifiAccessState.Unknown && !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100));
    }
}

internal enum WifiAccessState
{
    Unknown,
    Allowed,
    DeniedBySystem,
    DeniedByUser,
    Unavailable,
}

internal enum BluetoothAccessState
{
    Unknown,
    Allowed,
    DeniedBySystem,
    DeniedByUser,
    Unavailable,
}
