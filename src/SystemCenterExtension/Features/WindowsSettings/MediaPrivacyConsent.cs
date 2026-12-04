// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Security.Principal;
using Microsoft.Win32;

namespace JPSoftworks.SystemCenterExtension;

internal static partial class MediaPrivacyConsent
{
    private const string ManagerClassName = "Windows.Internal.CapabilityAccess.Management.CapabilityConsentManager";
    private const string ManagerKey = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager";
    private const string ConsentStoreKey = ManagerKey + @"\ConsentStore";
    private const int AccessDenied = unchecked((int)0x80070005);

    internal static readonly Capability Camera = new(
        "camera", "webcam",
        new("Camera access for this user", "ms-settings:privacy-webcam", "SystemSettings_CapabilityAccess_Camera_UserGlobal_ToggleSwitch"));

    internal static readonly Capability Microphone = new(
        "microphone", "microphone",
        new(
            "Microphone access for this user", "ms-settings:privacy-microphone",
            "SystemSettings_CapabilityAccess_Microphone_UserGlobal_ToggleSwitch"));

    internal static RegistryChangeWatcher[] Watch(Action refresh)
    {
        return
        [
            Watch(Registry.CurrentUser, Camera, refresh),
            Watch(Registry.CurrentUser, Microphone, refresh),
            Watch(Registry.LocalMachine, Camera, refresh),
            Watch(Registry.LocalMachine, Microphone, refresh),
        ];
    }

