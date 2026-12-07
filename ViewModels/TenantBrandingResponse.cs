namespace Hub.ViewModels;

public sealed record TenantBrandingResponse
{
    public int TenantId { get; init; }
    public required string CompanyName { get; init; }
    public required string[] AddressLines { get; init; }
    public required string Country { get; init; }
    public required string Phone { get; init; }
    public required string Email { get; init; }
    public required string Website { get; init; }
    public required string LogoUrl { get; init; }
    public required string PrimaryColour { get; init; }
    public required string HeaderTextColour { get; init; }
    public required string AccentColour { get; init; }
    public required string FooterText { get; init; }
    public required string DisclaimerText { get; init; }
    public required string PaperSize { get; init; }
    public required string TimeZoneId { get; init; }
    public required string CountryCode { get; init; }

    /// <summary>"Single" or "Structured" once the tenant saved an address through Settings; otherwise null.</summary>
    public string? AddressFormat { get; init; }

    /// <summary>Structured address parts; null unless <see cref="AddressFormat"/> is "Structured".</summary>
    public string? AddressLine1 { get; init; }
    public string? AddressLine2 { get; init; }
    public string? AddressLine3 { get; init; }
    public string? City { get; init; }
    public string? Region { get; init; }
    public string? PostalCode { get; init; }

    /// <summary>Stable, unsigned, versioned relative path to the logo (/api/logo/image?v=etag); null when the tenant has no logo.</summary>
    public string? LogoPath { get; init; }

    /// <summary>Where each effective value came from.</summary>
    public BrandingSources Sources { get; init; } = new();
}

/// <summary>Each value is "tenant", "masterController" or "default".</summary>
public sealed record BrandingSources
{
    public const string Tenant = "tenant";
    public const string MasterController = "masterController";
    public const string Default = "default";

    public string CompanyName { get; init; } = Default;
    public string Address { get; init; } = Default;
    public string Phone { get; init; } = Default;
    public string Website { get; init; } = Default;
    public string FooterText { get; init; } = Default;
    public string DisclaimerText { get; init; } = Default;
    public string PaperSize { get; init; } = Default;
    public string Colours { get; init; } = Default;
}
