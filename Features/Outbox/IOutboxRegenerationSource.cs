namespace Hub.Features.Outbox;

/// <summary>Tenant-DB reads for regeneration. Raw SqlClient: one proc and one projection.</summary>
public interface IOutboxRegenerationSource
{
    /// <summary>The row, only while the smppservice release worker has it claimed (Status 3) and it is in Regenerate mode.</summary>
    Task<OutboxRegenerationRow?> GetClaimedRowAsync(string tenantConnectionString, long id, CancellationToken ct);

    Task<OutboxContact?> GetContactAsync(string tenantConnectionString, int contactId, CancellationToken ct);
}