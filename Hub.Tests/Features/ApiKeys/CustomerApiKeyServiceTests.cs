using Hub.Features.ApiKeys;
using Hub.Interfaces;
using Hub.Models;
using Hub.Repositories;
using Hub.Tests.Helpers;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

namespace Hub.Tests.Features.ApiKeys;

// Configurator -> Hub: make a customer contact's key (spec JACOB-CUSTOMER-API-KEY-2026-12-03 s4.3, decisions 1 and 2).
[Collection("EnvironmentVariables")]
public class CustomerApiKeyServiceTests
{
    private const string JwtSecret = "ThisIsASecretKeyForTestingThatMustBeLongEnough123!";
    private const string ClaimsKey = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Harness(CustomerApiKeyService Service, DynamicDespatchDbContext Despatch);

    private static Harness Create()
    {
        var master = TestMasterContextFactory.CreateWithSeedData();
        var despatch = TestDespatchContextFactory.CreateWithSeedData();
        var despatchRepo = new Repository(despatch, Substitute.For<ITenantService>());
        var service = new CustomerApiKeyService(new AuthenticationRepository(master), despatchRepo,
            new ConnectionStringManager(), new ApiKeyIssuer(despatch, despatchRepo));
        return new Harness(service, despatch);
    }

    private static async Task WithEnvironmentAsync(Func<Task> body)
    {
        var names = new[] { "JWTSecretKey", "ClaimsKey", "Issuer", "Audience", "SQLCredentials" };
        var values = new[] { JwtSecret, ClaimsKey, "test-issuer", "test-audience", "User Id=x;Password=y;" };
        for (var i = 0; i < names.Length; i++) Environment.SetEnvironmentVariable(names[i], values[i]);
        try { await body(); }
        finally { foreach (var n in names) Environment.SetEnvironmentVariable(n, null); }
    }

    [Fact]
    public Task A_contact_with_a_login_gets_a_key_that_books_on_its_home_client() => WithEnvironmentAsync(async () =>
    {
        var h = Create();

        var result = await h.Service.IssueAsync("test", 1, contactId: 3, "george@urgent.test", Ct);

        Assert.Equal(CustomerApiKeyOutcome.Issued, result.Outcome);
        Assert.False(string.IsNullOrEmpty(result.ApiKey));
        Assert.Equal(1, result.HomeClientId);
        Assert.Equal("Test Client", result.HomeClientName);
        var row = await h.Despatch.TblApiKeys.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(result.ApiKeyId, row.ApiKeyId);
        Assert.Equal(3, row.ContactId);
        Assert.Equal("Configurator", row.CreatedVia);
        Assert.Equal("george@urgent.test", row.CreatedBy);
    });

    [Theory]
    [InlineData("second")]
    [InlineData(null)]
    public Task A_host_that_does_not_serve_the_tenant_is_refused(string? hostTenant) => WithEnvironmentAsync(async () =>
    {
        var h = Create();

        var result = await h.Service.IssueAsync(hostTenant, 1, 3, "george@urgent.test", Ct);

        Assert.Equal(CustomerApiKeyOutcome.TenantMismatch, result.Outcome);
        Assert.Empty(await h.Despatch.TblApiKeys.AsNoTracking().ToListAsync(Ct));
    });

    [Fact]
    public Task An_unknown_tenant_is_refused() => WithEnvironmentAsync(async () =>
    {
        var h = Create();

        var result = await h.Service.IssueAsync("test", 999, 3, "george@urgent.test", Ct);

        Assert.Equal(CustomerApiKeyOutcome.TenantMismatch, result.Outcome);
    });

    [Fact]
    public Task A_missing_contact_is_not_found() => WithEnvironmentAsync(async () =>
    {
        var h = Create();

        var result = await h.Service.IssueAsync("test", 1, 12345, "george@urgent.test", Ct);

        Assert.Equal(CustomerApiKeyOutcome.ContactNotFound, result.Outcome);
    });

    [Fact]
    public Task An_inactive_contact_gets_no_key() => WithEnvironmentAsync(async () =>
    {
        var h = Create();
        await h.Despatch.TucClientContacts.Where(c => c.UcctId == 3).ExecuteUpdateAsync(s => s.SetProperty(c => c.Active, false), Ct);

        var result = await h.Service.IssueAsync("test", 1, 3, "george@urgent.test", Ct);

        Assert.Equal(CustomerApiKeyOutcome.Inactive, result.Outcome);
        Assert.Empty(await h.Despatch.TblApiKeys.AsNoTracking().ToListAsync(Ct));
    });

    [Fact]
    public Task A_contact_with_no_email_gets_no_key() => WithEnvironmentAsync(async () =>
    {
        var h = Create();
        await h.Despatch.TucClientContacts.Where(c => c.UcctId == 3).ExecuteUpdateAsync(s => s.SetProperty(c => c.UcctEmail, ""), Ct);

        var result = await h.Service.IssueAsync("test", 1, 3, "george@urgent.test", Ct);

        Assert.Equal(CustomerApiKeyOutcome.NoEmail, result.Outcome);
    });

    [Fact]
    public Task A_contact_with_no_hub_login_gets_no_key() => WithEnvironmentAsync(async () =>
    {
        var h = Create();
        await h.Despatch.TucClientContacts.Where(c => c.UcctId == 3).ExecuteUpdateAsync(s => s.SetProperty(c => c.UcctEmail, "nobody@nowhere.test"), Ct);

        var result = await h.Service.IssueAsync("test", 1, 3, "george@urgent.test", Ct);

        Assert.Equal(CustomerApiKeyOutcome.NoLogin, result.Outcome);
        Assert.Empty(await h.Despatch.TblApiKeys.AsNoTracking().ToListAsync(Ct));
    });

    [Fact]
    public Task A_login_that_belongs_to_another_tenant_is_no_login() => WithEnvironmentAsync(async () =>
    {
        var h = Create();

        // legacy@test.com is a Hub user of tenant 1 only; tenant 2's host asks for the contact with that email.
        var result = await h.Service.IssueAsync("second", 2, 4, "george@urgent.test", Ct);

        Assert.Equal(CustomerApiKeyOutcome.NoLogin, result.Outcome);
    });
}
