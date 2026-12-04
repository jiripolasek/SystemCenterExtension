// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Runtime.InteropServices;
using System.Text;
using Windows.Networking.Connectivity;

namespace JPSoftworks.SystemCenterExtension;

internal static unsafe partial class WifiProfiles
{
    private static readonly UTF8Encoding SsidEncoding = new(false, true);

    public static Dictionary<WifiNetworkKey, Profile> GetVisible(Guid adapterId)
    {
        var profiles = new Dictionary<WifiNetworkKey, Profile>();
        if (WlanOpenHandle(2, 0, out _, out var client) != 0)
        {
            return profiles;
        }

        try
        {
            if (WlanGetAvailableNetworkList(client, in adapterId, 0, 0, out var list) != 0)
            {
                return profiles;
            }

            try
            {
                var count = *(uint*)list;
                var networks = (AvailableNetwork*)((uint*)list + 2);
                for (uint i = 0; i < count; i++)
                {
                    var network = &networks[i];
                    if ((network->Flags & 2) == 0 || network->SsidLength is 0 or > 32)
                    {
                        continue;
                    }

                    string ssid;
                    try
                    {
                        ssid = SsidEncoding.GetString(network->Ssid, (int)network->SsidLength);
                    }
                    catch (DecoderFallbackException)
                    {
                        continue;
                    }

                    var authentication = GetAuthentication(network->Authentication);
                    var key = new WifiNetworkKey(ssid, authentication, GetEncryption(network->Cipher, authentication));
                    var profile = new Profile(new string(network->ProfileName), (network->Flags & 1) != 0);
                    if (profile.Connected || !profiles.ContainsKey(key))
                    {
                        profiles[key] = profile;
                    }
                }
            }
            finally
            {
                WlanFreeMemory(list);
            }
        }
        finally
        {
            _ = WlanCloseHandle(client, 0);
        }

        return profiles;
    }

    internal static NetworkAuthenticationType GetAuthentication(uint algorithm)
    {
        return algorithm switch
        {
            1 => NetworkAuthenticationType.Open80211,
            2 => NetworkAuthenticationType.SharedKey80211,
            3 => NetworkAuthenticationType.Wpa,
            4 => NetworkAuthenticationType.WpaPsk,
            5 => NetworkAuthenticationType.WpaNone,
            6 => NetworkAuthenticationType.Rsna,
            7 => NetworkAuthenticationType.RsnaPsk,
            8 => NetworkAuthenticationType.Wpa3,
            9 => NetworkAuthenticationType.Wpa3Sae,
            10 => NetworkAuthenticationType.Owe,
            11 when OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348) => NetworkAuthenticationType.Wpa3Enterprise,
            >= 0x80000000 => NetworkAuthenticationType.Ihv,
            _ => NetworkAuthenticationType.Unknown,
        };
    }

    private static NetworkEncryptionType GetEncryption(uint cipher, NetworkAuthenticationType authentication)
    {
        return cipher switch
        {
            0 => NetworkEncryptionType.None,
            1 => NetworkEncryptionType.Wep40,
            2 => NetworkEncryptionType.Tkip,
            4 => NetworkEncryptionType.Ccmp,
            5 => NetworkEncryptionType.Wep104,
            8 when OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348) => NetworkEncryptionType.Gcmp,
            9 when OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348) => NetworkEncryptionType.Gcmp256,
            0x100 when authentication is NetworkAuthenticationType.Wpa or NetworkAuthenticationType.WpaPsk => NetworkEncryptionType
                .WpaUseGroup,
            0x100 => NetworkEncryptionType.RsnUseGroup,
            0x101 => NetworkEncryptionType.Wep,
            >= 0x80000000 => NetworkEncryptionType.Ihv,
            _ => NetworkEncryptionType.Unknown,
        };
    }

    public static bool Delete(Guid adapterId, string name)
    {
        if (WlanOpenHandle(2, 0, out _, out var client) != 0)
        {
            return false;
        }

        try
        {
            return WlanDeleteProfile(client, in adapterId, name, 0) == 0;
        }
        finally
        {
            _ = WlanCloseHandle(client, 0);
        }
    }

    [LibraryImport("wlanapi.dll")]
    private static partial uint WlanOpenHandle(uint version, nint reserved, out uint negotiatedVersion, out nint client);

    [LibraryImport("wlanapi.dll")]
    private static partial uint WlanCloseHandle(nint client, nint reserved);

    [LibraryImport("wlanapi.dll")]
    private static partial uint WlanGetAvailableNetworkList(nint client, in Guid adapterId, uint flags, nint reserved, out nint list);

    [LibraryImport("wlanapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint WlanDeleteProfile(nint client, in Guid adapterId, string profileName, nint reserved);

    [LibraryImport("wlanapi.dll")]
    private static partial void WlanFreeMemory(nint memory);

    internal sealed record Profile(string Name, bool Connected);

    [StructLayout(LayoutKind.Sequential)]
    private struct AvailableNetwork
    {
        public fixed char ProfileName[256];
        public uint SsidLength;
        public fixed byte Ssid[32];
        public uint BssType;
        public uint BssidCount;
        public int Connectable;
        public uint Reason;
        public uint PhyCount;
        public fixed uint PhyTypes[8];
        public int MorePhyTypes;
        public uint SignalQuality;
        public int SecurityEnabled;
        public uint Authentication;
        public uint Cipher;
        public uint Flags;
        public uint Reserved;
    }
}
