using Hub.Interfaces;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Serilog;

namespace Hub.Features.Branding;

/// <summary>The branding columns of a tenant's own tblSetting row. Everything is nullable: NULL means "not set by the tenant".</summary>
public sealed record TenantCompanySettings
{
    public static TenantCompanySettings Empty { get; } = new();

    public string? CompanyName { get; init; }
    public string? CompanyAddressFormat { get; init; }
    public string? CompanyAddress { get; init; }
    public string? CompanyAddressLine1 { get; init; }
    public string? CompanyAddressLine2 { get; init; }
    public string? CompanyAddressLine3 { get; init; }
    public string? CompanyCity { get; init; }
    public string? CompanyRegion { get; init; }
    public string? CompanyPostalCode { get; init; }
    public string? CompanyCountry { get; init; }
    public string? CompanyPhone { get; init; }
    public string? CompanyWebsite { get; init; }
    public string? DocumentFooterText { get; init; }
    public string? DocumentDisclaimerText { get; init; }
    public string? DocumentPaperSize { get; init; }
    public string? AppearanceDefaultsJson { get; init; }
}

public interface ITenantCompanySettingsService
{
    /// <summary>The tenant's own branding settings; <see cref="TenantCompanySettings.Empty"/> when unavailable.</summary>
    Task<TenantCompanySettings> GetAsync(int tenantId, CancellationToken cancellationToken = default);
}

public interface ITenantCompanySettingsSource
{
    /// <summary>The branding columns of the tenant's settings row; null when there is no row or the columns are not migrated yet.</summary>
    Task<TenantCompanySettings?> ReadAsync(string tenantConnectionString, CancellationToken cancellationToken = default);
}

public sealed class TenantCompanySettingsService(
    IAuthenticationRepository master,
    ITenantCompanySettingsSource source,
    IMemoryCache cache) : ITenantCompanySettingsService
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(60);

    public async Task<TenantCompanySettings> GetAsync(int tenantId, CancellationToken cancellationToken = default)
    {
        var key = $"tenant_company_settings_{tenantId}";
        if (cache.TryGetValue(key, out TenantCompanySettings? cached) && cached is not null) return cached;

        try
        {
            var connection = await master.GetTenantConnectionStringAsync(tenantId);
            if (string.IsNullOrEmpty(connection)) return TenantCompanySettings.Empty;

            var credentials = Environment.GetEnvironmentVariable("SQLCredentials") ?? string.Empty;
            var settings = await source.ReadAsync(connection + credentials, cancellationToken) ?? TenantCompanySettings.Empty;
            cache.Set(key, settings, CacheDuration);
            return settings;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Report config is consumed by invoices and reminders; a tenant DB hiccup must degrade to Master Controller values, not fail them.
            Log.Warning(ex, "Could not read branding settings from the database of tenant {TenantId}; using Master Controller values", tenantId);
            return TenantCompanySettings.Empty;
        }
    }
}

/// <summary>Projects only the branding columns, so a tenant where the migration has not run yet fails with SQL 207 and is treated as having no tenant values.</summary>
public sealed class SqlTenantCompanySettingsSource(IConnectionStringManager connectionStringManager, DynamicDespatchDbContext context)
    : ITenantCompanySettingsSource
{
    private const int InvalidColumnName = 207;

    public async Task<TenantCompanySettings?> ReadAsync(string tenantConnectionString, CancellationToken cancellationToken = default)
    {
        connectionStringManager.SetConnectionString(tenantConnectionString);
        try
        {
            return await context.TblSettings
                .AsNoTracking()
                .Select(s => new TenantCompanySettings
                {
                    CompanyName = s.CompanyName,
                    CompanyAddressFormat = s.CompanyAddressFormat,
                    CompanyAddress = s.CompanyAddress,
                    CompanyAddressLine1 = s.CompanyAddressLine1,
                    CompanyAddressLine2 = s.CompanyAddressLine2,
                    CompanyAddressLine3 = s.CompanyAddressLine3,
                    CompanyCity = s.CompanyCity,
                    CompanyRegion = s.CompanyRegion,
                    CompanyPostalCode = s.CompanyPostalCode,
                    CompanyCountry = s.CompanyCountry,
                    CompanyPhone = s.CompanyPhone,
                    CompanyWebsite = s.CompanyWebsite,
                    DocumentFooterText = s.DocumentFooterText,
                    DocumentDisclaimerText = s.DocumentDisclaimerText,
                    DocumentPaperSize = s.DocumentPaperSize,
                    AppearanceDefaultsJson = s.AppearanceDefaultsJson
                })
                .FirstOrDefaultAsync(cancellationToken);
        }
        catch (SqlException ex) when (ex.Number == InvalidColumnName)
        {
            Log.Warning("tblSetting branding columns do not exist on this tenant database yet; using Master Controller values");
            return null;
        }
    }
}
