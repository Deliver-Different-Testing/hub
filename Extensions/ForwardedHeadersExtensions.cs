using System.Net;
using Microsoft.AspNetCore.HttpOverrides;
using Serilog;

namespace Hub.Extensions;

public static class ForwardedHeadersExtensions
{
    public const string TrustedNetworksSetting = "Forwarded:TrustedNetworks";

    private static readonly string[] DefaultTrustedNetworks =
    [
        "127.0.0.0/8", "::1/128", "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "100.64.0.0/10", "fc00::/7"
    ];

    // TLS ends at the nginx ingress, so the pod sees http. OpenIddict refuses http and builds its endpoint URLs from
    // the request scheme, so take the proto the ingress forwards. Client addresses (X-Forwarded-For) are honoured only
    // from the CIDRs in Forwarded:TrustedNetworks; when none are configured the loopback and private ranges are trusted,
    // so a public peer can never spoof its address.
    public static IApplicationBuilder UseIngressForwardedHeaders(this IApplicationBuilder app, IConfiguration configuration) =>
        app.UseForwardedHeaders(CreateOptions(configuration));

    public static ForwardedHeadersOptions CreateOptions(IConfiguration configuration)
    {
        var networks = new List<System.Net.IPNetwork>();
        var entries = configuration.GetSection(TrustedNetworksSetting).Get<string[]>() ?? [];
        foreach (var entry in entries)
        {
            if (System.Net.IPNetwork.TryParse(entry?.Trim(), out var network))
            {
                networks.Add(network);
            }
            else
            {
                Log.Warning("{Setting} entry {Entry} is not a CIDR and is ignored", TrustedNetworksSetting, entry);
            }
        }

        if (entries.Length == 0)
        {
            networks.AddRange(DefaultTrustedNetworks.Select(System.Net.IPNetwork.Parse));
            Log.Information("{Setting} is not set, so the default private ranges are trusted for X-Forwarded-For", TrustedNetworksSetting);
        }
        else if (networks.Count == 0)
        {
            Log.Error("{Setting} has no valid CIDR, so no forwarded headers are trusted", TrustedNetworksSetting);
        }

        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = networks.Count > 0
                ? ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
                : ForwardedHeaders.None,
            ForwardLimit = 1
        };
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        foreach (var network in networks)
        {
            options.KnownIPNetworks.Add(network);
        }

        return options;
    }
}
