using Hub.Services;
using Hub.Features.AgentAccess.Capabilities;
using Hub.Features.AgentAccess.Gate;
using Hub.Interfaces;
using Serilog;

namespace Hub.Features.AgentAccess.Grants;

/// <param name="Capabilities">What the user's AI apps may do (Access Control); set only when Eligible.</param>
public sealed record AgentPassLoad(
    AgentGrantEligibility Eligibility,
    AgentPassIdentity? Identity,
    IReadOnlySet<string>? Capabilities = null,
    IReadOnlyDictionary<string, AgentToolDecision>? Tools = null);

public interface IAgentPassIdentityLoader
{
    /// <summary>
    /// With no cookie in play, who is this person right now, or why can they not have a pass (phases 1.6 and 1.9).
    /// Asked once per refresh and once per exchange.
    /// </summary>
    Task<AgentPassLoad> LoadAsync(int tenantId, string userId, int contactId, CancellationToken cancellationToken = default);
}

// A deactivated contact, a changed client type, a removed user, a tenant that is switched off or a role without
// agent-connect fails the refresh or the exchange. Anything that stops the check is Unknown, never Eligible.
public sealed class AgentPassIdentityLoader(
    IAuthenticationRepository master,
    IDespatchRepository tenant,
    IConnectionStringManager connectionStringManager,
    ITenantAgentSettingSource settings,
    IAgentGrantStore grants,
    IAgentCapabilityResolver capabilities) : IAgentPassIdentityLoader
{
    private static readonly HashSet<int> AllowedClientTypes = [4, 5];

    public async Task<AgentPassLoad> LoadAsync(
        int tenantId, string userId, int contactId, CancellationToken cancellationToken = default)
    {
        try
        {
            if (!int.TryParse(userId, out var masterUserId))
            {
                return NoLongerEligible(tenantId, userId, contactId, "UserID is not a number");
            }

            var user = await master.GetUserByIdAsync(masterUserId);
            if (user is null)
            {
                return NoLongerEligible(tenantId, userId, contactId, "no such master user");
            }

            if (user.IsCourier == true)
            {
                return NoLongerEligible(tenantId, userId, contactId, "user is a courier");
            }

            if (!await master.IsUserAssociatedWithTenantAsync(masterUserId, tenantId))
            {
                return NoLongerEligible(tenantId, userId, contactId, "user is not associated with the tenant");
            }

            var connection = await master.GetTenantConnectionStringAsync(tenantId);
            var credentials = Environment.GetEnvironmentVariable("SQLCredentials");
            if (string.IsNullOrEmpty(connection) || string.IsNullOrEmpty(credentials))
            {
                Log.Warning("Agent access could not check tenant {TenantId}: no connection available", tenantId);
                return Result(AgentGrantEligibility.Unknown);
            }

            connectionStringManager.SetConnectionString(connection + credentials);

            // The tenant database is the source of truth for the switch and the DF Admin force-off. When it says
            // off, the Redis flag the apps check is raised (or renewed), so a missed update heals on the next refresh. Only ever
            // raised here: clearing is left to expiry so a racing refresh can never undo a switch-off.
            var row = await settings.GetAsync(cancellationToken);
            if (row is not { SwitchOn: true, ForcedOff: false })
            {
                await grants.SetTenantOffAsync(tenantId, cancellationToken);
                return Result(AgentGrantEligibility.TenantOff);
            }

            var tenantRow = await master.GetTenantByIdAsync(tenantId);
            var contact = await tenant.FetchAgentContactAsync(contactId);
            if (tenantRow is null)
            {
                return NoLongerEligible(tenantId, userId, contactId, "tenant row not found");
            }

            if (contact is not { Active: true, UcctClient: { } client, UcctClientId: { } clientId, StaffId: { } staffId })
            {
                return NoLongerEligible(
                    tenantId, userId, contactId,
                    $"contact missing, inactive, or without client/staff (found {contact is not null}, Active {contact?.Active}, UcctClientId {contact?.UcctClientId}, StaffId {contact?.StaffId})");
            }

            if (!AllowedClientTypes.Contains(client.ClientTypeId))
            {
                return NoLongerEligible(tenantId, userId, contactId, $"client type {client.ClientTypeId} is not 4 or 5");
            }

            // Access Control: the role must hold agent-connect, read live on every refresh and exchange.
            var decision = await capabilities.ResolveDetailedAsync(
                new AgentCapabilitySubject(contact.UcctId, clientId, client.UcclInternal, tenantRow.CountryCode), cancellationToken);
            var allowed = decision.Capabilities;
            if (!allowed.Contains(AgentCapabilities.Connect))
            {
                return Result(AgentGrantEligibility.NotPermitted);
            }

            var identity = new AgentPassIdentity(
                Email: user.Email,
                UserId: user.UserId,
                TenantId: tenantId,
                ContactId: contact.UcctId,
                ClientId: clientId,
                StaffId: staffId,
                CountryCode: tenantRow.CountryCode ?? string.Empty,
                TimeZone: tenantRow.TimeZone ?? string.Empty,
                TenantCode: tenantRow.Code ?? string.Empty,
                Internal: client.UcclInternal,
                IsNetworkPartner: user.IsNetworkPartner ?? false,
                ContactRoleId: contact.ContactRoleId,
                ClientTypeId: client.ClientTypeId,
                NpAgentId: client.NpAgentId,
                FirstName: contact.UcctFirstname ?? string.Empty,
                Surname: contact.UcctSurname ?? string.Empty,
                AccountsMode: await tenant.GetAccountsModeAsync(),
                // Same rule as the cookie: only tenant staff are limited; DF Admin (5) is never given a restrictive claim.
                BranchIds: BranchClaim.For(client.ClientTypeId, contact.BranchIds));
            return new AgentPassLoad(AgentGrantEligibility.Eligible, identity, allowed, decision.Tools);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warning(ex, "Agent access could not load the identity for tenant {TenantId}", tenantId);
            return Result(AgentGrantEligibility.Unknown);
        }
    }

    private static AgentPassLoad NoLongerEligible(int tenantId, string userId, int contactId, string reason)
    {
        Log.Warning(
            "Agent access: not eligible for tenant {TenantId}, UserID {UserId}, ContactID {ContactId}: {Reason}",
            tenantId, userId, contactId, reason);
        return Result(AgentGrantEligibility.NoLongerEligible);
    }

    private static AgentPassLoad Result(AgentGrantEligibility eligibility) => new(eligibility, null);
}
