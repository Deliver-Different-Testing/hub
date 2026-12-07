namespace Hub.Features.ApiKeys;

/// <summary>Who a key is for. <see cref="ClientId"/> is the contact's home client; the key books against it.</summary>
public sealed record ApiKeySubject(
    string Email,
    int ClientId,
    int ContactId,
    int TenantId,
    string Connection,
    string TimeZone,
    string TenantCode);

public sealed record IssuedApiKey(string Token, Guid ApiKeyId, DateTime CreatedAtUtc);

public interface IApiKeyIssuer
{
    /// <summary>
    /// Makes a key for the subject, records it in the tenant DB and revokes the contact's older keys. The tenant
    /// connection string must already be set on the scoped connection manager.
    /// </summary>
    Task<IssuedApiKey> IssueAsync(ApiKeySubject subject, string createdBy, string createdVia,
        CancellationToken cancellationToken = default);
}
