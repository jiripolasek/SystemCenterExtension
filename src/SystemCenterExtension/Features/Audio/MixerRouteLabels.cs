// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

namespace JPSoftworks.SystemCenterExtension;

internal static partial class AudioDeviceManager
{
    private static void AddMixerRouteLabels(
        MmDeviceEnumeratorHandle enumerator,
        List<MixerSession> sessions,
        IReadOnlyList<AudioDeviceSnapshot> outputs)
    {
        if (!sessions.Any(HasRoutableIdentity))
        {
            return;
        }

        try
        {
            using var policy = AppAudioPolicy.Open();
            var labels = new Dictionary<string, (string? Output, string? Input)>(StringComparer.OrdinalIgnoreCase);
            RouteEndpoints? render = null;
            RouteEndpoints? capture = null;
            for (var index = 0; index < sessions.Count; index++)
            {
                var session = sessions[index];
                if (!HasRoutableIdentity(session))
                {
                    continue;
                }

                if (!labels.TryGetValue(session.AppKey, out var names))
                {
                    names = (ReadMixerRouteLabel(policy, session.ProcessId, EDataFlow.Render, enumerator, ref render, outputs),
                        ReadMixerRouteLabel(policy, session.ProcessId, EDataFlow.Capture, enumerator, ref capture));
                    labels.Add(session.AppKey, names);
                }

                if (names.Output is not null || names.Input is not null)
                {
                    sessions[index] = session with { PreferredOutputName = names.Output, PreferredInputName = names.Input };
                }
            }
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            ExtensionErrors.Trace("Read audio mixer route labels", ex);
        }
    }

    private static string? ReadMixerRouteLabel(
        AppAudioPolicy policy,
        uint pid,
        EDataFlow flow,
        MmDeviceEnumeratorHandle enumerator,
        ref RouteEndpoints? endpoints,
        IReadOnlyList<AudioDeviceSnapshot>? knownDevices = null)
    {
        try
        {
            var route = ReadAppRoutes(policy, pid, flow);
            if (route.All(string.IsNullOrEmpty))
            {
                return null;
            }

            endpoints ??= new(
                AppRoutingRoles.Select(role =>
                {
                    using var device = enumerator.TryGetDefaultDevice(flow, role);
                    return device?.Id;
                }).ToArray(), knownDevices ?? enumerator.GetDevices(flow, null, null));
            var ids = route.Select(value => UnpackRoute(value, flow)).ToArray();
            return DescribeMixerRoute(ids, endpoints.DefaultIds, endpoints.Devices);
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            return null;
        }
    }

    private static string? DescribeMixerRoute(string?[] ids, string?[] defaultIds, IReadOnlyList<AudioDeviceSnapshot> devices)
    {
        var names = ids.Zip(defaultIds).Where(pair => !string.IsNullOrEmpty(pair.First) && !SameRoute(pair.First, pair.Second))
            .Select(pair => devices.FirstOrDefault(device => SameRoute(device.Id, pair.First))?.Name ?? "Saved device unavailable")
            .Distinct(StringComparer.CurrentCultureIgnoreCase).ToArray();
        return names.Length == 0 ? null : string.Join(" / ", names);
    }

    private sealed record RouteEndpoints(string?[] DefaultIds, IReadOnlyList<AudioDeviceSnapshot> Devices);
}
