using Hub.Features.ApiKeys;
using Hub.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NSubstitute;

namespace Hub.Tests.Features.ApiKeys;

// POST /api/service/customer-api-key: Configurator-only, answers with a working credential
// (spec JACOB-CUSTOMER-API-KEY-2026-12-03 s4.3).
[Collection("EnvironmentVariables")]
public class CustomerApiKeyServiceControllerTests
{
    private const string Key = "configurator-test-key";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly CustomerApiKeyRequest Request = new(1, 3, "George H");

    private static (CustomerApiKeyServiceController Controller, ICustomerApiKeyService Service) Create(
        CustomerApiKeyResult? result = null)
    {
        var service = Substitute.For<ICustomerApiKeyService>();
        service.IssueAsync(Arg.Any<string?>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(result ?? new CustomerApiKeyResult(CustomerApiKeyOutcome.Issued, "the.jwt", Guid.NewGuid(),
                new DateTime(2026, 12, 3, 1, 2, 3, DateTimeKind.Utc), 7, "Neogenomics"));
        var controller = new CustomerApiKeyServiceController(service);
        ControllerTestBase.SetupHttpContext(controller);
        return (controller, service);
    }

    private static async Task WithKeyAsync(string? configured, Func<Task> body)
    {
        Environment.SetEnvironmentVariable(CustomerApiKeyServiceController.KeyVariable, configured);
        try { await body(); }
        finally { Environment.SetEnvironmentVariable(CustomerApiKeyServiceController.KeyVariable, null); }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("wrong-key")]
    public Task A_missing_or_wrong_key_is_401_and_nothing_is_issued(string? presented) => WithKeyAsync(Key, async () =>
    {
        var (controller, service) = Create();

        var result = await controller.Issue(Request, presented, Ct);

        Assert.IsType<UnauthorizedResult>(result);
        await service.DidNotReceiveWithAnyArgs().IssueAsync(default, default, default, default!, default);
    });

    [Fact]
    public Task When_no_key_is_configured_everyone_is_refused() => WithKeyAsync(null, async () =>
    {
        var (controller, _) = Create();

        Assert.IsType<UnauthorizedResult>(await controller.Issue(Request, "anything", Ct));
        Assert.IsType<UnauthorizedResult>(await controller.Issue(Request, null, Ct));
    });

    [Fact]
    public Task The_key_comes_back_once_and_is_never_cacheable() => WithKeyAsync(Key, async () =>
    {
        var (controller, service) = Create();

        var result = await controller.Issue(Request, Key, Ct);

        var ok = Assert.IsType<OkObjectResult>(result);
        var body = Assert.IsType<CustomerApiKeyResponse>(ok.Value);
        Assert.Equal("the.jwt", body.ApiKey);
        Assert.Equal(7, body.HomeClientId);
        Assert.Equal("Neogenomics", body.HomeClientName);
        Assert.Equal("no-store", controller.Response.Headers.CacheControl.ToString());
        await service.Received(1).IssueAsync(Arg.Any<string?>(), 1, 3, "George H", Ct);
    });

    [Theory]
    [InlineData(CustomerApiKeyOutcome.NoLogin, "no_login")]
    [InlineData(CustomerApiKeyOutcome.NoEmail, "no_email")]
    [InlineData(CustomerApiKeyOutcome.Inactive, "inactive")]
    [InlineData(CustomerApiKeyOutcome.NoHomeClient, "no_home_client")]
    public Task A_contact_that_cannot_have_a_key_is_422_with_the_reason(CustomerApiKeyOutcome outcome, string error)
        => WithKeyAsync(Key, async () =>
    {
        var (controller, _) = Create(new CustomerApiKeyResult(outcome));

        var result = await controller.Issue(Request, Key, Ct);

        var refusal = Assert.IsType<UnprocessableEntityObjectResult>(result);
        Assert.Equal(error, Assert.IsType<CustomerApiKeyRefusal>(refusal.Value).Error);
    });

    [Fact]
    public Task A_host_serving_another_tenant_is_403_and_an_unknown_contact_404() => WithKeyAsync(Key, async () =>
    {
        var (mismatch, _) = Create(new CustomerApiKeyResult(CustomerApiKeyOutcome.TenantMismatch));
        var (missing, _) = Create(new CustomerApiKeyResult(CustomerApiKeyOutcome.ContactNotFound));

        Assert.Equal(StatusCodes.Status403Forbidden,
            Assert.IsType<StatusCodeResult>(await mismatch.Issue(Request, Key, Ct)).StatusCode);
        Assert.IsType<NotFoundResult>(await missing.Issue(Request, Key, Ct));
    });

    [Fact]
    public Task A_missing_body_is_a_bad_request_not_a_crash() => WithKeyAsync(Key, async () =>
    {
        var (controller, _) = Create();
        Assert.IsType<BadRequestResult>(await controller.Issue(null!, Key, Ct));
    });

    [Fact]
    public Task An_over_long_requestedBy_is_cut_to_the_column_width() => WithKeyAsync(Key, async () =>
    {
        var (controller, service) = Create();
        await controller.Issue(new CustomerApiKeyRequest(1, 3, new string('x', 400)), Key, Ct);
        await service.Received(1).IssueAsync(Arg.Any<string?>(), 1, 3,
            Arg.Is<string>(s => s.Length == 256), Arg.Any<CancellationToken>());
    });
}
