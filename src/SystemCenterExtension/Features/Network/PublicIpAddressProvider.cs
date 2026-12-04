// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Net;
using System.Net.Sockets;

namespace JPSoftworks.SystemCenterExtension;

internal sealed record PublicIpAddressProvider(string Id, string Name, Uri Endpoint, Uri Ipv6Endpoint)
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(5), MaxResponseContentBufferSize = 256,
    };

    internal static IReadOnlyList<PublicIpAddressProvider> Available { get; } = (PublicIpAddressProvider[])
    [
        new("ipify", "ipify", new("https://api64.ipify.org/"), new("https://api6.ipify.org/")),
        new("icanhazip", "Cloudflare (icanhazip)", new("https://icanhazip.com/"), new("https://ipv6.icanhazip.com/")),
    ];

    internal async Task<string?> GetAddressAsync(bool ipv6Only, CancellationToken cancellationToken)
    {
        var endpoint = ipv6Only ? this.Ipv6Endpoint : this.Endpoint;
        var response = await Client.GetStringAsync(endpoint, cancellationToken).ConfigureAwait(false);
        return ParseAddress(response, ipv6Only);
    }

    internal static string? ParseAddress(string response, bool ipv6Only)
    {
        var value = response.AsSpan().Trim();
        if (value.Contains('%')
            || !IPAddress.TryParse(value, out var address)
            || (ipv6Only && (address.AddressFamily != AddressFamily.InterNetworkV6 || address.IsIPv4MappedToIPv6)))
        {
            return null;
        }

        var canonical = address.ToString();
        return address.AddressFamily == AddressFamily.InterNetwork && !value.SequenceEqual(canonical) ? null : canonical;
    }
}