    private static RegistryChangeWatcher Watch(RegistryKey root, Capability capability, Action refresh)
    {
        return new(root, [ConsentStoreKey + @"\" + capability.Id, ConsentStoreKey, ManagerKey], false, refresh);
    }

    internal static string ReadSubtitle(Capability capability)
    {
        var state = TryRead(capability);
        return state is { } current
            ? (current.Value == Consent.Allow ? "Allowed" : "Blocked") + (current.Managed ? " (controlled by Windows)" : string.Empty)
            : "Status unavailable";
    }

    internal static string Toggle(Capability capability, Func<bool?, string> settingsFallback)
    {
        var (message, target) = TryToggle(capability);
        return message ?? settingsFallback(target);
    }

    private static ConsentState? TryRead(Capability capability)
    {
        try
        {
            using var sid = new WinRtString(GetCurrentUserSid());
            using var manager = Open(capability.Id);
            return Read(manager.Value, sid.Handle);
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            return null;
        }
    }

    private static (string? Message, bool? Target) TryToggle(Capability capability)
    {
        var attempted = false;
        try
        {
            using var sid = new WinRtString(GetCurrentUserSid());
            using var manager = Open(capability.Id);
            var current = Read(manager.Value, sid.Handle);
            if (current.Managed)
            {
                return ($"Windows or your organization controls {capability.Name} access.", null);
            }

            var target = current.Value == Consent.Allow ? Consent.Deny : Consent.Allow;
            attempted = true;
            var result = manager.Value.SetUserGlobalConsent(sid.Handle, target);
            if (result == AccessDenied && TryReadValue(manager.Value, sid.Handle) == current.Value)
            {
                return UseSettings(capability, target, result);
            }

            var timer = Stopwatch.StartNew();
            do
            {
                if (TryReadValue(manager.Value, sid.Handle) == target)
                {
                    var state = target == Consent.Allow ? "allowed" : "blocked";
                    return ($"{capability.Settings.Label} is {state}.", null);
                }

                Thread.Sleep(100);
            } while (timer.Elapsed < TimeSpan.FromSeconds(3));

            if (result < 0 && TryReadValue(manager.Value, sid.Handle) == current.Value)
            {
                return UseSettings(capability, target, result);
            }

            Marshal.ThrowExceptionForHR(result);
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            ExtensionErrors.Log($"Change {capability.Name} access", ex);
        }

        return (attempted ? $"Windows did not confirm the change to {capability.Name} access." : null, null);
    }

    private static (string? Message, bool? Target) UseSettings(Capability capability, Consent target, int error)
    {
        ExtensionErrors.Log($"Change {capability.Name} access directly", Marshal.GetExceptionForHR(error, new nint(-1))!);
        return (null, target == Consent.Allow);
    }

    private static Consent? TryReadValue(IConsentManager manager, nint sid)
    {
        try
        {
            return Read(manager, sid).Value;
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            return null;
        }
    }

    private static ConsentState Read(IConsentManager manager, nint sid)
    {
        Marshal.ThrowExceptionForHR(manager.GetUserGlobalConsent(sid, out var item));
        using var consent = new OwnedInterface<IConsent>(item);
        Marshal.ThrowExceptionForHR(consent.Value.GetValue(out var value));
        Marshal.ThrowExceptionForHR(consent.Value.GetIsSetByHigherAuthority(out var managed));
        if (value is not (Consent.Allow or Consent.Deny))
        {
            throw new InvalidOperationException("Windows did not report a recognized consent value.");
        }

        return new(value, managed != 0);
    }

    private static OwnedInterface<IConsentManager> Open(string capability)
    {
        using var className = new WinRtString(ManagerClassName);
        using var capabilityName = new WinRtString(capability);
        var iid = typeof(IConsentFactory).GUID;
        Marshal.ThrowExceptionForHR(RoGetActivationFactory(className.Handle, in iid, out var factoryPointer));
        using var factory = new OwnedInterface<IConsentFactory>(factoryPointer);
        Marshal.ThrowExceptionForHR(factory.Value.Create(capabilityName.Handle, out var manager));
        return new(manager);
    }

    private static string GetCurrentUserSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value ?? throw new InvalidOperationException("Windows did not report the current user SID.");
    }

    [LibraryImport("combase.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int RoGetActivationFactory(nint className, in Guid iid, out nint factory);

    internal sealed record Capability(string Name, string Id, SettingsSwitch Settings);

    private readonly record struct ConsentState(Consent Value, bool Managed);

    internal enum Consent
    {
        Allow = 1,
        Deny = 2,
    }

    private readonly ref struct OwnedInterface<T>
        where T : class
    {
        internal T Value { get; }

        internal unsafe OwnedInterface(nint pointer)
        {
            if (pointer == 0)
            {
                throw new InvalidOperationException("Windows returned an empty COM interface.");
            }

            try
            {
                this.Value = UniqueComInterfaceMarshaller<T>.ConvertToManaged((void*)pointer)
                             ?? throw new InvalidOperationException("Windows returned an invalid COM interface.");
            }
            finally
            {
                Marshal.Release(pointer);
            }
        }

        public void Dispose()
        {
            ((object)this.Value as ComObject)?.FinalRelease();
        }
    }

    // The unused members reserve their slots in the private WinRT interfaces.
    [GeneratedComInterface(Options = ComInterfaceOptions.ComObjectWrapper)]
    [Guid("EF1A89C8-29B1-4AB0-94A7-851B33527A2E")]
    internal partial interface IConsentFactory
    {
        void GetIids();

        void GetRuntimeClassName();

        void GetTrustLevel();

        [PreserveSig] int Create(nint capability, out nint manager);
    }

    [GeneratedComInterface(Options = ComInterfaceOptions.ComObjectWrapper)]
    [Guid("5455DE8D-1F18-4201-96C9-4410B8AC430C")]
    internal partial interface IConsentManager
    {
        void GetIids();

        void GetRuntimeClassName();

        void GetTrustLevel();

        void GetSystemGlobalConsent();

        [PreserveSig] int GetUserGlobalConsent(nint sid, out nint consent);

        void GetUserGlobalConsentWithConsentId();

        void GetUserNonPackagedConsentForAllUsers();

        void GetUserGlobalConsentForSessionActiveUser();

        void GetUserAppConsent();

        void GetUserAppConsentWithConsentId();

        void GetUserAppConsentList();

        void SetSystemGlobalConsent();

        [PreserveSig] int SetUserGlobalConsent(nint sid, Consent value);
    }

    [GeneratedComInterface(Options = ComInterfaceOptions.ComObjectWrapper)]
    [Guid("B4B78257-EA0D-4842-8D24-AB5EC49D42CA")]
    internal partial interface IConsent
    {
        void GetIids();

        void GetRuntimeClassName();

        void GetTrustLevel();

        void GetUserSid();

        void GetCapability();

        void GetConsentId();

        void GetPackageFamilyName();

        [PreserveSig] int GetValue(out Consent value);

        void SetValue();

        [PreserveSig] int GetIsSetByHigherAuthority(out byte managed);
    }
}
