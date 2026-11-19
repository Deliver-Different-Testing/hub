using Hub.Controllers;
using Hub.Interfaces;
using Hub.Tests.Helpers;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Hub.Tests.Controllers;

public class LogoControllerTests
{
    private readonly ITenantLogoService _logoService;
    private readonly LogoController _controller;

    public LogoControllerTests()
    {
        _logoService = Substitute.For<ITenantLogoService>();
        _controller = new LogoController(_logoService)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
    }

    private static TenantLogoImage Image(string etag) => new(new MemoryStream([1, 2, 3]), etag, null);

    // GetLogo tests
    [Fact]
    public async Task GetLogo_LocalPath_ReturnsIsLocalTrue()
    {
        _logoService.GetLogoUrlAsync().Returns("/images/logo.png");

        var result = await _controller.GetLogo() as JsonResult;

        var value = result!.Value;
        AssertHelper.JsonEquivalent(new { success = true, logoUrl = "/images/logo.png", isLocal = true }, value);
    }

    [Fact]
    public async Task GetLogo_S3Url_ReturnsIsLocalFalse()
    {
        _logoService.GetLogoUrlAsync().Returns("https://s3.amazonaws.com/logo.png");

        var result = await _controller.GetLogo() as JsonResult;

        var value = result!.Value;
        AssertHelper.JsonEquivalent(new { success = true, logoUrl = "https://s3.amazonaws.com/logo.png", isLocal = false }, value);
    }

    [Fact]
    public async Task GetLogo_NullUrl_ReturnsIsLocalFalse()
    {
        _logoService.GetLogoUrlAsync().Returns((string)null!);

        var result = await _controller.GetLogo() as JsonResult;

        var value = result!.Value;
        AssertHelper.JsonEquivalent(new { success = true, logoUrl = (string?)null, isLocal = false }, value);
    }

    [Fact]
    public async Task GetLogo_ServiceThrows_ReturnsFailure()
    {
        _logoService.GetLogoUrlAsync().ThrowsAsync(new Exception("S3 error"));

        var result = await _controller.GetLogo() as JsonResult;

        var value = result!.Value;
        AssertHelper.JsonEquivalent(new { success = false, message = "Error retrieving logo", logoUrl = "/images/DFRNT_HorizLogo_RGB.png" }, value);
    }

    // LogoExists tests
    [Fact]
    public async Task LogoExists_Exists_ReturnsTrue()
    {
        _logoService.LogoExistsAsync().Returns(true);

        var result = await _controller.LogoExists() as JsonResult;

        AssertHelper.JsonEquivalent(new { success = true, exists = true }, result!.Value);
    }

    [Fact]
    public async Task LogoExists_NotExists_ReturnsFalse()
    {
        _logoService.LogoExistsAsync().Returns(false);

        var result = await _controller.LogoExists() as JsonResult;

        AssertHelper.JsonEquivalent(new { success = true, exists = false }, result!.Value);
    }

    [Fact]
    public async Task LogoExists_Throws_ReturnsFailure()
    {
        _logoService.LogoExistsAsync().ThrowsAsync(new Exception("error"));

        var result = await _controller.LogoExists() as JsonResult;

        AssertHelper.JsonEquivalent(new { success = false, exists = false }, result!.Value);
    }

    // ClearCache tests
    [Fact]
    public void ClearCache_Success_ReturnsOk()
    {
        var result = _controller.ClearCache() as JsonResult;

        AssertHelper.JsonEquivalent(new { success = true, message = "Cache cleared successfully" }, result!.Value);
    }

    [Fact]
    public void ClearCache_Throws_ReturnsFailure()
    {
        _logoService.When(s => s.ClearCache()).Throw(new Exception("error"));

        var result = _controller.ClearCache() as JsonResult;

        AssertHelper.JsonEquivalent(new { success = false, message = "Error clearing cache" }, result!.Value);
    }

    // GetLogoImage tests
    [Fact]
    public async Task GetLogoImage_MatchingVersion_IsImmutablyCached()
    {
        _logoService.GetLogoETagAsync().Returns("abc");
        _logoService.OpenLogoImageAsync().Returns(Image("abc"));

        var result = await _controller.GetLogoImage("abc");

        var file = Assert.IsType<FileStreamResult>(result);
        Assert.Equal("image/png", file.ContentType);
        Assert.Equal("\"abc\"", file.EntityTag!.Tag.Value);
        Assert.Equal("public, max-age=31536000, immutable", _controller.Response.Headers.CacheControl.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("stale")]
    public async Task GetLogoImage_MissingOrStaleVersion_IsCachedBriefly(string? v)
    {
        _logoService.GetLogoETagAsync().Returns("abc");
        _logoService.OpenLogoImageAsync().Returns(Image("abc"));

        var result = await _controller.GetLogoImage(v);

        Assert.IsType<FileStreamResult>(result);
        Assert.Equal("public, max-age=300", _controller.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task GetLogoImage_IfNoneMatchEqualsETag_Returns304WithoutOpeningTheObject()
    {
        _logoService.GetLogoETagAsync().Returns("abc");
        _controller.Request.Headers.IfNoneMatch = "\"abc\"";

        var result = await _controller.GetLogoImage("abc");

        Assert.Equal(StatusCodes.Status304NotModified, Assert.IsType<StatusCodeResult>(result).StatusCode);
        Assert.Equal("\"abc\"", _controller.Response.Headers.ETag.ToString());
        await _logoService.DidNotReceive().OpenLogoImageAsync();
    }

    [Fact]
    public async Task GetLogoImage_NoLogo_RedirectsToFallback()
    {
        _logoService.GetLogoETagAsync().Returns((string?)null);

        var result = await _controller.GetLogoImage("abc");

        var redirect = Assert.IsType<RedirectResult>(result);
        Assert.Equal("/images/DFRNT_HorizLogo_RGB.png", redirect.Url);
        Assert.False(redirect.Permanent);
    }

    [Fact]
    public async Task GetLogoImage_ObjectVanishesAfterETagLookup_RedirectsToFallback()
    {
        _logoService.GetLogoETagAsync().Returns("abc");
        _logoService.OpenLogoImageAsync().Returns((TenantLogoImage?)null);

        var result = await _controller.GetLogoImage("abc");

        Assert.IsType<RedirectResult>(result);
    }

    [Fact]
    public async Task GetLogoImage_ServiceThrows_RedirectsToFallback()
    {
        _logoService.GetLogoETagAsync().ThrowsAsync(new Exception("s3"));

        Assert.IsType<RedirectResult>(await _controller.GetLogoImage("abc"));
    }
}
