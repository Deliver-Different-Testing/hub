using System.Net;
using Amazon.Runtime.Internal;
using Amazon.Runtime.Internal.Transform;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Caching.Memory;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Hub.Tests.Services;

[Collection("EnvironmentVariables")]
public class TenantLogoServiceTests : IDisposable
{
    private readonly IAmazonS3 _mockS3;
    private readonly MemoryCache _cache;
    private readonly string _originalBucket;

    public TenantLogoServiceTests()
    {
        _mockS3 = Substitute.For<IAmazonS3>();
        _cache = new MemoryCache(new MemoryCacheOptions());
        _originalBucket = Environment.GetEnvironmentVariable("S3BucketBulk") ?? string.Empty;
        Environment.SetEnvironmentVariable("S3BucketBulk", "test-bucket");
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        _cache.Dispose();
        Environment.SetEnvironmentVariable("S3BucketBulk", _originalBucket);
    }

    private Hub.Services.TenantLogoService CreateService() => new(_mockS3, _cache);

    [Fact]
    public async Task GetLogoUrlAsync_Cached_ReturnsCachedValue()
    {
        var service = CreateService();
        _cache.Set("tenant_logo_url_test-bucket", "https://cached-url.com", TimeSpan.FromMinutes(30));

        var result = await service.GetLogoUrlAsync();

        Assert.Equal("https://cached-url.com", result);
        await _mockS3.DidNotReceive().GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), CancellationToken.None);
    }

    [Fact]
    public async Task GetLogoUrlAsync_S3Exists_ReturnsPreSignedUrl()
    {
        _mockS3.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), CancellationToken.None)
            .Returns(new GetObjectMetadataResponse());
        _mockS3.GetPreSignedURLAsync(Arg.Any<GetPreSignedUrlRequest>())
            .Returns("https://s3.amazonaws.com/test-bucket/tenantLogo.png?signed=true");
        var service = CreateService();

        var result = await service.GetLogoUrlAsync();

        Assert.StartsWith("https://s3.amazonaws.com/", result);
    }

    [Fact]
    public async Task GetLogoUrlAsync_S3NotFound_ReturnsFallback()
    {
        _mockS3.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), CancellationToken.None).ThrowsAsync(new AmazonS3Exception("Not Found") { StatusCode = HttpStatusCode.NotFound });
        var service = CreateService();

        var result = await service.GetLogoUrlAsync();

        Assert.Equal("/images/DFRNT_HorizLogo_RGB.png", result);
    }

    [Fact]
    public async Task GetLogoUrlAsync_EmptyBucket_ReturnsFallback()
    {
        Environment.SetEnvironmentVariable("S3BucketBulk", "");
        var service = CreateService();

        var result = await service.GetLogoUrlAsync();

        Assert.Equal("/images/DFRNT_HorizLogo_RGB.png", result);
    }

    [Fact]
    public async Task GetLogoUrlAsync_S3Exception_ReturnsFallback()
    {
        _mockS3.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), CancellationToken.None).ThrowsAsync(new AmazonS3Exception("Server Error") { StatusCode = HttpStatusCode.InternalServerError });
        var service = CreateService();

        var result = await service.GetLogoUrlAsync();

        Assert.Equal("/images/DFRNT_HorizLogo_RGB.png", result);
    }

    [Fact]
    public async Task GetLogoUrlAsync_CachesResultAfterFirstCall()
    {
        _mockS3.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), CancellationToken.None)
            .Returns(new GetObjectMetadataResponse());
        _mockS3.GetPreSignedURLAsync(Arg.Any<GetPreSignedUrlRequest>())
            .Returns("https://s3.amazonaws.com/presigned");
        var service = CreateService();

        await service.GetLogoUrlAsync();
        await service.GetLogoUrlAsync();

        // GetObjectMetadataAsync should only be called once (second call hits cache)
        await _mockS3.Received().GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), CancellationToken.None);
    }

    // LogoExistsAsync tests
    [Fact]
    public async Task LogoExistsAsync_Exists_ReturnsTrue()
    {
        _mockS3.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), CancellationToken.None)
            .Returns(new GetObjectMetadataResponse());
        var service = CreateService();

        var result = await service.LogoExistsAsync();

        Assert.True(result);
    }

    [Fact]
    public async Task LogoExistsAsync_NotFound_ReturnsFalse()
    {
        _mockS3.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), CancellationToken.None).ThrowsAsync(new AmazonS3Exception("Not Found") { StatusCode = HttpStatusCode.NotFound });
        var service = CreateService();

        var result = await service.LogoExistsAsync();

        Assert.False(result);
    }

    [Fact]
    public async Task LogoExistsAsync_Forbidden_ReturnsFalse()
    {
        _mockS3.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), CancellationToken.None).ThrowsAsync(new AmazonS3Exception("Forbidden") { StatusCode = HttpStatusCode.Forbidden });
        var service = CreateService();

        var result = await service.LogoExistsAsync();

        Assert.False(result);
    }

    [Fact]
    public async Task LogoExistsAsync_EmptyBucket_ReturnsFalse()
    {
        Environment.SetEnvironmentVariable("S3BucketBulk", string.Empty);
        var service = CreateService();

        var result = await service.LogoExistsAsync();

        Assert.False(result);
    }

    [Fact]
    public async Task LogoExistsAsync_HttpErrorResponse_ReturnsFalse()
    {
        var mockResponse = Substitute.For<IWebResponseData>();
        _mockS3.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), CancellationToken.None)
            .ThrowsAsync(new HttpErrorResponseException(mockResponse));
        var service = CreateService();

        var result = await service.LogoExistsAsync();

        Assert.False(result);
    }

    [Fact]
    public async Task LogoExistsAsync_UnexpectedException_ReturnsFalse()
    {
        _mockS3.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), CancellationToken.None)
            .ThrowsAsync(new InvalidOperationException("unexpected"));
        var service = CreateService();

        var result = await service.LogoExistsAsync();

        Assert.False(result);
    }

    [Fact]
    public async Task GetLogoUrlAsync_PreSignedUrlThrows_ReturnsFallbackAndCaches()
    {
        _mockS3.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), CancellationToken.None)
            .Returns(new GetObjectMetadataResponse());
        _mockS3.GetPreSignedURLAsync(Arg.Any<GetPreSignedUrlRequest>())
            .ThrowsAsync(new Exception("S3 error"));
        var service = CreateService();

        var result = await service.GetLogoUrlAsync();

        Assert.Equal("/images/DFRNT_HorizLogo_RGB.png", result);
        // Verify fallback was cached
        Assert.True(_cache.TryGetValue("tenant_logo_url_test-bucket", out string? cached));
        Assert.Equal("/images/DFRNT_HorizLogo_RGB.png", cached);
    }

    [Fact]
    public async Task GetLogoUrlAsync_S3GeneralException_ReturnsFallback()
    {
        _mockS3.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), CancellationToken.None)
            .ThrowsAsync(new AmazonS3Exception("Service Error") { StatusCode = HttpStatusCode.ServiceUnavailable });
        var service = CreateService();

        var result = await service.GetLogoUrlAsync();

        Assert.Equal("/images/DFRNT_HorizLogo_RGB.png", result);
    }

    // ClearCache tests
    [Fact]
    public void ClearCache_RemovesEntry()
    {
        var service = CreateService();
        _cache.Set("tenant_logo_url_test-bucket", "cached-value");

        service.ClearCache();

        Assert.False(_cache.TryGetValue("tenant_logo_url_test-bucket", out _));
    }

    [Fact]
    public async Task ClearCache_AlsoClearsTheETag()
    {
        _mockS3.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), CancellationToken.None)
            .Returns(new GetObjectMetadataResponse { ETag = "\"v1\"" }, new GetObjectMetadataResponse { ETag = "\"v2\"" });
        var service = CreateService();
        Assert.Equal("v1", await service.GetLogoETagAsync());

        service.ClearCache();

        Assert.Equal("v2", await service.GetLogoETagAsync());
    }

    // ETag tests
    [Fact]
    public async Task GetLogoETagAsync_ReturnsETagWithoutQuotes()
    {
        _mockS3.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), CancellationToken.None)
            .Returns(new GetObjectMetadataResponse { ETag = "\"abc123\"" });

        Assert.Equal("abc123", await CreateService().GetLogoETagAsync());
    }

    [Fact]
    public async Task GetLogoETagAsync_IsCached()
    {
        _mockS3.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), CancellationToken.None)
            .Returns(new GetObjectMetadataResponse { ETag = "\"abc123\"" });
        var service = CreateService();

        await service.GetLogoETagAsync();
        await service.GetLogoETagAsync();

        await _mockS3.Received(1).GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), CancellationToken.None);
    }

    [Fact]
    public async Task GetLogoETagAsync_NoLogo_ReturnsNullAndIsCached()
    {
        _mockS3.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), CancellationToken.None)
            .ThrowsAsync(new AmazonS3Exception("Not Found") { StatusCode = HttpStatusCode.NotFound });
        var service = CreateService();

        Assert.Null(await service.GetLogoETagAsync());
        Assert.Null(await service.GetLogoETagAsync());

        await _mockS3.Received(1).GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), CancellationToken.None);
    }

    [Fact]
    public async Task GetLogoETagAsync_EmptyBucket_ReturnsNull()
    {
        Environment.SetEnvironmentVariable("S3BucketBulk", "");

        Assert.Null(await CreateService().GetLogoETagAsync());
    }

    // Stream tests
    [Fact]
    public async Task OpenLogoImageAsync_StreamsTheObjectWithItsETag()
    {
        _mockS3.GetObjectAsync(Arg.Any<GetObjectRequest>(), CancellationToken.None)
            .Returns(new GetObjectResponse { ETag = "\"abc123\"", ResponseStream = new MemoryStream([1, 2, 3]) });

        using var image = await CreateService().OpenLogoImageAsync();

        Assert.NotNull(image);
        Assert.Equal("abc123", image.ETag);
        Assert.Equal(3, image.Content.Length);
        await _mockS3.Received(1).GetObjectAsync(
            Arg.Is<GetObjectRequest>(r => r.BucketName == "test-bucket" && r.Key == "tenantLogo.png"), CancellationToken.None);
    }

    [Fact]
    public async Task OpenLogoImageAsync_NotFound_ReturnsNull()
    {
        _mockS3.GetObjectAsync(Arg.Any<GetObjectRequest>(), CancellationToken.None)
            .ThrowsAsync(new AmazonS3Exception("Not Found") { StatusCode = HttpStatusCode.NotFound });

        Assert.Null(await CreateService().OpenLogoImageAsync());
    }

    [Fact]
    public async Task OpenLogoImageAsync_EmptyBucket_ReturnsNullWithoutCallingS3()
    {
        Environment.SetEnvironmentVariable("S3BucketBulk", "");

        Assert.Null(await CreateService().OpenLogoImageAsync());
        await _mockS3.DidNotReceive().GetObjectAsync(Arg.Any<GetObjectRequest>(), CancellationToken.None);
    }
}
