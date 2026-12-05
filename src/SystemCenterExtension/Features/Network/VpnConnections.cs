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
    internal bool HasProfileIdentity => this.ProfileId != Guid.Empty && !string.IsNullOrEmpty(this.Phonebook);

    internal bool CanReconnect =>
        this.Handle != 0 && this.SessionId != Guid.Empty && this.HasProfileIdentity;

    internal bool SameProfile(VpnEndpoint other)
    {
        return string.Equals(this.Name, other.Name, StringComparison.OrdinalIgnoreCase)
               && string.Equals(this.Phonebook, other.Phonebook, StringComparison.OrdinalIgnoreCase)
               && (this.ProfileId == Guid.Empty || other.ProfileId == Guid.Empty || this.ProfileId == other.ProfileId);
    }

    internal bool SameSession(VpnEndpoint other)
    {
        return this.Handle == other.Handle && this.SessionId == other.SessionId && this.SameProfile(other);
    }
}

internal static unsafe class VpnConnections
{
    private const uint BufferTooSmall = 603;
    private const uint InvalidHandle = 6;
    private const uint VpnEntryType = 2;
    private const string ChangeInProgress = "Finish the current VPN action before starting another.";
    private static readonly SemaphoreSlim ChangeGate = new(1, 1);

    internal static VpnEndpoint[] GetChoices(bool connect)
    {
        var active = GetActiveConnections();
        if (!connect)
        {
            return active;
        }

        return GetSavedProfiles().Where(profile => !active.Any(profile.SameProfile)).ToArray();
    }

    internal static VpnEndpoint[] GetActiveConnections()
    {
        return Enumerate(new RASCONNW { dwSize = (uint)sizeof(RASCONNW) }, PInvoke.RasEnumConnections)
            .Where(c => string.Equals(c.szDeviceType.ToString(), "vpn", StringComparison.OrdinalIgnoreCase)).Select(c => new VpnEndpoint(
                c.szEntryName.ToString(), c.szPhonebook.ToString(), c.guidEntry, (c.dwFlags & 1) != 0, c.hrasconn, c.guidCorrelationId))
            .ToArray();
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
        return RunChange(() => ChangeCore(selected, connect), ChangeInProgress);
    }

    internal static string Reconnect(VpnEndpoint selected)
    {
        return RunChange(
            () => ReconnectCore(
                selected, GetActiveConnections, GetVpnProfileId, static session => HangUp(session, waitForRelease: true),
                static profile => Dial(profile, reconnect: true)), ChangeInProgress);
    }

    internal static string? ReconnectDisconnected(VpnEndpoint profile)
    {
        return RunChange<string?>(
            () =>
            {
                var connected = GetActiveConnections().Any(profile.SameProfile);
                if (!profile.HasProfileIdentity || GetVpnProfileId(profile.Phonebook, profile.Name) != profile.ProfileId)
                {
                    return null;
                }

                return connected ? $"Already connected to {profile.Name}." : Dial(profile, reconnect: true);
            }, ChangeInProgress);
    }

    private static T RunChange<T>(Func<T> change, T busy)
    {
        if (!ChangeGate.Wait(0))
        {
            return busy;
        }

        try
        {
            return change();
        }
        finally
        {
            ChangeGate.Release();
        }
    }

    private static string ChangeCore(VpnEndpoint selected, bool connect)
    {
        var current = GetChoices(connect).FirstOrDefault(connect ? selected.SameProfile : selected.SameSession);
        if (current is null)
        {
            if (connect && GetChoices(connect: false).Any(selected.SameProfile))
            {
                return $"Already connected to {selected.Name}.";
            }

            return SelectionChanged(selected);
        }

        if (connect)
        {
            return Dial(current, reconnect: false);
        }

        return HangUp(current, waitForRelease: false)
            ? $"Disconnected from {current.Name}."
            : $"Windows is processing the disconnect request for {current.Name}.";
    }

    private static string ReconnectCore(
        VpnEndpoint selected,
        Func<VpnEndpoint[]> getActiveConnections,
        Func<string, string, Guid?> getProfileId,
        Func<VpnEndpoint, bool> disconnect,
        Func<VpnEndpoint, string> dial)
    {
        if (!selected.CanReconnect || getProfileId(selected.Phonebook, selected.Name) != selected.ProfileId)
        {
            return SelectionChanged(selected);
        }

        var active = getActiveConnections().Where(selected.SameProfile).ToArray();
        if (active.Any(candidate => !selected.SameSession(candidate)))
        {
            return $"Already connected to {selected.Name}.";
        }

        if (active.FirstOrDefault() is { } current && !disconnect(current))
        {
            return $"Windows is still disconnecting {selected.Name}. Use Connect VPN when it finishes.";
        }

        if (getActiveConnections().Any(selected.SameProfile))
        {
            return $"Already connected to {selected.Name}.";
        }

        return getProfileId(selected.Phonebook, selected.Name) == selected.ProfileId ? dial(selected) : SelectionChanged(selected);
    }

    private static string SelectionChanged(VpnEndpoint selected)
    {
        return $"The VPN profile or connection changed. Select {selected.Name} again.";
    }

    private static string Dial(VpnEndpoint profile, bool reconnect)
    {
        var dialog = new RASDIALDLG { dwSize = (uint)sizeof(RASDIALDLG) };
        fixed (char* book = profile.Phonebook, name = profile.Name)
        {
            if (PInvoke.RasDialDlg(book, name, null, ref dialog))
            {
                return reconnect ? $"Reconnected to {profile.Name}." : $"Connected to {profile.Name}.";
            }
        }

        if (dialog.dwError == 0)
        {
            return reconnect ? "VPN reconnection canceled." : "VPN connection canceled.";
        }

        var action = reconnect ? "reconnect" : "connect";
        return $"Windows could not {action} to {profile.Name} (RAS error {dialog.dwError}).";
    }

    private static bool HangUp(VpnEndpoint current, bool waitForRelease)
    {
        var handle = (HRASCONN)current.Handle;
        var result = PInvoke.RasHangUp(handle);
        if (waitForRelease && result == InvalidHandle)
        {
            return true;
        }

        if (result != 0)
        {
            throw Error(result);
        }

        var timer = Stopwatch.StartNew();
        var status = new RASCONNSTATUSW { dwSize = (uint)sizeof(RASCONNSTATUSW) };
        while (timer.Elapsed < TimeSpan.FromSeconds(3))
        {
            result = PInvoke.RasGetConnectStatus(handle, ref status);
            // RAS must release the old handle before the profile can be dialed again.
            if (result == InvalidHandle || (result == 0 && !waitForRelease && status.rasconnstate == RASCONNSTATE.RASCS_Disconnected))
            {
                return true;
            }

            if (result != 0)
            {
                break;
            }

            Thread.Sleep(100);
        }

        return false;
    }

    private static Win32Exception Error(uint code)
    {
        return new((int)code, $"Windows VPN returned RAS error {code}.");
    }

    private delegate uint EnumerateRas<T>(T* entries, ref uint bytes, out uint count)
        where T : unmanaged;
}
