// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace JPSoftworks.SystemCenterExtension;

internal static unsafe partial class ShellAutomation
{
    private const int DesktopWindowClass = 8;
    private const int NeedDispatch = 1;
    private const uint NoIcons = 0x1000;
    private const int FindWindowSwSlot = 15;
    private const int QueryActiveShellViewSlot = 15;
    private const int SetCurrentFolderFlagsSlot = 24;
    private const int GetCurrentFolderFlagsSlot = 25;

    private static readonly Guid ShellWindowsClass = new("9ba05972-f6a8-11cf-a442-00a0c90a8f39");
    private static readonly Guid ShellWindowsIid = new("85cb6900-4d95-11cf-960c-0080c7f4ee85");
    private static readonly Guid TopLevelBrowserService = new("4c96be40-915c-11cf-99d3-00aa004ae837");
    private static readonly Guid ShellBrowserIid = new("000214e2-0000-0000-c000-000000000046");
    private static readonly Guid FolderView2Iid = new("1af3a467-214f-4298-908e-06b03e0b39f9");

    [LibraryImport("shlwapi.dll")]
    private static partial int IUnknown_QueryService(nint unknown, in Guid service, in Guid iid, out nint result);

    public static bool? GetDesktopIconsVisible()
    {
        return AccessDesktopIcons(null);
    }

    public static bool SetDesktopIconsVisible(bool visible)
    {
        return AccessDesktopIcons(visible) == visible;
    }

    private static bool? AccessDesktopIcons(bool? requested)
    {
        if (GetShellWindow() == 0)
        {
            return null;
        }

        var initialized = CoInitializeEx(0, CoinitApartmentThreaded);
        if (initialized < 0 && initialized != RpcEChangedMode)
        {
            return null;
        }

        nint windows = 0, dispatch = 0, browser = 0, shellView = 0, folderView = 0;
        try
        {
            if (CoCreateInstance(in ShellWindowsClass, 0, ClsctxLocalServer, in ShellWindowsIid, out windows) < 0 || windows == 0)
            {
                return null;
            }

            var location = ComVariant.Create(0); // CSIDL_DESKTOP as VT_I4.
            var root = default(ComVariant);
            int hwnd;
            var findWindow
                = (delegate* unmanaged[Stdcall]<nint, ComVariant*, ComVariant*, int, int*, int, nint*, int>)(*(nint**)windows)[
                    FindWindowSwSlot];
            if (findWindow(windows, &location, &root, DesktopWindowClass, &hwnd, NeedDispatch, &dispatch) != 0
                || dispatch == 0
                || IUnknown_QueryService(dispatch, in TopLevelBrowserService, in ShellBrowserIid, out browser) < 0
                || browser == 0)
            {
                return null;
            }

            var queryActiveView = (delegate* unmanaged[Stdcall]<nint, nint*, int>)(*(nint**)browser)[QueryActiveShellViewSlot];
            if (queryActiveView(browser, &shellView) < 0 || shellView == 0)
            {
                return null;
            }

            var iid = FolderView2Iid;
            if ((*(DispatchVTable**)shellView)->QueryInterface(shellView, &iid, &folderView) < 0 || folderView == 0)
            {
                return null;
            }

            var methods = *(nint**)folderView;
            var getFlags = (delegate* unmanaged[Stdcall]<nint, uint*, int>)methods[GetCurrentFolderFlagsSlot];
            uint flags;
            if (getFlags(folderView, &flags) < 0)
            {
                return null;
            }

            var visible = (flags & NoIcons) == 0;
            if (requested is not bool desired || visible == desired)
            {
                return visible;
            }

            var setFlags = (delegate* unmanaged[Stdcall]<nint, uint, uint, int>)methods[SetCurrentFolderFlagsSlot];
            return setFlags(folderView, NoIcons, desired ? 0u : NoIcons) >= 0 && getFlags(folderView, &flags) >= 0
                ? (flags & NoIcons) == 0
                : null;
        }
        finally
        {
            Release(folderView);
            Release(shellView);
            Release(browser);
            Release(dispatch);
            Release(windows);
            if (initialized >= 0)
            {
                CoUninitialize();
            }
        }
    }
}
