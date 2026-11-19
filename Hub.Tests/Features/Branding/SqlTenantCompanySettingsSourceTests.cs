using Hub.Features.Branding;
using Hub.Tests.Helpers;
using Microsoft.EntityFrameworkCore;

namespace Hub.Tests.Features.Branding;

public class SqlTenantCompanySettingsSourceTests
{
    [Fact]
    public async Task ReadsTheBrandingColumnsOfTheSettingsRow()
    {
        await using var context = TestDespatchContextFactory.CreateWithSeedData();
        var setting = await context.TblSettings.AsTracking().SingleAsync(TestContext.Current.CancellationToken);
        setting.CompanyName = "Acme Ltd";
        setting.CompanyAddressFormat = "Structured";
        setting.CompanyAddress = "legacy";
        setting.CompanyAddressLine1 = "1 Main St";
        setting.CompanyAddressLine2 = "Unit 2";
        setting.CompanyAddressLine3 = "Level 3";
        setting.CompanyCity = "Auckland";
        setting.CompanyRegion = "AKL";
        setting.CompanyPostalCode = "1010";
        setting.CompanyCountry = "New Zealand";
        setting.CompanyPhone = "09 123";
        setting.CompanyWebsite = "acme.test";
        setting.DocumentFooterText = "foot";
        setting.DocumentDisclaimerText = "disc";
        setting.DocumentPaperSize = "Letter";
        setting.AppearanceDefaultsJson = """{"primary":"#13b964"}""";
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        var source = new SqlTenantCompanySettingsSource(new ConnectionStringManager(), context);

        var result = await source.ReadAsync("Server=x;", TestContext.Current.CancellationToken);

        Assert.Equal(new TenantCompanySettings
        {
            CompanyName = "Acme Ltd", CompanyAddressFormat = "Structured", CompanyAddress = "legacy",
            CompanyAddressLine1 = "1 Main St", CompanyAddressLine2 = "Unit 2", CompanyAddressLine3 = "Level 3",
            CompanyCity = "Auckland", CompanyRegion = "AKL", CompanyPostalCode = "1010", CompanyCountry = "New Zealand",
            CompanyPhone = "09 123", CompanyWebsite = "acme.test", DocumentFooterText = "foot",
            DocumentDisclaimerText = "disc", DocumentPaperSize = "Letter",
            AppearanceDefaultsJson = """{"primary":"#13b964"}"""
        }, result);
    }
}
