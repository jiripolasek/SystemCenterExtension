// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class FeatureCommandsProvider : CommandProvider
{
    private readonly CommandItem[] _commands;
    private readonly ICommandItem[] _bands;
    private readonly Action _startMonitoring;
    private readonly Func<string, ICommandItem?>? _restore;
    private readonly Func<ICommandItem[]>? _dynamicCommands;

    internal ProviderGroup Group { get; }

    internal FeatureCommandsProvider(
        ProviderGroup group,
        string id,
        string name,
        IconInfo icon,
        CommandItem[] commands,
        ICommandItem[] bands,
        Action startMonitoring,
        Func<string, ICommandItem?>? restore = null,
        Func<ICommandItem[]>? dynamicCommands = null)
    {
        this.Group = group;
        this.Id = CommandIds.NamespacePrefix + id;
        this.DisplayName = FeatureCommandItems.DockBandTitlePrefix + name;
        this.Icon = icon;
        this._commands = commands;
        this._bands = bands;
        this._startMonitoring = startMonitoring;
        this._restore = restore;
        this._dynamicCommands = dynamicCommands;
        foreach (var item in commands)
        {
            item.Subtitle = string.Empty;
            DockPinning.ForCommand(item);
        }
    }

    public override ICommandItem[] TopLevelCommands()
    {
        this._startMonitoring();
        return this._dynamicCommands is null ? this._commands : [.. this._commands, .. this._dynamicCommands()];
    }

    public override ICommandItem[] GetDockBands()
    {
        this._startMonitoring();
        return this._bands;
    }

    public override ICommandItem? GetCommandItem(string id)
    {
        this._startMonitoring();
        return DockPinning.ResolveCommandOrBand(id, this.FindCommandItem);
    }

    internal void UpdateCommands()
    {
        this.RaiseItemsChanged();
    }

    internal ICommandItem? FindCommandItem(string id)
    {
        return this._commands.FirstOrDefault(item => item.Command?.Id == id)
               ?? this._bands.FirstOrDefault(item => item.Command?.Id == id) ?? this._restore?.Invoke(id);
    }
}
