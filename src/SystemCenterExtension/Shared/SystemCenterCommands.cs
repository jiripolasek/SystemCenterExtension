// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class ResultCommand : InvokableCommand
{
    private Func<CommandResult> _action;

    public ResultCommand(string name, Func<CommandResult> action)
    {
        this.Name = name;
        this._action = action;
    }

    public ResultCommand()
        : this(string.Empty, static () => CommandResult.KeepOpen())
    {
    }

    public override CommandResult Invoke()
    {
        try
        {
            return Volatile.Read(ref this._action)();
        }
        catch (Exception ex) when (ExtensionErrors.IsRecoverable(ex))
        {
            ExtensionErrors.Log("Invoke command", ex);
            return SystemCenterToast.Create($"Windows could not complete '{this.Name}'.", CommandResult.KeepOpen());
        }
    }

    internal void UpdateAction(ResultCommand updated)
    {
        Volatile.Write(ref this._action, Volatile.Read(ref updated._action));
    }
}

internal static class SystemCenterToast
{
    internal static CommandResult Create(string message, CommandResult? result = null)
    {
        message = RemoveFinalPeriod(message);
        return result is null
            ? CommandResult.ShowToast(message)
            : CommandResult.ShowToast(new ToastArgs { Message = message, Result = result });
    }

    internal static void ShowStatus(string message)
    {
        new ToastStatusMessage(RemoveFinalPeriod(message)).Show();
    }

    private static string RemoveFinalPeriod(string message)
    {
        var text = message.AsSpan().TrimEnd();
        return text.EndsWith(".", StringComparison.Ordinal) && !text.EndsWith("...", StringComparison.Ordinal)
            ? message.Remove(text.Length - 1, 1)
            : message;
    }
}
