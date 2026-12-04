// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Runtime.InteropServices;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.Win32.Foundation;
using Windows.Win32.Media.Audio;

namespace JPSoftworks.SystemCenterExtension;

internal sealed record MixerSession(
    string OutputId,
    string OutputName,
    string AppKey,
    string Name,
    string InstanceId,
    int Level,
    bool Muted)
{
    internal uint ProcessId { get; init; }

    internal bool OutputIsHeadphones { get; init; }

    internal string? PreferredOutputName { get; init; }

    internal string? PreferredInputName { get; init; }

    internal IconInfo? Icon { get; init; }
}

internal sealed record MixerSnapshot(MixerSession[] Sessions, bool Complete, int? MasterLevel, bool MasterMuted, string? OutputName);

internal enum MixerChange { SetLevel, AdjustLevel, ToggleMute }

internal static partial class AudioDeviceManager
{
    internal const string SystemSoundsKey = "system";

    internal static unsafe MixerSnapshot ReadMixer()
    {
        using var enumerator = new MmDeviceEnumeratorHandle();
        using var defaultOutput = enumerator.TryGetDefaultDevice(EDataFlow.Render);
        var hasMaster = TryReadVolume(defaultOutput, out var master, out var muted);
        var outputs = enumerator.GetDevices(EDataFlow.Render, defaultOutput?.Id, null);
        var rows = new List<MixerSession>();
        var owners = new Dictionary<uint, (string Key, string Name)>();
        var complete = true;
        foreach (var output in outputs)
        {
            try
            {
                complete &= VisitSessions(
                    output.Id, (session, state) =>
                    {
                        if (state == AudioSessionState.AudioSessionStateExpired)
                        {
                            return;
                        }

                        var extended = ExtendedSession(session);
                        try
                        {
                            var id = InstanceId(extended);
                            if (MixerOwner(extended, id, owners, out var pid) is not { } owner)
                            {
                                return;
                            }

                            var volume = SessionVolume(session);
                            try
                            {
                                volume->GetMute(out var sessionMuted);
                                rows.Add(
                                    new MixerSession(output.Id, output.Name, owner.Key, owner.Name, id, VolumePercent(volume), sessionMuted)
                                    {
                                        ProcessId = pid,
                                        OutputIsHeadphones = output.IsHeadphones,
                                    });
                            }
                            finally
                            {
                                volume->Release();
                            }
                        }
                        finally
                        {
                            extended->Release();
                        }
                    });
            }
            catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
            {
                complete = false;
            }
        }

        AddMixerRouteLabels(enumerator, rows, outputs);
        return new(
            rows.OrderBy(s => s.OutputId, StringComparer.Ordinal).ThenBy(s => s.InstanceId, StringComparer.Ordinal).ToArray(), complete,
            hasMaster ? master : null, muted, defaultOutput?.Name);
    }

    private static unsafe (string Key, string Name)? MixerOwner(
        IAudioSessionControl2* session,
        string instanceId,
        Dictionary<uint, (string Key, string Name)> owners,
        out uint pid)
    {
        pid = 0;
        if (session->IsSystemSoundsSession().Value == 0)
        {
            return (SystemSoundsKey, "System sounds");
        }

        var singleOwner = session->GetProcessId(out pid).Value == 0 && pid != 0;
        if (singleOwner)
        {
            if (owners.TryGetValue(pid, out var cached))
            {
                return cached;
            }

            var path = ProcessImage.GetPath(pid, true, out var appId);
            var key = MixerAppKey(path, appId);
            if (key is not null && ProcessImage.GetDisplayName(path, appId) is { } name)
            {
                return owners[pid] = (key, name);
            }
        }

        session->GetDisplayName(out var text);
        var label = TakeString(text);
        if (string.IsNullOrWhiteSpace(label) || label.StartsWith('@'))
        {
            if (singleOwner && ProcessImage.HasExited(pid))
            {
                return null;
            }

            label = singleOwner ? $"Audio app (PID {pid})" : "Shared audio session";
        }

        return ("session:" + instanceId, label);
    }

    private static string? MixerAppKey(string? path, string? appId)
    {
        return appId is not null ? "app:" + appId : path is not null && !ProcessImage.IsSharedHost(path) ? "exe:" + path : null;
    }

    private static unsafe string InstanceId(IAudioSessionControl2* session)
    {
        session->GetSessionInstanceIdentifier(out var id);
        var value = TakeString(id);
        return value.Length > 0 ? value : throw new InvalidOperationException("Missing audio session instance ID.");
    }

    private static unsafe string TakeString(PWSTR text)
    {
        try
        {
            return text.Value == null ? string.Empty : new string(text.Value);
        }
        finally
        {
            Marshal.FreeCoTaskMem((nint)text.Value);
        }
    }

