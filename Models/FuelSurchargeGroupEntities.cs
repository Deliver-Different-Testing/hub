#nullable disable

namespace Hub.Models;

// Hand-written, narrow Hub-side entities for fuel surcharge groups and vehicle sizes.
// Mapped in DespatchContext.OnModelCreatingPartial - see DespatchContextTileAccess.cs.
public partial class TblFuelSurcharge
{
    public int? FuelSurchargeGroupId { get; set; }
}

public class FuelSurchargeGroupClient
{
    public int FuelSurchargeGroupClientId { get; set; }
    public int FuelSurchargeGroupId { get; set; }
    public int ClientId { get; set; }
}

public class VehicleSize
{
    public int VehicleSizeId { get; set; }
    public string VehicleName { get; set; }
}
