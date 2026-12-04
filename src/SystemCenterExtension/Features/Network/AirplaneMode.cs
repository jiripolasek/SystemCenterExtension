// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Windows.Win32;
using Windows.Win32.System.Com;

namespace JPSoftworks.SystemCenterExtension;

internal static partial class AirplaneMode
{
    private static readonly Guid RadioManagerClass = new("581333F6-28DB-41BE-BC7A-FF201F12F3F6");

    internal static bool? ReadState()
    {
        using var manager = RadioManager.Open();
        return FromRadioState(manager.Read());
    }

    internal static string Toggle(Func<string> settingsFallback)
    {
        using var manager = RadioManager.Open();
        return ToggleAndVerify(manager.Read, manager.Set, settingsFallback);
    }

    private static string ToggleAndVerify(Func<int?> readRadioState, Func<int, int> setRadioState, Func<string> settingsFallback)
    {
        if (FromRadioState(readRadioState()) is not bool current)
        {
            return settingsFallback();
        }

        var target = !current;
        var result = setRadioState(target ? 0 : 1);
        var timer = Stopwatch.StartNew();
        while (true)
        {
            if (FromRadioState(readRadioState()) == target)
            {
                return target ? "Airplane mode is on." : "Airplane mode is off.";
            }

            if (timer.Elapsed >= TimeSpan.FromSeconds(3))
            {
                break;
            }

            Thread.Sleep(150);
        }

        // A failed call can still have reached the service. Only read back after a write.
        return result < 0
            ? $"Windows could not confirm the change to airplane mode (0x{result:X8})."
            : "Windows did not confirm the change to airplane mode.";
    }

    private static bool? FromRadioState(int? state)
    {
        return state switch { 0 => true, 1 => false, _ => null };
    }

    private readonly struct RadioManager(IRadioManager? instance) : IDisposable
    {
        internal static unsafe RadioManager Open()
        {
            if (PInvoke.CoCreateInstance(RadioManagerClass, null, CLSCTX.CLSCTX_LOCAL_SERVER, typeof(IRadioManager).GUID, out var pointer)
                    .Failed
                || pointer == null)
            {
                return default;
            }

            try
            {
                return new(UniqueComInterfaceMarshaller<IRadioManager>.ConvertToManaged(pointer));
            }
            catch (COMException)
            {
                return default;
            }
            finally
            {
                Marshal.Release((nint)pointer);
            }
        }

        internal int? Read()
        {
            return instance is not null && instance.GetSystemRadioState(out var state, out _, out _) == 0 ? state : null;
        }

        internal int Set(int radioEnabled)
        {
            return instance!.SetSystemRadioState(radioEnabled);
        }

        public void Dispose()
        {
            ((object?)instance as ComObject)?.FinalRelease();
        }
    }

    // RmSvc's private IUnknown interface. Method order is part of the ABI.
    [GeneratedComInterface(Options = ComInterfaceOptions.ComObjectWrapper)]
    [Guid("DB3AFBFB-08E6-46C6-AA70-BF9A34C30AB7")]
    internal partial interface IRadioManager
    {
        [PreserveSig] int IsRMSupported(out uint supported);

        [PreserveSig] int GetUIRadioInstances(out nint instances);

        [PreserveSig] int GetSystemRadioState(out int radioEnabled, out int unused, out uint changeReason);

        [PreserveSig] int SetSystemRadioState(int radioEnabled);
    }
}
