using System.Security.Cryptography;
using Hub.Features.AgentAccess.Oauth;
using Hub.Features.TenantsApi;
using Hub.Shared;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Hub.Tests.Features.TenantsApi;

[Collection("PartnerDirectoryApiKey")]
public class TenantServiceCallerAuthorizerTests : IDisposable
{
    private const string Cluster = "https://oidc.eks.ap-southeast-2.amazonaws.com/id/ABC";
    private const string ImOne = "system:serviceaccount:im-1-ns:im";
    private const string ImTwo = "system:serviceaccount:im-2-ns:im";
    private const string Key = "shared-key";
    private static readonly RsaSecurityKey ClusterKey = new(RSA.Create(2048)) { KeyId = "k1" };

    public TenantServiceCallerAuthorizerTests() => Environment.SetEnvironmentVariable("PartnerDirectoryApiKey", Key);

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        Environment.SetEnvironmentVariable("PartnerDirectoryApiKey", null);
    }

    private static TenantServiceCallerAuthorizer Create(bool allowSharedKey = true) =>
        new(new TenantServiceCallerOptions(
                allowSharedKey,
                [
                    new TenantCallerRegistration { ServiceAccount = ImOne, TenantIds = [1] },
                    new TenantCallerRegistration { ServiceAccount = "system:serviceaccount:im-2-*", TenantIds = [2, 3] }
                ],
                AgentAccessMcpAssertionOptions.Resolve(Cluster, [ImOne, "system:serviceaccount:im-2-*"], "TenantsApi:Callers")),
            new StaticJwks());

    private static string Bearer(string subject, string audience = TenantServiceCallerAuthorizer.Audience) =>
        "Bearer " + new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Cluster,
            Audience = audience,
            Claims = new Dictionary<string, object> { ["sub"] = subject },
            IssuedAt = DateTime.UtcNow,
            NotBefore = DateTime.UtcNow,
            Expires = DateTime.UtcNow.AddMinutes(10),
            SigningCredentials = new SigningCredentials(ClusterKey, SecurityAlgorithms.RsaSha256)
        });

    [Fact]
    public async Task ServiceAccountForItsOwnTenant_IsAllowed() =>
        Assert.Equal(TenantCallerDecision.Allowed, await Create().AuthorizeAsync(Bearer(ImOne), null, null, 1));

    [Fact]
    public async Task ServiceAccountForAnotherTenant_IsForbidden() =>
        Assert.Equal(TenantCallerDecision.Forbidden, await Create().AuthorizeAsync(Bearer(ImOne), null, null, 2));

    [Fact]
    public async Task PrefixRegistration_AllowsOnlyItsListedTenants()
    {
        var sut = Create();
        Assert.Equal(TenantCallerDecision.Allowed, await sut.AuthorizeAsync(Bearer("system:serviceaccount:im-2-ns:im"), null, null, 3));
        Assert.Equal(TenantCallerDecision.Forbidden, await sut.AuthorizeAsync(Bearer("system:serviceaccount:im-2-ns:im"), null, null, 1));
    }

    [Fact]
    public async Task UnregisteredServiceAccount_IsUnauthorized() =>
        Assert.Equal(TenantCallerDecision.Unauthorized,
            await Create().AuthorizeAsync(Bearer("system:serviceaccount:other:x"), null, null, 1));

    [Fact]
    public async Task WrongAudience_IsUnauthorized() =>
        Assert.Equal(TenantCallerDecision.Unauthorized,
            await Create().AuthorizeAsync(Bearer(ImOne, "dfrnt-hub-admin"), null, null, 1));

    [Fact]
    public async Task RefusedBearer_IsNotRescuedByValidKey() =>
        Assert.Equal(TenantCallerDecision.Unauthorized,
            await Create().AuthorizeAsync(Bearer(ImOne, "wrong"), Key, null, 1));

    [Fact]
    public async Task SharedKey_StillWorksByDefault() =>
        Assert.Equal(TenantCallerDecision.Allowed, await Create().AuthorizeAsync(null, Key, null, 99));

    [Fact]
    public async Task SharedKey_RefusedWhenTransitionFlagIsOff() =>
        Assert.Equal(TenantCallerDecision.Unauthorized, await Create(allowSharedKey: false).AuthorizeAsync(null, Key, null, 1));

    private static string TenantKey(int tenantId) => TenantApiKey.Derive(Key, tenantId);

    [Fact]
    public void Derive_MatchesKnownAnswerVector() =>
        Assert.Equal("KbfZhueoZG9YJ4fxrIpvfbFs57B3FWO0nwjUUmsZB38", TenantApiKey.Derive("kat-master-secret", 42));

    [Fact]
    public async Task TenantKey_AllowsItsOwnTenant_EvenWhenSharedKeyIsOff() =>
        Assert.Equal(TenantCallerDecision.Allowed,
            await Create(allowSharedKey: false).AuthorizeAsync(null, null, TenantKey(7), 7));

    [Fact]
    public async Task TenantKey_IsRejectedForAnotherTenant() =>
        Assert.Equal(TenantCallerDecision.Unauthorized, await Create().AuthorizeAsync(null, null, TenantKey(7), 8));

    [Fact]
    public async Task WrongTenantKey_IsNotRescuedBySharedKey() =>
        Assert.Equal(TenantCallerDecision.Unauthorized, await Create().AuthorizeAsync(null, Key, "wrong", 7));

    [Fact]
    public async Task TenantKey_NeverAllowsWhenMasterUnset()
    {
        var key = TenantKey(7);
        Environment.SetEnvironmentVariable("PartnerDirectoryApiKey", null);
        Assert.Equal(TenantCallerDecision.Unauthorized, await Create().AuthorizeAsync(null, null, key, 7));
    }

    [Fact]
    public async Task RefusedBearer_IsNotRescuedByTenantKey() =>
        Assert.Equal(TenantCallerDecision.Unauthorized,
            await Create().AuthorizeAsync(Bearer(ImOne, "wrong"), null, TenantKey(1), 1));

    [Fact]
    public async Task NoCredential_IsUnauthorized() =>
        Assert.Equal(TenantCallerDecision.Unauthorized, await Create().AuthorizeAsync(null, null, null, 1));

    private sealed class StaticJwks : IAgentAccessClusterJwks
    {
        public BaseConfigurationManager? Manager { get; } = new StaticConfigurationManager<OpenIdConnectConfiguration>(
            new OpenIdConnectConfiguration { Issuer = Cluster, SigningKeys = { ClusterKey } });
    }
}
