// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CommandPalette.Extensions;
using Shmuelie.WinRTServer;
using WinRT;

namespace JPSoftworks.SystemCenterExtension;

public class Program
{
    internal const string VolumeClassId = "de994091-4ea0-4e38-bd11-57c86ed57633";
    internal const string AccessibilityClassId = "48c1ea15-6936-4213-937f-fae9f7df8671";
    internal const string TrayNotificationsClassId = "cd63f1b4-95d6-448e-a961-adfab13962ee";

    internal const string AudioClassId = "9f1ecb2e-656b-465d-902b-0639dc439b3b";
    internal const string ConnectivityClassId = "a7a83ed3-a89a-488e-bf2b-74dfb0d84ec2";
    internal const string DisplayClassId = "066b6f90-8236-4935-b406-64601d9613c5";
    internal const string PowerClassId = "813eadc1-4cee-4896-850f-f8ba54089ba3";
    internal const string SystemToolsClassId = "678e7c45-e9e6-4416-9f40-fc7675c004a0";

    [MTAThread]
    public static void Main(string[] args)
    {
        if (args.Length == 0 || args[0] != "-RegisterProcessAsComServer")
        {
            Console.WriteLine("Not being launched as an extension.");
            return;
        }

        using var diagnostics = DiagnosticLog.Current;
        diagnostics.Logger.Information("Starting System Center {Version} on Windows {WindowsVersion} ({Architecture})",
            typeof(Program).Assembly.GetName().Version, Environment.OSVersion.Version, System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture);
        try
        {
            RunServer();
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            ExtensionErrors.Log("Run System Center", ex);
            throw;
        }
        finally
        {
            diagnostics.Logger.Information("System Center stopped");
        }
    }

    private static void RunServer()
    {
        using var provider = new SystemCenterExtensionCommandsProvider();
        var lifetime = new ProviderLifetime();
        var server = new ComServer();
        var wrappers = new DefaultComWrappers();
        try
        {
            server.RegisterClassFactory(
                new ProviderClassFactory(typeof(SystemCenterExtension).GUID, () => lifetime.Activate(provider)), wrappers);
            server.RegisterClassFactory(
                new ProviderClassFactory(new Guid(VolumeClassId), () => lifetime.Activate(provider.VolumeProvider)), wrappers);
            server.RegisterClassFactory(
                new ProviderClassFactory(
                    new Guid(AccessibilityClassId), () => lifetime.Activate(provider.AccessibilityProvider)), wrappers);
            server.RegisterClassFactory(
                new ProviderClassFactory(new Guid(TrayNotificationsClassId), () => lifetime.Activate(provider.TrayNotificationsProvider)),
                wrappers);
            server.RegisterClassFactory(
                new ProviderClassFactory(new Guid(AudioClassId), () => lifetime.Activate(provider.AudioProvider)), wrappers);
            server.RegisterClassFactory(
                new ProviderClassFactory(new Guid(ConnectivityClassId), () => lifetime.Activate(provider.ConnectivityProvider)), wrappers);
            server.RegisterClassFactory(
                new ProviderClassFactory(new Guid(DisplayClassId), () => lifetime.Activate(provider.DisplayProvider)), wrappers);
            server.RegisterClassFactory(
                new ProviderClassFactory(new Guid(PowerClassId), () => lifetime.Activate(provider.PowerProvider)), wrappers);
            server.RegisterClassFactory(
                new ProviderClassFactory(new Guid(SystemToolsClassId), () => lifetime.Activate(provider.SystemToolsProvider)), wrappers);
            server.Start();
            lifetime.WaitForShutdown(server);
        }
        finally
        {
            server.UnsafeDispose();
        }
    }

    private sealed class ProviderClassFactory(Guid classId, Func<SystemCenterExtension> activate) : BaseClassFactory
    {
        protected override Guid Clsid => classId;

        protected override Guid Iid => typeof(IExtension).GUID;

        protected override object CreateInstance()
        {
            return activate();
        }
    }

    private sealed class ProviderLifetime
    {
        // CmdPal may reconnect just after disposing its providers during a reload.
        private static readonly TimeSpan ReloadGracePeriod = TimeSpan.FromSeconds(2);
        private readonly object _gate = new();
        private int _activeExtensions;
        private bool _activated;
        private bool _shuttingDown;

        internal SystemCenterExtension Activate(ICommandProvider provider)
        {
            lock (this._gate)
            {
                ObjectDisposedException.ThrowIf(this._shuttingDown, this);
                var extension = new SystemCenterExtension(provider, this.Release);
                this._activated = true;
                this._activeExtensions++;
                Monitor.Pulse(this._gate);
                return extension;
            }
        }

        internal void WaitForShutdown(ComServer server)
        {
            lock (this._gate)
            {
                while (true)
                {
                    if (!this._activated || this._activeExtensions != 0)
                    {
                        Monitor.Wait(this._gate);
                    }
                    else if (!Monitor.Wait(this._gate, ReloadGracePeriod) && this._activeExtensions == 0)
                    {
                        server.Stop();
                        this._shuttingDown = true;
                        return;
                    }
                }
            }
        }

        private void Release()
        {
            lock (this._gate)
            {
                this._activeExtensions--;
                Monitor.Pulse(this._gate);
            }
        }
    }
}
