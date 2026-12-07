using Hub.Interfaces;
using Hub.Models.Master;

namespace Hub.Services;

public sealed class TenantService(IAuthenticationRepository authenticationRepository) : ITenantService
{
    public async Task<IReadOnlyList<Tenant>> GetTenantsForUserAsync(int userId) =>
        await authenticationRepository.GetTenantsByUserIdAsync(userId);

    /// <summary>
    /// Gets the current date/time converted to the tenant's timezone.
    /// </summary>
    public async Task<DateTime> GetCurrentTenantTimeAsync(int tenantId)
    {
        var timeZoneId = await authenticationRepository.GetTenantTimeZoneAsync(tenantId);
        var timeZoneInfo = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId ?? "UTC");
        return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, timeZoneInfo);
    }
}
