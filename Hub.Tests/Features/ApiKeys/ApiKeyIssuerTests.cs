using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;
using Hub.Features.ApiKeys;
using Hub.Interfaces;
using Hub.Shared;
using Hub.Tests.Helpers;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

namespace Hub.Tests.Features.ApiKeys;

// Customer API keys carry a jti that matches a tblApiKey row so api can revoke them (spec
// JACOB-CUSTOMER-API-KEY-2026-12-03 s4.2/4.3). Issuing a key revokes the contact's older ones in the same transaction.
[Collection("EnvironmentVariables")]
public class ApiKeyIssuerTests
{
    private const string JwtSecret = "ThisIsASecretKeyForTestingThatMustBeLongEnough123!";
    private const string ClaimsKey = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ApiKeySubject Subject(int contactId = 10, int clientId = 1) =>
        new("booking@customer.test", clientId, contactId, 3, "Server=tenant;Database=T;", "New Zealand Standard Time", "urgent");

    private static (ApiKeyIssuer Issuer, DynamicDespatchDbContext Ctx) Create()
    {
        var ctx = TestDespatchContextFactory.CreateWithSeedData();
        var repo = Substitute.For<IDespatchRepository>();
        repo.FetchSubAccountsAsync(Arg.Any<int>()).Returns("5,6");
        return (new ApiKeyIssuer(ctx, repo), ctx);
    }

    private static (ApiKeyIssuer Issuer, DynamicDespatchDbContext Ctx, FailFirstSaves Failures) CreateWithArmedFailures(int count)
    {
        var failures = new FailFirstSaves(count);
        var ctx = TestDespatchContextFactory.CreateWithSeedData(interceptor: failures);
        var repo = Substitute.For<IDespatchRepository>();
        repo.FetchSubAccountsAsync(Arg.Any<int>()).Returns("5,6");
        var issuer = new ApiKeyIssuer(ctx, repo);
        failures.Armed = true;
        return (issuer, ctx, failures);
    }

    private static async Task WithKeysAsync(Func<Task> body)
    {
        Environment.SetEnvironmentVariable("JWTSecretKey", JwtSecret);
        Environment.SetEnvironmentVariable("ClaimsKey", ClaimsKey);
        Environment.SetEnvironmentVariable("Issuer", "test-issuer");
        Environment.SetEnvironmentVariable("Audience", "test-audience");
        try { await body(); }
        finally
        {
            Environment.SetEnvironmentVariable("JWTSecretKey", null);
            Environment.SetEnvironmentVariable("ClaimsKey", null);
            Environment.SetEnvironmentVariable("Issuer", null);
            Environment.SetEnvironmentVariable("Audience", null);
        }
    }

    [Fact]
    public Task The_token_is_typed_as_an_api_key_and_keeps_the_shared_audience_by_default() => WithKeysAsync(async () =>
    {
        var (issuer, _) = Create();

        var issued = await issuer.IssueAsync(Subject(), "self (Hub)", "Hub", Ct);

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(issued.Token);
        Assert.Equal(JwtTokenKind.ApiKey, jwt.Header.Typ);
        Assert.Equal("test-audience", Assert.Single(jwt.Audiences));
    });

    [Fact]
    public Task A_configured_api_key_audience_replaces_the_shared_one() => WithKeysAsync(async () =>
    {
        Environment.SetEnvironmentVariable("ApiKeyAudience", "dfrnt-api-keys");
        try
        {
            var (issuer, _) = Create();
            var issued = await issuer.IssueAsync(Subject(), "self (Hub)", "Hub", Ct);
            Assert.Equal("dfrnt-api-keys", Assert.Single(new JwtSecurityTokenHandler().ReadJwtToken(issued.Token).Audiences));
        }
        finally
        {
            Environment.SetEnvironmentVariable("ApiKeyAudience", null);
        }
    });

    [Theory]
    [InlineData(null, true)]
    [InlineData("JWT", true)]
    [InlineData(JwtTokenKind.ApiKey, true)]
    [InlineData("dfrnt-service+jwt", false)]
    public void Verifiers_accept_legacy_untyped_keys_but_not_another_kind(string? typ, bool accepted) =>
        Assert.Equal(accepted, JwtTokenKind.IsApiKey(typ));

    [Fact]
    public Task The_token_jti_is_the_id_of_the_row_that_was_inserted() => WithKeysAsync(async () =>
    {
        var (issuer, ctx) = Create();

        var issued = await issuer.IssueAsync(Subject(), "George H", "Configurator", Ct);

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(issued.Token);
        Assert.Equal(issued.ApiKeyId.ToString(), jwt.Id);
        var row = await ctx.TblApiKeys.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(issued.ApiKeyId, row.ApiKeyId);
        Assert.Equal(10, row.ContactId);
        Assert.Equal(1, row.ClientId);
        Assert.Equal("George H", row.CreatedBy);
        Assert.Equal("Configurator", row.CreatedVia);
        Assert.Null(row.RevokedAtUtc);
    });

