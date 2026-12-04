// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.Devices.Enumeration;
using Windows.Foundation;
using Windows.Media.Devices;
using static JPSoftworks.SystemCenterExtension.FeatureCommandItems;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class AudioFeatureProvider : IDisposable
{
    private readonly SystemCenterService _service;
    private readonly ResultCommand _microphoneMuteCommand;
    private readonly ListItem _dockMicrophoneItem;
    private readonly ListItem _dockAudioPageItem;
    private readonly ListItem _homeMicrophoneItem;
    private readonly ListItem _homeMicrophoneActivityItem;
    private readonly ListItem _homeTestMicrophoneItem;
    private readonly ListItem _homeSpeakerItem;
    private readonly ForegroundAppTracker _foregroundApp;
    private readonly CommandItem _homeOutputItem;
    private readonly CommandItem _homeInputItem;
    private readonly CommandItem[] _homeVolumeItems;
    private readonly TypedEventHandler<object, DefaultAudioCaptureDeviceChangedEventArgs> _defaultAudioCaptureChangedHandler;
    private readonly TypedEventHandler<object, DefaultAudioRenderDeviceChangedEventArgs> _defaultAudioRenderChangedHandler;
    private readonly List<DeviceWatcher> _audioDeviceWatchers = [];
    private readonly MicrophoneActivityReader _microphoneActivity = new();

    private readonly object _monitorGate;
    private readonly Func<bool> _isDisposed;
    private readonly Action _refreshAudio;
    private readonly Action _refreshDevices;
    private readonly Action _refreshEndpointSettings;
    private readonly Action<AudioStatusSnapshot, IconInfo> _updateHomeSummary;
    private readonly QuickControlStatusChanged _updateQuickControlStatus;
    private readonly ListItem _homeUserMicrophoneAccessItem;
    private IDisposable? _volumeSubscription;
    private IDisposable? _audioEndpointSettingsSubscription;
    private IDisposable? _microphoneSubscription;
    private string? _observedMicrophoneId;
    private bool _monitoringStarted;
    private volatile MicrophoneStatus? _lastMicrophone;
    private IReadOnlyList<AudioDeviceSnapshot> _lastMicrophoneDockDevices = [];
    private (bool Available, int Volume, bool Muted, string? Output)? _lastPlayback;

    internal AudioPage Page { get; }

    internal WrappedDockItem VolumeBand { get; }

    internal WrappedDockItem MicrophoneBand { get; }

    internal CommandItem[] HomeCommands { get; }

    internal CommandItem[] VolumeCommands { get; }

    internal AudioFeatureProvider(
        SystemCenterService service,
        ListItem userMicrophoneAccess,
        object monitorGate,
        Func<bool> isDisposed,
        Action refreshAudio,
        Action refreshDevices,
        Action refreshEndpointSettings,
        Action<AudioStatusSnapshot, IconInfo> updateHomeSummary,
        QuickControlStatusChanged updateQuickControlStatus)
    {
        this._service = service;
        this._homeUserMicrophoneAccessItem = userMicrophoneAccess;
        this._monitorGate = monitorGate;
        this._isDisposed = isDisposed;
        this._refreshAudio = refreshAudio;
        this._refreshDevices = refreshDevices;
        this._refreshEndpointSettings = refreshEndpointSettings;
        this._updateHomeSummary = updateHomeSummary;
        this._updateQuickControlStatus = updateQuickControlStatus;
        this.Page = new AudioPage(service, refreshAudio) { Id = CommandIds.Pages.Audio };

        this._dockAudioPageItem = CreatePageItem(this.Page, "Volume & mixer", string.Empty, Icons.Mixer);
        this._dockAudioPageItem.MoreCommands = this.Page.GetDockActions();
        this._microphoneMuteCommand = new ResultCommand("Toggle microphone mute", this.ChangeMicrophoneMute)
        {
            Id = CommandIds.Actions.MicrophoneMute, Icon = Icons.MicrophoneUnavailable,
        };
        this._dockMicrophoneItem = new ListItem(this._microphoneMuteCommand)
        {
            Title = "Microphone mute",
            Subtitle = "Checking the default input device",
            Icon = Icons.MicrophoneUnavailable,
            MoreCommands = this.Page.GetMicrophoneDockActions([], this._homeUserMicrophoneAccessItem, this._refreshDevices),
        };

        SetDockLabelHints(this._dockAudioPageItem, "Volume", "Volume - Speakers", tabularDigits: true);
        SetDockLabelHints(this._dockMicrophoneItem, "Listening", "Microphone - Unmuted");
        this.VolumeBand = CreateSingleItemDockBand(CommandIds.Dock.Audio, this.Page.Title, this._dockAudioPageItem);
        this.MicrophoneBand = CreateSingleItemDockBand(CommandIds.Dock.Microphone, "Microphone mute", this._dockMicrophoneItem);

        this._homeMicrophoneItem = new ListItem(this._microphoneMuteCommand)
        {
            Title = "Toggle microphone mute",
            Section = "Audio",
            Icon = Icons.MicrophoneUnavailable,
            MoreCommands = [this.Page.OpenAudioControlsAction],
        };
        this._homeMicrophoneActivityItem = SystemCenterListPage.ActionItem(
            "Which apps are using my microphone?", string.Empty, "Audio", "Show microphone activity", this.ShowMicrophoneActivity,
            Icons.MicrophoneUnavailable, CommandIds.Actions.MicrophoneActivity);
        this._homeTestMicrophoneItem = SystemCenterListPage.ActionItem(
            "Test microphone", string.Empty, "Audio", "Open microphone test", this.OpenMicrophoneTest, Icons.Microphone,
            CommandIds.Actions.MicrophoneTest);
        this._homeSpeakerItem = SystemCenterListPage.ActionItem(
            "Toggle speaker mute", string.Empty, "Audio", "Toggle mute", this.Page.ToggleSpeakerMute, Icons.VolumeMute,
            CommandIds.Actions.SpeakerMute);
        var appMute = SystemCenterListPage.ActionItem(
            "Toggle app mute", string.Empty, "Audio", "Toggle mute", this.ChangeAppMute, Icons.VolumeMute, CommandIds.Actions.AppMute);
        var currentAppVolumeItem = new CommandItem();
        this._foregroundApp = service.ForegroundApp;
        this._foregroundApp.PaletteTargetChanged += name =>
        {
            appMute.Subtitle = name;
            currentAppVolumeItem.Subtitle = name;
        };
        var currentAppVolume = new CurrentAppVolumePage(this._foregroundApp.Target, this.Page.Mixer.QueueRefresh)
        {
            Id = CommandIds.Pages.VolumeApp,
        };
        currentAppVolumeItem.Command = currentAppVolume;
        currentAppVolumeItem.Title = currentAppVolume.Title;
        currentAppVolumeItem.Icon = currentAppVolume.Icon;
        this._homeVolumeItems =
        [
            this.Page.CreateVolumeCommand(increase: true),
            this.Page.CreateVolumeCommand(increase: false),
            new CommandItem(this.Page.ExactVolume) { Title = "Set volume...", Icon = Icons.Mixer },
        ];
        this._homeOutputItem = new CommandItem(this.Page.Outputs) { Title = this.Page.Outputs.Title, Icon = this.Page.Outputs.Icon };
        this._homeInputItem = new CommandItem(this.Page.Microphones)
        {
            Title = this.Page.Microphones.Title, Icon = this.Page.Microphones.Icon
        };

        this.VolumeCommands =
        [
            this._homeSpeakerItem,
            appMute,
            currentAppVolumeItem,
            .. this._homeVolumeItems,
        ];
        this.HomeCommands =
        [
            this._homeMicrophoneItem,
            this._homeMicrophoneActivityItem,
            this._homeTestMicrophoneItem,
            this._homeOutputItem,
            this._homeInputItem,
            new CommandItem(this.Page.Mixer) { Title = VolumeMixerPage.OpenTitle, Icon = Icons.Mixer },
        ];

        this._defaultAudioRenderChangedHandler = this.OnDefaultAudioRenderDeviceChanged;
        this._defaultAudioCaptureChangedHandler = this.OnDefaultAudioCaptureDeviceChanged;
    }

    public void Dispose()
    {
        ExtensionErrors.TryMonitor(() => this._volumeSubscription?.Dispose());
        this._volumeSubscription = null;
        ExtensionErrors.TryMonitor(() => this._audioEndpointSettingsSubscription?.Dispose());
        this._audioEndpointSettingsSubscription = null;
        ExtensionErrors.TryMonitor(() => this._microphoneSubscription?.Dispose());
        this._microphoneSubscription = null;
        foreach (var watcher in this._audioDeviceWatchers)
        {
            this.StopAudioDeviceWatcher(watcher);
        }

        this._audioDeviceWatchers.Clear();

        this.Page.Mixer.Dispose();
        if (this._monitoringStarted)
        {
            ExtensionErrors.TryMonitor(() => MediaDevice.DefaultAudioRenderDeviceChanged -= this._defaultAudioRenderChangedHandler);
            ExtensionErrors.TryMonitor(() => MediaDevice.DefaultAudioCaptureDeviceChanged -= this._defaultAudioCaptureChangedHandler);
        }
    }

    internal void InitializeHomeStatus()
    {
        this._homeMicrophoneActivityItem.Subtitle = FormatMicrophoneActivity(null);
    }

    internal void StartMonitoring()
    {
        this._monitoringStarted = true;
        ExtensionErrors.TryMonitor(() => MediaDevice.DefaultAudioRenderDeviceChanged += this._defaultAudioRenderChangedHandler);
        ExtensionErrors.TryMonitor(() => MediaDevice.DefaultAudioCaptureDeviceChanged += this._defaultAudioCaptureChangedHandler);
        ExtensionErrors.TryMonitor(() => this.WatchAudioDevices(MediaDevice.GetAudioRenderSelector()));
        ExtensionErrors.TryMonitor(() => this.WatchAudioDevices(MediaDevice.GetAudioCaptureSelector()));
        ExtensionErrors.TryMonitor(() =>
            this._audioEndpointSettingsSubscription = AudioDeviceManager.ObserveEndpointSettings(this._refreshEndpointSettings));
        this.MonitorVolume();
    }

    internal void PollMicrophoneActivity()
    {
        if (this._lastMicrophone is { Id: not null } mic)
        {
            this.UpdateMicrophoneActivity(mic, readActivity: true);
        }
    }

    internal void RefreshDevices()
    {
        this.UpdateMicrophoneDockActions(this.Page.RefreshDevices());
    }

    internal ICommandItem? FindStaticCommandItem(string id)
    {
        return id switch
        {
            CommandIds.Pages.Audio => this._dockAudioPageItem,
            CommandIds.Pages.VolumeLevel => this._homeVolumeItems[2],
            CommandIds.Actions.MasterVolume => this.Page.MasterVolume,
            CommandIds.Actions.OpenWindowsVolumeMixer => this.Page.OpenWindowsMixerCommand(),
            CommandIds.Dock.Audio => this.VolumeBand,
            CommandIds.Dock.Microphone => this.MicrophoneBand,
            _ => null,
        };
    }

    internal bool UpdateAudioVisuals(bool readActivity)
    {
        var audio = this._service.GetAudioStatus(includeDevices: false);
        if (this._isDisposed())
        {
            return false;
        }

        this.MonitorMicrophone(audio.Microphone.IsMuted.HasValue ? audio.Microphone.Id : null);
        this.UpdateMicrophoneActivity(audio.Microphone, readActivity);
        var inputSubtitle = audio.DefaultInputName ?? "No default input device";
        if (this._homeTestMicrophoneItem.Subtitle != inputSubtitle)
        {
            this._homeTestMicrophoneItem.Subtitle = inputSubtitle;
        }

        if (this._homeInputItem.Subtitle != inputSubtitle)
        {
            this._homeInputItem.Subtitle = inputSubtitle;
        }

        var playback = (audio.IsAvailable, audio.VolumePercent, audio.IsMuted, audio.DefaultOutputName);
        if (this._lastPlayback == playback)
        {
            return false;
        }

        this._lastPlayback = playback;
        var outputSubtitle = audio.DefaultOutputName ?? "No default playback device";
        if (this._homeOutputItem.Subtitle != outputSubtitle)
        {
            this._homeOutputItem.Subtitle = outputSubtitle;
        }

        this._dockAudioPageItem.Title = audio switch
        {
            { IsAvailable: false } => "Volume",
            { IsMuted: true } => "Muted",
            _ => $"{audio.VolumePercent}%",
        };
        var audioSubtitle = FormatAudioSubtitle(audio);
        this._dockAudioPageItem.Subtitle = audio switch
        {
            { IsAvailable: false } => "No default playback device",
            { IsMuted: true } => $"Volume - {audio.VolumePercent}% - {audio.DefaultOutputName ?? "Default output"}",
            _ => $"Volume - {audio.DefaultOutputName ?? "Default output"}",
        };
        foreach (var item in this._homeVolumeItems)
        {
            item.Subtitle = audioSubtitle;
        }

        AudioPage.UpdateVolumePresets(this._dockAudioPageItem.MoreCommands, audio.IsAvailable ? audio.VolumePercent : null);
        var icon = Icons.Volume(audio);
        this._homeSpeakerItem.Subtitle = audio.IsAvailable
            ? $"{(audio.IsMuted ? "Muted" : "Unmuted")} - {audio.DefaultOutputName ?? "Default output"}"
            : "No default playback device";
        this._homeSpeakerItem.Icon = icon;
        this._dockAudioPageItem.Icon = icon;
        this.Page.Icon = icon;
        this.VolumeBand.Subtitle = this._dockAudioPageItem.Subtitle;
        this.VolumeBand.Icon = icon;
        this._updateQuickControlStatus(
            this.VolumeBand, audio.IsAvailable ? this._dockAudioPageItem.Title : "Unavailable",
            audio.IsAvailable ? audioSubtitle : this._dockAudioPageItem.Subtitle);
        this.Page.UpdateVolume(audio);
        this._updateHomeSummary(audio, icon);
        return true;
    }

    private void UpdateMicrophoneDockActions(IReadOnlyList<AudioDeviceSnapshot> devices)
    {
        if (!devices.SequenceEqual(this._lastMicrophoneDockDevices))
        {
            this._dockMicrophoneItem.MoreCommands = this.Page.GetMicrophoneDockActions(
                devices, this._homeUserMicrophoneAccessItem, this._refreshDevices);
            this._lastMicrophoneDockDevices = devices;
        }
    }

    private void UpdateMicrophoneActivity(MicrophoneStatus microphone, bool readActivity)
    {
        var activity = !readActivity && this._lastMicrophone is { } previous && previous.Id == microphone.Id
            ? previous.Activity
            : this._microphoneActivity.Read(microphone.Id);
        if (!this._isDisposed())
        {
            this.UpdateMicrophoneVisuals(microphone with { Activity = activity });
        }
    }

    private void UpdateMicrophoneVisuals(MicrophoneStatus microphone)
    {
        var previous = this._lastMicrophone;
        if (previous == microphone)
        {
            return;
        }

        this._lastMicrophone = microphone;
        var muted = microphone.IsMuted;
        var state = muted switch { true => "Muted", false => "Unmuted", null => "Mute state unavailable" };
        var subtitle = microphone.Id is null
            ? "No default microphone"
            : $"Microphone - {state} - {microphone.Activity.Description} - {microphone.Name}";
        if (muted is null)
        {
            subtitle += " - Open Sound settings";
        }

        if (previous is null || previous.IsMuted != muted)
        {
            // An open dock menu observes changes on this command.
            (this._microphoneMuteCommand.Name, this._microphoneMuteCommand.Icon) = muted switch
            {
                true => ("Unmute microphone", Icons.Microphone),
                false => ("Mute microphone", Icons.MicrophoneOff),
                null => ("Open sound settings", Icons.Settings),
            };
        }

        if (previous is null || previous.Id != microphone.Id || previous.IsMuted != muted || previous.Name != microphone.Name)
        {
            this._homeMicrophoneItem.Subtitle = microphone.Id is null ? "No default input device" : $"{state} - {microphone.Name}";
        }

        if (previous is null || previous.IsMuted != muted || (previous.Activity.InUse == true) != (microphone.Activity.InUse == true))
        {
            var icon = muted switch
            {
                true => Icons.MicrophoneOff,
                false when microphone.Activity.InUse == true => Icons.MicrophoneListening,
                false => Icons.Microphone,
                null => Icons.MicrophoneUnavailable,
            };
            this._dockMicrophoneItem.Icon = icon;
            this.MicrophoneBand.Icon = icon;
            this._homeMicrophoneItem.Icon = icon;
            this._homeMicrophoneActivityItem.Icon = icon;
        }

        this._dockMicrophoneItem.Title = muted switch
        {
            false when microphone.Activity.InUse == true => "Listening",
            null => "Mic",
            _ => state,
        };
        this._dockMicrophoneItem.Subtitle = subtitle;
        this.MicrophoneBand.Subtitle = subtitle;
        var microphoneStatus = microphone.Id is null ? "No microphone" : muted is null ? "Unavailable" : this._dockMicrophoneItem.Title;
        this._updateQuickControlStatus(this.MicrophoneBand, microphoneStatus, subtitle);
        this._homeMicrophoneActivityItem.Subtitle = FormatMicrophoneActivity(microphone);
    }

    private static string FormatAudioSubtitle(AudioStatusSnapshot audio)
    {
        if (!audio.IsAvailable)
        {
            return "Unavailable";
        }

        var volume = audio.IsMuted ? $"{audio.VolumePercent}% muted" : $"{audio.VolumePercent}%";
        return string.IsNullOrEmpty(audio.DefaultOutputName) ? volume : $"{volume} - {audio.DefaultOutputName}";
    }

    private static string FormatMicrophoneActivity(MicrophoneStatus? microphone)
    {
        return microphone switch
        {
            null => "Checking the default input device.",
            { Id: null } => "No default input device",
            _ => $"{microphone.Activity.Description} - {microphone.Name}",
        };
    }

    private CommandResult ShowMicrophoneActivity()
    {
        return SystemCenterToast.Create(FormatMicrophoneActivity(this._lastMicrophone), CommandResult.KeepOpen());
    }

    private CommandResult OpenMicrophoneTest()
    {
        var hasInput = this._service.GetAudioStatus(includeDevices: false).Microphone.Id is not null;
        return (hasInput
                && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)
                && this._service.OpenUri("ms-settings:sound-defaultinputproperties"))
               || this._service.OpenUri("ms-settings:sound")
            ? CommandResult.Hide()
            : SystemCenterToast.Create("Windows could not open microphone settings.");
    }

    private CommandResult ChangeAppMute()
    {
        var app = this._foregroundApp.Target();
        var message = app is null ? "The previously active app is unavailable." : AudioDeviceManager.ToggleAppMute(app);
        return SystemCenterToast.Create(message, CommandResult.KeepOpen());
    }

    private CommandResult ChangeMicrophoneMute()
    {
        // Apply the advertised action to its endpoint even if Windows changed since the last refresh.
        var microphone = this._lastMicrophone ?? this._service.GetAudioStatus(includeDevices: false).Microphone;
        if (microphone.Id is not string id || microphone.IsMuted is not bool wasMuted)
        {
            return this._service.OpenUri("ms-settings:sound")
                ? CommandResult.Hide()
                : SystemCenterToast.Create("Windows could not open Sound settings.");
        }

        var message = AudioDeviceManager.SetMicrophoneMute(id, !wasMuted);
        this._refreshAudio();
        return SystemCenterToast.Create(message, CommandResult.KeepOpen());
    }

    private void OnDefaultAudioCaptureDeviceChanged(object sender, DefaultAudioCaptureDeviceChangedEventArgs args)
    {
        this._refreshDevices();
    }

    private void OnDefaultAudioRenderDeviceChanged(object sender, DefaultAudioRenderDeviceChangedEventArgs args)
    {
        if (args.Role == AudioDeviceRole.Default)
        {
            _ = Task.Run(this.MonitorVolume);
        }

        this._refreshDevices();
    }

    private void WatchAudioDevices(string selector)
    {
        var watcher = DeviceInformation.CreateWatcher(selector);
        this._audioDeviceWatchers.Add(watcher);
        watcher.Added += this.OnAudioDeviceAdded;
        watcher.Removed += this.OnAudioDeviceUpdated;
        watcher.Updated += this.OnAudioDeviceUpdated;
        watcher.EnumerationCompleted += this.OnAudioDeviceEnumerationCompleted;
        watcher.Start();
    }

    private void StopAudioDeviceWatcher(DeviceWatcher watcher)
    {
        ExtensionErrors.TryMonitor(() => watcher.Added -= this.OnAudioDeviceAdded);
        ExtensionErrors.TryMonitor(() => watcher.Removed -= this.OnAudioDeviceUpdated);
        ExtensionErrors.TryMonitor(() => watcher.Updated -= this.OnAudioDeviceUpdated);
        ExtensionErrors.TryMonitor(() => watcher.EnumerationCompleted -= this.OnAudioDeviceEnumerationCompleted);
        ExtensionErrors.TryMonitor(() =>
        {
            if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
            {
                watcher.Stop();
            }
        });
    }

    private void OnAudioDeviceAdded(DeviceWatcher watcher, DeviceInformation args)
    {
        this.RefreshAudioDevices(watcher);
    }

    private void OnAudioDeviceUpdated(DeviceWatcher watcher, DeviceInformationUpdate args)
    {
        this.RefreshAudioDevices(watcher);
    }

    private void OnAudioDeviceEnumerationCompleted(DeviceWatcher watcher, object args)
    {
        this.RefreshAudioDevices(watcher);
    }

    private void RefreshAudioDevices(DeviceWatcher watcher)
    {
        if (!this._isDisposed() && watcher.Status == DeviceWatcherStatus.EnumerationCompleted)
        {
            this._refreshDevices();
        }
    }

    private void MonitorVolume()
    {
        lock (this._monitorGate)
        {
            if (this._isDisposed())
            {
                return;
            }

            ExtensionErrors.TryMonitor(() => this._volumeSubscription?.Dispose());
            this._volumeSubscription = null;
            ExtensionErrors.TryMonitor(() =>
                this._volumeSubscription = AudioDeviceManager.ObserveVolume(this._refreshAudio, AudioDeviceManager.EDataFlow.Render));
        }
    }

    private void MonitorMicrophone(string? deviceId)
    {
        lock (this._monitorGate)
        {
            if (this._isDisposed()
                || (this._observedMicrophoneId == deviceId && (deviceId is null || this._microphoneSubscription is not null)))
            {
                return;
            }

            ExtensionErrors.TryMonitor(() => this._microphoneSubscription?.Dispose());
            this._microphoneSubscription = null;
            this._observedMicrophoneId = deviceId;
            if (deviceId is not null)
            {
                ExtensionErrors.TryMonitor(() => this._microphoneSubscription = AudioDeviceManager.ObserveVolume(
                    this._refreshAudio, AudioDeviceManager.EDataFlow.Capture, deviceId));
            }
        }
    }
}
