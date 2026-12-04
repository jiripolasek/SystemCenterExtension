// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Runtime.InteropServices;
using WinRT;

namespace JPSoftworks.SystemCenterExtension;

internal static partial class AudioDeviceManager
{
    private const string EndpointPrefix = @"\\?\SWD#MMDEVAPI#";
    private const string RenderInterface = "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";
    private const string CaptureInterface = "#{2eef81be-33fa-4800-9670-1cd474972c3f}";
    private static readonly Lock AppRoutingGate = new();
    private static readonly ERole[] AppRoutingRoles = [ERole.Console, ERole.Multimedia, ERole.Communications];

    internal static bool CanRouteApp(MixerSession[] sessions)
    {
        return sessions.Any(HasRoutableIdentity);
    }

    internal static bool HasRoutableIdentity(MixerSession session)
    {
        return session.ProcessId != 0
               && (session.AppKey.StartsWith("app:", StringComparison.Ordinal)
                   || session.AppKey.StartsWith("exe:", StringComparison.Ordinal));
    }

    internal static IReadOnlyList<AudioDeviceSnapshot> GetRoutingDevices(EDataFlow flow)
    {
        using var enumerator = new MmDeviceEnumeratorHandle();
        return enumerator.GetDevices(flow, null, null);
    }

    internal static (bool Available, bool Mixed, string? DeviceId) ReadAppRoute(MixerSession[] sessions, EDataFlow flow)
    {
        try
        {
            var pid = FindRoutingProcess(sessions);
            if (pid == 0)
            {
                return default;
            }

            using var policy = AppAudioPolicy.Open();
            var routes = ReadAppRoutes(policy, pid, flow);
            return (true, routes.Any(route => !SameRoute(route, routes[0])), UnpackRoute(routes[0], flow));
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            return default;
        }
    }

    internal static (bool Success, string Message) SetAppRoute(MixerSession[] sessions, EDataFlow flow, string? deviceId)
    {
        lock (AppRoutingGate)
        {
            try
            {
                var pid = FindRoutingProcess(sessions);
                if (pid == 0)
                {
                    return (false, "The app's audio process is no longer available.");
                }

                if (deviceId is not null && !GetRoutingDevices(flow).Any(device => SameRoute(device.Id, deviceId)))
                {
                    return (false, "This audio device is no longer available.");
                }

                using var policy = AppAudioPolicy.Open();
                var original = ReadAppRoutes(policy, pid, flow);
                var target = deviceId is null ? null : EndpointPrefix + deviceId + RouteSuffix(flow);
                var attempted = new List<int>();
                try
                {
                    for (var index = 0; index < AppRoutingRoles.Length; index++)
                    {
                        if (!SameRoute(original[index], target))
                        {
                            if (!HasRoutingIdentity(pid, sessions[0].AppKey))
                            {
                                throw new InvalidOperationException("The audio process changed.");
                            }

                            attempted.Add(index);
                            policy.Set(pid, flow, AppRoutingRoles[index], target);
                        }
                    }

                    if (ReadAppRoutes(policy, pid, flow).All(route => SameRoute(route, target)))
                    {
                        return (true, flow == EDataFlow.Render ? "App output preference updated." : "App input preference updated.");
                    }
                }
                catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
                {
                    ExtensionErrors.Trace("Change playback session route", ex);
                }

                var restored = RestoreAppRoutes(policy, sessions[0].AppKey, pid, flow, original, target, attempted);
                return (false,
                    restored
                        ? "Windows could not confirm the app's device preference."
                        : "Windows could not confirm all audio roles. Review this app's device preference.");
            }
            catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
            {
                ExtensionErrors.Log("Change app audio routing", ex);
                return (false, "Windows could not change the app's device preference.");
            }
        }
    }