    private static unsafe int VolumePercent(ISimpleAudioVolume* volume)
    {
        volume->GetMasterVolume(out var scalar);
        return (int)MathF.Round(scalar * 100, MidpointRounding.AwayFromZero);
    }

    internal static unsafe (bool Success, string Message) ChangeMixerSessions(MixerSession[] selected, MixerChange change, int amount)
    {
        if (selected.Length == 0 || (change == MixerChange.SetLevel && amount is < 0 or > 100))
        {
            return (false, "Select a playback session and a volume from 0 to 100.");
        }

        lock (AppMuteGate)
        {
            var first = selected[0];
            var expected = selected.Select(s => s.InstanceId).ToHashSet(StringComparer.Ordinal);
            var controls = new List<nint>();
            var membershipChanged = false;
            try
            {
                var owners = new Dictionary<uint, (string Key, string Name)>();
                var complete = VisitSessions(
                    first.OutputId, (session, state) =>
                    {
                        if (state == AudioSessionState.AudioSessionStateExpired)
                        {
                            return;
                        }

                        var extended = ExtendedSession(session);
                        try
                        {
                            var id = InstanceId(extended);
                            if (!string.Equals(
                                    MixerOwner(extended, id, owners, out _)?.Key, first.AppKey, StringComparison.OrdinalIgnoreCase))
                            {
                                return;
                            }

                            if (expected.Remove(id))
                            {
                                controls.Add((nint)SessionVolume(session));
                            }
                            else
                            {
                                membershipChanged = true;
                            }
                        }
                        finally
                        {
                            extended->Release();
                        }
                    });
                if (!complete || membershipChanged || expected.Count != 0 || controls.Count == 0)
                {
                    return (false, "The playback sessions changed or are unavailable. Select the app again.");
                }

                if (change == MixerChange.ToggleMute)
                {
                    return ToggleSessions(first.Name, controls);
                }

                return ChangeSessionLevels(first.Name, controls, change, amount);
            }
            catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
            {
                return (false, "The playback device or session is unavailable.");
            }
            finally
            {
                foreach (var control in controls)
                {
                    ((ISimpleAudioVolume*)control)->Release();
                }
            }
        }
    }

    internal static unsafe string ResetMixerVolumes(MixerSession[] selected)
    {
        const int resetLevel = 100;
        if (selected.Length == 0)
        {
            return "No app playback volumes to reset.";
        }

        lock (AppMuteGate)
        {
            var confirmed = 0;
            foreach (var output in selected.GroupBy(session => session.OutputId))
            {
                var expected = output.Select(session => session.InstanceId).ToHashSet(StringComparer.Ordinal);
                try
                {
                    VisitSessions(
                        output.Key, (session, state) =>
                        {
                            if (state == AudioSessionState.AudioSessionStateExpired)
                            {
                                return;
                            }

                            var extended = ExtendedSession(session);
                            try
                            {
                                if (!expected.Remove(InstanceId(extended)))
                                {
                                    return;
                                }
                            }
                            finally
                            {
                                extended->Release();
                            }

                            var volume = SessionVolume(session);
                            try
                            {
                                if (SetSessionLevel(volume, resetLevel))
                                {
                                    confirmed++;
                                }
                            }
                            finally
                            {
                                volume->Release();
                            }
                        });
                }
                catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
                {
                    ExtensionErrors.Trace("Reset app volumes on playback device", ex);
                }
            }

            return confirmed == selected.Length
                ? $"App volumes reset to {resetLevel}%."
                : $"Reset {confirmed} of {selected.Length} playback sessions to {resetLevel}%.";
        }
    }

    private static unsafe bool SetSessionLevel(ISimpleAudioVolume* volume, int level)
    {
        volume->SetMasterVolume(level / 100f, null);
        return VolumePercent(volume) == level;
    }

    private static unsafe (bool Success, string Message) ChangeSessionLevels(
        string name,
        List<nint> controls,
        MixerChange change,
        int amount)
    {
        var confirmed = 0;
        foreach (var pointer in controls)
        {
            var volume = (ISimpleAudioVolume*)pointer;
            try
            {
                var level = change == MixerChange.SetLevel ? amount : Math.Clamp(VolumePercent(volume) + amount, 0, 100);
                if (SetSessionLevel(volume, level))
                {
                    confirmed++;
                }
            }
            catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
            {
            }
        }

        if (confirmed != controls.Count)
        {
            return (false, $"Windows confirmed the volume for {confirmed} of {controls.Count} sessions.");
        }

        return (true, change == MixerChange.SetLevel ? $"{name} volume set to {amount}%." : $"{name} volume adjusted.");
    }
}
