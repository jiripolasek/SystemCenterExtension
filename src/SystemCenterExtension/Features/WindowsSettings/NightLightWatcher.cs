// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Security;
using Microsoft.Win32;

namespace JPSoftworks.SystemCenterExtension;

internal static class NightLightWatcher
{
    private const string CloudStoreKey = @"Software\Microsoft\Windows\CurrentVersion\CloudStore";
    private const string CurrentAccountKey = CloudStoreKey + @"\Store\DefaultAccount\Current";
    private const string StateName = "windows.data.bluelightreduction.bluelightreductionstate";
    private const string StateParentKey = CurrentAccountKey + @"\default$" + StateName;
    private const string StateKey = StateParentKey + @"\" + StateName;

    internal static RegistryChangeWatcher Create(Action refresh)
    {
        return new(
            Registry.CurrentUser, [StateParentKey, CurrentAccountKey, CloudStoreKey, @"Software\Microsoft\Windows\CurrentVersion"], true,
            refresh);
    }

    internal static bool? ReadState()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(StateKey);
            return DecodeState(key?.GetValue("Data") as byte[]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return null;
        }
    }

    private static bool? DecodeState(byte[]? data)
    {
        return data is { Length: >= 25 }
            ? (data[23], data[24]) switch
            {
                (0x10, 0x00) => true,
                (0xD0, 0x0A) => false,
                _ => null,
            }
            : null;
    }
}
