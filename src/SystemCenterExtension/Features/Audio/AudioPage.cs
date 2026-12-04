// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.System;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class AudioPage : SystemCenterListPage
{
    private static readonly int[] VolumePresets = [0, 25, 50, 75, 100];
    private readonly Lock _audioGate = new();
    private readonly ListItem _masterVolume;
    private bool? _hasMasterVolume;
    private AudioStatusSnapshot? _devices;

    internal VolumeLevelPage ExactVolume { get; }

    internal CommandPickerPage Outputs { get; }

    internal CommandPickerPage Microphones { get; }

    internal VolumeMixerPage Mixer { get; }

    internal ListItem MasterVolume => this._masterVolume;

    internal CommandContextItem OpenAudioControlsAction { get; }

    public AudioPage(SystemCenterService service, Action? stateChanged = null)
        : base(service, stateChanged)
    {
        this.Icon = Icons.Mixer;
        this.Title = "Volume & mixer";
        this.Name = "Audio controls";
        this.PlaceholderText = "Search audio controls";
        this.OpenAudioControlsAction = new CommandContextItem(this) { Title = "Open audio controls" };
        this.Mixer = new VolumeMixerPage(service, this);
        this.Outputs = new CommandPickerPage(
            CommandIds.Pages.AudioOutput, "Switch audio output...", "Choose output", "Search output devices",
            Icons.AudioDevice(output: true), () => this.DeviceItems(this.Service.GetAudioStatus().OutputDevices, output: true).ToArray());
        this.Microphones = new CommandPickerPage(
            CommandIds.Pages.AudioInput, "Switch microphone...", "Choose microphone", "Search microphones",
            Icons.AudioDevice(output: false), () => this.DeviceItems(this.Service.GetAudioStatus().InputDevices, output: false).ToArray());
        this.ExactVolume = new VolumeLevelPage(service, () => this.NotifyStateChanged()) { Id = CommandIds.Pages.VolumeLevel, };
        this._masterVolume = this.CreateMasterVolumeRow("Volume");
    }

    public override IListItem[] GetItems()
    {
        var items = new List<IListItem>();
        AudioStatusSnapshot audio;
        lock (this._audioGate)
        {
            audio = this.Service.GetAudioStatus();
            this._devices ??= audio;
            this.ApplyVolume(audio);
        }

        items.Add(SeparatorItem("Volume"));
        if (audio.IsAvailable)
        {
            items.Add(this._masterVolume);
            items.Add(this.CreateVolumeCommand(increase: true));
            items.Add(this.CreateVolumeCommand(increase: false));
        }
        else
        {
            items.Add(StatusItem("Master volume", "No default playback device available", "Volume", Icons.Mixer));
        }

        items.Add(SeparatorItem("Output devices"));
        items.AddRange(this.DeviceItems(audio.OutputDevices, output: true));
        items.Add(SeparatorItem("Input devices"));
        items.AddRange(this.DeviceItems(audio.InputDevices, output: false));
        items.Add(SeparatorItem("Tools"));
        items.Add(NavigationItem(this.Mixer, VolumeMixerPage.OpenTitle, string.Empty, "Tools", Icons.Mixer));

        items.Add(this.CreateSoundSettingsItem());

        if (audio.InputDevices.Count == 0)
        {
            items.Add(this.CreateMicrophonePrivacySettingsItem());
        }

        return [.. items];
    }

    internal void UpdateVolume(AudioStatusSnapshot audio)
    {
        bool availabilityChanged;
        lock (this._audioGate)
        {
            availabilityChanged = this._hasMasterVolume is bool available && available != audio.IsAvailable;
            this.ApplyVolume(audio);
        }

        if (availabilityChanged)
        {
            this.RefreshSoft();
        }
    }

    private void ApplyVolume(AudioStatusSnapshot audio)
    {
        this._hasMasterVolume = audio.IsAvailable;
        if (audio.IsAvailable)
        {
            var subtitle = $"{audio.VolumePercent}%{(audio.IsMuted ? " muted" : "")} - {audio.DefaultOutputName}";
            UpdateMasterVolumeRow(this._masterVolume, audio.VolumePercent, audio.IsMuted, subtitle, Icons.Volume(audio));
        }
    }

    internal IReadOnlyList<AudioDeviceSnapshot> RefreshDevices()
    {
        AudioStatusSnapshot audio;
        bool outputChanged;
        bool inputChanged;
        lock (this._audioGate)
        {
            audio = this.Service.GetAudioStatus();
            outputChanged = this._devices is null || !audio.OutputDevices.SequenceEqual(this._devices.OutputDevices);
            inputChanged = this._devices is null || !audio.InputDevices.SequenceEqual(this._devices.InputDevices);
            this._devices = audio;
        }

        if (outputChanged)
        {
            this.Outputs.Refresh();
        }

        if (inputChanged)
        {
            this.Microphones.Refresh();
        }

        if (outputChanged || inputChanged)
        {
            this.RefreshSoft();
        }

        return audio.InputDevices;
    }

    internal ListItem CreateMasterVolumeRow(string section)
    {
        var row = ActionItem(
            "Master volume", string.Empty, section, "Mute", this.ToggleSpeakerMute, Icons.Mixer, CommandIds.Actions.MasterVolume);
        row.MoreCommands = this.GetVolumeActions(includeMute: false);
        return row;
    }

    internal static void UpdateMasterVolumeRow(ListItem row, int level, bool muted, string subtitle, IconInfo icon)
    {
        UpdateVolumeRow(row, level, muted, subtitle);
        UpdateVolumePresets(row.MoreCommands, level);
        var command = (ResultCommand)row.Command!;
        if (row.Icon?.Dark?.Icon != icon.Dark?.Icon)
        {
            row.Icon = icon;
            command.Icon = icon;
        }
    }

    internal static void UpdateVolumeRow(ListItem row, int? level, bool muted, string subtitle)
    {
        var command = (ResultCommand)row.Command!;
        var name = muted ? "Unmute" : "Mute";
        if (command.Name != name)
        {
            command.Name = name;
        }

        if (row.Subtitle != subtitle)
        {
            row.Subtitle = subtitle;
        }

        UpdatePercentageMeter(row, level);
    }

    internal ListItem OpenWindowsMixerCommand()
    {
        return ActionItem(
            "Open Windows volume mixer", string.Empty, "Mixer controls", "Windows mixer",
            () => this.Service.OpenUri("ms-settings:apps-volume")
                ? CommandResult.Hide()
                : KeepOpenToast("Windows could not open the volume mixer."), Icons.Mixer, CommandIds.Actions.OpenWindowsVolumeMixer);
    }

    private CommandResult OpenSoundSettings()
    {
        return this.Service.OpenUri("ms-settings:sound") ? CommandResult.Hide() : KeepOpenToast("Windows could not open sound settings.");
    }

    internal ListItem? Restore(string id)
    {
        if (id == CommandIds.Actions.AudioSettings)
        {
            return this.CreateSoundSettingsItem();
        }

        var output = id.StartsWith(CommandIds.Actions.AudioOutputDevicePrefix, StringComparison.Ordinal);
        if (!output && !id.StartsWith(CommandIds.Actions.AudioInputDevicePrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var prefix = output ? CommandIds.Actions.AudioOutputDevicePrefix : CommandIds.Actions.AudioInputDevicePrefix;
        var deviceId = Uri.UnescapeDataString(id[prefix.Length..]);
        if (deviceId.Length == 0 || !string.Equals(prefix + Uri.EscapeDataString(deviceId), id, StringComparison.Ordinal))
        {
            return null;
        }

        var audio = this.Service.GetAudioStatus();
        var devices = output ? audio.OutputDevices : audio.InputDevices;
        return this.DeviceItems(devices.Where(device => device.Id == deviceId).ToArray(), output).OfType<ListItem>()
                   .FirstOrDefault(item => item.Command?.Id == id)
               ?? ActionItem(
                   output ? "Switch audio output" : "Switch microphone", "Saved audio device currently unavailable", "Actions",
                   "Use for media and calls", () => this.SetDevice(deviceId, AudioUsage.MediaAndCalls), Icons.AudioDevice(output), id);
    }

    private ListItem CreateSoundSettingsItem()
    {
        return ActionItem(
            "Open sound settings", string.Empty, "Actions", "Sound settings", this.OpenSoundSettings, Icons.Settings,
            CommandIds.Actions.AudioSettings);
    }

    private ListItem CreateMicrophonePrivacySettingsItem()
    {
        return ActionItem(
            "Open microphone privacy settings", "Check microphone access for packaged apps", "Actions", "Microphone privacy",
            () => this.Service.OpenUri("ms-settings:privacy-microphone")
                ? CommandResult.Hide()
                : KeepOpenToast("Windows could not open microphone privacy settings."), Icons.Settings);
    }

    private CommandResult SetDevice(string deviceId, AudioUsage usage)
    {
        return this.ApplyDeviceChange(this.Service.SetDefaultAudioDevice(deviceId, usage));
    }

    private CommandResult ApplyDeviceChange(string message)
    {
        var result = this.Updated(message);
        this.RefreshDevices();
        return result;
    }

    private IEnumerable<IListItem> DeviceItems(IReadOnlyList<AudioDeviceSnapshot> devices, bool output)
    {
        var section = output ? "Output devices" : "Input devices";
        if (devices.Count == 0)
        {
            yield return StatusItem($"No {section.ToLowerInvariant()} found", string.Empty, section, Icons.AudioDevice(output));
        }

        foreach (var device in devices)
        {
            var status = DescribeDefaultRoles(device);

            if (device.EnhancementsEnabled is bool enabled)
            {
                status += enabled ? " - Audio enhancements on" : " - Audio enhancements off";
            }

            var listening = output ? null : device.ListenToThisDeviceEnabled;
            if (listening.HasValue)
            {
                status += listening.Value ? " - Listen to this device is on" : " - Listen to this device is off";
            }

            var icon = Icons.AudioDevice(output, device.IsHeadphones);
            var prefix = output ? CommandIds.Actions.AudioOutputDevicePrefix : CommandIds.Actions.AudioInputDevicePrefix;
            var id = prefix + Uri.EscapeDataString(device.Id);
            var item = ActionItem(
                device.Name, status, section, "Media and calls", () => this.SetDevice(device.Id, AudioUsage.MediaAndCalls),
                Icons.AudioDevice(output, device.IsHeadphones, current: device.IsDefault || device.IsCallsDefault), id);
            var actions = new List<IContextItem>
            {
                ContextCommand(
                    "Use for media", "System sounds and media playback or recording", section, "Use for media",
                    () => this.SetDevice(device.Id, AudioUsage.Media), icon, VirtualKey.M),
                ContextCommand(
                    "Use for calls", "Communications apps using the Windows default", section, "Use for calls",
                    () => this.SetDevice(device.Id, AudioUsage.Calls), icon, VirtualKey.C),
            };
            if (device.EnhancementsEnabled is bool enhancements)
            {
                var title = enhancements ? "Turn off audio enhancements" : "Turn on audio enhancements";
                actions.Add(
                    ContextCommand(
                        title, $"Change audio enhancements for {device.Name}", section, enhancements ? "Disable effects" : "Enable effects",
                        () => this.ApplyDeviceChange(this.Service.SetAudioEnhancements(device.Id, !enhancements)),
                        Icons.Checkbox(enhancements)));
            }

            if (listening is bool isListening)
            {
                var title = isListening ? "Turn off Listen to this device" : "Turn on Listen to this device";
                actions.Add(
                    ContextCommand(
                        title, "Play this microphone through its Windows playback device", section,
                        isListening ? "Stop listening" : "Listen",
                        () => this.ApplyDeviceChange(this.Service.SetListenToThisDevice(device.Id, !isListening)),
                        Icons.Checkbox(isListening)));
            }

            item.MoreCommands = [.. actions];
            yield return item;
        }
    }

    private static string DescribeDefaultRoles(AudioDeviceSnapshot device)
    {
        return (device.IsDefault, device.IsCallsDefault) switch
        {
            (true, true) => "Default for media and calls",
            (true, false) => "Default for media",
            (false, true) => "Default for calls",
            _ => "Use for media and calls",
        };
    }

    public IContextItem[] GetVolumeActions(bool includeMute)
    {
        var actions = VolumeLevelActions(this.ExactVolume, this.AdjustVolume, percent => this.Updated(this.Service.SetVolume(percent)));
        if (!includeMute)
        {
            return actions;
        }

        return
        [
            ContextCommand(
                "Mute or unmute master output", string.Empty, "Volume", "Toggle mute", this.ToggleSpeakerMute, Icons.VolumeMute,
                VirtualKey.M),
            .. actions
        ];
    }

    internal IContextItem[] GetDockActions()
    {
        var mixer = this.OpenWindowsMixerCommand();
        return
        [
            ContextCommand("Sound settings", string.Empty, "Actions", "Sound settings", this.OpenSoundSettings, Icons.Settings),
            new CommandContextItem(mixer.Command!) { Title = mixer.Title, Subtitle = mixer.Subtitle },
            this.CreateTroubleshootSoundAction(),
            ContextSeparator(),
            .. this.GetVolumeActions(includeMute: true),
        ];
    }

    internal IContextItem[] GetMicrophoneDockActions(IReadOnlyList<AudioDeviceSnapshot> devices, ListItem userAccess, Action refresh)
    {
        var actions = new List<IContextItem>
        {
            ContextCommand(this.CreateMicrophonePrivacySettingsItem()),
            this.OpenAudioControlsAction,
            this.CreateTroubleshootSoundAction(),
            ContextSeparator(),
            ContextCommand(userAccess),
        };
        if (devices.Count > 0)
        {
            actions.Add(ContextSeparator());
        }

        foreach (var device in devices)
        {
            actions.Add(
                ContextCommand(
                    device.Name, DescribeDefaultRoles(device), "Input devices", "Use for media and calls", () =>
                    {
                        var result = this.SetDevice(device.Id, AudioUsage.MediaAndCalls);
                        refresh();
                        return result;
                    }, Icons.AudioDevice(output: false, current: device.IsDefault || device.IsCallsDefault)));
        }

        return [.. actions];
    }

    private CommandContextItem CreateTroubleshootSoundAction()
    {
        return ContextCommand(
            "Troubleshoot sound problems", string.Empty, "Actions", "Troubleshoot sound problems",
            () => this.Service.OpenTroubleshooter("ms-contact-support://settings/SettingsPageTroubleshootAudio")
                ? CommandResult.Hide()
                : KeepOpenToast("Windows could not open audio troubleshooting."), Icons.Troubleshooting);
    }

    internal static IContextItem[] VolumeLevelActions(VolumeLevelPage exact, Func<int, CommandResult> adjust, Func<int, CommandResult> set)
    {
        var actions = new List<IContextItem>
        {
            new CommandContextItem(exact)
            {
                Title = exact.Name, RequestedShortcut = KeyChordHelpers.FromModifiers(ctrl: true, shift: true, vkey: VirtualKey.V),
            },
            ContextSeparator(),
            VolumeStepAction(increase: true, () => adjust(5)),
            VolumeStepAction(increase: false, () => adjust(-5)),
            ContextSeparator(),
        };
        foreach (var percent in VolumePresets)
        {
            var title = $"Set volume to {percent}%";
            var key = VirtualKey.Number0 + (percent / 25);
            actions.Add(
                ContextCommand(title, string.Empty, "Volume", $"Set to {percent}%", () => set(percent), Icons.VolumeLevel(percent), key));
        }

        return [.. actions];
    }

    internal static void UpdateVolumePresets(IContextItem[] actions, int? currentPercent)
    {
        var offset = actions.Length - VolumePresets.Length;
        for (var index = 0; index < VolumePresets.Length; index++)
        {
            var item = (CommandContextItem)actions[offset + index];
            var selected = currentPercent == VolumePresets[index];
            var subtitle = selected ? "Current volume" : string.Empty;
            if (item.Subtitle != subtitle)
            {
                item.Subtitle = subtitle;
            }
        }
    }

    private static CommandContextItem VolumeStepAction(bool increase, Func<CommandResult> action)
    {
        var item = ContextCommand(
            increase ? "Volume up" : "Volume down", string.Empty, "Volume", increase ? "Raise volume" : "Lower volume", action,
            increase ? Icons.VolumeUp : Icons.VolumeDown);
        item.RequestedShortcut = KeyChordHelpers.FromModifiers(ctrl: true, vkey: increase ? VirtualKey.Add : VirtualKey.Subtract);
        return item;
    }

    internal CommandResult ToggleSpeakerMute()
    {
        return this.Updated(this.Service.ToggleMute());
    }

    internal ListItem CreateVolumeCommand(bool increase)
    {
        return ActionItem(
            increase ? "Volume up" : "Volume down", string.Empty, "Actions", increase ? "Raise volume" : "Lower volume",
            () => this.AdjustVolume(increase ? 5 : -5), increase ? Icons.VolumeUp : Icons.VolumeDown,
            increase ? CommandIds.Actions.RaiseVolume : CommandIds.Actions.LowerVolume);
    }

    private CommandResult AdjustVolume(int deltaPercent)
    {
        return this.Updated(this.Service.AdjustVolume(deltaPercent));
    }

    private CommandResult Updated(string message)
    {
        this.NotifyStateChanged();
        return KeepOpenToast(message);
    }
}
