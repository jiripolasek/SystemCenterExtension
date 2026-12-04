// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed class MediaPrivacyFeatureProvider
{
    private readonly RegistryChangeWatcher[] _watchers;
    private readonly ListItem _userCameraAccess;

    internal ListItem UserMicrophoneAccess { get; }

    internal CommandItem[] HomeCommands { get; }

    internal MediaPrivacyFeatureProvider(SystemCenterService service, Action refresh)
    {
        this.UserMicrophoneAccess = WindowsToggleCommands.CreateUserMediaAccess(
            service, MediaPrivacyConsent.Microphone, CommandIds.Actions.UserMicrophoneAccessToggle, Icons.Microphone, refresh);
        this._userCameraAccess = WindowsToggleCommands.CreateUserMediaAccess(
            service, MediaPrivacyConsent.Camera, CommandIds.Actions.UserCameraAccessToggle, Icons.Camera, refresh);
        this._watchers = MediaPrivacyConsent.Watch(refresh);
        this.HomeCommands = [WindowsToggleCommands.CreateCameraAccess(service), this._userCameraAccess, this.UserMicrophoneAccess];
    }

    internal void UpdateVisuals()
    {
        this._userCameraAccess.Subtitle = MediaPrivacyConsent.ReadSubtitle(MediaPrivacyConsent.Camera);
        this.UserMicrophoneAccess.Subtitle = MediaPrivacyConsent.ReadSubtitle(MediaPrivacyConsent.Microphone);
    }

    internal void StartMonitoring()
    {
        foreach (var watcher in this._watchers)
        {
            ExtensionErrors.TryMonitor(watcher.Start);
        }
    }

    internal void StopMonitoring()
    {
        foreach (var watcher in this._watchers)
        {
            ExtensionErrors.TryMonitor(watcher.Dispose);
        }
    }
}
