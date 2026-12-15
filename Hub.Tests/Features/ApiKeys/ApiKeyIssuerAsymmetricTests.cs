using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography;
using Hub.Features.AgentAccess.Keys;
using Hub.Features.ApiKeys;
using Hub.Interfaces;
using Hub.Shared;
using Hub.Tests.Helpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;

namespace Hub.Tests.Features.ApiKeys;

[Collection("EnvironmentVariables")]
public class ApiKeyIssuerAsymmetricTests : IDisposable
{
    private const string JwtSecret = "ThisIsASecretKeyForTestingThatMustBeLongEnough123!";
    private const string ClaimsKey = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ApiKeyIssuerAsymmetricTests()
    {
        Environment.SetEnvironmentVariable("JWTSecretKey", JwtSecret);
        Environment.SetEnvironmentVariable("ClaimsKey", ClaimsKey);
        Environment.SetEnvironmentVariable("Issuer", "test-issuer");
        Environment.SetEnvironmentVariable("Audience", "test-audience");
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        foreach (var name in new[]
                 {
                     "JWTSecretKey", "ClaimsKey", "Issuer", "Audience",
                     ApiKeySigning.AsymmetricSetting, ApiKeySigning.OmitConnectionSetting
                 })
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    private static ApiKeySubject Subject() =>
        new("booking@customer.test", 1, 10, 3, "Server=tenant;Database=T;", "New Zealand Standard Time", "urgent");

    private static RsaSecurityKey NewKey(string kid) => new(RSA.Create(2048)) { KeyId = kid };

    private static AgentAccessKeyHolder Holder(RsaSecurityKey key, bool persistent = true) =>
        new(new AgentAccessBootstrapResult(
            new AgentAccessKeys([key], [NewKey("enc")]), null, new AgentAccessKeyState(persistent, "test", key.KeyId)));

    private static ApiKeyIssuer Issuer(AgentAccessKeyHolder? holder)
    {
        var repo = Substitute.For<IDespatchRepository>();
        repo.FetchSubAccountsAsync(Arg.Any<int>()).Returns("5,6");
        return new ApiKeyIssuer(TestDespatchContextFactory.CreateWithSeedData(), repo, holder);
    }

    [Fact]
    public async Task FlagOff_StillSignsHs256_EvenWithKeysAvailable()
    {
        var issued = await Issuer(Holder(NewKey("k1"))).IssueAsync(Subject(), "t", "Hub", Ct);

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(issued.Token);
        Assert.Equal(SecurityAlgorithms.HmacSha256, jwt.Header.Alg);
        Assert.Null(jwt.Header.Kid);
    }

    [Fact]
    public async Task FlagOn_SignsRs256WithKid_AndVerifiesAgainstThePublishedJwks()
    {
        Environment.SetEnvironmentVariable(ApiKeySigning.AsymmetricSetting, "true");
        var key = NewKey("kid-1");
        var holder = Holder(key);

        var issued = await Issuer(holder).IssueAsync(Subject(), "t", "Hub", Ct);

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(issued.Token);
        Assert.Equal(SecurityAlgorithms.RsaSha256, jwt.Header.Alg);
        Assert.Equal("kid-1", jwt.Header.Kid);
        Assert.Equal(JwtTokenKind.ApiKey, jwt.Header.Typ);

        var jwks = ApiKeySigning.PublicJwks(holder);
        var published = Assert.Single(jwks.Keys);
        Assert.Equal("kid-1", published.Kid);
        Assert.Equal("RS256", published.Alg);
        Assert.Null(published.D);

        new JwtSecurityTokenHandler().ValidateToken(issued.Token, new TokenValidationParameters
        {
            ValidateIssuer = false,
            ValidateAudience = false,
            ValidateLifetime = false,
            IssuerSigningKeys = jwks.Keys,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256]
        }, out _);
    }

    [Fact]
    public async Task FlagOn_ButKeysNotPersistent_FallsBackToHs256()
    {
        Environment.SetEnvironmentVariable(ApiKeySigning.AsymmetricSetting, "true");

        var issued = await Issuer(Holder(NewKey("k"), persistent: false)).IssueAsync(Subject(), "t", "Hub", Ct);

        Assert.Equal(SecurityAlgorithms.HmacSha256, new JwtSecurityTokenHandler().ReadJwtToken(issued.Token).Header.Alg);
    }

    [Fact]
    public async Task FlagOn_WithoutAHolder_FallsBackToHs256()
    {
        Environment.SetEnvironmentVariable(ApiKeySigning.AsymmetricSetting, "true");

        var issued = await Issuer(null).IssueAsync(Subject(), "t", "Hub", Ct);

        Assert.Equal(SecurityAlgorithms.HmacSha256, new JwtSecurityTokenHandler().ReadJwtToken(issued.Token).Header.Alg);
    }

    private static string DecryptedClaims(string token)
    {
        var sc = new JwtSecurityTokenHandler().ReadJwtToken(token).Claims.Single(c => c.Type == "SC").Value;
        return ClaimsCipher.Decrypt(sc, ClaimsKey);
    }

    [Fact]
    public async Task Connection_IsCarriedByDefault_AndDroppedOnlyBehindItsFlag()
    {
        var kept = await Issuer(null).IssueAsync(Subject(), "t", "Hub", Ct);
        Assert.Contains("\"Connection\"", DecryptedClaims(kept.Token));

        Environment.SetEnvironmentVariable(ApiKeySigning.OmitConnectionSetting, "true");
        var dropped = await Issuer(null).IssueAsync(Subject(), "t", "Hub", Ct);
        Assert.DoesNotContain("Connection", DecryptedClaims(dropped.Token));
        Assert.Contains("\"TenantId\"", DecryptedClaims(dropped.Token));
    }

    [Fact]
    public void JwksController_Returns404WhenOffAndPublicKeysWhenOn()
    {
        var holder = Holder(NewKey("kid-9"));
        var controller = new Hub.Features.ApiKeys.ApiKeyJwksController(holder);

        Assert.IsType<NotFoundResult>(controller.Get());

        Environment.SetEnvironmentVariable(ApiKeySigning.AsymmetricSetting, "true");
        var ok = Assert.IsType<ContentResult>(controller.Get());
        Assert.Contains("kid-9", ok.Content);
        Assert.DoesNotContain("\"d\"", ok.Content);
    }
}
