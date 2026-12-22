using Hub.Interfaces;
using Hub.ViewModels;
using Microsoft.EntityFrameworkCore;
using Serilog;

namespace Hub.Repositories;

public sealed class FuelSurchargeRepository(DynamicDespatchDbContext context) : IFuelSurchargeRepository
{
    public async Task<List<FuelSurchargeRow>> GetHistoryAsync(int? clientId, DateTime now, CancellationToken ct, int limit = 500)
    {
        try
        {
            // Same group the rating functions use: the client's first membership.
            var groupId = clientId == null
                ? null
                : await context.FuelSurchargeGroupClients
                    .AsNoTracking()
                    .Where(g => g.ClientId == clientId)
                    .OrderBy(g => g.FuelSurchargeGroupClientId)
                    .Select(g => (int?)g.FuelSurchargeGroupId)
                    .FirstOrDefaultAsync(ct);

            var query = context.TblFuelSurcharges
                .AsNoTracking()
                .Where(f => f.Active)
                .Where(f => f.ClientId == null && f.FuelSurchargeGroupId == null
                    || clientId != null && f.ClientId == clientId
                    || groupId != null && f.ClientId == null && f.FuelSurchargeGroupId == groupId)
                .OrderByDescending(f => f.Start)
                .Select(f => new FuelSurchargeRow
                {
                    FuelSurchargeId = f.FuelSurchargeId,
                    ClientId = f.ClientId,
                    GroupId = f.FuelSurchargeGroupId,
                    VehicleSizeId = f.VehicleSizeId,
                    VehicleName = context.VehicleSizes
                        .Where(v => v.VehicleSizeId == f.VehicleSizeId)
                        .Select(v => v.VehicleName)
                        .FirstOrDefault(),
                    ClientName = f.Client != null ? f.Client.UcclName : null,
                    Rate = f.Rate,
                    PumpPrice = f.PumpPrice,
                    Start = f.Start,
                    End = f.End,
                    Active = f.Active,
                    IsCurrent = f.Active && f.Start <= now
                });

            return await query.Take(limit).ToListAsync(ct);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error fetching fuel surcharge history for client {ClientId}", clientId);
            return [];
        }
    }
}