    [Fact]
    public Task The_encrypted_claims_match_what_the_self_serve_key_always_carried() => WithKeysAsync(async () =>
    {
        var (issuer, _) = Create();

        var issued = await issuer.IssueAsync(Subject(), "self (Hub)", "Hub", Ct);

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(issued.Token);
        Assert.Equal("test-issuer", jwt.Issuer);
        Assert.Contains("test-audience", jwt.Audiences);
        Assert.Equal("booking@customer.test", jwt.Claims.First(c => c.Type is "unique_name" or "name" or System.Security.Claims.ClaimTypes.Name).Value);
        var sc = JsonDocument.Parse(ClaimsCipher.Decrypt(jwt.Claims.First(c => c.Type == "SC").Value, ClaimsKey)).RootElement;
        Assert.Equal("1", sc.GetProperty("ClientId").GetString());
        Assert.Equal("5,6", sc.GetProperty("SubAccounts").GetString());
        Assert.Equal("10", sc.GetProperty("ContactId").GetString());
        Assert.Equal("3", sc.GetProperty("TenantId").GetString());
        Assert.Equal("Server=tenant;Database=T;", sc.GetProperty("Connection").GetString());
        Assert.Equal("New Zealand Standard Time", sc.GetProperty("TimeZone").GetString());
        Assert.Equal("urgent", sc.GetProperty("TenantCode").GetString());
    });

    [Fact]
    public Task Issuing_a_new_key_revokes_the_contacts_open_keys_and_nobody_elses() => WithKeysAsync(async () =>
    {
        var (issuer, ctx) = Create();
        var first = await issuer.IssueAsync(Subject(10), "a", "Hub", Ct);
        var other = await issuer.IssueAsync(Subject(11), "b", "Hub", Ct);

        var second = await issuer.IssueAsync(Subject(10), "George H", "Configurator", Ct);

        var rows = await ctx.TblApiKeys.AsNoTracking().ToDictionaryAsync(r => r.ApiKeyId, Ct);
        Assert.NotNull(rows[first.ApiKeyId].RevokedAtUtc);
        Assert.Equal("George H", rows[first.ApiKeyId].RevokedBy);
        Assert.Null(rows[second.ApiKeyId].RevokedAtUtc);
        Assert.Null(rows[other.ApiKeyId].RevokedAtUtc);
    });

    [Fact]
    public Task An_already_revoked_key_keeps_its_original_revocation() => WithKeysAsync(async () =>
    {
        var (issuer, ctx) = Create();
        var first = await issuer.IssueAsync(Subject(10), "a", "Hub", Ct);
        var revokedAt = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        await ctx.TblApiKeys.Where(r => r.ApiKeyId == first.ApiKeyId)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.RevokedAtUtc, revokedAt).SetProperty(r => r.RevokedBy, "earlier"), Ct);

        await issuer.IssueAsync(Subject(10), "George H", "Configurator", Ct);

        var row = await ctx.TblApiKeys.AsNoTracking().SingleAsync(r => r.ApiKeyId == first.ApiKeyId, Ct);
        Assert.Equal(revokedAt, row.RevokedAtUtc);
        Assert.Equal("earlier", row.RevokedBy);
    });

    [Fact]
    public Task A_deadlock_victim_is_rerun_and_leaves_exactly_one_live_key() => WithKeysAsync(async () =>
    {
        var (issuer, ctx, failures) = CreateWithArmedFailures(1);

        var issued = await issuer.IssueAsync(Subject(), "George H", "Configurator", Ct);

        var row = await ctx.TblApiKeys.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(issued.ApiKeyId, row.ApiKeyId);
        Assert.Equal(0, failures.Remaining);
    });

    [Fact]
    public Task A_deadlock_that_keeps_happening_is_not_swallowed() => WithKeysAsync(async () =>
    {
        var (issuer, _, _) = CreateWithArmedFailures(10);

        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => issuer.IssueAsync(Subject(), "a", "Hub", Ct));
    });

    private sealed class FailFirstSaves(int count) : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public bool Armed { get; set; }
        public int Remaining { get; private set; } = count;

        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData, Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (!Armed || Remaining == 0) return ValueTask.FromResult(result);
            Remaining--;
            throw SqlExceptionFactory.Create(1205);
        }
    }
}
