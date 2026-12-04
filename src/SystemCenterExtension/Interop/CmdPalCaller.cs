// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Rpc;

namespace JPSoftworks.SystemCenterExtension;

internal static partial class CmdPalCaller
{
    private const uint QueryLimitedInformation = 0x1000;

    internal static unsafe string? SettingsPath()
    {
        var call = new RPC_CALL_ATTRIBUTES_V2_W { Version = 2, Flags = PInvoke.RPC_QUERY_CLIENT_PID, };
        if (RpcServerInqCallAttributesW(0, &call) != 0 || call.ClientPID.IsNull)
        {
            return null;
        }

        using var process = OpenProcess(QueryLimitedInformation, 0, (uint)(nuint)call.ClientPID.Value);
        if (process.IsInvalid)
        {
            return null;
        }

        Span<char> family = stackalloc char[65];
        uint length = (uint)family.Length;
        var result = PInvoke.GetPackageFamilyName(process, ref length, family);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return result switch
        {
            0 => Path.Combine(local, "Packages", new string(family[..((int)length - 1)]), "LocalState", "settings.json"),
            WIN32_ERROR.APPMODEL_ERROR_NO_PACKAGE => Path.Combine(local, "Microsoft.CmdPal", "settings.json"),
            _ => null,
        };
    }

    [LibraryImport("rpcrt4.dll")]
    private static unsafe partial int RpcServerInqCallAttributesW(nint binding, void* call);

    [LibraryImport("kernel32.dll")]
    private static partial SafeProcessHandle OpenProcess(uint access, int inherit, uint processId);
}
