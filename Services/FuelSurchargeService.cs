using System.Security.Claims;
using Hub.Interfaces;
using Hub.ViewModels;

namespace Hub.Services;

public class FuelSurchargeService(
    IConnectionStringManager connectionStringManager,
    IFuelSurchargeRepository fuelSurchargeRepository,
    ITenantService tenantService) : IFuelSurchargeService
{
    public async Task<FuelSurchargeResult> GetCardAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        var connectionString = user.Claims.FirstOrDefault(x => x.Type == "Connection")?.Value;
        var tenantCode = user.Claims.FirstOrDefault(x => x.Type == "TenantCode")?.Value;
        var tenantIdClaim = user.Claims.FirstOrDefault(x => x.Type == "CurrentTenantID")?.Value;
        var clientIdClaim = user.Claims.FirstOrDefault(x => x.Type == "ClientID")?.Value;
        var isCourierClaim = user.Claims.FirstOrDefault(x => x.Type == "IsCourier")?.Value;

        if (connectionString == null)
        {
            return new FuelSurchargeResult(FuelSurchargeStatus.NotAuthenticated);
        }

        var isCourier = bool.TryParse(isCourierClaim, out var c) && c;
        var isUrgentTenant = string.Equals(tenantCode, "urgent", StringComparison.OrdinalIgnoreCase);
        if (isCourier || !isUrgentTenant)
        {
            return new FuelSurchargeResult(FuelSurchargeStatus.NotAvailable);
        }

        SetTenantConnectionString(connectionString);

        int? clientId = int.TryParse(clientIdClaim, out var parsedClientId) && parsedClientId > 0
            ? parsedClientId
            : null;

        var tenantId = int.TryParse(tenantIdClaim, out var parsedTenantId) ? parsedTenantId : 0;
        var now = await tenantService.GetCurrentTenantTimeAsync(tenantId);

        var rows = await fuelSurchargeRepository.GetHistoryAsync(clientId, now, ct);
        return new FuelSurchargeResult(FuelSurchargeStatus.Ok, BuildViewModel(rows, now));
    }

    private static FuelSurchargeCardViewModel BuildViewModel(List<FuelSurchargeRow> rows, DateTime now)
    {
        if (rows.Count == 0)
        {
            return new FuelSurchargeCardViewModel { Today = now };
        }

        // "Current" = most-recently-started active record whose Start has passed.
        // We intentionally ignore End so a stale End date doesn't blank the stat cards —
        // a rate continues to apply until a newer record supersedes it.
        FuelSurchargeRow? Latest(IEnumerable<FuelSurchargeRow> candidates) =>
            candidates.Where(r => r.Active && r.Start <= now).MaxBy(r => r.Start);

        var currentStandard = Latest(rows.Where(r => r.IsStandard && r.VehicleSizeId == null));

        // Same tier order as UTL_fncMFV_FAF_Rates: client, then group, then the tenant default;
        // within a tier a vehicle-specific row beats a row with no vehicle.
        FuelSurchargeRow? Resolve(int? vehicleSizeId)
        {
            foreach (var tier in new Func<FuelSurchargeRow, bool>[]
                     {
                         r => r.ClientId != null,
                         r => r.ClientId == null && r.GroupId != null,
                         r => r.IsStandard
                     })
            {
                var inTier = rows.Where(tier).ToList();
                var hit = (vehicleSizeId != null ? Latest(inTier.Where(r => r.VehicleSizeId == vehicleSizeId)) : null)
                          ?? Latest(inTier.Where(r => r.VehicleSizeId == null));
                if (hit != null)
                {
                    return hit;
                }
            }

            return null;
        }

        var sizes = rows
            .Where(r => r.VehicleSizeId != null)
            .GroupBy(r => r.VehicleSizeId!.Value)
            .Select(g => (Id: (int?)g.Key, Name: g.Select(r => r.VehicleName).FirstOrDefault(n => n != null)))
            .OrderBy(x => x.Name)
            .ToList();
        sizes.Add((null, null));

        var currentRates = new List<FuelSurchargeCurrentRate>();
        foreach (var (id, name) in sizes)
        {
            var row = Resolve(id);
            if (row == null)
            {
                continue;
            }

            currentRates.Add(new FuelSurchargeCurrentRate { VehicleSizeId = id, VehicleName = name, Row = row with { IsCurrent = true } });
        }

        var currentIds = currentRates.Select(c => c.Row.FuelSurchargeId).ToHashSet();
        if (currentStandard != null)
        {
            currentIds.Add(currentStandard.FuelSurchargeId);
        }

        var historyRows = rows
            .Select(r => r with { IsCurrent = currentIds.Contains(r.FuelSurchargeId) })
            .OrderByDescending(r => r.IsCurrent)
            .ThenByDescending(r => r.Start)
            .ToList();

        currentStandard = currentStandard is null ? null : currentStandard with { IsCurrent = true };

        // Belongs to the standard readout; the account's own pump price shows in its own rates table.
        var pumpPrice = currentStandard?.PumpPrice;

        return new FuelSurchargeCardViewModel
        {
            HasData = true,
            Today = now,
            CurrentStandard = currentStandard,
            CurrentRates = currentRates,
            History = historyRows,
            PumpPrice = pumpPrice
        };
    }

    private void SetTenantConnectionString(string dbConnection)
    {
        var credentials = Environment.GetEnvironmentVariable("SQLCredentials") ?? string.Empty;
        if (string.IsNullOrEmpty(credentials))
        {
            throw new InvalidOperationException("Could not find a environment variable string named 'SQLCredentials'.");
        }

        connectionStringManager.SetConnectionString(dbConnection + credentials);
    }
}
