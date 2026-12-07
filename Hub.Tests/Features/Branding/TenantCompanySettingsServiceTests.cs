using Hub.Features.Branding;
using Hub.Interfaces;
using Microsoft.Extensions.Caching.Memory;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Hub.Tests.Features.Branding;

public class TenantCompanySettingsServiceTests
{
    private readonly IAuthenticationRepository _master = Substitute.For<IAuthenticationRepository>();
    private readonly ITenantCompanySettingsSource _source = Substitute.For<ITenantCompanySettingsSource>();
    private readonly IMemoryCache _cache = new MemoryCache(new MemoryCacheOptions());

    private TenantCompanySettingsService CreateService() => new(_master, _source, _cache);

    [Fact]
    public async Task UnknownTenantConnection_ReturnsEmptyWithoutReading()
    {
        _master.GetTenantConnectionStringAsync(9).Returns((string?)null);

        var result = await CreateService().GetAsync(9, TestContext.Current.CancellationToken);

        Assert.Equal(TenantCompanySettings.Empty, result);
        await _source.DidNotReceiveWithAnyArgs().ReadAsync(null!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task StoredSettings_AreReturned()
    {
        _master.GetTenantConnectionStringAsync(1).Returns("Server=x;");
        _source.ReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new TenantCompanySettings { CompanyName = "Acme" });

        var result = await CreateService().GetAsync(1, TestContext.Current.CancellationToken);

        Assert.Equal("Acme", result.CompanyName);
    }

    [Fact]
    public async Task NothingStored_ReturnsEmpty()
    {
        _master.GetTenantConnectionStringAsync(1).Returns("Server=x;");
        _source.ReadAsync(null!, TestContext.Current.CancellationToken).ReturnsForAnyArgs((TenantCompanySettings?)null);

        Assert.Equal(TenantCompanySettings.Empty, await CreateService().GetAsync(1, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Result_IsCachedPerTenant()
    {
        _master.GetTenantConnectionStringAsync(1).Returns("Server=x;");
        _source.ReadAsync(null!, TestContext.Current.CancellationToken)
            .ReturnsForAnyArgs(new TenantCompanySettings { CompanyName = "Acme" });
        var service = CreateService();

        await service.GetAsync(1, TestContext.Current.CancellationToken);
        await service.GetAsync(1, TestContext.Current.CancellationToken);

        await _source.ReceivedWithAnyArgs(1).ReadAsync(null!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task SourceFailure_ReturnsEmptyAndIsNotCached()
    {
        _master.GetTenantConnectionStringAsync(1).Returns("Server=x;");
        _source.ReadAsync(null!, TestContext.Current.CancellationToken)
            .ThrowsAsyncForAnyArgs(new InvalidOperationException("db down"));
        var service = CreateService();

        var first = await service.GetAsync(1, TestContext.Current.CancellationToken);
        var second = await service.GetAsync(1, TestContext.Current.CancellationToken);

        Assert.Equal(TenantCompanySettings.Empty, first);
        Assert.Equal(TenantCompanySettings.Empty, second);
        await _source.ReceivedWithAnyArgs(2).ReadAsync(null!, TestContext.Current.CancellationToken);
    }
}
