// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

namespace JPSoftworks.SystemCenterExtension;

internal readonly record struct NetworkAdapterCopyField(string Title, string Label, string Value);

internal static class NetworkAdapterCopyHelper
{
    public static IReadOnlyList<NetworkAdapterCopyField> GetCopyFields(ActiveNetworkAdapterSnapshot adapter)
    {
        var fields = new List<NetworkAdapterCopyField>();

        AddField(fields, "Copy IPv4", "IPv4", adapter.IPv4Addresses);
        AddField(fields, "Copy IPv6", "IPv6", adapter.IPv6Addresses);
        AddField(fields, "Copy MAC", "MAC address", adapter.MacAddress);
        AddField(fields, "Copy gateway", "gateway", adapter.GatewayAddresses);
        AddField(fields, "Copy DNS", "DNS servers", adapter.DnsServers);

        return fields;
    }

    public static string BuildAllInfo(ActiveNetworkAdapterSnapshot adapter)
    {
        var lines = new List<string> { $"Adapter: {adapter.Name}", $"Type: {adapter.TypeLabel}", };

        if (adapter.LinkSpeedText is string speed)
        {
            lines.Add($"Link speed: {speed}");
        }

        if (!string.IsNullOrWhiteSpace(adapter.MacAddress))
        {
            lines.Add($"MAC: {adapter.MacAddress}");
        }

        if (adapter.IPv4Addresses.Count > 0)
        {
            lines.Add($"IPv4: {string.Join(", ", adapter.IPv4Addresses)}");
        }

        if (adapter.IPv6Addresses.Count > 0)
        {
            lines.Add($"IPv6: {string.Join(", ", adapter.IPv6Addresses)}");
        }

        if (adapter.GatewayAddresses.Count > 0)
        {
            lines.Add($"Gateway: {string.Join(", ", adapter.GatewayAddresses)}");
        }

        if (adapter.DnsServers.Count > 0)
        {
            lines.Add($"DNS: {string.Join(", ", adapter.DnsServers)}");
        }

        return string.Join(Environment.NewLine, lines);
    }

    private static void AddField(List<NetworkAdapterCopyField> fields, string title, string label, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        fields.Add(new NetworkAdapterCopyField(title, label, value));
    }

    private static void AddField(List<NetworkAdapterCopyField> fields, string title, string label, IReadOnlyList<string> values)
    {
        if (values.Count == 0)
        {
            return;
        }

        fields.Add(new NetworkAdapterCopyField(title, label, string.Join(Environment.NewLine, values)));
    }
}
