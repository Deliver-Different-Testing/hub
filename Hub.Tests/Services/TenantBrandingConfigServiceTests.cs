using Hub.Features.Branding;
using Hub.Interfaces;
using Hub.Services;
using Hub.Tests.Helpers;
using NSubstitute;

namespace Hub.Tests.Services;

public class TenantBrandingConfigServiceTests
{
    private readonly ITenantLogoService _mockLogoService;
    private readonly ITenantCompanySettingsService _tenantSettings = Substitute.For<ITenantCompanySettingsService>();

    public TenantBrandingConfigServiceTests()
    {
        _mockLogoService = Substitute.For<ITenantLogoService>();
        _mockLogoService.GetLogoUrlAsync()
            .Returns("https://s3.amazonaws.com/logo.png");
        _tenantSettings.GetAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(TenantCompanySettings.Empty);
    }

    private void TenantHas(TenantCompanySettings settings, int tenantId = 1) =>
        _tenantSettings.GetAsync(tenantId, Arg.Any<CancellationToken>()).Returns(settings);

    private TenantBrandingConfigService CreateService()
    {
        var context = TestMasterContextFactory.CreateWithSeedData();
        return new TenantBrandingConfigService(context, _mockLogoService, _tenantSettings);
    }

    [Fact]
    public async Task GetReportConfigAsync_ExistingTenant_ReturnsFullResponse()
    {
        var service = CreateService();

        var result = await service.GetReportConfigAsync(1);

        Assert.NotNull(result);
        Assert.Equal(1, result.TenantId);
        Assert.Equal("Test Company", result.CompanyName);
        Assert.Equal("+64 9 123 4567", result.Phone);
        Assert.Equal("#FF0000", result.PrimaryColour);
        Assert.Equal("A4", result.PaperSize);
    }

    [Fact]
    public async Task GetReportConfigAsync_BlankCompanyName_FallsBackToTenantName()
    {
        var context = TestMasterContextFactory.CreateWithSeedData();
        context.TenantBrandings.First(b => b.TenantId == 1).CompanyName = "  ";
        await context.SaveChangesAsync();
        var tenantName = context.Tenants.First(t => t.TenantId == 1).Name;
        var service = new TenantBrandingConfigService(context, _mockLogoService, _tenantSettings);

        var result = await service.GetReportConfigAsync(1);

        Assert.False(string.IsNullOrWhiteSpace(tenantName));
        Assert.Equal(tenantName, result!.CompanyName);
        Assert.Equal("default", result.Sources.CompanyName);
    }

    // The logo lives in this Hub deployment's own S3 bucket. hub.crisis returned the crisis-prod logo for every tenant id
    // (spec GARRY-CRISIS-ACCOUNTS-TENANT-NAME-2026-12-16, M4); now only the tenant this Hub serves gets it.
    private TenantBrandingConfigService ServiceOnHub(string? tenantUrl)
    {
        _mockLogoService.GetLogoETagAsync().Returns("etag1");
        return new TenantBrandingConfigService(TestMasterContextFactory.CreateWithSeedData(), _mockLogoService, _tenantSettings, () => tenantUrl);
    }

    [Theory]
    [InlineData("https://app_name.test.deliverdifferent.com")]
    [InlineData("https://app_name.TEST.staging.deliverdifferent.com")]
    public async Task GetReportConfigAsync_OwnTenant_ReturnsThisHubsLogo(string tenantUrl)
    {
        var result = await ServiceOnHub(tenantUrl).GetReportConfigAsync(1); // seed tenant 1 = code "test"

        Assert.Equal("https://s3.amazonaws.com/logo.png", result!.LogoUrl);
        Assert.Equal("/api/logo/image?v=etag1", result.LogoPath);
    }

