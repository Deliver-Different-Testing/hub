using Hub.Interfaces;
using Serilog;

namespace Hub.Features.ApiKeys;

public enum CustomerApiKeyOutcome
{
    Issued,
    TenantMismatch,
    ContactNotFound,
    Inactive,
    NoEmail,
    NoLogin,
    NoHomeClient
}

public sealed record CustomerApiKeyResult(
    CustomerApiKeyOutcome Outcome,
    string? ApiKey = null,
    Guid? ApiKeyId = null,
    DateTime? GeneratedAtUtc = null,
    int? HomeClientId = null,
    string? HomeClientName = null);

public interface ICustomerApiKeyService
{
    /// <param name="hostTenantCode">The tenant code of the host that received the request (null when it has none).</param>
    Task<CustomerApiKeyResult> IssueAsync(string? hostTenantCode, int tenantId, int contactId, string requestedBy,
        CancellationToken cancellationToken = default);
}

// Configurator asks Hub to make a customer contact's key so it never holds the signing secrets (spec
// JACOB-CUSTOMER-API-KEY-2026-12-03 s4.3). The key books against the contact's home client and the contact must
// have a Hub login (George, 3 Dec: no login, no key).
public sealed class CustomerApiKeyService(
    IAuthenticationRepository authenticationRepository,
    IDespatchRepository despatchRepository,
    IConnectionStringManager connectionStringManager,
    IApiKeyIssuer issuer) : ICustomerApiKeyService
{
    public async Task<CustomerApiKeyResult> IssueAsync(string? hostTenantCode, int tenantId, int contactId,
        string requestedBy, CancellationToken cancellationToken = default)
    {
        var tenant = await authenticationRepository.GetTenantByIdAsync(tenantId);

        // Same guard as AcceptTenantSwitchToken: this Hub must serve the tenant the request is about.
        if (tenant == null || hostTenantCode == null ||
            !string.Equals(hostTenantCode, tenant.Code, StringComparison.OrdinalIgnoreCase))
        {
            Log.Warning("Customer API key refused: host tenant {HostTenant} does not match tenant {TenantId}",
                hostTenantCode, tenantId);
            return new CustomerApiKeyResult(CustomerApiKeyOutcome.TenantMismatch);
        }

        var credentials = Environment.GetEnvironmentVariable("SQLCredentials");
        if (string.IsNullOrEmpty(credentials))
        {
            throw new InvalidOperationException("Could not find a environment variable string named 'SQLCredentials'.");
        }

        connectionStringManager.SetConnectionString(tenant.Dbconnection + credentials);

        var contact = await despatchRepository.FetchContactWithClientAsync(contactId);
        if (contact == null) return new CustomerApiKeyResult(CustomerApiKeyOutcome.ContactNotFound);
        if (!contact.Active) return new CustomerApiKeyResult(CustomerApiKeyOutcome.Inactive);
        if (string.IsNullOrWhiteSpace(contact.UcctEmail)) return new CustomerApiKeyResult(CustomerApiKeyOutcome.NoEmail);

        if (contact.UcctClientId is not int homeClientId) return new CustomerApiKeyResult(CustomerApiKeyOutcome.NoHomeClient);

        var masterUser = await authenticationRepository.GetUserByEmailAsync(contact.UcctEmail);
        if (masterUser == null ||
            !await authenticationRepository.IsUserAssociatedWithTenantAsync(masterUser.UserId, tenant.TenantId))
        {
            return new CustomerApiKeyResult(CustomerApiKeyOutcome.NoLogin);
        }

        var issued = await issuer.IssueAsync(
            new ApiKeySubject(masterUser.Email, homeClientId, contact.UcctId, tenant.TenantId,
                tenant.Dbconnection, tenant.TimeZone, tenant.Code ?? string.Empty),
            requestedBy, "Configurator", cancellationToken);

        return new CustomerApiKeyResult(CustomerApiKeyOutcome.Issued, issued.Token, issued.ApiKeyId,
            issued.CreatedAtUtc, homeClientId, contact.UcctClient?.UcclName);
    }
}
