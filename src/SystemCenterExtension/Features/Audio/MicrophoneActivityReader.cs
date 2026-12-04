// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Windows.Win32.Media.Audio;

namespace JPSoftworks.SystemCenterExtension;

internal sealed record MicrophoneActivity(bool? InUse, string? Applications)
{
    internal static readonly MicrophoneActivity Unavailable = new(null, null);
    internal static readonly MicrophoneActivity Idle = new(false, null);

    internal string Description => this.InUse switch
    {
        true when this.Applications is not null => $"In use by {this.Applications}",
        true => "In use - app unidentified",
        false => "No active session",
        null => "Activity unavailable",
    };

    internal static MicrophoneActivity FromSessions(IEnumerable<string?> activeOwners, bool complete)
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var unidentified = false;
        foreach (var owner in activeOwners)
        {
            if (string.IsNullOrWhiteSpace(owner))
            {
                unidentified = true;
            }
            else
            {
                names.Add(owner);
            }
        }

        if (names.Count == 0)
        {
            return unidentified ? new(true, null) : complete ? Idle : Unavailable;
        }

        var applications = string.Join(", ", names);
        return new(true, unidentified ? applications + " and an unidentified app" : applications);
    }
}

internal sealed class MicrophoneActivityReader
{
    private Dictionary<(string? AppId, string? Path), string?> _appNames = new();

    internal MicrophoneActivity Read(string? endpointId)
    {
        if (endpointId is null)
        {
            this._appNames.Clear();
            return MicrophoneActivity.Unavailable;
        }

        var currentNames = new Dictionary<(string? AppId, string? Path), string?>();
        try
        {
            return this.ReadSessions(endpointId, currentNames);
        }
        catch (Exception ex)
        {
            ExtensionErrors.Trace("Read active microphone sessions", ex);
            return MicrophoneActivity.Unavailable;
        }

        finally
        {
            this._appNames = currentNames;
        }
    }

    private unsafe MicrophoneActivity ReadSessions(string endpointId, Dictionary<(string? AppId, string? Path), string?> currentNames)
    {
        var activeOwners = new List<string?>();
        var complete = AudioDeviceManager.VisitSessions(
            endpointId, (session, state) =>
            {
                if (state == AudioSessionState.AudioSessionStateActive)
                {
                    activeOwners.Add(this.ReadOwner(session, currentNames));
                }
            });
        return MicrophoneActivity.FromSessions(activeOwners, complete);
    }

    private unsafe string? ReadOwner(IAudioSessionControl* session, Dictionary<(string? AppId, string? Path), string?> currentNames)
    {
        var iid = IAudioSessionControl2.IID_Guid;
        void* pointer = null;
        if (session->QueryInterface(&iid, &pointer).Failed)
        {
            return null;
        }

        var extended = (IAudioSessionControl2*)pointer;
        try
        {
            uint pid;
            // A cross-process session also returns a PID, but only S_OK identifies one owner.
            if (extended->GetProcessId(&pid).Value != 0 || pid == 0)
            {
                return null;
            }

            var path = ProcessImage.GetPath(pid, true, out var appId);
            if (appId is null && path is null)
            {
                return null;
            }

            var key = (appId, path);
            if (!currentNames.TryGetValue(key, out var name))
            {
                if (!this._appNames.TryGetValue(key, out name))
                {
                    name = ProcessImage.GetDisplayName(path, appId);
                }

                currentNames.Add(key, name);
            }

            return name;
        }
        catch (Exception ex)
        {
            ExtensionErrors.Trace("Read microphone session name", ex);
            return null;
        }
        finally
        {
            extended->Release();
        }
    }
}
