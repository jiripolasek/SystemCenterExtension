// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Drawing;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.UI.Accessibility;

namespace JPSoftworks.SystemCenterExtension;

internal sealed record TrayButton(
    string Name,
    Point Center,
    bool Overflow,
    bool Chevron,
    nint Window,
    int IconSize,
    string RuntimeId,
    bool OriginalNameUnique = false);

internal sealed record TrayButtons(List<TrayButton> Items, bool OverflowOpen);

internal static unsafe partial class TrayIconActions
{
    private static readonly Guid AutomationClass = new("FF48DBA4-60EF-4201-AA87-54103EEF594E");

    internal static TrayButtons ReadButtons(IReadOnlySet<Point> registeredCenters)
    {
        var buttons = new List<TrayButton>();
        var open = false;
        Visit((window, legacy, overflow, element) =>
        {
            open |= overflow;
            if (Describe(window, legacy, overflow, element, registeredCenters) is { } button)
            {
                buttons.Add(button);
            }

            return false;
        });
        return new(buttons, open);
    }

    internal static bool Open(TrayIconEntry entry, bool contextMenu = false)
    {
        var registered = entry.Identity.Size != 0;
        var centers = new HashSet<Point>();
        if (registered)
        {
            var matches = TrayIconCatalog.Read().Where(candidate => candidate.PlacementId == entry.PlacementId).ToArray();
            var active = Array.Find(matches, candidate => candidate.Key == entry.Key) ?? (matches.Length == 1 ? matches[0] : null);
            if (active is null || !Locate(active.Identity, centers))
            {
                return false;
            }

            entry = active;
        }

        if (InvokeButton(entry, centers, contextMenu, out var found))
        {
            return true;
        }

        if (found)
        {
            return false;
        }

        if (entry.Button is { Overflow: false })
        {
            return false;
        }

        if (!registered)
        {
            foreach (var icon in TrayIconCatalog.Read())
            {
                Locate(icon.Identity, centers);
            }
        }

        if (!ShowOverflow(centers))
        {
            return false;
        }

        for (var attempt = 0; attempt < 15; attempt++)
        {
            Thread.Sleep(60);
            centers.Clear();
            if (registered && !Locate(entry.Identity, centers))
            {
                return false;
            }

            if (InvokeButton(entry, centers, contextMenu, out found))
            {
                return true;
            }

            if (found)
            {
                return false;
            }
        }

        return false;
    }

    internal static bool ShowOverflow(IReadOnlySet<Point> centers)
    {
        if (OverflowWindow() != 0)
        {
            return true;
        }

        return Visit((window, legacy, overflow, element) =>
            Describe(window, legacy, overflow, element, centers) is { Chevron: true } && Invoke(element));
    }

    private static bool Locate(TrayIconIdentity identity, HashSet<Point> centers)
    {
        if (!TrayIconCatalog.TryLocate(identity, out var center))
        {
            return false;
        }

        centers.Add(center);
        return true;
    }

    private static bool InvokeButton(TrayIconEntry entry, HashSet<Point> centers, bool contextMenu, out bool found)
    {
        var matched = false;
        TrayButton? accessibleTarget = null;
        if (entry.Button is { } accessibleButton)
        {
            var candidates = ReadButtons(centers).Items.Where(button => !button.Chevron && button.Overflow == accessibleButton.Overflow);
            accessibleTarget = MatchAccessibleButton(accessibleButton, candidates);
            if (accessibleTarget is null)
            {
                found = candidates.Any(button => button.Name == accessibleButton.Name);
                return false;
            }
        }

        var invoked = Visit((window, legacy, overflow, element) =>
        {
            if (Describe(window, legacy, overflow, element, centers) is not { Chevron: false } button)
            {
                return false;
            }

            var target = accessibleTarget is { } accessible
                ? accessible.Overflow == overflow
                  && (accessible.RuntimeId.Length > 0
                      ? button.Window == accessible.Window && button.RuntimeId == accessible.RuntimeId
                      : accessible.Name == button.Name && accessible.Center == button.Center)
                : centers.Contains(button.Center);
            if (!target
                || entry.Identity.Size != 0 && (!TrayIconCatalog.TryLocate(entry.Identity, out var current) || current != button.Center))
            {
                return false;
            }

            matched = true;
            return contextMenu ? OpenContextMenu(element) : Invoke(element);
        });
        found = matched;
        return invoked;
    }

