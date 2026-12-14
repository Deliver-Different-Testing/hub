using Hub.Features.AgentAccess.Grants;
using Hub.Features.AgentAccess.Oauth;
using System.Text.RegularExpressions;
using Hub.Interfaces;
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

public sealed partial record TenantServiceCallerOptions(
    bool AllowSharedKey,
    IReadOnlyList<TenantCallerRegistration> Callers,
    AgentAccessMcpAssertionOptions Tokens,
    IReadOnlyList<string>? NamespacePrefixes = null)
{
    public const string ConfigSection = "TenantsApi";

    public static readonly string[] DefaultNamespacePrefixes = ["integration-manager-788-", "dfrntcrm-840-", "despatchweb-594-"];

    private const string SubjectPrefix = "system:serviceaccount:";

    public static TenantServiceCallerOptions KeyOnly { get; } = new(true, [], AgentAccessMcpAssertionOptions.Disabled, []);

    /// <summary>Subject patterns the token validator accepts: every registered caller plus each namespace prefix.</summary>
    public static IEnumerable<string> AllowList(IEnumerable<string> callers, IEnumerable<string> prefixes) =>
        callers.Concat(prefixes.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => $"{SubjectPrefix}{p.Trim()}*"));

    /// <summary>The tenant code carried by the caller's namespace (after a configured prefix, before the environment suffix), or null.</summary>
    public string? NamespaceTenantCode(string subject)
    {
        if (!subject.StartsWith(SubjectPrefix, StringComparison.Ordinal)) return null;
        var rest = subject[SubjectPrefix.Length..];
        var colon = rest.IndexOf(':');
        if (colon <= 0) return null;
        var ns = rest[..colon];
        foreach (var raw in NamespacePrefixes ?? [])
        {
            var prefix = raw?.Trim();
            if (string.IsNullOrEmpty(prefix) || !ns.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var match = NamespaceTail().Match(ns[prefix.Length..]);
            if (match.Success) return match.Groups["code"].Value;
        }

        return null;
    }

    [GeneratedRegex("^(?<code>.+)-(staging|prod|production)$", RegexOptions.CultureInvariant)]
    private static partial Regex NamespaceTail();

    public static TenantServiceCallerOptions FromConfiguration(IConfiguration configuration)
    {
        var callers = configuration.GetSection($"{ConfigSection}:Callers").Get<List<TenantCallerRegistration>>() ?? [];
        var allowSharedKey = configuration.GetValue($"{ConfigSection}:AllowSharedKey", true);
        var prefixes = configuration.GetSection($"{ConfigSection}:NamespacePrefixes").Get<string[]>() ?? DefaultNamespacePrefixes;
        var tokens = AgentAccessMcpAssertionOptions.Resolve(
            configuration["AgentAccess:ClusterIssuer"], AllowList(callers.Select(c => c.ServiceAccount), prefixes), $"{ConfigSection}:Callers");
        return new TenantServiceCallerOptions(allowSharedKey, callers, tokens, prefixes);
    }
}

public interface ITenantCodeLookup
{
    Task<string?> GetCodeAsync(int tenantId);
}

public sealed class TenantCodeLookup(IServiceScopeFactory scopes) : ITenantCodeLookup
{
    public async Task<string?> GetCodeAsync(int tenantId)
    {
        using var scope = scopes.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IAuthenticationRepository>();
        return (await repository.GetTenantByIdAsync(tenantId))?.Code;
    }
}

public enum TenantCallerDecision { Allowed, Unauthorized, Forbidden }

public interface ITenantServiceCallerAuthorizer
{
    Task<TenantCallerDecision> AuthorizeAsync(
        string? authorization, string? apiKey, string? tenantKey, int tenantId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Decides whether a caller of the tenant-directory endpoints may read one tenant. A service account may read the tenant
/// whose Code its namespace carries (TenantsApi:NamespacePrefixes; namespace "prefix + code + -staging|-prod|-production")
/// or any tenant registered for it in TenantsApi:Callers. A bearer token is an
/// attempt at the service-account path and is never rescued by the shared key. An X-Tenant-Key header carries
/// a key derived from PartnerDirectoryApiKey for that one tenant (see TenantApiKey and tools/Get-TenantApiKey.ps1),
/// is checked against the tenant id in the route and is likewise never rescued by the shared key; the shared key stays only
/// as a flagged transition path (TenantsApi:AllowSharedKey) and logs a deprecation line on each use.
/// </summary>
public sealed class TenantServiceCallerAuthorizer(TenantServiceCallerOptions options, IAgentAccessClusterJwks? jwks, ITenantCodeLookup? tenantCodes = null)
    : ITenantServiceCallerAuthorizer
{
    public const string Audience = "dfrnt-hub-tenants";

    private readonly AgentAccessServiceTokenValidator? _tokens =
        jwks is null ? null : new AgentAccessServiceTokenValidator(options.Tokens, jwks, Audience, "Tenants API");

    private async Task<bool> NamespaceOwnsTenantAsync(string caller, int tenantId)
    {
        var code = options.NamespaceTenantCode(caller);
        if (code is null || tenantCodes is null) return false;

        var tenantCode = await tenantCodes.GetCodeAsync(tenantId);
        return !string.IsNullOrWhiteSpace(tenantCode) && string.Equals(code, tenantCode, StringComparison.OrdinalIgnoreCase);
    }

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

            var allowed = options.Callers.Any(c => c.Matches(caller) && c.TenantIds.Contains(tenantId))
                || await NamespaceOwnsTenantAsync(caller, tenantId);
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
