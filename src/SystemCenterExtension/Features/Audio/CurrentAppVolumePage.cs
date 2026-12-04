// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class CurrentAppVolumePage(Func<ForegroundApp?> getTarget, Action changed) : ContentPage
{
    public override string Name => "Set app volume";

    public override string Title => "Set current app volume...";

    public override IconInfo Icon => Icons.Mixer;

    public override IContent[] GetContent()
    {
        if (getTarget() is not { } target)
        {
            return [new MarkdownContent("The previously active app is unavailable.")];
        }

        return [new VolumeLevelForm($"{target.Name} volume (%)", AudioDeviceManager.ReadAppVolume(target), SetLevel)];

        (bool Success, string Message) SetLevel(int percent)
        {
            if (!ForegroundAppTracker.IsAvailable(target))
            {
                return (false, $"{target.Name} is no longer available. Open Set current app volume again.");
            }

            var result = AudioDeviceManager.SetAppVolume(target, percent);
            changed();
            return result;
        }
    }
}
