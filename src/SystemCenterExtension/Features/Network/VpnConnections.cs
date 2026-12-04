// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.ComponentModel;
using System.Diagnostics;
using Windows.Win32;
using Windows.Win32.NetworkManagement.Rras;

namespace JPSoftworks.SystemCenterExtension;

internal sealed record VpnEndpoint(string Name, string Phonebook, Guid ProfileId, bool AllUsers, nint Handle = 0, Guid SessionId = default)
{
    internal bool SameProfile(VpnEndpoint other)
    {
        return string.Equals(this.Name, other.Name, StringComparison.OrdinalIgnoreCase)
               && string.Equals(this.Phonebook, other.Phonebook, StringComparison.OrdinalIgnoreCase)
               && (this.ProfileId == Guid.Empty || other.ProfileId == Guid.Empty || this.ProfileId == other.ProfileId);
    }
}

internal static unsafe class VpnConnections
{
    private const uint BufferTooSmall = 603;
    private const uint VpnEntryType = 2;

    internal static VpnEndpoint[] GetChoices(bool connect)
    {
        var active = Enumerate(new RASCONNW { dwSize = (uint)sizeof(RASCONNW) }, PInvoke.RasEnumConnections)
            .Where(c => string.Equals(c.szDeviceType.ToString(), "vpn", StringComparison.OrdinalIgnoreCase)).Select(c => new VpnEndpoint(
                c.szEntryName.ToString(), c.szPhonebook.ToString(), c.guidEntry, (c.dwFlags & 1) != 0, c.hrasconn, c.guidCorrelationId))
            .ToArray();
        if (!connect)
        {
            return active;
        }

        return GetSavedProfiles().Where(profile => !active.Any(profile.SameProfile)).ToArray();
    }

    internal static VpnEndpoint[] GetSavedProfiles()
    {
        var entries = Enumerate(
            new RASENTRYNAMEW { dwSize = (uint)sizeof(RASENTRYNAMEW) },
            static (RASENTRYNAMEW* buffer, ref uint bytes, out uint count) =>
                PInvoke.RasEnumEntries(null, null, buffer, ref bytes, out count));
        var choices = new List<VpnEndpoint>();
        foreach (var entry in entries)
        {
            var name = entry.szEntryName.ToString();
            var phonebook = entry.szPhonebookPath.ToString();
            if (GetVpnProfileId(phonebook, name) is not Guid id)
            {
                continue;
            }

            choices.Add(new VpnEndpoint(name, phonebook, id, (entry.dwFlags & 1) != 0));
        }

        return choices.ToArray();
    }

    private static T[] Enumerate<T>(T first, EnumerateRas<T> enumerate)
        where T : unmanaged
    {
        uint bytes = (uint)sizeof(T);
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var buffer = new T[checked((bytes + (uint)sizeof(T) - 1) / (uint)sizeof(T))];
            buffer[0] = first;
            uint result, count;
            fixed (T* data = buffer)
            {
                result = enumerate(data, ref bytes, out count);
            }

            if (result == 0)
            {
                return buffer[..checked((int)count)];
            }

            if (result != BufferTooSmall)
            {
                throw Error(result);
            }
        }

        throw Error(BufferTooSmall);
    }

    private static Guid? GetVpnProfileId(string phonebook, string name)
    {
        uint bytes = (uint)sizeof(RASENTRYW);
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var buffer = new byte[bytes];
            fixed (byte* data = buffer)
            {
                var entry = (RASENTRYW*)data;
                entry->dwSize = (uint)sizeof(RASENTRYW);
                var result = PInvoke.RasGetEntryProperties(phonebook, name, entry, ref bytes, null, null);
                if (result == 0)
                {
                    return entry->dwType == VpnEntryType ? entry->guidId : null;
                }

                if (result == 623)
                {
                    return null; // The entry was removed after enumeration.
                }

                if (result != BufferTooSmall)
                {
                    throw Error(result);
                }
            }
        }

        throw Error(BufferTooSmall);
    }

    internal static string Change(VpnEndpoint selected, bool connect)
    {
        var current = GetChoices(connect).FirstOrDefault(candidate => selected.SameProfile(candidate)
                                                                      && (connect
                                                                          || (candidate.Handle == selected.Handle
                                                                              && candidate.SessionId == selected.SessionId)));
        if (current is null)
        {
            if (connect && GetChoices(connect: false).Any(selected.SameProfile))
            {
                return $"Already connected to {selected.Name}.";
            }

            return $"The VPN profile or connection changed. Select {selected.Name} again.";
        }

        if (connect)
        {
            var dialog = new RASDIALDLG { dwSize = (uint)sizeof(RASDIALDLG) };
            fixed (char* book = current.Phonebook, name = current.Name)
            {
                if (PInvoke.RasDialDlg(book, name, null, ref dialog))
                {
                    return $"Connected to {current.Name}.";
                }
            }

            return dialog.dwError == 0
                ? "VPN connection canceled."
                : $"Windows could not connect to {current.Name} (RAS error {dialog.dwError}).";
        }

        var handle = (HRASCONN)current.Handle;
        var result = PInvoke.RasHangUp(handle);
        if (result != 0)
        {
            throw Error(result);
        }

        var timer = Stopwatch.StartNew();
        var status = new RASCONNSTATUSW { dwSize = (uint)sizeof(RASCONNSTATUSW) };
        while (timer.Elapsed < TimeSpan.FromSeconds(3))
        {
            result = PInvoke.RasGetConnectStatus(handle, ref status);
            if (result == 6 || (result == 0 && status.rasconnstate == RASCONNSTATE.RASCS_Disconnected))
            {
                return $"Disconnected from {current.Name}.";
            }

            if (result != 0)
            {
                break;
            }

            Thread.Sleep(100);
        }

        return $"Windows is processing the disconnect request for {current.Name}.";
    }

    private static Win32Exception Error(uint code)
    {
        return new((int)code, $"Windows VPN returned RAS error {code}.");
    }

    private delegate uint EnumerateRas<T>(T* entries, ref uint bytes, out uint count)
        where T : unmanaged;
}
