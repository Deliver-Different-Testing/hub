namespace Hub.ViewModels;

public sealed record FuelSurchargeRow
{
    public int FuelSurchargeId { get; init; }
    public int? ClientId { get; init; }
    public int? GroupId { get; init; }
    public int? VehicleSizeId { get; init; }
    public string? VehicleName { get; init; }
    public string? ClientName { get; init; }
    public decimal Rate { get; init; }
    public decimal? PumpPrice { get; init; }
    public DateTime Start { get; init; }
    public DateTime? End { get; init; }
    public bool Active { get; init; }
    public bool IsCurrent { get; init; }
    public bool IsStandard => ClientId == null && GroupId == null;
    public string ScopeLabel => ClientId.HasValue ? "Client-specific" : GroupId.HasValue ? "Group" : "Standard";
}

/// <summary>The rate that applies today to one vehicle size (null size = vehicles with no rate of their own).</summary>
public sealed record FuelSurchargeCurrentRate
{
    public int? VehicleSizeId { get; init; }
    public string? VehicleName { get; init; }
    public required FuelSurchargeRow Row { get; init; }
    public string Source => Row.ScopeLabel;
}

public sealed record FuelSurchargeCardViewModel
{
    public bool HasData { get; init; }

    /// <summary>Tenant-local "now", for the header date. Never the server clock.</summary>
    public DateTime Today { get; init; }
    public FuelSurchargeRow? CurrentStandard { get; init; }
    public IReadOnlyList<FuelSurchargeCurrentRate> CurrentRates { get; init; } = [];
    public IReadOnlyList<FuelSurchargeRow> History { get; init; } = [];
    public decimal? PumpPrice { get; init; }
}
