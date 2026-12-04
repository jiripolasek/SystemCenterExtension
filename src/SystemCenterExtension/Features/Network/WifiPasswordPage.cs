// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace JPSoftworks.SystemCenterExtension;

internal sealed partial class WifiPasswordPage : ContentPage
{
    private readonly WifiPasswordForm _form;

    public WifiPasswordPage(SystemCenterService service, WifiNetworkOption network, Action? stateChanged = null)
    {
        this._form = new WifiPasswordForm(service, network, stateChanged);

        this.Icon = Icons.NetworkSecure;
        this.Title = $"Join {network.Ssid}";
        this.Name = "Enter password";
    }

    public override IContent[] GetContent()
    {
        return [this._form];
    }
}

internal sealed partial class WifiPasswordForm : FormContent
{
    private readonly WifiNetworkOption _network;
    private readonly Action? _stateChanged;
    private readonly SystemCenterService _service;

    public WifiPasswordForm(SystemCenterService service, WifiNetworkOption network, Action? stateChanged = null)
    {
        this._service = service;
        this._network = network;
        this._stateChanged = stateChanged;

        this.DataJson = new JsonObject { ["networkTitle"] = $"Join {network.Ssid}" }.ToJsonString();
        this.TemplateJson = $$"""
                              {
                                "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
                                "type": "AdaptiveCard",
                                "version": "1.6",
                                "body": [
                                  {
                                    "type": "TextBlock",
                                    "text": "${networkTitle}",
                                    "size": "Medium",
                                    "weight": "Bolder",
                                    "wrap": true,
                                    "style": "heading"
                                  },
                                  {
                                    "type": "TextBlock",
                                    "text": "Enter the Wi-Fi password to connect to this secured network.",
                                    "wrap": true,
                                    "spacing": "Small"
                                  },
                                  {
                                    "type": "TextBlock",
                                    "text": "Signal strength: {{network.SignalPercent}}%",
                                    "wrap": true,
                                    "spacing": "Small",
                                    "isSubtle": true
                                  },
                                  {
                                    "type": "Input.Text",
                                    "id": "Password",
                                    "label": "Password",
                                    "style": "password",
                                    "isRequired": true,
                                    "errorMessage": "A password is required",
                                    "placeholder": "Enter Wi-Fi password"
                                  }
                                ],
                                "actions": [
                                  {
                                    "type": "Action.Submit",
                                    "title": "Connect"
                                  }
                                ]
                              }
                              """;
    }

    public override CommandResult SubmitForm(string payload)
    {
        string? password = null;
        try
        {
            if (JsonNode.Parse(payload) is JsonObject form && form["Password"] is JsonValue value)
            {
                value.TryGetValue(out password);
            }
        }
        catch (JsonException)
        {
        }

        if (string.IsNullOrEmpty(password))
        {
            return SystemCenterToast.Create("Enter a Wi-Fi password before connecting.", CommandResult.KeepOpen());
        }

        var message = this._service.ConnectToWifi(this._network, password);
        if (message.StartsWith("Connected to ", StringComparison.OrdinalIgnoreCase))
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(500).ConfigureAwait(false);
                this._stateChanged?.Invoke();
            });
        }

        var result = message.StartsWith("Connected to ", StringComparison.OrdinalIgnoreCase)
            ? CommandResult.GoBack()
            : CommandResult.KeepOpen();

        return SystemCenterToast.Create(message, result);
    }
}
