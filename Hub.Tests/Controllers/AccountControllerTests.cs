using Hub.Controllers;
using Hub.Interfaces;
using Hub.Tests.Helpers;
using Microsoft.AspNetCore.Mvc;
using NSubstitute;

namespace Hub.Tests.Controllers;

[Collection("EnvironmentVariables")]
public class AccountControllerTests
{
    private static (AccountController Controller, IAccountService Service) Create()
    {
        var service = Substitute.For<IAccountService>();
        var controller = new AccountController(service);
        ControllerTestBase.SetupHttpContext(controller, ClaimsPrincipalFactory.CreateAnonymous());
        return (controller, service);
    }

    [Fact]
    public async Task AcceptTenantSwitchToken_Accepted_RedirectsToHome()
    {
        var (controller, service) = Create();
        service.AcceptTenantSwitchTokenAsync(controller.HttpContext, "tok").Returns(true);

        var redirect = Assert.IsType<RedirectResult>(await controller.AcceptTenantSwitchToken("tok"));

        Assert.Equal("/", redirect.Url);
    }

    [Fact]
    public async Task AcceptTenantSwitchToken_Rejected_RedirectsToLogin()
    {
        var (controller, service) = Create();
        service.AcceptTenantSwitchTokenAsync(controller.HttpContext, "tok").Returns(false);

        var redirect = Assert.IsType<RedirectResult>(await controller.AcceptTenantSwitchToken("tok"));

        Assert.Equal("/Account/Login", redirect.Url);
    }

    [Fact]
    public async Task AcceptCourierAppToken_Accepted_RedirectsToThisTenantsAfterHours()
    {
        var (controller, service) = Create();
        service.AcceptCourierAppTokenAsync(controller.HttpContext, "tok").Returns(true);
        Environment.SetEnvironmentVariable("TenantURL", "https://app_name.test.staging.deliverdifferent.com");
        try
        {
            var redirect = Assert.IsType<RedirectResult>(await controller.AcceptCourierAppToken("tok"));

            Assert.Equal("https://afterhours.test.staging.deliverdifferent.com", redirect.Url);
        }
        finally
        {
            Environment.SetEnvironmentVariable("TenantURL", null);
        }
    }

    [Fact]
    public async Task AcceptCourierAppToken_Rejected_RedirectsToLoginWithTheAutoLoginCode()
    {
        var (controller, service) = Create();
        service.AcceptCourierAppTokenAsync(controller.HttpContext, "tok").Returns(false);

        var redirect = Assert.IsType<RedirectResult>(await controller.AcceptCourierAppToken("tok"));

        Assert.Equal("/Account/Login?error=autologin-failed", redirect.Url);
    }
}