    private static bool RestoreAppRoutes(
        AppAudioPolicy policy,
        string appKey,
        uint pid,
        EDataFlow flow,
        string?[] original,
        string? target,
        List<int> attempted)
    {
        var restored = true;
        foreach (var index in attempted)
        {
            if (!HasRoutingIdentity(pid, appKey))
            {
                return false;
            }

            try
            {
                var role = AppRoutingRoles[index];
                var current = policy.Get(pid, flow, role);
                if (SameRoute(current, target))
                {
                    policy.Set(pid, flow, role, original[index]);
                    current = policy.Get(pid, flow, role);
                }

                restored &= SameRoute(current, original[index]);
            }
            catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
            {
                restored = false;
            }
        }

        return restored;
    }

    private static uint FindRoutingProcess(MixerSession[] sessions)
    {
        return CanRouteApp(sessions)
            ? sessions.Select(session => session.ProcessId).Distinct().FirstOrDefault(pid => HasRoutingIdentity(pid, sessions[0].AppKey))
            : 0;
    }

    private static bool HasRoutingIdentity(uint pid, string appKey)
    {
        if (pid == 0)
        {
            return false;
        }

        var path = ProcessImage.GetPath(pid, true, out var appId);
        return string.Equals(MixerAppKey(path, appId), appKey, StringComparison.OrdinalIgnoreCase);
    }

    private static string?[] ReadAppRoutes(AppAudioPolicy policy, uint pid, EDataFlow flow)
    {
        return AppRoutingRoles.Select(role => policy.Get(pid, flow, role)).ToArray();
    }

    private static bool SameRoute(string? left, string? right)
    {
        return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }

    private static string RouteSuffix(EDataFlow flow)
    {
        return flow == EDataFlow.Render ? RenderInterface : CaptureInterface;
    }

    private static string? UnpackRoute(string? route, EDataFlow flow)
    {
        var suffix = RouteSuffix(flow);
        return route is not null
               && route.StartsWith(EndpointPrefix, StringComparison.OrdinalIgnoreCase)
               && route.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
            ? route[EndpointPrefix.Length..^suffix.Length]
            : route;
    }

    [LibraryImport("combase.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int RoGetActivationFactory(nint className, in Guid iid, out nint factory);

    private sealed unsafe partial class AppAudioPolicy(nint pointer) : IDisposable
    {
        // Both WinRT interfaces place the routing methods after the same 25 slots.
        private const int SetSlot = 25;
        private const int GetSlot = 26;
        private const int NotFound = unchecked((int)0x80070490);
        private static readonly Guid CurrentInterface = new("ab3d4648-e242-459f-b02f-541c70306324");
        private static readonly Guid LegacyInterface = new("2a59116d-6c4f-45e0-a74f-707e3fef9258");

        private nint* Slots => *(nint**)pointer;

        public void Dispose()
        {
            Marshal.Release(pointer);
        }

        internal static AppAudioPolicy Open()
        {
            using var className = new WinRtString("Windows.Media.Internal.AudioPolicyConfig");
            if (RoGetActivationFactory(className.Handle, in CurrentInterface, out var factory) < 0)
            {
                Marshal.ThrowExceptionForHR(RoGetActivationFactory(className.Handle, in LegacyInterface, out factory));
            }

            if (factory == 0)
            {
                throw new InvalidOperationException("Windows did not return an audio policy interface.");
            }

            return new(factory);
        }

        internal string? Get(uint pid, EDataFlow flow, ERole role)
        {
            var get = (delegate* unmanaged[Stdcall]<nint, uint, EDataFlow, ERole, nint*, int>)this.Slots[GetSlot];
            nint value = 0;
            var result = get(pointer, pid, flow, role, &value);
            try
            {
                if (result == NotFound)
                {
                    return null;
                }

                Marshal.ThrowExceptionForHR(result);
                return value == 0 ? null : MarshalString.FromAbi(value);
            }
            finally
            {
                MarshalString.DisposeAbi(value);
            }
        }

        internal void Set(uint pid, EDataFlow flow, ERole role, string? route)
        {
            var set = (delegate* unmanaged[Stdcall]<nint, uint, EDataFlow, ERole, nint, int>)this.Slots[SetSlot];
            using var value = new WinRtString(route ?? string.Empty);
            Marshal.ThrowExceptionForHR(set(pointer, pid, flow, role, value.Handle));
        }
    }
}
