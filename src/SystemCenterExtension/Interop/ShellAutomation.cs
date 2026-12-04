// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Runtime.InteropServices;

namespace JPSoftworks.SystemCenterExtension;

internal static unsafe partial class ShellAutomation
{
    private const uint ClsctxInprocServer = 0x1;
    private const uint ClsctxLocalServer = 0x4;
    private const uint ClsctxShellAutomation = ClsctxInprocServer | ClsctxLocalServer;
    private const uint CoinitApartmentThreaded = 0x2;
    private const ushort DispatchMethod = 0x1;
    private const int RpcEChangedMode = unchecked((int)0x80010106);
    private static readonly Guid IDispatchIid = new("00020400-0000-0000-C000-000000000046");
    private static readonly Guid ShellObjectClsid = new("13709620-C279-11CE-A49E-444553540000");

    public static bool ToggleDesktop()
    {
        // Shell automation exposes ToggleDesktop through an IDispatch-based interface.
        // We invoke it manually so the desktop toggle stays compatible with trimming/AOT.
        if (GetShellWindow() == IntPtr.Zero)
        {
            return false;
        }

        var initializationResult = CoInitializeEx(IntPtr.Zero, CoinitApartmentThreaded);
        var shouldUninitialize = initializationResult >= 0;

        if (initializationResult < 0 && initializationResult != RpcEChangedMode)
        {
            return false;
        }

        nint dispatch = 0;

        try
        {
            var createResult = CoCreateInstance(in ShellObjectClsid, IntPtr.Zero, ClsctxShellAutomation, in IDispatchIid, out dispatch);
            if (createResult < 0 || dispatch == 0)
            {
                return false;
            }

            return InvokeToggleDesktop(dispatch);
        }
        finally
        {
            Release(dispatch);

            if (shouldUninitialize)
            {
                CoUninitialize();
            }
        }
    }

    private static bool InvokeToggleDesktop(nint dispatch)
    {
        var vtable = *(DispatchVTable**)dispatch;
        if (vtable is null)
        {
            return false;
        }

        Span<char> methodName = stackalloc char[] { 'T', 'o', 'g', 'g', 'l', 'e', 'D', 'e', 's', 'k', 't', 'o', 'p', '\0', };

        var dispIds = stackalloc int[1];
        var names = stackalloc char*[1];

        fixed (char* methodNamePtr = methodName)
        fixed (Guid* nullIid = &Guid.Empty)
        {
            names[0] = methodNamePtr;

            var getIdsResult = vtable->GetIdsOfNames(dispatch, nullIid, names, 1, 0, dispIds);
            if (getIdsResult < 0)
            {
                return false;
            }

            var dispatchParameters = new DispatchParameters();
            var invokeResult = vtable->Invoke(dispatch, dispIds[0], nullIid, 0, DispatchMethod, &dispatchParameters, null, null, null);
            return invokeResult >= 0;
        }
    }

    private static void Release(nint instance)
    {
        if (instance != 0)
        {
            var vtable = *(DispatchVTable**)instance;
            _ = vtable->Release(instance);
        }
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid clsid, nint outer, uint clsContext, in Guid iid, out nint instance);

    [LibraryImport("ole32.dll")]
    private static partial int CoInitializeEx(nint reserved, uint coInit);

    [LibraryImport("ole32.dll")]
    private static partial void CoUninitialize();

    [LibraryImport("user32.dll")]
    internal static partial nint GetShellWindow();

    [StructLayout(LayoutKind.Sequential)]
    private struct DispatchParameters
    {
        public nint Arguments;
        public nint NamedArgumentDispIds;
        public uint ArgumentCount;
        public uint NamedArgumentCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DispatchVTable
    {
        public delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int> QueryInterface;
        public delegate* unmanaged[Stdcall]<nint, uint> AddRef;
        public delegate* unmanaged[Stdcall]<nint, uint> Release;
        public delegate* unmanaged[Stdcall]<nint, uint*, int> GetTypeInfoCount;
        public delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, int> GetTypeInfo;
        public delegate* unmanaged[Stdcall]<nint, Guid*, char**, uint, uint, int*, int> GetIdsOfNames;
        public delegate* unmanaged[Stdcall]<nint, int, Guid*, uint, ushort, DispatchParameters*, void*, void*, uint*, int> Invoke;
    }
}
