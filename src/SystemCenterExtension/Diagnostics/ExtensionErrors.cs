// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions.Toolkit;
using Serilog.Events;

namespace JPSoftworks.SystemCenterExtension;

internal static class ExtensionErrors
{
    internal static bool IsRecoverable(Exception error)
    {
        return error is not (OutOfMemoryException or StackOverflowException or AccessViolationException);
    }

    internal static void RunCallback(string operation, Action callback)
    {
        try
        {
            callback();
        }
        catch (Exception ex) when (IsRecoverable(ex))
        {
            Log(operation, ex);
        }
    }

    internal static void TryMonitor(Action change)
    {
        try
        {
            change();
        }
        catch (Exception ex)
        {
            Trace("Change background monitor subscription", ex);
        }
    }

    internal static void Log(string operation, Exception error)
    {
        var summary = DiagnosticLog.Current.WriteFailure(operation, error, LogEventLevel.Warning);
        try
        {
            ExtensionHost.LogMessage(summary);
        }
        catch (Exception ex) when (IsRecoverable(ex))
        {
            Trace("Send diagnostic to Command Palette", ex);
        }
    }

    internal static void Trace(string operation, Exception error)
    {
        if (DiagnosticLog.Current.DetailedLogging)
        {
            DiagnosticLog.Current.WriteFailure(operation, error, LogEventLevel.Debug);
        }
    }
}
