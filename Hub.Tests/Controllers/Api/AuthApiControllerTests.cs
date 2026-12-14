using Hub.Controllers.Api;
using Hub.Interfaces;
using Hub.Tests.Helpers;
using Hub.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Routing;
using NSubstitute;
using static Hub.Tests.Helpers.ApiControllerTestHelpers;

namespace Hub.Tests.Controllers.Api;

public class AuthApiControllerTests
{
    private static (AuthApiController Controller, IAccountService Service) Create()
    {
        var service = Substitute.For<IAccountService>();
        var controller = new AuthApiController(service);
        ControllerTestBase.SetupHttpContext(controller, ClaimsPrincipalFactory.CreateAnonymous());
        controller.Url = new UrlHelper(new ActionContext(
            controller.HttpContext, new Microsoft.AspNetCore.Routing.RouteData(), new ActionDescriptor()));
        return (controller, service);
    }

    private static LoginViewModel Model(string? returnUrl = null) =>
        new() { Email = "staff@test.com", Password = "TestPassword1!", ReturnUrl = returnUrl };

    private static (AuthApiController Controller, IAccountService Service) CreateLimited()
    {
        var service = Substitute.For<IAccountService>();
        var controller = new AuthApiController(service, new Hub.Features.RateLimiting.AuthAttemptLimiter());
        ControllerTestBase.SetupHttpContext(controller, ClaimsPrincipalFactory.CreateAnonymous());
        return (controller, service);
    }

    [Fact]
    public async Task Login_TooManyFailuresForOneEmail_Returns429WithRetryAfter_OtherEmailsStillWork()
    {
        var (controller, service) = CreateLimited();
        service.LoginAsync(null!, null!, null).ReturnsForAnyArgs(AuthResult.Failure("no"));
        for (var i = 0; i < Hub.Features.RateLimiting.HubRateLimiting.LoginPerEmail; i++) await controller.Login(Model());

        var blocked = Assert.IsType<ObjectResult>(await controller.Login(Model()));
        Assert.Equal(429, blocked.StatusCode);
        Assert.True(int.Parse(controller.Response.Headers.RetryAfter.ToString()) >= 1);

        var other = await controller.Login(new LoginViewModel { Email = "other@test.com", Password = "x" });
        Assert.Equal(400, Assert.IsType<BadRequestObjectResult>(other).StatusCode);
    }

    [Fact]
    public async Task Login_Success_ClearsTheFailureCount()
    {
        var (controller, service) = CreateLimited();
        service.LoginAsync(null!, null!, null).ReturnsForAnyArgs(AuthResult.Failure("no"));
        for (var i = 0; i < Hub.Features.RateLimiting.HubRateLimiting.LoginPerEmail - 1; i++) await controller.Login(Model());
        service.LoginAsync(null!, null!, null).ReturnsForAnyArgs(AuthResult.Redirect("/"));
        await controller.Login(Model());
        service.LoginAsync(null!, null!, null).ReturnsForAnyArgs(AuthResult.Failure("no"));

        Assert.IsType<BadRequestObjectResult>(await controller.Login(Model()));
    }

    [Fact]
    public async Task ForgotPassword_SixthRequestForOneEmailInAnHour_Returns429()
    {
        var (controller, service) = CreateLimited();
        for (var i = 0; i < Hub.Features.RateLimiting.HubRateLimiting.ResetPerEmail; i++)
        {
            Assert.IsType<OkObjectResult>(await controller.ForgotPassword(new ForgotPasswordViewModel { Email = "a@x.com" }));
        }

        var blocked = Assert.IsType<ObjectResult>(await controller.ForgotPassword(new ForgotPasswordViewModel { Email = "A@x.com" }));
        Assert.Equal(429, blocked.StatusCode);
        await service.Received(Hub.Features.RateLimiting.HubRateLimiting.ResetPerEmail)
            .ForgotPasswordAsync(Arg.Any<string>(), Arg.Any<string>());
    }

