using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace Hub.Features.RateLimiting;

public static class HubRateLimiting
{
    public const string AuthPolicy = "auth";
    public const string ApiPolicy = "api";

    public const int LoginPerEmail = 10;
    public static readonly TimeSpan LoginWindow = TimeSpan.FromMinutes(15);
    public const int ResetPerEmail = 5;
    public static readonly TimeSpan ResetWindow = TimeSpan.FromHours(1);
    public const int ResetCodeTries = 5;
    public const int ResetCodeTriesPerAddress = 20;
    public const int AuthPerIpPerMinute = 30;
    public const int ApiPerKeyPerMinute = 120;
    public const int ApiPerIpPerMinute = 600;

    public static void Configure(RateLimiterOptions options)
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

        options.AddPolicy(AuthPolicy, context => PerMinute("auth-ip:" + ClientKey(context), AuthPerIpPerMinute));
        options.AddPolicy(ApiPolicy, context => PerMinute(ApiPartition(context), ApiPerKeyPerMinute));

        // Backstop per address for service endpoints, so rotating made-up keys does not buy a fresh bucket each time.
        options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            UsesPolicy(context, ApiPolicy)
                ? FixedWindow("api-ip:" + ClientKey(context), ApiPerIpPerMinute, TimeSpan.FromMinutes(1))
                : RateLimitPartition.GetNoLimiter("none"));

        options.OnRejected = async (context, cancellationToken) =>
        {
            var seconds = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
                ? (int)Math.Ceiling(retryAfter.TotalSeconds)
                : 60;
            context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            context.HttpContext.Response.Headers.RetryAfter = Math.Max(seconds, 1).ToString(CultureInfo.InvariantCulture);
            await context.HttpContext.Response.WriteAsJsonAsync(
                new { error = "Too many requests. Try again later." }, cancellationToken);
        };
    }

    /// <summary>The address a limiter counts: IPv6 collapses to its /64, because one subscriber holds the whole prefix.</summary>
    public static string ClientKey(HttpContext context) => NormaliseAddress(context.Connection.RemoteIpAddress);

    public static string NormaliseAddress(IPAddress? address)
    {
        if (address is null) return "unknown";
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily != AddressFamily.InterNetworkV6) return address.ToString();

        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes) + "/64";
    }

    /// <summary>A hash of the presented credential, so a key's bucket is its own and no secret is held as a dictionary key.</summary>
    public static string CredentialKey(string credential) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(credential)), 0, 8);

    private static string ApiPartition(HttpContext context)
    {
        var request = context.Request;
        if (request.Headers.TryGetValue("X-Tenant-Key", out var tenantKey) && !string.IsNullOrEmpty(tenantKey.ToString()))
        {
            return "tenant-key:" + CredentialKey(tenantKey.ToString());
        }

        if (request.Headers.TryGetValue("X-Api-Key", out var key) && !string.IsNullOrEmpty(key.ToString()))
        {
            return "key:" + CredentialKey(key.ToString());
        }

        var authorization = request.Headers.Authorization.ToString();
        return authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? "bearer:" + CredentialKey(authorization[7..].Trim())
            : "api-anon:" + ClientKey(context);
    }

    private static bool UsesPolicy(HttpContext context, string policy) =>
        context.GetEndpoint()?.Metadata.GetOrderedMetadata<EnableRateLimitingAttribute>()
            .Any(a => string.Equals(a.PolicyName, policy, StringComparison.Ordinal)) == true;

    private static RateLimitPartition<string> PerMinute(string key, int permits) =>
        FixedWindow(key, permits, TimeSpan.FromMinutes(1));

    private static RateLimitPartition<string> FixedWindow(string key, int permits, TimeSpan window) =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permits,
            Window = window,
            QueueLimit = 0
        });
}