    internal static TrayButton? MatchAccessibleButton(TrayButton original, IEnumerable<TrayButton> candidates)
    {
        if (original.RuntimeId.Length > 0
            && candidates.FirstOrDefault(button => button.Window == original.Window && button.RuntimeId == original.RuntimeId) is
                { } sameElement)
        {
            return sameElement;
        }

        if (!original.OriginalNameUnique || original.RuntimeId.Length > 0 && !original.Overflow)
        {
            return null;
        }

        // Explorer can recreate the overflow tree. Only a unique name can identify the replacement.
        var byName = candidates.Where(button => button.Name == original.Name).Take(2).ToArray();
        return byName.Length == 1 ? byName[0] : null;
    }

    private static TrayButton? Describe(nint window, bool legacy, bool overflow, IUIAutomationElement* element, IReadOnlySet<Point> centers)
    {
        if (element->CurrentControlType != UIA_CONTROLTYPE_ID.UIA_ButtonControlTypeId)
        {
            return null;
        }

        var box = element->CurrentBoundingRectangle;
        if (box.Width <= 0 || box.Height <= 0)
        {
            return null;
        }

        var center = new Point(box.left + box.Width / 2, box.top + box.Height / 2);
        var id = TakeString(element->CurrentAutomationId);
        var type = TakeString(element->CurrentClassName);
        var kind = ClassifyButton(legacy, overflow, id, type, centers.Contains(center));
        if (kind == ButtonKind.Other)
        {
            return null;
        }

        var name = TakeString(element->CurrentName).Trim();
        var size = Math.Min(Math.Min(box.Width, box.Height), (int)(16 * GetDpiForWindow(window) / 96));
        return name.Length == 0 ? null : new(name, center, overflow, kind == ButtonKind.Chevron, window, size, ReadRuntimeId(element));
    }

    private static string ReadRuntimeId(IUIAutomationElement* element)
    {
        nint array;
        try
        {
            array = (nint)element->GetRuntimeId();
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            return string.Empty;
        }

        if (array == 0)
        {
            return string.Empty;
        }

        try
        {
            if (SafeArrayGetLBound(array, 1, out var first) < 0
                || SafeArrayGetUBound(array, 1, out var last) < 0
                || last < first
                || (long)last - first >= 128
                || SafeArrayAccessData(array, out var data) < 0)
            {
                return string.Empty;
            }

            try
            {
                return string.Join(".", new ReadOnlySpan<int>((void*)data, last - first + 1).ToArray());
            }
            finally
            {
                _ = SafeArrayUnaccessData(array);
            }
        }
        finally
        {
            _ = SafeArrayDestroy(array);
        }
    }

    [LibraryImport("oleaut32.dll")] private static partial int SafeArrayGetLBound(nint array, uint dimension, out int bound);

    [LibraryImport("oleaut32.dll")] private static partial int SafeArrayGetUBound(nint array, uint dimension, out int bound);

    [LibraryImport("oleaut32.dll")] private static partial int SafeArrayAccessData(nint array, out nint data);

    [LibraryImport("oleaut32.dll")] private static partial int SafeArrayUnaccessData(nint array);

    [LibraryImport("oleaut32.dll")] private static partial int SafeArrayDestroy(nint array);

    private static ButtonKind ClassifyButton(bool legacy, bool overflow, string id, string type, bool isRegisteredCenter)
    {
        if (legacy)
        {
            return !overflow && type == "Button" ? ButtonKind.Chevron : ButtonKind.Icon;
        }

        if (id == "NotifyItemIcon")
        {
            return ButtonKind.Icon;
        }

        return !overflow && id == "SystemTrayIcon" && type == "SystemTray.NormalButton" && isRegisteredCenter
            ? ButtonKind.Chevron
            : ButtonKind.Other;
    }

    private static bool OpenContextMenu(IUIAutomationElement* element)
    {
        var iid = IUIAutomationElement3.IID_Guid;
        void* result;
        if (element->QueryInterface(&iid, &result).Failed)
        {
            return false;
        }

        var extended = (IUIAutomationElement3*)result;
        try
        {
            extended->ShowContextMenu();
            return true;
        }
        finally
        {
            extended->Release();
        }
    }

    private static bool Invoke(IUIAutomationElement* element)
    {
        var iid = IUIAutomationInvokePattern.IID_Guid;
        IUIAutomationInvokePattern* pattern = null;
        try
        {
            pattern = (IUIAutomationInvokePattern*)element->GetCurrentPatternAs(UIA_PATTERN_ID.UIA_InvokePatternId, &iid);
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
        }

        if (pattern != null)
        {
            try
            {
                pattern->Invoke();
                return true;
            }
            finally
            {
                pattern->Release();
            }
        }

        iid = IUIAutomationLegacyIAccessiblePattern.IID_Guid;
        var legacy = (IUIAutomationLegacyIAccessiblePattern*)element->GetCurrentPatternAs(
            UIA_PATTERN_ID.UIA_LegacyIAccessiblePatternId, &iid);
        if (legacy == null)
        {
            return false;
        }

        try
        {
            legacy->DoDefaultAction();
            return true;
        }
        finally
        {
            legacy->Release();
        }
    }

