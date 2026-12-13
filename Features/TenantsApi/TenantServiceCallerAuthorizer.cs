using Hub.Features.AgentAccess.Grants;
using Hub.Features.AgentAccess.Oauth;
using Hub.Shared;
using Serilog;

namespace Hub.Features.TenantsApi;

/// <summary>One row of the registration table: a caller's service account (exact, or a prefix ending in one "*") and the tenants it may read.</summary>
public sealed class TenantCallerRegistration
{
    public string ServiceAccount { get; set; } = string.Empty;
    public List<int> TenantIds { get; set; } = [];

    public bool Matches(string subject) =>
        !string.IsNullOrEmpty(ServiceAccount)
        && (ServiceAccount.EndsWith('*')
            ? subject.StartsWith(ServiceAccount[..^1], StringComparison.Ordinal)
            : string.Equals(ServiceAccount, subject, StringComparison.Ordinal));
}

public sealed record TenantServiceCallerOptions(
    bool AllowSharedKey,
    IReadOnlyList<TenantCallerRegistration> Callers,
    AgentAccessMcpAssertionOptions Tokens)
{
    public const string ConfigSection = "TenantsApi";

    public static TenantServiceCallerOptions KeyOnly { get; } = new(true, [], AgentAccessMcpAssertionOptions.Disabled);

    public static TenantServiceCallerOptions FromConfiguration(IConfiguration configuration)
    {
        var callers = configuration.GetSection($"{ConfigSection}:Callers").Get<List<TenantCallerRegistration>>() ?? [];
        var allowSharedKey = configuration.GetValue($"{ConfigSection}:AllowSharedKey", true);
        var tokens = AgentAccessMcpAssertionOptions.Resolve(
            configuration["AgentAccess:ClusterIssuer"], callers.Select(c => c.ServiceAccount), $"{ConfigSection}:Callers");
        return new TenantServiceCallerOptions(allowSharedKey, callers, tokens);
    }
}

public enum TenantCallerDecision { Allowed, Unauthorized, Forbidden }

public interface ITenantServiceCallerAuthorizer
{
    Task<TenantCallerDecision> AuthorizeAsync(
        string? authorization, string? apiKey, string? tenantKey, int tenantId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Decides whether a caller of the tenant-directory endpoints may read one tenant. A bearer token is an
/// attempt at the service-account path and is never rescued by the shared key. An X-Tenant-Key header carries
/// a key derived from PartnerDirectoryApiKey for that one tenant (see TenantApiKey and tools/Get-TenantApiKey.ps1),
/// is checked against the tenant id in the route and is likewise never rescued by the shared key; the shared key stays only
/// as a flagged transition path (TenantsApi:AllowSharedKey) and logs a deprecation line on each use.
/// </summary>
public sealed class TenantServiceCallerAuthorizer(TenantServiceCallerOptions options, IAgentAccessClusterJwks? jwks)
    : ITenantServiceCallerAuthorizer
{
    public const string Audience = "dfrnt-hub-tenants";

    private readonly AgentAccessServiceTokenValidator? _tokens =
        jwks is null ? null : new AgentAccessServiceTokenValidator(options.Tokens, jwks, Audience, "Tenants API");

    public async Task<TenantCallerDecision> AuthorizeAsync(
        string? authorization, string? apiKey, string? tenantKey, int tenantId, CancellationToken cancellationToken = default)
    {
        if (authorization?.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) == true)
        {
            if (_tokens is null || !options.Tokens.Enabled
                || await _tokens.AuthenticateAsync(authorization, cancellationToken) is not { } caller)
            {
                return TenantCallerDecision.Unauthorized;
            }

            var allowed = options.Callers.Any(c => c.Matches(caller) && c.TenantIds.Contains(tenantId));
            if (!allowed)
            {
                Log.Warning("Tenants API: {Caller} is not registered for tenant {TenantId}", caller, tenantId);
                return TenantCallerDecision.Forbidden;
            }

            return TenantCallerDecision.Allowed;
        }

        if (!string.IsNullOrEmpty(tenantKey))
        {
            if (TenantApiKey.Matches(tenantKey, Environment.GetEnvironmentVariable("PartnerDirectoryApiKey"), tenantId))
            {
                return TenantCallerDecision.Allowed;
            }

            Log.Warning("Tenants API: invalid tenant key for tenant {TenantId}", tenantId);
            return TenantCallerDecision.Unauthorized;
        }

        if (options.AllowSharedKey && ServiceApiKey.Matches(apiKey, Environment.GetEnvironmentVariable("PartnerDirectoryApiKey")))
        {
            Log.Warning("Tenants API: tenant {TenantId} served on the shared API key, which is deprecated; move the caller to its service-account token", tenantId);
            return TenantCallerDecision.Allowed;
        }

        Log.Warning("Service request rejected: invalid or missing credential");
        return TenantCallerDecision.Unauthorized;
    }
}