    [Fact]
    public async Task ResetPassword_FifthFailedTryOnACode_BlocksFurtherTries()
    {
        var (controller, service) = CreateLimited();
        service.ResetPasswordAsync(null!, null!).ReturnsForAnyArgs(AuthResult.Failure("expired"));
        var model = new ResetPasswordViewModel { Code = "guess", Password = "Abcdef1!x", ConfirmPassword = "Abcdef1!x" };
        for (var i = 0; i < Hub.Features.RateLimiting.HubRateLimiting.ResetCodeTries; i++) await controller.ResetPassword(model);

        Assert.Equal(429, Assert.IsType<ObjectResult>(await controller.ResetPassword(model)).StatusCode);
    }

    [Fact]
    public async Task ValidateResetCode_ManyDifferentGuessesFromOneAddress_Returns429()
    {
        var (controller, service) = CreateLimited();
        service.GetResetEmailAsync(null!).ReturnsForAnyArgs((string?)null);
        for (var i = 0; i < Hub.Features.RateLimiting.HubRateLimiting.ResetCodeTriesPerAddress; i++)
            await controller.ValidateResetCode("guess" + i);

        Assert.Equal(429, Assert.IsType<ObjectResult>(await controller.ValidateResetCode("fresh")).StatusCode);
    }

    [Fact]
    public async Task ResetPassword_ManyDifferentGuessesFromOneAddress_Returns429()
    {
        var (controller, service) = CreateLimited();
        service.ResetPasswordAsync(null!, null!).ReturnsForAnyArgs(AuthResult.Failure("expired"));
        for (var i = 0; i < Hub.Features.RateLimiting.HubRateLimiting.ResetCodeTriesPerAddress; i++)
            await controller.ResetPassword(new ResetPasswordViewModel { Code = "guess" + i, Password = "Abcdef1!x", ConfirmPassword = "Abcdef1!x" });

        var fresh = new ResetPasswordViewModel { Code = "fresh", Password = "Abcdef1!x", ConfirmPassword = "Abcdef1!x" };
        Assert.Equal(429, Assert.IsType<ObjectResult>(await controller.ResetPassword(fresh)).StatusCode);
    }

    [Fact]
    public void AuthViewModels_RejectOversizeEmailAndCode()
    {
        static bool Valid(object m) => System.ComponentModel.DataAnnotations.Validator.TryValidateObject(
            m, new System.ComponentModel.DataAnnotations.ValidationContext(m), [], true);
        var longEmail = new string('a', 250) + "@x.com";

        Assert.False(Valid(new LoginViewModel { Email = longEmail, Password = "x" }));
        Assert.False(Valid(new ForgotPasswordViewModel { Email = longEmail }));
        Assert.False(Valid(new ResetPasswordViewModel { Code = new string('c', 65), Password = "Abcdef1!x", ConfirmPassword = "Abcdef1!x" }));
        Assert.True(Valid(new ResetPasswordViewModel { Code = new string('c', 64), Password = "Abcdef1!x", ConfirmPassword = "Abcdef1!x" }));
    }

    // ---- login ----

    [Fact]
    public async Task Login_Success_Returns200WithRedirectUrl()
    {
        var (controller, service) = Create();
        service.LoginAsync(null!, null!, null).ReturnsForAnyArgs(AuthResult.Redirect("/"));

        var body = Body<RedirectResponse>(await controller.Login(Model()), 200);

        Assert.Equal("/", body.RedirectUrl);
    }

    [Fact]
    public async Task Login_Failure_Returns400WithError()
    {
        var (controller, service) = Create();
        service.LoginAsync(null!, null!, null).ReturnsForAnyArgs(AuthResult.Failure("The email or password is incorrect. Check them and try again."));

        var body = Body<ApiError>(await controller.Login(Model()), 400);

        Assert.Equal("The email or password is incorrect. Check them and try again.", body.Error);
    }

    [Fact]
    public async Task Login_LocalReturnUrl_IsPassedToTheService()
    {
        var (controller, service) = Create();
        service.LoginAsync(null!, null!, null).ReturnsForAnyArgs(AuthResult.Redirect("/x"));
        var model = Model("/connect/authorize?client_id=dfrnt-claude&state=abc");

        await controller.Login(model);

        await service.Received(1).LoginAsync(
            controller.HttpContext, model, "/connect/authorize?client_id=dfrnt-claude&state=abc");
    }

