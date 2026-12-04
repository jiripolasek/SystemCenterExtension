// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class VolumeMixerPage : LiveSystemMenuPage<MixerSnapshot>
{
    internal const string OpenTitle = "Open volume mixer";

    private const string VolumeSection = "Volume";
    private const string AppsSection = "Apps";
    private const string MixerControlsSection = "Mixer controls";
    private readonly AudioPage _audio;
    private readonly MixerAppIcons _icons = new();
    private readonly Lock _itemsGate = new();
    private MixerView? _view;

    protected override MixerSnapshot UnavailableSnapshot => new([], false, null, false, null);

    private MixerOutput? SelectedOutput => (this.Filters as MixerOutputFilters)?.SelectedOutput;

    internal VolumeMixerPage(SystemCenterService service, AudioPage audio)
        : base(service)
    {
        this._audio = audio;
        this.Id = CommandIds.Pages.AudioMixer;
        this.Title = "Volume mixer";
        this.Name = "Open mixer";
        this.PlaceholderText = "Search the volume mixer";
        this.Icon = Icons.Mixer;
    }

    protected override MixerSnapshot ReadSnapshot()
    {
        return this._icons.Apply(AudioDeviceManager.ReadMixer());
    }

    protected override bool IsSame(MixerSnapshot current, MixerSnapshot previous)
    {
        return current.MasterLevel == previous.MasterLevel
               && current.MasterMuted == previous.MasterMuted
               && current.OutputName == previous.OutputName
               && current.Complete == previous.Complete
               && current.Sessions.SequenceEqual(previous.Sessions);
    }

    public override IListItem[] GetItems()
    {
        lock (this._itemsGate)
        {
            var snapshot = this.Snapshot;
            if (!this.TryApplySnapshot(snapshot))
            {
                this._view = this.BuildItems(snapshot);
            }

            return this._view!.Items;
        }
    }

    protected override bool TryUpdateItems(MixerSnapshot current)
    {
        lock (this._itemsGate)
        {
            return this.TryApplySnapshot(current);
        }
    }

    private bool TryApplySnapshot(MixerSnapshot? current)
    {
        var view = this._view;
        if (!ReferenceEquals(current, view?.Snapshot))
        {
            this.UpdateOutputFilters(current);
        }

        if (view is null || view.Output != this.SelectedOutput)
        {
            return false;
        }

        if (ReferenceEquals(current, view.Snapshot))
        {
            return true;
        }

        if (current is null || view.Snapshot is not { } previous
            || current.Complete != previous.Complete
            || current.MasterLevel.HasValue != previous.MasterLevel.HasValue)
        {
            return false;
        }

        var groups = GroupSessions(SessionsForOutput(current, view.Output?.Id));
        if (groups.Length != view.Apps.Count || !groups.Zip(view.Apps, (sessions, app) => app.Matches(sessions[0])).All(matches => matches))
        {
            return false;
        }

        for (var index = 0; index < groups.Length; index++)
        {
            view.Apps[index].Update(this, groups[index]);
        }

        if (view.Master is not null)
        {
            UpdateMaster(view.Master, current);
        }

        this._view = view with { Snapshot = current };
        return true;
    }

    private MixerView BuildItems(MixerSnapshot? snapshot)
    {
        var output = this.SelectedOutput;
        var apps = new List<AppVolumeRow>();
        var items = new List<IListItem>();
        ListItem? master = null;
        if (snapshot?.MasterLevel is not null)
        {
            items.Add(SeparatorItem(VolumeSection));
            master = this._audio.CreateMasterVolumeRow(VolumeSection);
            UpdateMaster(master, snapshot);
            items.Add(master);
        }

        items.Add(SeparatorItem(AppsSection));
        if (snapshot is null)
        {
            items.Add(StatusItem("Reading playback sessions...", string.Empty, AppsSection, Icons.Mixer));
        }
        else
        {
            var sessions = SessionsForOutput(snapshot, output?.Id);
            var groups = GroupSessions(sessions);
            if (groups.Length == 0 || !IsSystemSounds(groups[0][0]))
            {
                items.Add(StatusItem(
                    "System sounds", "Windows did not report a playback session.", AppsSection, Icons.AudioDevice(output: true)));
            }

            foreach (var group in groups)
            {
                var app = new AppVolumeRow(this, group);
                apps.Add(app);
                items.Add(app.Item);
            }

            if (!snapshot.Complete)
            {
                items.Add(StatusItem("Some playback sessions are unavailable", string.Empty, AppsSection, Icons.Mixer));
            }
            else if (sessions.Length == 0)
            {
                items.Add(StatusItem("No app playback sessions", "Apps appear here when they open an audio output.", AppsSection, Icons.Mixer));
            }
        }

        items.Add(SeparatorItem(MixerControlsSection));
        items.Add(this._audio.OpenWindowsMixerCommand());
        items.Add(ActionItem(
            "Reset app volumes", $"Set playback sessions on {output?.Name ?? "all outputs"} to 100%", MixerControlsSection, "Reset app volumes",
            () => this.ResetAppVolumes(output?.Id), Icons.Refresh));
        return new(snapshot, items.ToArray(), apps, master, output);
    }

    private void UpdateOutputFilters(MixerSnapshot? snapshot)
    {
        var filters = this.Filters as MixerOutputFilters;
        var outputs = GetFilterOutputs(snapshot);
        if (outputs.SequenceEqual(filters?.Outputs ?? []))
        {
            return;
        }

        var replacement = outputs.Length > 0 ? new MixerOutputFilters(outputs, filters?.SelectedOutput?.Id) : null;
        if (filters is not null)
        {
            filters.PropChanged -= this.OutputFilterChanged;
        }

        if (replacement is not null)
        {
            replacement.PropChanged += this.OutputFilterChanged;
        }

        this.Filters = replacement;
    }

    private void OutputFilterChanged(object sender, IPropChangedEventArgs args)
    {
        if (args.PropertyName == nameof(IFilters.CurrentFilterId) && ReferenceEquals(sender, this.Filters))
        {
            this.RefreshSoft();
        }
    }

    private static MixerOutput[] GetFilterOutputs(MixerSnapshot? snapshot)
    {
        if (snapshot is null)
        {
            return [];
        }

        var outputs = snapshot.Sessions.DistinctBy(session => session.OutputId)
            .Select(session => new MixerOutput(session.OutputId, session.OutputName))
            .OrderBy(output => output.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(output => output.Id, StringComparer.Ordinal)
            .ToArray();
        return outputs.Length < 2
            ? []
            : outputs.GroupBy(output => output.Name, StringComparer.CurrentCultureIgnoreCase)
                .SelectMany(group => group.Skip(1).Any()
                    ? group.Select((output, index) => output with { Name = $"{output.Name} ({index + 1})" })
                    : group)
                .ToArray();
    }

    private static MixerSession[] SessionsForOutput(MixerSnapshot? snapshot, string? outputId)
    {
        var sessions = snapshot?.Sessions ?? [];
        return outputId is null ? sessions : sessions.Where(session => session.OutputId == outputId).ToArray();
    }

    private static MixerSession[][] GroupSessions(MixerSession[] sessions)
    {
        return sessions.GroupBy(s => s.OutputId)
            .SelectMany(output => output.GroupBy(s => s.AppKey, StringComparer.OrdinalIgnoreCase))
            .OrderByDescending(app => IsSystemSounds(app.First()))
            .ThenBy(app => app.First().Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(app => app.First().OutputName, StringComparer.CurrentCultureIgnoreCase)
            .Select(app => app.ToArray()).ToArray();
    }

    private static bool IsSystemSounds(MixerSession session)
    {
        return session.AppKey == AudioDeviceManager.SystemSoundsKey;
    }

    private static void UpdateMaster(ListItem row, MixerSnapshot snapshot)
    {
        var level = snapshot.MasterLevel!.Value;
        var subtitle = $"{level}%{(snapshot.MasterMuted ? " - Muted" : "")}";
        if (!string.IsNullOrEmpty(snapshot.OutputName))
        {
            subtitle += $" - {snapshot.OutputName}";
        }

        AudioPage.UpdateMasterVolumeRow(
            row, level, snapshot.MasterMuted, subtitle, snapshot.MasterMuted ? Icons.VolumeMute : Icons.OutputDevice);
    }

    private (bool Success, string Message) Change(MixerSession[] sessions, MixerChange change, int amount)
    {
        try
        {
            return AudioDeviceManager.ChangeMixerSessions(sessions, change, amount);
        }
        finally
        {
            this.QueueRefresh();
        }
    }

    private CommandResult ResetAppVolumes(string? outputId)
    {
        MixerSession[] sessions;
        lock (this._itemsGate)
        {
            sessions = SessionsForOutput(this._view?.Snapshot, outputId);
        }

        try
        {
            return KeepOpenToast(AudioDeviceManager.ResetMixerVolumes(sessions));
        }
        finally
        {
            this.QueueRefresh();
        }
    }

    private sealed record MixerView(
        MixerSnapshot? Snapshot, IListItem[] Items, List<AppVolumeRow> Apps, ListItem? Master, MixerOutput? Output);

    private sealed record MixerOutput(string Id, string Name)
    {
        internal string FilterId { get; } = $"output:{Id}";
    }

    private sealed partial class MixerOutputFilters : Filters
    {
        private const string AllOutputs = "all";

        internal MixerOutput[] Outputs { get; }

        internal MixerOutput? SelectedOutput
        {
            get
            {
                var filterId = this.CurrentFilterId;
                return Array.Find(this.Outputs, output => output.FilterId == filterId);
            }
        }

        internal MixerOutputFilters(MixerOutput[] outputs, string? selectedOutputId)
        {
            this.Outputs = outputs;
            this.CurrentFilterId = Array.Find(outputs, output => output.Id == selectedOutputId)?.FilterId ?? AllOutputs;
        }

        public override IFilterItem[] GetFilters() =>
            [
                new Filter { Id = AllOutputs, Name = "All outputs" },
                .. this.Outputs.Select(output => new Filter { Id = output.FilterId, Name = output.Name }),
            ];
    }

    private sealed class AppVolumeRow
    {
        private static readonly IconInfo DefaultIcon = Icons.Mixer;
        private readonly IContextItem[] _volumeActions;
        private MixerSession[] _sessions;
        private uint _routeProcessId;

        internal ListItem Item { get; }

        internal AppVolumeRow(VolumeMixerPage page, MixerSession[] sessions)
        {
            this._sessions = sessions;
            var app = sessions[0];

            (bool Success, string Message) Change(MixerChange change, int amount)
            {
                return page.Change(Volatile.Read(ref this._sessions), change, amount);
            }

            var form = new VolumeLevelPage(
                $"Set volume for {app.Name}", "App volume (%)", this.GetSharedLevel, percent => Change(MixerChange.SetLevel, percent));
            this.Item = ActionItem(
                app.Name, string.Empty, AppsSection, "Mute", () => KeepOpenToast(Change(MixerChange.ToggleMute, 0).Message), Icons.VolumeMute);
            this._volumeActions = AudioPage.VolumeLevelActions(
                form, delta => KeepOpenToast(Change(MixerChange.AdjustLevel, delta).Message),
                percent => KeepOpenToast(Change(MixerChange.SetLevel, percent).Message));
            this.Item.MoreCommands = this._volumeActions;
            this.Update(page, sessions);
        }

        internal bool Matches(MixerSession first)
        {
            var app = this._sessions[0];
            return app.OutputId == first.OutputId
                   && app.OutputName == first.OutputName
                   && app.Name == first.Name
                   && string.Equals(app.AppKey, first.AppKey, StringComparison.OrdinalIgnoreCase);
        }

        internal void Update(VolumeMixerPage page, MixerSession[] sessions)
        {
            Volatile.Write(ref this._sessions, sessions);
            var routable = Array.Find(sessions, AudioDeviceManager.HasRoutableIdentity);
            var routeProcessId = routable?.ProcessId ?? 0;
            if (routeProcessId != this._routeProcessId)
            {
                this._routeProcessId = routeProcessId;
                this.Item.MoreCommands = routable is null
                    ? this._volumeActions
                    :
                    [
                        .. this._volumeActions,
                        ContextSeparator(),
                        page.CreateRouteAction(routable, () => Volatile.Read(ref this._sessions), AudioDeviceManager.EDataFlow.Render),
                        page.CreateRouteAction(routable, () => Volatile.Read(ref this._sessions), AudioDeviceManager.EDataFlow.Capture),
                    ];
            }

            var low = sessions.Min(s => s.Level);
            var high = sessions.Max(s => s.Level);
            var allMuted = sessions.All(s => s.Muted);
            var muteState = allMuted ? "Muted" : sessions.Any(s => s.Muted) ? "Partly muted" : "Unmuted";
            var level = low == high ? $"{low}%" : $"{low}-{high}%";
            var app = sessions[0];
            var subtitle = $"{level} - {muteState} - {app.OutputName}";

            if (app.PreferredOutputName is { } output)
            {
                subtitle += $" - Output: {output}";
            }

            if (app.PreferredInputName is { } input)
            {
                subtitle += $" - Input: {input}";
            }

            int? sharedLevel = low == high ? low : null;
            AudioPage.UpdateVolumeRow(this.Item, sharedLevel, allMuted, subtitle);
            AudioPage.UpdateVolumePresets(this._volumeActions, sharedLevel);
            var icon = IsSystemSounds(app)
                ? Icons.AudioDevice(output: true, isHeadphones: app.OutputIsHeadphones)
                : sessions.Select(s => s.Icon).FirstOrDefault(icon => icon is not null) ?? DefaultIcon;
            if (!ReferenceEquals(this.Item.Icon, icon))
            {
                this.Item.Icon = icon;
            }
        }

        private int? GetSharedLevel()
        {
            var sessions = Volatile.Read(ref this._sessions);
            var level = sessions[0].Level;
            return sessions.All(s => s.Level == level) ? level : null;
        }
    }
}