    [Fact]
    public async Task GetReportConfigAsync_OtherTenant_ReturnsNoLogo_ButItsOwnName()
    {
        var result = await ServiceOnHub("https://app_name.test.deliverdifferent.com").GetReportConfigAsync(2); // code "second"

        Assert.NotNull(result);
        Assert.Equal(2, result.TenantId);
        Assert.Equal(string.Empty, result.LogoUrl);
        Assert.Null(result.LogoPath);
        await _mockLogoService.DidNotReceive().GetLogoUrlAsync();
        await _mockLogoService.DidNotReceive().GetLogoETagAsync();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://app_name.local.deliverdifferent.com")]
    public async Task GetReportConfigAsync_HubTenantUnknown_KeepsReturningTheLogo(string? tenantUrl)
    {
        var result = await ServiceOnHub(tenantUrl).GetReportConfigAsync(2);

        Assert.Equal("https://s3.amazonaws.com/logo.png", result!.LogoUrl);
    }

    [Fact]
    public async Task GetReportConfigAsync_UnknownTenant_ReturnsNull()
    {
        var service = CreateService();

        var result = await service.GetReportConfigAsync(999);

        Assert.Null(result);
    }

    [Fact]
    public async Task GetReportConfigAsync_FiltersEmptyAddressLines()
    {
        var service = CreateService();

        var result = await service.GetReportConfigAsync(1);

        // AddressLine3 is null in seed data, so should be filtered out
        Assert.Equal(2, result!.AddressLines.Length);
        Assert.Contains("123 Test St", result.AddressLines);
        Assert.Contains("Suite 100", result.AddressLines);
    }

    [Fact]
    public async Task GetReportConfigAsync_IncludesLogoUrl()
    {
        var service = CreateService();

        var result = await service.GetReportConfigAsync(1);

        Assert.Equal("https://s3.amazonaws.com/logo.png", result!.LogoUrl);
    }

    [Fact]
    public async Task GetReportConfigAsync_IncludesTimezoneAndCountry()
    {
        var service = CreateService();

        var result = await service.GetReportConfigAsync(1);

        Assert.Equal("New Zealand Standard Time", result!.TimeZoneId);
        Assert.Equal("NZ", result.CountryCode);
    }

    [Fact]
    public async Task GetReportConfigAsync_IncludesBrandingColors()
    {
        var service = CreateService();

        var result = await service.GetReportConfigAsync(1);

        Assert.Equal("#FFFFFF", result!.HeaderTextColour);
        Assert.Equal("#00FF00", result.AccentColour);
    }

    // ---- precedence: tenant DB -> Master Controller branding -> defaults ----

    [Fact]
    public async Task TenantSettingsOnly_TenantWinsAndMasterRowMissing_StillReturnsFullConfig()
    {
        TenantHas(new TenantCompanySettings
        {
            CompanyName = "Tenant Co", CompanyPhone = "111", CompanyWebsite = "tenant.test",
            DocumentFooterText = "tf", DocumentDisclaimerText = "td", DocumentPaperSize = "Letter",
            CompanyAddressFormat = "Single", CompanyAddress = "1 A St\r\nTown"
        }, 2);

        var result = await CreateService().GetReportConfigAsync(2);

        Assert.NotNull(result);
        Assert.Equal("Tenant Co", result.CompanyName);
        Assert.Equal("111", result.Phone);
        Assert.Equal("tenant.test", result.Website);
        Assert.Equal("tf", result.FooterText);
        Assert.Equal("td", result.DisclaimerText);
        Assert.Equal("Letter", result.PaperSize);
        Assert.Equal(string.Empty, result.Email);
        Assert.Equal("AUS Eastern Standard Time", result.TimeZoneId);
        Assert.Equal("tenant", result.Sources.CompanyName);
        Assert.Equal("tenant", result.Sources.Phone);
        Assert.Equal("tenant", result.Sources.Website);
        Assert.Equal("tenant", result.Sources.FooterText);
        Assert.Equal("tenant", result.Sources.DisclaimerText);
        Assert.Equal("tenant", result.Sources.PaperSize);
        Assert.Equal("tenant", result.Sources.Address);
    }

    [Fact]
    public async Task MasterOnly_UsesMasterValues_AndExistingBehaviourIsKept()
    {
        var result = await CreateService().GetReportConfigAsync(1);

        Assert.Equal("Test Company", result!.CompanyName);
        Assert.Equal("+64 9 123 4567", result.Phone);
        Assert.Equal("https://test.com", result.Website);
        Assert.Equal("Test Footer", result.FooterText);
        Assert.Equal("Test Disclaimer", result.DisclaimerText);
        Assert.Equal("New Zealand", result.Country);
        Assert.Equal("masterController", result.Sources.CompanyName);
        Assert.Equal("masterController", result.Sources.Address);
        Assert.Equal("masterController", result.Sources.Phone);
        Assert.Equal("masterController", result.Sources.Website);
        Assert.Equal("masterController", result.Sources.FooterText);
        Assert.Equal("masterController", result.Sources.DisclaimerText);
        Assert.Equal("masterController", result.Sources.PaperSize);
        Assert.Equal("masterController", result.Sources.Colours);
        Assert.Null(result.AddressFormat);
        Assert.Null(result.AddressLine1);
    }

    [Fact]
    public async Task Neither_FallsBackToTenantNameAndDefaults()
    {
        var result = await CreateService().GetReportConfigAsync(2);

        Assert.Equal("Second Tenant", result!.CompanyName);
        Assert.Empty(result.AddressLines);
        Assert.Equal(string.Empty, result.Country);
        Assert.Equal(string.Empty, result.Phone);
        Assert.Equal(string.Empty, result.Website);
        Assert.Equal(string.Empty, result.FooterText);
        Assert.Equal(string.Empty, result.DisclaimerText);
        Assert.Equal("A4", result.PaperSize);
        Assert.Equal("#3BC7F4", result.PrimaryColour);
        Assert.Equal("#0D0C2C", result.HeaderTextColour);
        Assert.Equal("#0D0C2C", result.AccentColour);
        Assert.Equal("default", result.Sources.CompanyName);
        Assert.Equal("default", result.Sources.Address);
        Assert.Equal("default", result.Sources.Phone);
        Assert.Equal("default", result.Sources.Website);
        Assert.Equal("default", result.Sources.FooterText);
        Assert.Equal("default", result.Sources.DisclaimerText);
        Assert.Equal("default", result.Sources.PaperSize);
        Assert.Equal("default", result.Sources.Colours);
    }

    [Fact]
    public async Task BlankTenantValues_FallThroughToMaster()
    {
        TenantHas(new TenantCompanySettings { CompanyName = "  ", CompanyPhone = "", DocumentPaperSize = " " });

        var result = await CreateService().GetReportConfigAsync(1);

        Assert.Equal("Test Company", result!.CompanyName);
        Assert.Equal("+64 9 123 4567", result.Phone);
        Assert.Equal("masterController", result.Sources.Phone);
        Assert.Equal("A4", result.PaperSize);
    }

    [Fact]
    public async Task Structured_UsesStructuredPartsAndLocalityLine()
    {
        TenantHas(new TenantCompanySettings
        {
            CompanyAddressFormat = "Structured", CompanyAddress = "legacy line",
            CompanyAddressLine1 = "1 Main St", CompanyAddressLine2 = " ", CompanyAddressLine3 = "Level 3",
            CompanyCity = "Auckland", CompanyRegion = "AKL", CompanyPostalCode = "1010", CompanyCountry = "New Zealand"
        });

        var result = await CreateService().GetReportConfigAsync(1);

        Assert.Equal(["1 Main St", "Level 3", "Auckland AKL 1010"], result!.AddressLines);
        Assert.Equal("New Zealand", result.Country);
        Assert.Equal("Structured", result.AddressFormat);
        Assert.Equal("1 Main St", result.AddressLine1);
        Assert.Null(result.AddressLine2);
        Assert.Equal("Level 3", result.AddressLine3);
        Assert.Equal("Auckland", result.City);
        Assert.Equal("AKL", result.Region);
        Assert.Equal("1010", result.PostalCode);
        Assert.Equal("tenant", result.Sources.Address);
    }

    [Fact]
    public async Task Structured_LocalityLineOmittedWhenEmpty()
    {
        TenantHas(new TenantCompanySettings { CompanyAddressFormat = "Structured", CompanyAddressLine1 = "1 Main St", CompanyCountry = "NZ" });

        var result = await CreateService().GetReportConfigAsync(1);

        Assert.Equal(["1 Main St"], result!.AddressLines);
    }

    [Fact]
    public async Task Single_SplitsLegacyAddressOnAnyLineBreakAndDropsBlanks()
    {
        TenantHas(new TenantCompanySettings
        {
            CompanyAddressFormat = "Single",
            CompanyAddress = " 1 Main St \r\n\r\nAuckland\n1010\r"
        });

        var result = await CreateService().GetReportConfigAsync(1);

        Assert.Equal(["1 Main St", "Auckland", "1010"], result!.AddressLines);
        Assert.Equal("Single", result.AddressFormat);
        Assert.Null(result.AddressLine1);
        Assert.Null(result.City);
        Assert.Equal("tenant", result.Sources.Address);
    }

    [Fact]
    public async Task NullFormat_IgnoresLegacyCompanyAddress()
    {
        TenantHas(new TenantCompanySettings { CompanyAddress = "Legacy St\r\nOld Town" });

        var result = await CreateService().GetReportConfigAsync(1);

        Assert.Equal(["123 Test St", "Suite 100"], result!.AddressLines);
        Assert.Equal("masterController", result.Sources.Address);
        Assert.Equal("Test Company", result.CompanyName);
    }

    [Fact]
    public async Task UnrecognisedFormat_IsTreatedAsNull()
    {
        TenantHas(new TenantCompanySettings { CompanyAddressFormat = "Weird", CompanyAddress = "Legacy" });

        var result = await CreateService().GetReportConfigAsync(1);

        Assert.Equal(["123 Test St", "Suite 100"], result!.AddressLines);
        Assert.Null(result.AddressFormat);
    }

    // ---- colours ----

    [Fact]
    public async Task TenantAppearance_DerivesColours()
    {
        TenantHas(new TenantCompanySettings { AppearanceDefaultsJson = """{"primary":"#3bc7f4","secondary":"#13b964"}""" });

        var result = await CreateService().GetReportConfigAsync(1);

        Assert.Equal("#3BC7F4", result!.PrimaryColour);
        Assert.Equal("#13B964", result.AccentColour);
        Assert.Equal("#0D0C2C", result.HeaderTextColour);
        Assert.Equal("tenant", result.Sources.Colours);
    }

    [Fact]
    public async Task TenantAppearance_NoSecondary_AccentIsPrimary_DarkPrimaryGetsWhiteText()
    {
        TenantHas(new TenantCompanySettings { AppearanceDefaultsJson = """{"primary":"#1a237e"}""" });

        var result = await CreateService().GetReportConfigAsync(1);

        Assert.Equal("#1A237E", result!.AccentColour);
        Assert.Equal("#FFFFFF", result.HeaderTextColour);
    }

    [Fact]
    public async Task TenantAppearance_HonoursTextLight()
    {
        TenantHas(new TenantCompanySettings { AppearanceDefaultsJson = """{"primary":"#f0f0f0","textLight":"#202020"}""" });

        var result = await CreateService().GetReportConfigAsync(1);

        Assert.Equal("#202020", result!.HeaderTextColour);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{bad")]
    [InlineData("""{"secondary":"#13b964"}""")]
    [InlineData("""{"primary":"red"}""")]
    public async Task AppearanceWithoutValidPrimary_UsesMasterColours(string? json)
    {
        TenantHas(new TenantCompanySettings { AppearanceDefaultsJson = json });

        var result = await CreateService().GetReportConfigAsync(1);

        Assert.Equal("#FF0000", result!.PrimaryColour);
        Assert.Equal("masterController", result.Sources.Colours);
    }

    // ---- logo ----

    [Fact]
    public async Task LogoPath_IsVersionedByETag_AndLogoUrlStaysPreSigned()
    {
        _mockLogoService.GetLogoETagAsync().Returns("abc123");

        var result = await CreateService().GetReportConfigAsync(1);

        Assert.Equal("/api/logo/image?v=abc123", result!.LogoPath);
        Assert.Equal("https://s3.amazonaws.com/logo.png", result.LogoUrl);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task LogoPath_NullWhenNoLogo(string? etag)
    {
        _mockLogoService.GetLogoETagAsync().Returns(etag);

        Assert.Null((await CreateService().GetReportConfigAsync(1))!.LogoPath);
    }
}
