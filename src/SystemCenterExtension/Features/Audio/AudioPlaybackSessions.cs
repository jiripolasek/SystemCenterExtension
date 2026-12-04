// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Windows.Win32.Foundation;
using Windows.Win32.Media.Audio;

namespace JPSoftworks.SystemCenterExtension;

internal static partial class AudioDeviceManager
{
    private static readonly object AppMuteGate = new();

    internal static unsafe bool VisitSessions(string endpointId, SessionVisitor visit)
    {
        var manager = (IAudioSessionManager2*)ActivateAudioInterface(endpointId, IAudioSessionManager2.IID_Guid);
        IAudioSessionEnumerator* sessions = null;
        try
        {
            sessions = manager->GetSessionEnumerator();
            sessions->GetCount(out var count);
            var complete = true;
            for (var index = 0; index < count; index++)
            {
                IAudioSessionControl* session = null;
                try
                {
                    sessions->GetSession(index, &session);
                    session->GetState(out var state);
                    visit(session, state);
                }
                catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
                {
                    ExtensionErrors.Trace("Read audio playback session", ex);
                    complete = false;
                }
                finally
                {
                    if (session != null)
                    {
                        session->Release();
                    }
                }
            }

            return complete;
        }
        finally
        {
            if (sessions != null)
            {
                sessions->Release();
            }

            manager->Release();
        }
    }

    internal static string ToggleAppMute(ForegroundApp app)
    {
        return WithAppSessions(app, static message => message, controls => ToggleSessions(app.Name, controls).Message);
    }

    internal static unsafe int? ReadAppVolume(ForegroundApp app)
    {
        return WithAppSessions<int?>(
            app, static _ => null, controls =>
            {
                var level = VolumePercent((ISimpleAudioVolume*)controls[0]);
                return controls.TrueForAll(control => VolumePercent((ISimpleAudioVolume*)control) == level) ? level : null;
            });
    }

    internal static (bool Success, string Message) SetAppVolume(ForegroundApp app, int percent)
    {
        return WithAppSessions(
            app, static message => (false, message), controls => ChangeSessionLevels(app.Name, controls, MixerChange.SetLevel, percent));
    }

    private static unsafe T WithAppSessions<T>(ForegroundApp app, Func<string, T> unavailable, Func<List<nint>, T> useSessions)
    {
        lock (AppMuteGate)
        {
            var controls = new List<nint>();
            try
            {
                using var enumerator = new MmDeviceEnumeratorHandle();
                var outputs = enumerator.GetDevices(EDataFlow.Render, null, null);
                if (outputs.Length == 0)
                {
                    return unavailable("No playback device is available.");
                }

                var complete = true;
                foreach (var output in outputs)
                {
                    try
                    {
                        complete &= VisitSessions(
                            output.Id, (session, state) =>
                            {
                                if (state == AudioSessionState.AudioSessionStateExpired || !BelongsTo(session, app))
                                {
                                    return;
                                }

                                controls.Add((nint)SessionVolume(session));
                            });
                    }
                    catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
                    {
                        complete = false;
                    }
                }

                if (!complete)
                {
                    return unavailable($"Windows could not check all playback sessions for {app.Name}. Try again.");
                }

                return controls.Count == 0 ? unavailable($"No app playback session was found for {app.Name}.") : useSessions(controls);
            }
            catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
            {
                ExtensionErrors.Trace("Access app playback sessions", ex);
                return unavailable($"Windows could not read or update playback sessions for {app.Name}.");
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

    private static unsafe ISimpleAudioVolume* SessionVolume(IAudioSessionControl* session)
    {
        var iid = ISimpleAudioVolume.IID_Guid;
        void* pointer = null;
        session->QueryInterface(&iid, &pointer).ThrowOnFailure();
        return (ISimpleAudioVolume*)pointer;
    }

    private static unsafe IAudioSessionControl2* ExtendedSession(IAudioSessionControl* session)
    {
        var iid = IAudioSessionControl2.IID_Guid;
        void* pointer = null;
        session->QueryInterface(&iid, &pointer).ThrowOnFailure();
        return (IAudioSessionControl2*)pointer;
    }

    private static unsafe bool BelongsTo(IAudioSessionControl* session, ForegroundApp app)
    {
        var extended = ExtendedSession(session);
        try
        {
            if (extended->IsSystemSoundsSession().Value != 1 || extended->GetProcessId(out var pid).Value != 0 || pid == 0)
            {
                return false;
            }

            if (pid == app.Pid)
            {
                return true;
            }

            var path = ProcessImage.GetPath(pid, true, out var appId);
            return app.OwnsSession(pid, path, appId);
        }
        finally
        {
            extended->Release();
        }
    }

    private static unsafe (bool Success, string Message) ToggleSessions(string name, List<nint> controls)
    {
        bool IsMuted(nint control)
        {
            ((ISimpleAudioVolume*)control)->GetMute(out var muted);
            return muted;
        }

        var mute = controls.Exists(control => !IsMuted(control));
        var confirmed = 0;
        foreach (var pointer in controls)
        {
            var volume = (ISimpleAudioVolume*)pointer;
            try
            {
                if (IsMuted(pointer) != mute)
                {
                    volume->SetMute((BOOL)mute, null);
                }

                if (IsMuted(pointer) == mute)
                {
                    confirmed++;
                }
            }
            catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
            {
                ExtensionErrors.Trace("Change playback session mute state", ex);
            }
        }

        return confirmed == controls.Count
            ? (true, $"{name} {(mute ? "muted" : "unmuted")}.")
            : (false, $"Windows confirmed {(mute ? "mute" : "unmute")} for {confirmed} of {controls.Count} playback sessions for {name}.");
    }

    internal unsafe delegate void SessionVisitor(IAudioSessionControl* session, AudioSessionState state);
}
