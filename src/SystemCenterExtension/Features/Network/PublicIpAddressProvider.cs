// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using System.Net;
using System.Net.Sockets;

namespace JPSoftworks.SystemCenterExtension;

internal sealed record PublicIpAddressProvider(string Id, string Name, Uri Ipv4Endpoint, Uri Ipv6Endpoint)
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(5), MaxResponseContentBufferSize = 256,
    };

    internal static IReadOnlyList<PublicIpAddressProvider> Available { get; } = (PublicIpAddressProvider[])
    [
        new("ipify", "ipify", new("https://api.ipify.org/"), new("https://api6.ipify.org/")),
        new("icanhazip", "Cloudflare (icanhazip)", new("https://ipv4.icanhazip.com/"), new("https://ipv6.icanhazip.com/")),
    ];

    internal async Task<string?> GetAddressAsync(bool ipv6Only, CancellationToken cancellationToken)
    {
        var endpoint = ipv6Only ? this.Ipv6Endpoint : this.Ipv4Endpoint;
        var response = await Client.GetStringAsync(endpoint, cancellationToken).ConfigureAwait(false);
        return ParseAddress(response, ipv6Only);
    }

    internal static string? ParseAddress(string response, bool ipv6Only)
    {
        var value = response.AsSpan().Trim();
        var expectedFamily = ipv6Only ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork;
        if (value.Contains('%')
            || !IPAddress.TryParse(value, out var address)
            || address.AddressFamily != expectedFamily
            || address.IsIPv4MappedToIPv6)
        {
            return null;
        }

        var canonical = address.ToString();
        return !ipv6Only && !value.SequenceEqual(canonical) ? null : canonical;
    }
}
