// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class VolumeLevelPage(
    string title,
    string label,
    Func<int?> getLevel,
    Func<int, (bool Success, string Message)> setLevel) : ContentPage
{
    public override string Name => "Set exact volume";

    public override string Title => title;

    public override IconInfo Icon => Icons.Mixer;

    internal VolumeLevelPage(SystemCenterService service, Action changed)
        : this(
            "Set exact volume", "Master volume (%)", () => service.GetAudioStatus(includeDevices: false).VolumePercent, percent =>
            {
                var message = service.SetVolume(percent);
                var success = message.StartsWith("Volume set to ", StringComparison.Ordinal);
                if (success)
                {
                    changed();
                }

                return (success, message);
            })
    {
    }

    public override IContent[] GetContent()
    {
        return [new VolumeLevelForm(label, getLevel(), setLevel)];
    }
}

internal sealed partial class VolumeLevelForm : FormContent
{
    private readonly Func<int, (bool Success, string Message)> _setLevel;

    public VolumeLevelForm(string label, int? current, Func<int, (bool Success, string Message)> setLevel)
    {
        this._setLevel = setLevel;
        var input = new JsonObject
        {
            ["type"] = "Input.Number",
            ["id"] = "level",
            ["label"] = label,
            ["min"] = 0,
            ["max"] = 100,
            ["isRequired"] = true,
            ["errorMessage"] = "Enter a whole number from 0 to 100."
        };
        if (current.HasValue)
        {
            input["value"] = current.Value;
        }

        this.TemplateJson = $$"""
                              {
                                "type": "AdaptiveCard", "version": "1.5",
                                "body": [{{input.ToJsonString()}}],
                                "actions": [{ "type": "Action.Submit", "title": "Set volume" }]
                              }
                              """;
    }

    public override CommandResult SubmitForm(string payload)
    {
        var message = "Enter a whole number from 0 to 100.";
        var result = CommandResult.KeepOpen();
        try
        {
            if (JsonNode.Parse(payload) is JsonObject form
                && form["level"] is JsonValue level
                && decimal.TryParse(level.ToString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var percent)
                && percent is >= 0 and <= 100
                && percent == decimal.Truncate(percent))
            {
                var change = this._setLevel((int)percent);
                message = change.Message;
                if (change.Success)
                {
                    result = CommandResult.GoBack();
                }
            }
        }
        catch (JsonException)
        {
        }

        return SystemCenterToast.Create(message, result);
    }
}
