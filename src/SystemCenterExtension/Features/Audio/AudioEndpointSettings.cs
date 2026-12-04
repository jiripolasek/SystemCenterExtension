// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace JPSoftworks.SystemCenterExtension;

internal static partial class AudioDeviceManager
{
    private const int EndpointStore = 0;
    private const int EffectsStore = 1;
    private static readonly PropertyKey DisableSystemEffectsKey = new(new Guid("1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E"), 5);
    private static readonly PropertyKey ListenToThisDeviceKey = new(new Guid("24DBB0FC-9311-4B3D-9CF0-18FF155639D4"), 1);
    private static readonly Guid EffectClsidFormat = new("D04E05A6-594B-4FB6-A80D-01AF5EED7D1D");
    private static readonly uint[] EffectClsidProperties = [1, 2, 5, 6, 7, 13, 14, 15];
    private static readonly Lock EndpointSettingsGate = new();

    internal static string SetEnhancements(string deviceId, bool enabled)
    {
        return SetEndpointSwitch(deviceId, enabled, EndpointSwitch.Enhancements);
    }

    internal static string SetListenToThisDevice(string deviceId, bool enabled)
    {
        return SetEndpointSwitch(deviceId, enabled, EndpointSwitch.Listening);
    }

    private static string SetEndpointSwitch(string deviceId, bool enabled, EndpointSwitch setting)
    {
        var listening = setting == EndpointSwitch.Listening;
        var label = listening ? "Listen to this device" : "audio enhancements";
        lock (EndpointSettingsGate)
        {
            IMMDeviceEnumerator? enumerator = null;
            IMMDevice? device = null;
            IPolicyConfig? policy = null;
            try
            {
                enumerator = CreateComObject<IMMDeviceEnumerator>(DeviceEnumeratorClass);
                enumerator.GetDevice(deviceId, out device);
                device.GetState(out var state);
                if (state != DeviceState.Active)
                {
                    return "This audio device is no longer active.";
                }

                if (listening && !IsCaptureEndpoint(device))
                {
                    return "Listen to this device is available for recording devices.";
                }

                policy = TryOpenEndpointPolicy();
                if (ReadEndpointSwitch(policy, deviceId, setting) is not bool current)
                {
                    return $"Windows did not report {label} for this device.";
                }

                if (current != enabled)
                {
                    // Clearing the override lets Windows use the device's default effects.
                    var value = listening ? PropVariant.FromBoolean(enabled) : enabled ? default : PropVariant.FromUInt32(1);
                    var key = listening ? ListenToThisDeviceKey : DisableSystemEffectsKey;
                    policy!.SetPropertyValue(deviceId, listening ? EndpointStore : EffectsStore, in key, in value);
                    var timer = Stopwatch.StartNew();
                    while (ReadEndpointSwitch(policy, deviceId, setting) != enabled)
                    {
                        if (timer.Elapsed >= TimeSpan.FromSeconds(2))
                        {
                            return $"Windows did not confirm the change to {label}.";
                        }

                        Thread.Sleep(100);
                    }
                }

                return listening ? $"Listen to this device is {(enabled ? "on" : "off")} for this microphone." :
                    enabled ? "Audio enhancements enabled for this device." : "Audio enhancements turned off for this device.";
            }
            catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
            {
                ExtensionErrors.Log($"Change {label}", ex);
                return $"Windows could not change {label} for this device.";
            }
            finally
            {
                Release(policy);
                Release(device);
                Release(enumerator);
            }
        }
    }

    private static bool IsCaptureEndpoint(IMMDevice device)
    {
        if (device is not IMMEndpoint endpoint)
        {
            return false;
        }

        endpoint.GetDataFlow(out var flow);
        return flow == EDataFlow.Capture;
    }

    private static IPolicyConfig? TryOpenEndpointPolicy()
    {
        try
        {
            return CreateComObject<IPolicyConfig>(PolicyConfigClass);
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            return null;
        }
    }

    private static bool? ReadEndpointSwitch(IPolicyConfig? policy, string deviceId, EndpointSwitch setting)
    {
        return setting == EndpointSwitch.Listening ? TryReadListening(policy, deviceId) : TryReadEnhancements(policy, deviceId);
    }

