// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace JPSoftworks.SystemCenterExtension;

internal static partial class AudioDeviceManager
{
    private static readonly PropertyKey DeviceFriendlyNameKey = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);
    private static readonly PropertyKey DeviceFormFactorKey = new(new Guid("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), 0);

    private static readonly Guid DeviceEnumeratorClass = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid PolicyConfigClass = new("870af99c-171d-4f9e-af0d-e63df40c2bc9");

    [LibraryImport("ole32.dll")]
    private static unsafe partial int CoCreateInstance(in Guid clsid, nint outer, ClsCtx context, in Guid iid, out void* instance);

    private static unsafe T CreateComObject<T>(in Guid clsid)
        where T : class
    {
        var iid = typeof(T).GUID;
        Marshal.ThrowExceptionForHR(CoCreateInstance(in clsid, 0, ClsCtx.All, in iid, out var pointer));
        return WrapOwnedInterface<T>((nint)pointer);
    }

    private static unsafe T WrapOwnedInterface<T>(nint pointer)
        where T : class
    {
        try
        {
            return UniqueComInterfaceMarshaller<T>.ConvertToManaged((void*)pointer)!;
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }

    private static void Release(object? wrapper)
    {
        (wrapper as ComObject)?.FinalRelease();
    }

    public static string AdjustVolume(int deltaPercent)
    {
        try
        {
            using var endpoint = AudioEndpointVolumeHandle.TryCreateDefaultDevice(EDataFlow.Render);
            if (endpoint is null)
            {
                return "Audio controls are unavailable.";
            }

            var nextPercent = endpoint.ChangeVolume(Math.Clamp(deltaPercent, -100, 100) / 100f);
            if (deltaPercent > 0 && endpoint.GetMute() && nextPercent > 0)
            {
                endpoint.SetMute(false);
            }

            return $"Volume set to {nextPercent}%";
        }
        catch
        {
            return "Windows could not change the volume.";
        }
    }

    public static AudioStatusSnapshot GetAudioStatus(bool includeDevices)
    {
        IPolicyConfig? policy = null;
        try
        {
            using var enumerator = new MmDeviceEnumeratorHandle();
            using var defaultOutput = enumerator.TryGetDefaultDevice(EDataFlow.Render);
            using var defaultInput = enumerator.TryGetDefaultDevice(EDataFlow.Capture);
            var hasVolume = TryReadVolume(defaultOutput, out var volume, out var isMuted);
            using var callsOutput = includeDevices ? enumerator.TryGetDefaultDevice(EDataFlow.Render, ERole.Communications) : null;
            using var callsInput = includeDevices ? enumerator.TryGetDefaultDevice(EDataFlow.Capture, ERole.Communications) : null;
            policy = includeDevices ? TryOpenEndpointPolicy() : null;
            var outputDevices = includeDevices ? enumerator.GetDevices(EDataFlow.Render, defaultOutput?.Id, callsOutput?.Id, policy) : [];
            var inputDevices = includeDevices ? enumerator.GetDevices(EDataFlow.Capture, defaultInput?.Id, callsInput?.Id, policy) : [];

            return new AudioStatusSnapshot(
                hasVolume, volume, isMuted, ResolveDefaultDeviceName(defaultOutput, outputDevices), ReadMicrophone(defaultInput),
                outputDevices, inputDevices);
        }
        catch
        {
            return new AudioStatusSnapshot(false, 0, false, null, MicrophoneStatus.Unavailable, [], []);
        }
        finally
        {
            Release(policy);
        }
    }

    private static MicrophoneStatus ReadMicrophone(AudioDeviceInfo? input)
    {
        if (input is null)
        {
            return MicrophoneStatus.Unavailable;
        }

        bool? muted = null;
        try
        {
            using var endpoint = AudioEndpointVolumeHandle.FromDevice(input.Device);
            muted = endpoint.GetMute();
        }
        catch (Exception ex)
        {
            ExtensionErrors.Trace("Read microphone mute state", ex);
        }

        return new MicrophoneStatus(input.Id, input.Name, muted);
    }

    internal static nint ActivateAudioInterface(string endpointId, Guid iid)
    {
        var enumerator = CreateComObject<IMMDeviceEnumerator>(DeviceEnumeratorClass);
        IMMDevice? device = null;
        try
        {
            enumerator.GetDevice(endpointId, out device);
            device.Activate(ref iid, ClsCtx.All, 0, out var pointer);
            return pointer;
        }
        finally
        {
            Release(device);
            Release(enumerator);
        }
    }

    internal static string SetMicrophoneMute(string expectedId, bool muted)
    {
        try
        {
            using var endpoint = AudioEndpointVolumeHandle.TryCreateDefaultDevice(EDataFlow.Capture, expectedId);
            if (endpoint is null)
            {
                return "The default microphone changed or is unavailable.";
            }

            endpoint.SetMute(muted);
            if (endpoint.GetMute() != muted)
            {
                return "Windows could not confirm the microphone mute state.";
            }

            return muted ? "Microphone muted." : "Microphone unmuted.";
        }
        catch (Exception ex)
        {
            ExtensionErrors.Trace("Change microphone mute state", ex);
            return "Windows could not change the microphone mute state.";
        }
    }

    private static bool TryReadVolume(AudioDeviceInfo? output, out int percent, out bool muted)
    {
        percent = 0;
        muted = false;
        if (output is null)
        {
            return false;
        }

        try
        {
            using var endpoint = AudioEndpointVolumeHandle.FromDevice(output.Device);
            percent = endpoint.GetVolumePercent();
            muted = endpoint.GetMute();
            return true;
        }
        catch (Exception ex)
        {
            ExtensionErrors.Trace("Read audio endpoint volume", ex);
            return false;
        }
    }

    public static string SetVolume(int percent)
    {
        try
        {
            using var endpoint = AudioEndpointVolumeHandle.TryCreateDefaultDevice(EDataFlow.Render);
            if (endpoint is null)
            {
                return "Audio controls are unavailable.";
            }

            endpoint.SetVolumePercent(percent);
            var current = endpoint.GetVolumePercent();
            return endpoint.GetMute() ? $"Volume set to {current}%. Audio is muted." : $"Volume set to {current}%.";
        }
        catch
        {
            return "Windows could not set the volume.";
        }
    }

    public static string ToggleMute()
    {
        try
        {
            using var endpoint = AudioEndpointVolumeHandle.TryCreateDefaultDevice(EDataFlow.Render);
            if (endpoint is null)
            {
                return "Audio controls are unavailable.";
            }

            var muted = !endpoint.GetMute();
            endpoint.SetMute(muted);
            return muted ? "Audio muted." : "Audio unmuted.";
        }
        catch
        {
            return "Windows could not change the mute state.";
        }
    }

    public static string SetDefaultDevice(string deviceId, AudioUsage usage)
    {
        IPolicyConfig? policyConfig = null;
        var changed = false;
        try
        {
            policyConfig = CreateComObject<IPolicyConfig>(PolicyConfigClass);
            if (usage is AudioUsage.Media or AudioUsage.MediaAndCalls)
            {
                policyConfig.SetDefaultEndpoint(deviceId, ERole.Console);
                changed = true;
                policyConfig.SetDefaultEndpoint(deviceId, ERole.Multimedia);
            }

            if (usage is AudioUsage.Calls or AudioUsage.MediaAndCalls)
            {
                policyConfig.SetDefaultEndpoint(deviceId, ERole.Communications);
            }

            return "Audio device preference updated.";
        }
        catch
        {
            return changed ? "Windows updated only some audio defaults." : "Windows could not switch the audio device.";
        }
        finally
        {
            Release(policyConfig);
        }
    }

    public static IDisposable? ObserveVolume(Action changed, EDataFlow flow, string? expectedId = null)
    {
        var endpoint = AudioEndpointVolumeHandle.TryCreateDefaultDevice(flow, expectedId);
        if (endpoint is null)
        {
            return null;
        }

        try
        {
            return endpoint.Observe(changed);
        }
        catch
        {
            endpoint.Dispose();
            throw;
        }
    }

    private static string? ResolveDefaultDeviceName(AudioDeviceInfo? defaultDevice, IReadOnlyList<AudioDeviceSnapshot> devices)
    {
        return devices.FirstOrDefault(device => device.IsDefault)?.Name ?? defaultDevice?.Name;
    }

    [GeneratedComInterface]
    [Guid("657804FA-D6AD-4496-8A60-352752AF4F89")]
    internal partial interface IAudioEndpointVolumeCallback
    {
        void OnNotify(nint data);
    }

    [GeneratedComClass]
    private sealed partial class VolumeCallback(Action changed) : IAudioEndpointVolumeCallback
    {
        public void OnNotify(nint data)
        {
            ThreadPool.QueueUserWorkItem(
                static action => ExtensionErrors.RunCallback("Notify audio change", action), changed, preferLocal: false);
        }
    }

    private sealed partial class VolumeSubscription(IAudioEndpointVolume endpoint, VolumeCallback callback) : IDisposable
    {
        public void Dispose()
        {
            try
            {
                endpoint.UnregisterControlChangeNotify(callback);
            }
            finally
            {
                Release(endpoint);
            }
        }
    }

    private sealed partial class AudioEndpointVolumeHandle(IAudioEndpointVolume endpointVolume) : IDisposable
    {
        private readonly IAudioEndpointVolume _endpointVolume = endpointVolume;

        public void Dispose()
        {
            Release(this._endpointVolume);
        }

        public static AudioEndpointVolumeHandle FromDevice(IMMDevice device)
        {
            var iid = typeof(IAudioEndpointVolume).GUID;
            device.Activate(ref iid, ClsCtx.All, IntPtr.Zero, out var endpoint);
            return new AudioEndpointVolumeHandle(WrapOwnedInterface<IAudioEndpointVolume>(endpoint));
        }

        public static AudioEndpointVolumeHandle? TryCreateDefaultDevice(EDataFlow flow, string? expectedId = null)
        {
            using var enumerator = new MmDeviceEnumeratorHandle();
            using var device = enumerator.TryGetDefaultDevice(flow);
            return device is null || (expectedId is not null && !string.Equals(device.Id, expectedId, StringComparison.OrdinalIgnoreCase))
                ? null
                : FromDevice(device.Device);
        }

        public void SetVolumePercent(int percent)
        {
            this._endpointVolume.SetMasterVolumeLevelScalar(Math.Clamp(percent, 0, 100) / 100f, IntPtr.Zero);
        }

        public VolumeSubscription Observe(Action changed)
        {
            var callback = new VolumeCallback(changed);
            var subscription = new VolumeSubscription(this._endpointVolume, callback);
            this._endpointVolume.RegisterControlChangeNotify(callback);
            return subscription;
        }

        public int ChangeVolume(float delta)
        {
            this._endpointVolume.GetMasterVolumeLevelScalar(out var currentVolume);
            var nextVolume = Math.Clamp(currentVolume + delta, 0f, 1f);
            this._endpointVolume.SetMasterVolumeLevelScalar(nextVolume, IntPtr.Zero);
            return (int)Math.Round(nextVolume * 100, MidpointRounding.AwayFromZero);
        }

        public bool GetMute()
        {
            this._endpointVolume.GetMute(out var isMuted);
            return isMuted;
        }

        public int GetVolumePercent()
        {
            this._endpointVolume.GetMasterVolumeLevelScalar(out var currentVolume);
            return (int)Math.Round(currentVolume * 100, MidpointRounding.AwayFromZero);
        }

        public void SetMute(bool isMuted)
        {
            this._endpointVolume.SetMute(isMuted, IntPtr.Zero);
        }
    }

    private sealed partial class MmDeviceEnumeratorHandle : IDisposable
    {
        private readonly IMMDeviceEnumerator _enumerator = CreateComObject<IMMDeviceEnumerator>(DeviceEnumeratorClass);

        public void Dispose()
        {
            Release(this._enumerator);
        }

        public AudioDeviceSnapshot[] GetDevices(
            EDataFlow dataFlow,
            string? defaultDeviceId,
            string? callsDeviceId,
            IPolicyConfig? policy = null)
        {
            var snapshots = new List<AudioDeviceSnapshot>();
            IMMDeviceCollection? collection = null;

            try
            {
                this._enumerator.EnumAudioEndpoints(dataFlow, DeviceState.Active, out collection);
                collection.GetCount(out var count);
                for (uint i = 0; i < count; i++)
                {
                    IMMDevice? device = null;
                    try
                    {
                        collection.Item(i, out device);
                        var snapshot = TryReadSnapshot(device, dataFlow, defaultDeviceId, callsDeviceId, policy);
                        if (snapshot is not null)
                        {
                            snapshots.Add(snapshot);
                        }
                    }
                    catch
                    {
                    }
                    finally
                    {
                        Release(device);
                    }
                }
            }
            catch
            {
            }
            finally
            {
                Release(collection);
            }

            return snapshots.OrderByDescending(device => device.IsDefault)
                .ThenBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }

        public AudioDeviceInfo? TryGetDefaultDevice(EDataFlow dataFlow, ERole role = ERole.Multimedia)
        {
            IMMDevice? device = null;
            try
            {
                this._enumerator.GetDefaultAudioEndpoint(dataFlow, role, out device);
                return ReadDeviceInfo(device);
            }
            catch
            {
                Release(device);

                return null;
            }
        }

        private static AudioDeviceInfo ReadDeviceInfo(IMMDevice device)
        {
            device.GetId(out var deviceId);
            var (name, _) = ReadDeviceProperties(device, deviceId, readFormFactor: false);
            return new AudioDeviceInfo(deviceId, name, device);
        }

        private static (string Name, bool IsHeadphones) ReadDeviceProperties(IMMDevice device, string deviceId, bool readFormFactor)
        {
            IPropertyStore? propertyStore = null;
            var name = deviceId;
            try
            {
                device.OpenPropertyStore(StorageMode.Read, out propertyStore);
                var friendlyNameKey = DeviceFriendlyNameKey;
                propertyStore.GetValue(ref friendlyNameKey, out var propVariant);
                try
                {
                    name = propVariant.GetString() ?? deviceId;
                }
                finally
                {
                    propVariant.Dispose();
                }

                if (!readFormFactor)
                {
                    return (name, false);
                }

                var formFactorKey = DeviceFormFactorKey;
                propertyStore.GetValue(ref formFactorKey, out var formFactor);
                try
                {
                    var kind = (EndpointFormFactor?)formFactor.GetUInt32();
                    return (name, kind is EndpointFormFactor.Headphones or EndpointFormFactor.Headset);
                }
                finally
                {
                    formFactor.Dispose();
                }
            }
            catch (Exception ex)
            {
                ExtensionErrors.Trace("Read audio endpoint properties", ex);
                return (name, false);
            }
            finally
            {
                Release(propertyStore);
            }
        }

        private static AudioDeviceSnapshot? TryReadSnapshot(
            IMMDevice device,
            EDataFlow flow,
            string? defaultDeviceId,
            string? callsDeviceId,
            IPolicyConfig? policy)
        {
            try
            {
                device.GetId(out var deviceId);
                var (name, isHeadphones) = ReadDeviceProperties(device, deviceId, readFormFactor: flow == EDataFlow.Render);
                return new AudioDeviceSnapshot(
                    deviceId, name, string.Equals(deviceId, defaultDeviceId, StringComparison.OrdinalIgnoreCase),
                    string.Equals(deviceId, callsDeviceId, StringComparison.OrdinalIgnoreCase))
                {
                    IsHeadphones = isHeadphones,
                    EnhancementsEnabled = TryReadEnhancements(policy, deviceId),
                    ListenToThisDeviceEnabled = flow == EDataFlow.Capture ? TryReadListening(policy, deviceId) : null,
                };
            }
            catch (Exception ex)
            {
                ExtensionErrors.Trace("Read audio endpoint details", ex);
                return null;
            }
        }
    }

    private sealed partial record AudioDeviceInfo(string Id, string Name, IMMDevice Device) : IDisposable
    {
        public void Dispose()
        {
            Release(this.Device);
        }
    }

    private enum EndpointFormFactor : uint
    {
        Headphones = 3,
        Headset = 5,
    }

    internal enum ClsCtx
    {
        InprocServer = 0x1,
        InprocHandler = 0x2,
        LocalServer = 0x4,
        RemoteServer = 0x10,
        All = InprocServer | InprocHandler | LocalServer | RemoteServer,
    }

    internal enum DeviceState
    {
        Active = 0x1,
    }

    internal enum EDataFlow
    {
        Render,
        Capture,
        All,
    }

    internal enum ERole
    {
        Console,
        Multimedia,
        Communications,
    }

    internal enum StorageMode
    {
        Read = 0,
    }

    [GeneratedComInterface(Options = ComInterfaceOptions.ComObjectWrapper, StringMarshalling = StringMarshalling.Utf16)]
    [Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99")]
    internal partial interface IPropertyStore
    {
        void GetCount(out uint propertyCount);

        void GetAt(uint propertyIndex, out PropertyKey key);

        void GetValue(ref PropertyKey key, out PropVariant value);

        void SetValue(ref PropertyKey key, ref PropVariant value);

        void Commit();
    }

    [GeneratedComInterface(Options = ComInterfaceOptions.ComObjectWrapper, StringMarshalling = StringMarshalling.Utf16)]
    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    internal partial interface IAudioEndpointVolume
    {
        void RegisterControlChangeNotify(IAudioEndpointVolumeCallback notify);

        void UnregisterControlChangeNotify(IAudioEndpointVolumeCallback notify);

        void GetChannelCount(out uint channelCount);

        void SetMasterVolumeLevel(float levelDb, IntPtr eventContext);

        void SetMasterVolumeLevelScalar(float level, IntPtr eventContext);

        void GetMasterVolumeLevel(out float levelDb);

        void GetMasterVolumeLevelScalar(out float level);

        void SetChannelVolumeLevel(uint channelNumber, float levelDb, IntPtr eventContext);

        void SetChannelVolumeLevelScalar(uint channelNumber, float level, IntPtr eventContext);

        void GetChannelVolumeLevel(uint channelNumber, out float levelDb);

        void GetChannelVolumeLevelScalar(uint channelNumber, out float level);

        void SetMute([MarshalAs(UnmanagedType.Bool)] bool isMuted, IntPtr eventContext);

        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool isMuted);

        void GetVolumeStepInfo(out uint step, out uint stepCount);

        void VolumeStepUp(IntPtr eventContext);

        void VolumeStepDown(IntPtr eventContext);

        void QueryHardwareSupport(out uint hardwareSupportMask);

        void GetVolumeRange(out float volumeMinDb, out float volumeMaxDb, out float volumeIncrementDb);
    }

    [GeneratedComInterface(Options = ComInterfaceOptions.ComObjectWrapper, StringMarshalling = StringMarshalling.Utf16)]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    internal partial interface IMMDevice
    {
        void Activate(ref Guid iid, ClsCtx clsCtx, IntPtr activationParams, out nint endpoint);

        void OpenPropertyStore(
            StorageMode storageMode,
            [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IPropertyStore>))] out IPropertyStore properties);

        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string deviceId);

        void GetState(out DeviceState state);
    }

    [GeneratedComInterface(Options = ComInterfaceOptions.ComObjectWrapper, StringMarshalling = StringMarshalling.Utf16)]
    [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
    internal partial interface IMMDeviceCollection
    {
        void GetCount(out uint deviceCount);

        void Item(uint deviceNumber, [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IMMDevice>))] out IMMDevice device);
    }

    [GeneratedComInterface(Options = ComInterfaceOptions.ComObjectWrapper, StringMarshalling = StringMarshalling.Utf16)]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    internal partial interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(
            EDataFlow dataFlow,
            DeviceState stateMask,
            [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IMMDeviceCollection>))] out IMMDeviceCollection devices);

        void GetDefaultAudioEndpoint(
            EDataFlow dataFlow,
            ERole role,
            [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IMMDevice>))] out IMMDevice endpoint);

        void GetDevice(
            [MarshalAs(UnmanagedType.LPWStr)] string deviceId,
            [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IMMDevice>))] out IMMDevice device);

        void RegisterEndpointNotificationCallback(IAudioEndpointNotificationClient client);

        void UnregisterEndpointNotificationCallback(IAudioEndpointNotificationClient client);
    }

    [GeneratedComInterface(Options = ComInterfaceOptions.ComObjectWrapper, StringMarshalling = StringMarshalling.Utf16)]
    [Guid("F8679F50-850A-41CF-9C72-430F290290C8")]
    internal partial interface IPolicyConfig
    {
        void GetMixFormat();

        void GetDeviceFormat();

        void ResetDeviceFormat();

        void SetDeviceFormat();

        void GetProcessingPeriod();

        void SetProcessingPeriod();

        void GetShareMode();

        void SetShareMode();

        void GetPropertyValue(
            [MarshalAs(UnmanagedType.LPWStr)] string deviceId,
            int effectsStore,
            in PropertyKey key,
            out PropVariant value);

        void SetPropertyValue(
            [MarshalAs(UnmanagedType.LPWStr)] string deviceId,
            int effectsStore,
            in PropertyKey key,
            in PropVariant value);

        void SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, ERole role);

        void SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string deviceId, [MarshalAs(UnmanagedType.Bool)] bool isVisible);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct PropertyKey(Guid formatId, uint propertyId)
    {
        public Guid FormatId { get; } = formatId;

        public uint PropertyId { get; } = propertyId;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    internal struct PropVariant
    {
        private const ushort Empty = 0;
        private const ushort Boolean = 11;
        private const ushort UInt32 = 19;
        private const ushort WideString = 31;
        private const ushort GuidType = 72;
        private const ushort WideStringVector = 0x1000 | WideString;
        private const ushort GuidVector = 0x1000 | GuidType;

        [FieldOffset(0)]
        private ushort _variantType;

        [FieldOffset(8)]
        private IntPtr _stringPointer;

        [FieldOffset(8)]
        private uint _unsignedValue;

        [FieldOffset(8)]
        private short _booleanValue;

        internal bool IsEmpty => this._variantType == Empty;

        internal static PropVariant FromUInt32(uint value)
        {
            return new PropVariant { _variantType = UInt32, _unsignedValue = value };
        }

        internal uint? GetUInt32()
        {
            return this._variantType == UInt32 ? this._unsignedValue : null;
        }

        internal static PropVariant FromBoolean(bool value)
        {
            return new PropVariant { _variantType = Boolean, _booleanValue = value ? (short)-1 : (short)0 };
        }

        internal bool? GetBoolean()
        {
            return this._variantType == Boolean ? this._booleanValue != 0 : null;
        }

        internal bool HasEffectClsid()
        {
            return this._variantType switch
            {
                WideString => Guid.TryParse(this.GetString(), out var id) && id != Guid.Empty,
                GuidType => this._stringPointer != 0 && Marshal.PtrToStructure<Guid>(this._stringPointer) != Guid.Empty,
                WideStringVector or GuidVector => this._unsignedValue > 0,
                _ => false,
            };
        }

        public void Dispose()
        {
            _ = PropVariantClear(ref this);
        }

        public string? GetString()
        {
            return this._variantType == WideString ? Marshal.PtrToStringUni(this._stringPointer) : null;
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PropVariant variant);
    }
}
