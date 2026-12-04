// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using WinRT;

namespace JPSoftworks.SystemCenterExtension;

internal readonly partial struct WindowsBooleanSetting(WindowsBooleanSetting.ISettingItem? item) : IDisposable
{
    internal delegate int GetSettingHandler(nint settingId, out nint setting);

    internal static unsafe WindowsBooleanSetting Open(string id, GetSettingHandler getSetting, string label)
    {
        try
        {
            using var settingId = new WinRtString(id);
            if (getSetting(settingId.Handle, out var pointer) < 0 || pointer == 0)
            {
                return default;
            }

            try
            {
                return new(UniqueComInterfaceMarshaller<ISettingItem>.ConvertToManaged((void*)pointer));
            }
            finally
            {
                Marshal.Release(pointer);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or COMException or InvalidCastException)
        {
            ExtensionErrors.Log($"Open {label} setting", ex);
            return default;
        }
    }

    internal bool? WaitForState(nint name, TimeSpan timeout, bool? expected = null)
    {
        if (item is null)
        {
            return null;
        }

        var timer = Stopwatch.StartNew();
        while (true)
        {
            var state = this.Read(name);
            if (state.HasValue && (!expected.HasValue || state == expected))
            {
                return state;
            }

            if (timer.Elapsed >= timeout)
            {
                return null;
            }

            Thread.Sleep(50);
        }
    }

    internal bool? Read(nint name)
    {
        if (item is null)
        {
            return null;
        }

        try
        {
            if (item.GetIsApplicable(out var applicable) < 0 || applicable == 0 || item.GetValue(name, out var value) < 0 || value == 0)
            {
                return null;
            }

            try
            {
                return MarshalInspectable<object>.FromAbi(value) is bool enabled ? enabled : null;
            }
            finally
            {
                Marshal.Release(value);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    internal int Write(nint name, bool enabled)
    {
        var value = MarshalInspectable<object>.FromManaged(enabled);
        try
        {
            return item!.SetValue(name, value);
        }
        finally
        {
            Marshal.Release(value);
        }
    }

    public void Dispose()
    {
        ((object?)item as ComObject)?.FinalRelease();
    }

    // The private interface includes the three IInspectable methods.
    [GeneratedComInterface(Options = ComInterfaceOptions.ComObjectWrapper)]
    [Guid("40C037CC-D8BF-489E-8697-D66BAA3221BF")]
    internal partial interface ISettingItem
    {
        [PreserveSig] int GetIids(out uint count, out nint iids);

        [PreserveSig] int GetRuntimeClassName(out nint className);

        [PreserveSig] int GetTrustLevel(out int trustLevel);

        [PreserveSig] int GetId(out nint id);

        [PreserveSig] int GetSettingType(out int type);

        [PreserveSig] int GetIsSetByGroupPolicy(out byte managed);

        [PreserveSig] int GetIsEnabled(out byte enabled);

        [PreserveSig] int GetIsApplicable(out byte applicable);

        [PreserveSig] int GetDescription(out nint description);

        [PreserveSig] int GetIsUpdating(out byte updating);

        [PreserveSig] int GetValue(nint name, out nint value);

        [PreserveSig] int SetValue(nint name, nint value);
    }
}
