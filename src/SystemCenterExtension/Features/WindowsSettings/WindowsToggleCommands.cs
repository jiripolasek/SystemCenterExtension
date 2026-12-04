// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.Networking.Connectivity;
using Windows.Networking.NetworkOperators;

namespace JPSoftworks.SystemCenterExtension;

internal static class WindowsToggleCommands
{
    private static readonly SemaphoreSlim SettingsGate = new(1, 1);
    private static readonly SemaphoreSlim HotspotGate = new(1, 1);

    internal static ListItem CreateCameraAccess(SystemCenterService service)
    {
        return Toggle(
            CommandIds.Actions.CameraAccessToggle, "camera access", Icons.Camera,
            () => Change(SettingsGate, () => ToggleInSettings(service, SettingsSwitch.CameraAccess)));
    }

    internal static ListItem CreateUserMediaAccess(
        SystemCenterService service,
        MediaPrivacyConsent.Capability capability,
        string id,
        IconInfo icon,
        Action refresh)
    {
        return Toggle(
            id, $"{capability.Name} access for this user", icon, () => Change(
                SettingsGate, () =>
                {
                    try
                    {
                        return MediaPrivacyConsent.Toggle(capability, target => ToggleInSettings(service, capability.Settings, target));
                    }
                    finally
                    {
                        refresh();
                    }
                }));
    }

    internal static ListItem CreateHotspot(Action refresh)
    {
        return Toggle(
            CommandIds.Actions.HotspotToggle, "mobile hotspot", Icons.MobileHotspot(null), () => Change(
                HotspotGate, () =>
                {
                    try
                    {
                        return ToggleHotspot();
                    }
                    finally
                    {
                        refresh();
                    }
                }));
    }

    internal static bool? ReadHotspotState()
    {
        try
        {
            var (manager, _) = OpenHotspotManager();
            return manager?.TetheringOperationalState switch
            {
                TetheringOperationalState.On => true,
                TetheringOperationalState.Off => false,
                _ => null,
            };
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            ExtensionErrors.Trace("Read mobile hotspot state", ex);
            return null;
        }
    }

    internal static ListItem CreateNightLight(SystemCenterService service, Action refresh)
    {
        return Toggle(
            CommandIds.Actions.NightLightToggle, "night light", Icons.NightLight(null), () => Change(
                SettingsGate, () =>
                {
                    try
                    {
                        return NightLight.Toggle(() => ToggleInSettings(service, SettingsSwitch.NightLight));
                    }
                    finally
                    {
                        refresh();
                    }
                }));
    }

    internal static ListItem CreateAirplaneMode(SystemCenterService service, Action refresh)
    {
        return Toggle(
            CommandIds.Actions.AirplaneToggle, "airplane mode", Icons.AirplaneMode(null), () => Change(
                SettingsGate, () =>
                {
                    try
                    {
                        return AirplaneMode.Toggle(() => ToggleInSettings(service, SettingsSwitch.AirplaneMode));
                    }
                    finally
                    {
                        refresh();
                    }
                }));
    }

    internal static ListItem Toggle(string id, string label, IconInfo icon, Func<CommandResult> invoke)
    {
        return SystemCenterListPage.ActionItem("Toggle " + label, string.Empty, "Actions", "Toggle", invoke, icon, id);
    }

    private static string ToggleInSettings(SystemCenterService service, SettingsSwitch setting, bool? target = null)
    {
        return service.OpenUri(setting.Uri)
            ? WindowsSettingsSwitch.Toggle(setting, target)
            : $"Windows could not open {setting.Label} settings.";
    }

    internal static CommandResult Change(SemaphoreSlim gate, Func<string> change)
    {
        if (!gate.Wait(0))
        {
            return SystemCenterToast.Create("A change is already in progress.");
        }

        try
        {
            return SystemCenterToast.Create(change(), CommandResult.KeepOpen());
        }
        finally
        {
            gate.Release();
        }
    }

    private static string ToggleHotspot()
    {
        var (manager, message) = OpenHotspotManager();
        if (manager is null)
        {
            return message;
        }

        var state = manager.TetheringOperationalState;
        if (state == TetheringOperationalState.InTransition)
        {
            return "Mobile hotspot is already changing.";
        }

        if (state is not (TetheringOperationalState.On or TetheringOperationalState.Off))
        {
            return "Windows could not read the mobile hotspot state.";
        }

        var enable = state == TetheringOperationalState.Off;
        var operation = enable ? manager.StartTetheringAsync() : manager.StopTetheringAsync();
        var result = operation.AsTask().GetAwaiter().GetResult();
        if (result.Status == TetheringOperationStatus.Success)
        {
            return enable ? "Mobile hotspot is on." : "Mobile hotspot is off.";
        }

        return string.IsNullOrWhiteSpace(result.AdditionalErrorMessage)
            ? $"Windows could not change mobile hotspot ({result.Status})."
            : result.AdditionalErrorMessage;
    }

    private static (NetworkOperatorTetheringManager? Manager, string Message) OpenHotspotManager()
    {
        var profile = NetworkInformation.GetInternetConnectionProfile();
        if (profile is null)
        {
            return (null, "No internet connection is available to share.");
        }

        return NetworkOperatorTetheringManager.GetTetheringCapabilityFromConnectionProfile(profile) switch
        {
            TetheringCapability.Enabled => (NetworkOperatorTetheringManager.CreateFromConnectionProfile(profile), string.Empty),
            TetheringCapability.DisabledByGroupPolicy => (null, "Mobile hotspot is disabled by policy."),
            TetheringCapability.DisabledByOperator => (null, "Your network operator has disabled mobile hotspot."),
            TetheringCapability.DisabledByHardwareLimitation => (null, "This hardware cannot provide a mobile hotspot."),
            _ => (null, "Mobile hotspot is unavailable for this connection."),
        };
    }
}