    private static bool? TryReadListening(IPolicyConfig? policy, string deviceId)
    {
        if (policy is null)
        {
            return null;
        }

        try
        {
            policy.GetPropertyValue(deviceId, EndpointStore, in ListenToThisDeviceKey, out var value);
            try
            {
                return value.IsEmpty ? false : value.GetBoolean();
            }
            finally
            {
                value.Dispose();
            }
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            return null;
        }
    }

    private static bool? TryReadEnhancements(IPolicyConfig? effects, string deviceId)
    {
        if (effects is null)
        {
            return null;
        }

        try
        {
            effects.GetPropertyValue(deviceId, EffectsStore, in DisableSystemEffectsKey, out var value);
            try
            {
                var disabled = value.GetUInt32();
                return (value.IsEmpty || disabled is 0 or 1) && HasRegisteredEffects(effects, deviceId) ? disabled != 1 : null;
            }
            finally
            {
                value.Dispose();
            }
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            return null;
        }
    }

    private static bool HasRegisteredEffects(IPolicyConfig effects, string deviceId)
    {
        foreach (var id in EffectClsidProperties)
        {
            var key = new PropertyKey(EffectClsidFormat, id);
            effects.GetPropertyValue(deviceId, EffectsStore, in key, out var value);
            try
            {
                if (value.HasEffectClsid())
                {
                    return true;
                }
            }
            finally
            {
                value.Dispose();
            }
        }

        return false;
    }

    internal static IDisposable ObserveEndpointSettings(Action changed)
    {
        var enumerator = CreateComObject<IMMDeviceEnumerator>(DeviceEnumeratorClass);
        var callback = new EndpointSettingsCallback(changed);
        try
        {
            enumerator.RegisterEndpointNotificationCallback(callback);
            return new EndpointSettingsSubscription(enumerator, callback);
        }
        catch
        {
            Release(enumerator);
            throw;
        }
    }

    private enum EndpointSwitch
    {
        Enhancements,
        Listening,
    }

    [GeneratedComInterface(Options = ComInterfaceOptions.ComObjectWrapper)]
    [Guid("1BE09788-6894-4089-8586-9A2A6C265AC5")]
    internal partial interface IMMEndpoint
    {
        void GetDataFlow(out EDataFlow flow);
    }

    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0")]
    internal partial interface IAudioEndpointNotificationClient
    {
        void OnDeviceStateChanged(string deviceId, DeviceState state);

        void OnDeviceAdded(string deviceId);

        void OnDeviceRemoved(string deviceId);

        void OnDefaultDeviceChanged(EDataFlow flow, ERole role, string? deviceId);

        void OnPropertyValueChanged(string deviceId, PropertyKey key);
    }

    [GeneratedComClass]
    private sealed partial class EndpointSettingsCallback(Action changed) : IAudioEndpointNotificationClient
    {
        public void OnDeviceStateChanged(string deviceId, DeviceState state) { }

        public void OnDeviceAdded(string deviceId) { }

        public void OnDeviceRemoved(string deviceId) { }

        public void OnDefaultDeviceChanged(EDataFlow flow, ERole role, string? deviceId) { }

        public void OnPropertyValueChanged(string deviceId, PropertyKey key)
        {
            if ((key.FormatId == DisableSystemEffectsKey.FormatId && key.PropertyId == DisableSystemEffectsKey.PropertyId)
                || (key.FormatId == ListenToThisDeviceKey.FormatId && key.PropertyId == ListenToThisDeviceKey.PropertyId)
                || (key.FormatId == EffectClsidFormat && EffectClsidProperties.Contains(key.PropertyId)))
            {
                ThreadPool.QueueUserWorkItem(
                    static action => ExtensionErrors.RunCallback("Notify audio endpoint setting change", action), changed,
                    preferLocal: false);
            }
        }
    }

    private sealed partial class EndpointSettingsSubscription(IMMDeviceEnumerator enumerator, EndpointSettingsCallback callback)
        : IDisposable
    {
        public void Dispose()
        {
            try
            {
                enumerator.UnregisterEndpointNotificationCallback(callback);
            }
            finally
            {
                Release(enumerator);
            }
        }
    }
}
