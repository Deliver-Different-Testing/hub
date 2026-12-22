using System.Security.Claims;
using System.Security.Cryptography;
using Hub.Features.AgentAccess.Gate;
using Hub.Features.AgentAccess.Keys;
using Hub.Features.ChatToken;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Hub.Tests.Features.ChatToken;

public sealed class ChatTokenMinterTests
{
    private static readonly Uri Issuer = new("https://hub.example.deliverdifferent.com/");
    private static readonly RsaSecurityKey SigningKey = new(RSA.Create(2048)) { KeyId = "sig-1" };

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static AgentAccessKeyHolder Keys(bool persistent) =>
        new(new AgentAccessBootstrapResult(
            new AgentAccessKeys([SigningKey], [new RsaSecurityKey(RSA.Create(2048))]),
            Issuer,
            new AgentAccessKeyState(persistent, "test", "sig-1", "enc-1")));

    private static ClaimsPrincipal User(string? userId = "42", string? tenantId = "7") =>
        new(new ClaimsIdentity(
            new[]
            {
                userId is null ? null : new Claim("UserID", userId),
                tenantId is null ? null : new Claim("CurrentTenantID", tenantId),
                new Claim("FirstName", "Pat"),
                new Claim("Surname", " Lee "),
                new Claim(ClaimTypes.Name, "pat@example.com")
            }.OfType<Claim>(),
            "test", ClaimTypes.Name, ClaimTypes.Role));

    private static ChatTokenMinter Minter(bool persistent = true, Uri? issuer = null, ChatTokenOptions? options = null) =>
        new(Keys(persistent), new AgentAccessIssuer(issuer ?? Issuer), options ?? new ChatTokenOptions { Enabled = true },
            new FixedClock(new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero)));

    private static async Task<TokenValidationResult> Validate(string token, string audience = "mc-chat") =>
        await new JsonWebTokenHandler().ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = "https://hub.example.deliverdifferent.com",
            ValidAudience = audience,
            IssuerSigningKey = SigningKey,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ValidateLifetime = false
        });

    [Fact]
    public async Task A_signed_in_user_gets_a_token_the_issuers_published_key_verifies()
    {
        var result = Minter().Mint(User());

        Assert.NotNull(result);
        var validated = await Validate(result.Token);
        Assert.True(validated.IsValid);
        var jwt = (JsonWebToken)validated.SecurityToken;
        Assert.Equal("sig-1", jwt.Kid);
        Assert.Equal(("42", "7", "Pat Lee", "pat@example.com"),
            (jwt.Subject, jwt.GetClaim("tenant_id").Value, jwt.GetClaim("name").Value, jwt.GetClaim("email").Value));
        Assert.False(string.IsNullOrEmpty(jwt.Id));
        Assert.Equal(new DateTime(2026, 12, 15, 0, 5, 0, DateTimeKind.Utc), result.ExpiresAtUtc);
    }

    [Fact]
    public async Task A_token_for_another_audience_is_not_valid_for_the_chat_host()
    {
        var result = Minter(options: new ChatTokenOptions { Enabled = true, Audience = "something-else" }).Mint(User());

        Assert.False((await Validate(result!.Token)).IsValid);
    }

    [Fact]
    public void The_lifetime_is_capped()
    {
        var result = Minter(options: new ChatTokenOptions { Enabled = true, LifetimeMinutes = 600 }).Mint(User());

        Assert.Equal(new DateTime(2026, 12, 15, 0, ChatTokenOptions.MaxLifetimeMinutes, 0, DateTimeKind.Utc), result!.ExpiresAtUtc);
    }

    [Fact]
    public void No_token_without_a_user_a_tenant_persistent_keys_or_an_issuer()
    {
        Assert.Null(Minter().Mint(User(userId: null)));
        Assert.Null(Minter().Mint(User(tenantId: null)));
        Assert.Null(Minter().Mint(User(tenantId: "0")));
        Assert.Null(Minter(persistent: false).Mint(User()));
        Assert.Null(new ChatTokenMinter(Keys(true), new AgentAccessIssuer(null), new ChatTokenOptions { Enabled = true }, TimeProvider.System).Mint(User()));
    }
}
