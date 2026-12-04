// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Runtime.InteropServices;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;

namespace JPSoftworks.SystemCenterExtension;

internal static unsafe partial class ShellAutomation
{
    private static readonly Lock TouchKeyboardGate = new();
    private static readonly Guid FrameworkInputPaneClsid = new("D5120AA3-46BA-44C5-822D-CA8092C1FC72");
    private static readonly Guid TouchKeyboardHostClsid = new("4CE576FA-83DC-4F88-951C-9D0782B4E376");
    private static readonly Guid TipInvocationIid = new("37C994E7-432B-4834-A2F7-DCE1F13B834B");

    public static bool ShowTouchKeyboard(Func<bool> launchTabTip)
    {
        lock (TouchKeyboardGate)
        {
            var hr = CoInitializeEx(0, CoinitApartmentThreaded);
            if (hr < 0 && hr != RpcEChangedMode)
            {
                return false;
            }

            IFrameworkInputPane* pane = null;
            try
            {
                if (CoCreateInstance(in FrameworkInputPaneClsid, 0, ClsctxInprocServer, in IFrameworkInputPane.IID_Guid, out var instance)
                    < 0
                    || instance == 0)
                {
                    return false;
                }

                pane = (IFrameworkInputPane*)instance;
                var visible = IsInputPaneVisible(pane);
                if (visible is not false)
                {
                    return visible == true;
                }

                if (!TryToggleTouchKeyboard())
                {
                    if (!launchTabTip())
                    {
                        return false;
                    }

                    // Some Windows versions show the keyboard when TabTip starts.
                    if (WaitForInputPane(pane, 750))
                    {
                        return true;
                    }

                    visible = IsInputPaneVisible(pane);
                    if (visible is not false)
                    {
                        return visible == true;
                    }

                    if (!TryToggleTouchKeyboard())
                    {
                        return false;
                    }
                }

                return WaitForInputPane(pane, 1250);
            }
            finally
            {
                if (pane != null)
                {
                    pane->Release();
                }

                if (hr >= 0)
                {
                    CoUninitialize();
                }
            }
        }
    }

    private static bool WaitForInputPane(IFrameworkInputPane* pane, int timeoutMs)
    {
        return SpinWait.SpinUntil(() => IsInputPaneVisible(pane) == true, timeoutMs);
    }

    private static bool? IsInputPaneVisible(IFrameworkInputPane* pane)
    {
        RECT bounds;
        return pane->Location(&bounds).Succeeded ? bounds.right > bounds.left && bounds.bottom > bounds.top : null;
    }

    private static bool TryToggleTouchKeyboard()
    {
        // The shell exposes this action through the undocumented ITipInvocation interface.
        const uint clsctxInprocHandler = 0x2;
        if (CoCreateInstance(in TouchKeyboardHostClsid, 0, clsctxInprocHandler | ClsctxLocalServer, in TipInvocationIid, out var instance)
            < 0
            || instance == 0)
        {
            return false;
        }

        try
        {
            var toggle = (delegate* unmanaged[Stdcall]<nint, nint, int>)(*(nint**)instance)[3];
            return toggle(instance, GetDesktopWindow()) >= 0;
        }
        finally
        {
            Release(instance);
        }
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetDesktopWindow();
}
