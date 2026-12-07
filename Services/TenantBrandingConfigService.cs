using Hub.Features.Branding;
using Hub.Interfaces;
using Hub.Models.Master;
using Hub.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace Hub.Services;

/// <summary>
/// Effective branding for documents: the tenant's own settings win, then the Master Controller TenantBranding row,
/// then built-in defaults. The legacy free-text address and SystemName are only used when the tenant opted in via AddressFormat.
/// </summary>
public sealed class TenantBrandingConfigService(
    MasterContext context,
    ITenantLogoService tenantLogoService,
    ITenantCompanySettingsService tenantSettingsService) : ITenantBrandingConfigService
{
    private const string DefaultPrimary = "#3BC7F4";
    private const string DefaultHeaderText = "#0D0C2C";
    private const string DefaultAccent = "#0D0C2C";
    private const string DefaultPaperSize = "A4";
    private static readonly string[] LineBreaks = ["\r\n", "\n", "\r"];

    public async Task<TenantBrandingResponse?> GetReportConfigAsync(int tenantId)
    {
        var tenant = await context.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.TenantId == tenantId);
        if (tenant == null)
        {
            return null;
        }

        var branding = await context.TenantBrandings.AsNoTracking().FirstOrDefaultAsync(tb => tb.TenantId == tenantId);
        var own = await tenantSettingsService.GetAsync(tenantId);

        // Consumers (Accounts invoices, reminders, reports) show the name to customers, so it is never blank.
        var companyName = Pick(own.CompanyName, branding?.CompanyName, tenant.Name);
        var phone = Pick(own.CompanyPhone, branding?.Phone);
        var website = Pick(own.CompanyWebsite, branding?.Website);
        var footer = Pick(own.DocumentFooterText, branding?.FooterText);
        var disclaimer = Pick(own.DocumentDisclaimerText, branding?.DisclaimerText);
        var paperSize = Pick(own.DocumentPaperSize, branding?.PaperSize, DefaultPaperSize);
        var address = ResolveAddress(own, branding);
        var colours = ResolveColours(own, branding);

        var logoUrl = await tenantLogoService.GetLogoUrlAsync();
        var etag = await tenantLogoService.GetLogoETagAsync();

        return new TenantBrandingResponse
        {
            TenantId = tenantId,
            CompanyName = companyName.Value,
            AddressLines = address.Lines,
            Country = address.Country,
            Phone = phone.Value,
            Email = branding?.Email ?? string.Empty,
            Website = website.Value,
            LogoUrl = logoUrl ?? string.Empty,
            PrimaryColour = colours.Primary,
            HeaderTextColour = colours.HeaderText,
            AccentColour = colours.Accent,
            FooterText = footer.Value,
            DisclaimerText = disclaimer.Value,
            PaperSize = paperSize.Value,
            TimeZoneId = tenant.TimeZone,
            CountryCode = tenant.CountryCode,
            AddressFormat = address.Format,
            AddressLine1 = address.Line1,
            AddressLine2 = address.Line2,
            AddressLine3 = address.Line3,
            City = address.City,
            Region = address.Region,
            PostalCode = address.PostalCode,
            LogoPath = string.IsNullOrWhiteSpace(etag) ? null : $"/api/logo/image?v={Uri.EscapeDataString(etag)}",
            Sources = new BrandingSources
            {
                CompanyName = companyName.Source,
                Address = address.Source,
                Phone = phone.Source,
                Website = website.Source,
                FooterText = footer.Source,
                DisclaimerText = disclaimer.Source,
                PaperSize = paperSize.Source,
                Colours = colours.Source
            }
        };
    }

    /// <summary>Tenant value, else Master Controller value, else the fallback (reported as "default").</summary>
    private static (string Value, string Source) Pick(string? tenantValue, string? masterValue, string? fallback = null)
    {
        if (!string.IsNullOrWhiteSpace(tenantValue)) return (tenantValue.Trim(), BrandingSources.Tenant);
        if (!string.IsNullOrWhiteSpace(masterValue)) return (masterValue, BrandingSources.MasterController);
        return (fallback ?? string.Empty, BrandingSources.Default);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static ResolvedAddress ResolveAddress(TenantCompanySettings own, TenantBranding? branding)
    {
        if (string.Equals(own.CompanyAddressFormat, "Structured", StringComparison.OrdinalIgnoreCase))
        {
            var (l1, l2, l3) = (Clean(own.CompanyAddressLine1), Clean(own.CompanyAddressLine2), Clean(own.CompanyAddressLine3));
            var (city, region, postal) = (Clean(own.CompanyCity), Clean(own.CompanyRegion), Clean(own.CompanyPostalCode));
            var locality = string.Join(' ', new[] { city, region, postal }.Where(p => p is not null));
            var lines = new[] { l1, l2, l3, locality }.Where(l => !string.IsNullOrEmpty(l)).Select(l => l!).ToArray();
            return new ResolvedAddress(lines, Clean(own.CompanyCountry) ?? string.Empty, BrandingSources.Tenant,
                "Structured", l1, l2, l3, city, region, postal);
        }

        if (string.Equals(own.CompanyAddressFormat, "Single", StringComparison.OrdinalIgnoreCase))
        {
            var lines = (own.CompanyAddress ?? string.Empty)
                .Split(LineBreaks, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            // The free-text format has no country of its own, so keep the Master Controller one.
            return new ResolvedAddress(lines, branding?.Country ?? string.Empty, BrandingSources.Tenant, "Single");
        }

        var masterLines = new[] { branding?.AddressLine1, branding?.AddressLine2, branding?.AddressLine3 }
            .Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a!).ToArray();
        var country = branding?.Country ?? string.Empty;
        var source = masterLines.Length > 0 || country.Length > 0 ? BrandingSources.MasterController : BrandingSources.Default;
        return new ResolvedAddress(masterLines, country, source, null);
    }

    private static ResolvedColours ResolveColours(TenantCompanySettings own, TenantBranding? branding)
    {
        if (TenantAppearanceParser.Parse(own.AppearanceDefaultsJson) is { Primary: { } primary } appearance)
        {
            var upperPrimary = primary.ToUpperInvariant();
            return new ResolvedColours(
                upperPrimary,
                BrandColours.PickHeaderText(upperPrimary, appearance.TextLight),
                (appearance.Secondary ?? primary).ToUpperInvariant(),
                BrandingSources.Tenant);
        }

        var hasMaster = branding is not null && (
            !string.IsNullOrWhiteSpace(branding.PrimaryColour) ||
            !string.IsNullOrWhiteSpace(branding.HeaderTextColour) ||
            !string.IsNullOrWhiteSpace(branding.AccentColour));
        if (!hasMaster)
        {
            return new ResolvedColours(DefaultPrimary, DefaultHeaderText, DefaultAccent, BrandingSources.Default);
        }

        return new ResolvedColours(
            Clean(branding!.PrimaryColour) ?? DefaultPrimary,
            Clean(branding.HeaderTextColour) ?? DefaultHeaderText,
            Clean(branding.AccentColour) ?? DefaultAccent,
            BrandingSources.MasterController);
    }

    private sealed record ResolvedAddress(
        string[] Lines, string Country, string Source, string? Format,
        string? Line1 = null, string? Line2 = null, string? Line3 = null,
        string? City = null, string? Region = null, string? PostalCode = null);

    private sealed record ResolvedColours(string Primary, string HeaderText, string Accent, string Source);
}