    [Theory]
    [InlineData("https://evil.example.test/")]
    [InlineData("//evil.example.test/path")]
    [InlineData("/\\evil.example.test")]
    [InlineData("javascript:alert(1)")]
    [InlineData("")]
    [InlineData(null)]
    public async Task Login_ReturnUrlsThatLeaveHub_AreDroppedBeforeTheService(string? returnUrl)
    {
        var (controller, service) = Create();
        service.LoginAsync(null!, null!, null).ReturnsForAnyArgs(AuthResult.Redirect("/"));
        var model = Model(returnUrl);

        await controller.Login(model);

        await service.Received(1).LoginAsync(controller.HttpContext, model, null);
    }

    // ---- logout ----

    [Fact]
    public async Task Logout_SignsOutAndReturnsLoginUrl()
    {
        var (controller, service) = Create();

        var body = Body<RedirectResponse>(await controller.Logout(), 200);

        Assert.Equal("/Account/Login", body.RedirectUrl);
        await service.Received(1).SignOutAsync(controller.HttpContext);
    }

    // ---- forgot password ----

    [Theory]
    [InlineData(ForgotPasswordOutcome.Sent)]
    [InlineData(ForgotPasswordOutcome.UserNotFound)]
    [InlineData(ForgotPasswordOutcome.ContactValidationFailed)]
    public async Task ForgotPassword_EveryOutcomeButCaptcha_Returns200Empty(ForgotPasswordOutcome outcome)
    {
        var (controller, service) = Create();
        service.ForgotPasswordAsync("staff@test.com", "tok").Returns(outcome);

        var result = await controller.ForgotPassword(
            new ForgotPasswordViewModel { Email = "staff@test.com", RecaptchaToken = "tok" });

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Equal("{}", System.Text.Json.JsonSerializer.Serialize(ok.Value));
    }

    [Fact]
    public async Task ForgotPassword_CaptchaFailed_Returns400()
    {
        var (controller, service) = Create();
        service.ForgotPasswordAsync("staff@test.com", "tok").Returns(ForgotPasswordOutcome.CaptchaFailed);

        var body = Body<ApiError>(
            await controller.ForgotPassword(new ForgotPasswordViewModel { Email = "staff@test.com", RecaptchaToken = "tok" }),
            400);

        Assert.Equal("Couldn't confirm you're not a robot. Try again.", body.Error);
    }

    // ---- reset password ----

    [Fact]
    public async Task ValidateResetCode_Valid_ReturnsEmail()
    {
        var (controller, service) = Create();
        service.GetResetEmailAsync("abc").Returns("reset@test.com");

        var body = Body<ResetCodeResponse>(await controller.ValidateResetCode("abc"), 200);

        Assert.Equal("reset@test.com", body.Email);
    }

    [Fact]
    public async Task ValidateResetCode_Invalid_Returns404()
    {
        var (controller, service) = Create();
        service.GetResetEmailAsync("bad").Returns((string?)null);

        Body<ApiError>(await controller.ValidateResetCode("bad"), 404);
    }

    [Fact]
    public async Task ResetPassword_Success_Returns200WithRedirectUrl()
    {
        var (controller, service) = Create();
        service.ResetPasswordAsync(null!, null!).ReturnsForAnyArgs(AuthResult.Redirect("/"));

        var body = Body<RedirectResponse>(
            await controller.ResetPassword(new ResetPasswordViewModel { Code = "c", Password = "NewStrong1!" }), 200);

        Assert.Equal("/", body.RedirectUrl);
    }

    [Fact]
    public async Task ResetPassword_Failure_Returns400WithError()
    {
        var (controller, service) = Create();
        service.ResetPasswordAsync(null!, null!)
            .ReturnsForAnyArgs(AuthResult.Failure("This reset link has expired or already been used. Request a new one."));

        var body = Body<ApiError>(
            await controller.ResetPassword(new ResetPasswordViewModel { Code = "c", Password = "NewStrong1!" }), 400);

        Assert.Equal("This reset link has expired or already been used. Request a new one.", body.Error);
    }
}
