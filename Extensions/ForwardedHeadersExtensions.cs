using System.Net;
using Microsoft.AspNetCore.HttpOverrides;
using Serilog;

namespace Hub.Extensions;

public static class ForwardedHeadersExtensions
{
    public const string TrustedNetworksSetting = "Forwarded:TrustedNetworks";

    // TLS ends at the nginx ingress, so the pod sees http. OpenIddict refuses http and builds its endpoint URLs from
    // the request scheme, so take the proto the ingress forwards. Client addresses (X-Forwarded-For) are honoured only
    // from the CIDRs in Forwarded:TrustedNetworks (the ingress/pod network, per environment); with none configured the
    // client address is never taken from a header, because every sender would be trusted.
    public static IApplicationBuilder UseIngressForwardedHeaders(this IApplicationBuilder app, IConfiguration configuration) =>
        app.UseForwardedHeaders(CreateOptions(configuration));

    public static ForwardedHeadersOptions CreateOptions(IConfiguration configuration)
    {
        var networks = new List<System.Net.IPNetwork>();
        foreach (var entry in configuration.GetSection(TrustedNetworksSetting).Get<string[]>() ?? [])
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

        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = networks.Count > 0
                ? ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
                : ForwardedHeaders.XForwardedProto,
            ForwardLimit = 1
        };
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        foreach (var network in networks)
        {
            options.KnownIPNetworks.Add(network);
        }

        if (networks.Count == 0)
        {
            Log.Warning("{Setting} is not set, so X-Forwarded-For is ignored and per-IP rate limits see the ingress address", TrustedNetworksSetting);
        }

        return options;
    }
}
