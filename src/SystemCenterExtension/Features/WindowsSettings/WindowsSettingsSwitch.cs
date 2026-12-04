// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.System.Variant;
using Windows.Win32.UI.Accessibility;

namespace JPSoftworks.SystemCenterExtension;

internal sealed record SettingsSwitch(string Label, string Uri, string ControlId, string? TurnOnButtonId = null)
{
    internal static readonly SettingsSwitch AirplaneMode = new(
        "Airplane mode", "ms-settings:network-airplanemode", "SystemSettings_Radio_IsAirplaneModeEnabled_SettingsApp_ToggleSwitch");

    internal static readonly SettingsSwitch CameraAccess = new(
        "Camera access", "ms-settings:privacy-webcam", "SystemSettings_CapabilityAccess_Camera_SystemGlobal_ToggleSwitch");

    internal static readonly SettingsSwitch NightLight = new(
        "Night light", "ms-settings:nightlight", "SystemSettings_Display_BlueLight_ManualToggleOff_Button",
        "SystemSettings_Display_BlueLight_ManualToggleOn_Button");
}

internal static unsafe class WindowsSettingsSwitch
{
    private static readonly Guid AutomationClass = new("FF48DBA4-60EF-4201-AA87-54103EEF594E");

    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows), "ImmersiveControlPanel", "SystemSettings.exe");

    private static readonly string FramePath = Path.Combine(Environment.SystemDirectory, "ApplicationFrameHost.exe");

    internal static bool InvokeButtonInGroup(string groupId)
    {
        PInvoke.CoCreateInstance(AutomationClass, null, CLSCTX.CLSCTX_INPROC_SERVER, IUIAutomation.IID_Guid, out var instance)
            .ThrowOnFailure();
        var automation = (IUIAutomation*)instance;
        try
        {
            var value = new VARIANT();
            value.Anonymous.Anonymous.vt = VARENUM.VT_I4;
            value.Anonymous.Anonymous.Anonymous.lVal = (int)UIA_CONTROLTYPE_ID.UIA_ButtonControlTypeId;
            var condition = automation->CreatePropertyCondition(UIA_PROPERTY_ID.UIA_ControlTypePropertyId, value);
            try
            {
                return SpinWait.SpinUntil(() => TryInvokeGroupButton(automation, condition, groupId), 2500);
            }
            finally
            {
                condition->Release();
            }
        }
        finally
        {
            automation->Release();
        }
    }

    private static bool TryInvokeGroupButton(IUIAutomation* automation, IUIAutomationCondition* condition, string groupId)
    {
        var window = NativeMethods.GetForegroundWindow();
        if (window == 0 || !IsSettingsWindow(window))
        {
            return false;
        }

        IUIAutomationElement* root = null;
        IUIAutomationElement* group = null;
        IUIAutomationElement* button = null;
        try
        {
            root = automation->ElementFromHandle(new HWND(window));
            group = root == null ? null : FindControl(automation, root, groupId);
            button = group == null ? null : group->FindFirst(TreeScope.TreeScope_Descendants, condition);
            return button != null && window == NativeMethods.GetForegroundWindow() && InvokeButton(button);
        }
        catch (COMException)
        {
            return false;
        }
        finally
        {
            if (button != null)
            {
                button->Release();
            }

            if (group != null)
            {
                group->Release();
            }

            if (root != null)
            {
                root->Release();
            }
        }
    }

    internal static string Toggle(SettingsSwitch setting, bool? target = null)
    {
        PInvoke.CoCreateInstance(AutomationClass, null, CLSCTX.CLSCTX_INPROC_SERVER, IUIAutomation.IID_Guid, out var instance)
            .ThrowOnFailure();
        var automation = (IUIAutomation*)instance;
        bool? expected = null;
        try
        {
            var timer = Stopwatch.StartNew();
            while (timer.Elapsed < TimeSpan.FromSeconds(6))
            {
                var window = NativeMethods.GetForegroundWindow();
                if (window != 0 && IsSettingsWindow(window))
                {
                    IUIAutomationElement* control = null;
                    bool? state = null;
                    try
                    {
                        try
                        {
                            state = FindSwitch(automation, window, setting, out control);
                        }
                        catch (COMException)
                        {
                        } // Settings can replace the page while it loads.

                        if (state.HasValue && control != null && window == NativeMethods.GetForegroundWindow())
                        {
                            if ((expected ?? target) == state)
                            {
                                return $"{setting.Label} is {(state.Value ? "on" : "off")}.";
                            }

                            if (expected is null)
                            {
                                expected = target ?? !state.Value;
                                Activate(control, setting);
                                timer.Restart();
                            }
                        }
                    }
                    finally
                    {
                        if (control != null)
                        {
                            control->Release();
                        }
                    }
                }

                Thread.Sleep(150);
            }

            return expected.HasValue
                ? $"Windows did not confirm the change to {setting.Label}."
                : $"The {setting.Label} control is unavailable in Windows Settings.";
        }
        finally
        {
            automation->Release();
        }
    }

    private static bool IsSettingsWindow(nint window)
    {
        uint pid;
        if (NativeMethods.GetWindowThreadProcessId(window, (nint)(&pid)) == 0)
        {
            return false;
        }

        var path = ProcessImage.GetPath(pid);
        return string.Equals(path, SettingsPath, StringComparison.OrdinalIgnoreCase)
               || string.Equals(path, FramePath, StringComparison.OrdinalIgnoreCase);
    }

    private static bool? FindSwitch(IUIAutomation* automation, nint window, SettingsSwitch setting, out IUIAutomationElement* control)
    {
        control = null;
        var root = automation->ElementFromHandle(new HWND(window));
        if (root == null)
        {
            return null;
        }

        try
        {
            control = FindControl(automation, root, setting.ControlId);
            if (setting.TurnOnButtonId is { } turnOnButtonId)
            {
                if (control != null)
                {
                    return true;
                }

                control = FindControl(automation, root, turnOnButtonId);
                return control != null ? false : null;
            }

            if (control == null)
            {
                return null;
            }

            var pattern = GetTogglePattern(control);
            if (pattern == null)
            {
                return null;
            }

            try
            {
                return pattern->CurrentToggleState switch
                {
                    ToggleState.ToggleState_On => true,
                    ToggleState.ToggleState_Off => false,
                    _ => null,
                };
            }
            finally
            {
                pattern->Release();
            }
        }
        finally
        {
            root->Release();
        }
    }

    private static IUIAutomationElement* FindControl(IUIAutomation* automation, IUIAutomationElement* root, string id)
    {
        var text = Marshal.StringToBSTR(id);
        try
        {
            var value = new VARIANT();
            value.Anonymous.Anonymous.vt = VARENUM.VT_BSTR;
            value.Anonymous.Anonymous.Anonymous.bstrVal = new BSTR((char*)text);
            var condition = automation->CreatePropertyCondition(UIA_PROPERTY_ID.UIA_AutomationIdPropertyId, value);
            try
            {
                var control = root->FindFirst(TreeScope.TreeScope_Descendants, condition);
                if (control == null)
                {
                    return null;
                }

                try
                {
                    if (control->CurrentIsEnabled
                        && !control->CurrentIsOffscreen
                        && string.Equals(
                            ProcessImage.GetPath((uint)control->CurrentProcessId), SettingsPath, StringComparison.OrdinalIgnoreCase))
                    {
                        var result = control;
                        control = null;
                        return result;
                    }

                    return null;
                }
                finally
                {
                    if (control != null)
                    {
                        control->Release();
                    }
                }
            }
            finally
            {
                condition->Release();
            }
        }
        finally
        {
            Marshal.FreeBSTR(text);
        }
    }

    private static IUIAutomationTogglePattern* GetTogglePattern(IUIAutomationElement* control)
    {
        var iid = IUIAutomationTogglePattern.IID_Guid;
        return (IUIAutomationTogglePattern*)control->GetCurrentPatternAs(UIA_PATTERN_ID.UIA_TogglePatternId, &iid);
    }

    private static void Activate(IUIAutomationElement* control, SettingsSwitch setting)
    {
        if (setting.TurnOnButtonId is null)
        {
            var toggle = GetTogglePattern(control);
            if (toggle == null)
            {
                throw new InvalidOperationException($"{setting.Label} toggle unavailable.");
            }

            try
            {
                toggle->Toggle();
            }
            finally
            {
                toggle->Release();
            }

            return;
        }

        if (!InvokeButton(control))
        {
            throw new InvalidOperationException($"{setting.Label} button unavailable.");
        }
    }

    private static bool InvokeButton(IUIAutomationElement* control)
    {
        var iid = IUIAutomationInvokePattern.IID_Guid;
        var button = (IUIAutomationInvokePattern*)control->GetCurrentPatternAs(UIA_PATTERN_ID.UIA_InvokePatternId, &iid);
        if (button == null)
        {
            return false;
        }

        try
        {
            button->Invoke();
            return true;
        }
        finally
        {
            button->Release();
        }
    }
}