    private static bool Visit(VisitButton visit)
    {
        var oldDpi = SetThreadDpiAwarenessContext(-4);
        Exception? firstFailure = null;
        IUIAutomation* automation = null;
        IUIAutomationCondition* condition = null;
        try
        {
            PInvoke.CoCreateInstance(AutomationClass, null, CLSCTX.CLSCTX_INPROC_SERVER, IUIAutomation.IID_Guid, out var instance)
                .ThrowOnFailure();

            automation = (IUIAutomation*)instance;
            var value = new Windows.Win32.System.Variant.VARIANT();
            value.Anonymous.Anonymous.vt = Windows.Win32.System.Variant.VARENUM.VT_I4;
            value.Anonymous.Anonymous.Anonymous.lVal = (int)UIA_CONTROLTYPE_ID.UIA_ButtonControlTypeId;
            condition = automation->CreatePropertyCondition(UIA_PROPERTY_ID.UIA_ControlTypePropertyId, value);
            var taskbar = FindWindowExW(0, 0, "Shell_TrayWnd", null);
            var classic = taskbar == 0 ? 0 : FindWindowExW(taskbar, 0, "TrayNotifyWnd", null);
            if (taskbar != 0 && ReadWindow(taskbar, false, false, automation, condition, visit, ref firstFailure))
            {
                return true;
            }

            if (classic != 0 && ReadWindow(classic, true, false, automation, condition, visit, ref firstFailure))
            {
                return true;
            }

            var overflow = OverflowWindow();
            if (overflow == 0)
            {
                return false;
            }

            var legacyOverflow = overflow == FindWindowExW(0, 0, "NotifyIconOverflowWindow", null);
            return ReadWindow(overflow, legacyOverflow, true, automation, condition, visit, ref firstFailure);
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            firstFailure ??= ex;
            return false;
        }
        finally
        {
            if (condition != null)
            {
                condition->Release();
            }

            if (automation != null)
            {
                automation->Release();
            }

            if (oldDpi != 0)
            {
                SetThreadDpiAwarenessContext(oldDpi);
            }

            if (firstFailure is not null)
            {
                ExtensionErrors.Log("Visit notification area buttons", firstFailure);
            }
        }
    }

    private static bool ReadWindow(
        nint window,
        bool legacy,
        bool overflow,
        IUIAutomation* automation,
        IUIAutomationCondition* condition,
        VisitButton visit,
        ref Exception? firstFailure)
    {
        IUIAutomationElement* root = null;
        IUIAutomationElementArray* buttons = null;
        try
        {
            root = automation->ElementFromHandle(new HWND(window));
            if (root == null)
            {
                return false;
            }

            buttons = root->FindAll(TreeScope.TreeScope_Descendants, condition);
            if (buttons == null)
            {
                return false;
            }

            var count = buttons->Length;
            for (var index = 0; index < count; index++)
            {
                IUIAutomationElement* element = null;
                try
                {
                    element = buttons->GetElement(index);
                    if (element != null && visit(window, legacy, overflow, element))
                    {
                        return true;
                    }
                }
                catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
                {
                    firstFailure ??= ex;
                }
                finally
                {
                    if (element != null)
                    {
                        element->Release();
                    }
                }
            }
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            firstFailure ??= ex;
            return false;
        }
        finally
        {
            if (buttons != null)
            {
                buttons->Release();
            }

            if (root != null)
            {
                root->Release();
            }
        }

        return false;
    }

    private static nint OverflowWindow()
    {
        foreach (var name in new[] { "TopLevelWindowForOverflowXamlIsland", "NotifyIconOverflowWindow" })
        {
            var window = FindWindowExW(0, 0, name, null);
            if (window != 0 && IsWindowVisible(window))
            {
                return window;
            }
        }

        return 0;
    }

    private static string TakeString(BSTR value)
    {
        try
        {
            return value.ToString() ?? string.Empty;
        }
        finally
        {
            Marshal.FreeBSTR(value);
        }
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowExW(nint parent, nint previous, string windowClass, string? title);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint window);

    [LibraryImport("user32.dll")]
    internal static partial uint GetDpiForWindow(nint window);

    [LibraryImport("user32.dll")]
    internal static partial nint SetThreadDpiAwarenessContext(nint context);

    private enum ButtonKind { Other, Icon, Chevron }

    private unsafe delegate bool VisitButton(nint window, bool legacy, bool overflow, IUIAutomationElement* element);
}
