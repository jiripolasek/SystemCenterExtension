// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class VolumeMixerPage
{
    private CommandContextItem CreateRouteAction(MixerSession app, Func<MixerSession[]> sessions, AudioDeviceManager.EDataFlow flow)
    {
        var output = flow == AudioDeviceManager.EDataFlow.Render;
        var direction = output ? "output" : "input";
        var name = $"Set {direction} device";
        var icon = Icons.AudioDevice(output);
        var picker = new CommandPickerPage(
            CommandIds.Pages.MixerRoute(direction, app.ProcessId), $"{app.Name} {direction} device", name, $"Search {direction} devices",
            icon, () => this.GetRouteItems(sessions, flow, icon));
        return new CommandContextItem(picker) { Title = name + "...", Icon = icon };
    }

    private IListItem[] GetRouteItems(Func<MixerSession[]> sessions, AudioDeviceManager.EDataFlow flow, IconInfo icon)
    {
        const string section = "Devices";
        var route = AudioDeviceManager.ReadAppRoute(sessions(), flow);
        if (!route.Available)
        {
            return
            [
                StatusItem("App device preference unavailable", "Windows could not read this application's audio route.", section, icon)
            ];
        }

        IReadOnlyList<AudioDeviceSnapshot> devices;
        try
        {
            devices = AudioDeviceManager.GetRoutingDevices(flow);
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            return [StatusItem("Audio devices unavailable", string.Empty, section, icon)];
        }

        var items = new List<IListItem> { Choice("System default", null) };
        if (route.Mixed)
        {
            items.Add(StatusItem("Different devices by audio role", "Choose one device for media and calls.", section, icon));
        }
        else if (route.DeviceId is not null && !devices.Any(device => SameDevice(device.Id, route.DeviceId)))
        {
            items.Add(StatusItem("Current device unavailable", "The saved device is disconnected or disabled.", section, icon));
        }

        items.AddRange(devices.Select(device => Choice(device.Name, device)));
        return [.. items];

        ListItem Choice(string name, AudioDeviceSnapshot? device)
        {
            var id = device?.Id;
            var current = !route.Mixed && SameDevice(id, route.DeviceId);
            var choiceIcon = device is not null
                ?
                Icons.AudioDevice(flow == AudioDeviceManager.EDataFlow.Render, device.IsHeadphones, current)
                : current
                    ? Icons.CheckboxChecked
                    : icon;
            return ActionItem(
                name, current ? "Current" : string.Empty, section, device is null ? "Use default" : "Use device", () =>
                {
                    var result = AudioDeviceManager.SetAppRoute(sessions(), flow, id);
                    this.QueueRefresh();
                    return result.Success ? GoBackToast(result.Message) : KeepOpenToast(result.Message);
                }, choiceIcon);
        }
    }

    private static bool SameDevice(string? left, string? right)
    {
        return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }
}
