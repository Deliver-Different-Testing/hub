using Hub.Repositories;
using Hub.Services;
using Hub.Tests.Helpers;

namespace Hub.Tests.Services;

public class TenantServiceTests
{
    private (TenantService service, AuthenticationRepository authRepo) CreateService()
    {
        var context = TestMasterContextFactory.CreateWithSeedData();
        var authRepo = new AuthenticationRepository(context);
        var service = new TenantService(authRepo);
        return (service, authRepo);
    }

    [Fact]
    public async Task GetTenantsForUserAsync_WithTenants_ReturnsTenants()
    {
        var service = CreateService().service;

        var tenants = await service.GetTenantsForUserAsync(1);

        Assert.Equal(2, tenants.Count);
    }

    [Fact]
    public async Task GetTenantsForUserAsync_NoTenants_ReturnsEmpty()
    {
        var service = CreateService().service;

        var tenants = await service.GetTenantsForUserAsync(999);

        Assert.Empty(tenants);
    }

    [Fact]
    public async Task GetCurrentTenantTimeAsync_ValidTenant_ReturnsConvertedTime()
    {
        var service = CreateService().service;

        var result = await service.GetCurrentTenantTimeAsync(1);

        // Tenant 1 has "New Zealand Standard Time" which is UTC+12/+13
        // The converted time should differ from UTC
        var utcNow = DateTime.UtcNow;
        Assert.NotEqual(utcNow.Hour, result.Hour);
    }

    [Fact]
    public async Task GetCurrentTenantTimeAsync_UnknownTenant_FallsBackToUtc()
    {
        var service = CreateService().service;

        // Tenant 999 doesn't exist, GetTenantTimeZoneAsync returns null, falls back to "UTC"
        var result = await service.GetCurrentTenantTimeAsync(999);

        var utcNow = DateTime.UtcNow;
        Assert.True(Math.Abs((result - utcNow).TotalSeconds) < 5);
    }
}
