// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Runtime.InteropServices;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class EnergySaverMonitor : IDisposable
{
    public event Action? Changed;

    private const ulong EnergySaverStateName = 0x41840B3EA3BDF075;
    private const ulong EnergySaverOverrideName = 0x41C6013DA3BC3075;
    private const ulong EnergySaverActiveMask = 0x003FC000;
    private static readonly Lock OverrideGate = new();
    private static readonly Guid EnergySaverStatus = new("550e8400-e29b-41d4-a716-446655440000");
    private static readonly Guid BatterySaverStatus = new("e00958c0-c213-4ace-ac77-fecced2eeea5");
    private readonly SettingCallback _callback;
    private readonly Guid _setting = SupportsAcPower ? EnergySaverStatus : BatterySaverStatus;
    private nint _registration;
    private int _status = -1;

    public static bool SupportsAcPower => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100);

    public static string FeatureName => SupportsAcPower ? "Energy saver" : "Battery saver";

    public EnergySaverMonitor()
    {
        this._callback = this.OnSettingChanged;
        var recipient = new SubscriptionParameters(Marshal.GetFunctionPointerForDelegate(this._callback), 0);
        const uint deviceNotifyCallback = 2;
        try
        {
            var error = PowerSettingRegisterNotification(in this._setting, deviceNotifyCallback, in recipient, out var registration);
            if (error == 0)
            {
                this._registration = registration;
            }
            else
            {
                ExtensionErrors.Log("Register energy saver notifications", new System.ComponentModel.Win32Exception((int)error));
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            ExtensionErrors.Log("Register energy saver notifications", ex);
        }
    }

    public void Dispose()
    {
        this.Unregister();
        GC.SuppressFinalize(this);
    }

    public (bool? IsOn, bool CanToggle) GetState(NativeMethods.SystemPowerStatus? powerStatus)
    {
        if (SupportsAcPower)
        {
            var state = ReadEnergySaver();
            return (state ?? DecodeStatus(true, Volatile.Read(ref this._status), null), state.HasValue);
        }

        var legacy = ReadBatterySaver(powerStatus);
        return (legacy ?? DecodeStatus(false, Volatile.Read(ref this._status), null),
            legacy.HasValue && powerStatus is { ACLineStatus: 0 });
    }

    public static string SetEnabled(bool enabled)
    {
        lock (OverrideGate)
        {
            var direction = enabled ? "on" : "off";
            try
            {
                var modern = SupportsAcPower;
                bool? current;
                if (modern)
                {
                    current = ReadEnergySaver();
                }
                else
                {
                    var hasStatus = NativeMethods.GetSystemPowerStatus(out var powerStatus);
                    current = ReadBatterySaver(hasStatus ? powerStatus : null);
                    if (current.HasValue && powerStatus.ACLineStatus != 0)
                    {
                        return "Battery saver requires running on battery power.";
                    }
                }

                if (!current.HasValue)
                {
                    return $"Windows could not read the current {FeatureName} state.";
                }

                if (current == enabled)
                {
                    return $"{FeatureName} is already {direction}.";
                }

                uint request = enabled ? 1u : 2u;
                var status = RtlPublishWnfStateData(EnergySaverOverrideName, 0, in request, sizeof(uint), 0);
                if (status < 0)
                {
                    Marshal.ThrowExceptionForHR(status | 0x10000000);
                }

                var timer = Stopwatch.StartNew();
                do
                {
                    current = modern
                        ? ReadEnergySaver()
                        : ReadBatterySaver(NativeMethods.GetSystemPowerStatus(out var powerStatus) ? powerStatus : null);
                    if (current == enabled)
                    {
                        return $"{FeatureName} turned {direction}.";
                    }

                    Thread.Sleep(100);
                } while (timer.Elapsed < TimeSpan.FromSeconds(2));
            }
            catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
            {
                ExtensionErrors.Log($"Turn {FeatureName} {direction}", ex);
                return $"Windows could not turn {FeatureName} {direction}.";
            }

            return $"Windows did not turn {FeatureName} {direction}.";
        }
    }

    private static bool? ReadEnergySaver()
    {
        try
        {
            var size = (uint)sizeof(ulong);
            var status = NtQueryWnfStateData(EnergySaverStateName, 0, 0, out _, out var data, ref size);
            return status >= 0 && size == sizeof(ulong) ? (data & EnergySaverActiveMask) != 0 : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    private static bool? ReadBatterySaver(NativeMethods.SystemPowerStatus? powerStatus)
    {
        return powerStatus is { BatteryFlag: < 128, SystemStatusFlag: <= 1 } status ? status.SystemStatusFlag == 1 : null;
    }

    internal static bool? DecodeStatus(bool modern, int status, bool? legacyStatus)
    {
        return status switch
        {
            0 => false,
            1 => true,
            2 when modern => true,
            _ => modern ? null : legacyStatus,
        };
    }

    private unsafe uint OnSettingChanged(nint context, uint type, nint setting)
    {
        const uint powerSettingChange = 0x8013;
        var change = (PowerSettingChange*)setting;
        if (type == powerSettingChange && change != null && change->Setting == this._setting && change->DataLength == sizeof(int))
        {
            var value = change->Value;
            if (Interlocked.Exchange(ref this._status, value) != value && this.Changed is { } changed)
            {
                _ = Task.Run(() => ExtensionErrors.RunCallback("Notify energy saver change", changed));
            }
        }

        return 0;
    }

    ~EnergySaverMonitor() => this.Unregister();

    private void Unregister()
    {
        var registration = Interlocked.Exchange(ref this._registration, 0);
        if (registration != 0)
        {
            _ = PowerSettingUnregisterNotification(registration);
            GC.KeepAlive(this._callback);
        }
    }

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerSettingRegisterNotification(
        in Guid setting,
        uint flags,
        in SubscriptionParameters recipient,
        out nint registration);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerSettingUnregisterNotification(nint registration);

    [LibraryImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int NtQueryWnfStateData(
        in ulong stateName,
        nint typeId,
        nint scope,
        out uint changeStamp,
        out ulong data,
        ref uint size);

    [LibraryImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int RtlPublishWnfStateData(ulong stateName, nint typeId, in uint data, uint size, nint scope);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint SettingCallback(nint context, uint type, nint setting);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct SubscriptionParameters(nint Callback, nint Context);

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerSettingChange
    {
        public Guid Setting;
        public uint DataLength;
        public int Value;
    }
}
