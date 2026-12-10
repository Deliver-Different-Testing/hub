namespace Hub.Features.Outbox;

public enum OutboxRegenerationStatus
{
    /// <summary>The message was rebuilt with a fresh reset key.</summary>
    Rebuilt,
    /// <summary>No claimed Regenerate row with that id in this tenant (wrong id, not being sent right now, or another tenant).</summary>
    NotFound,
    /// <summary>The row exists but cannot be rebuilt (contact gone, no login, no link). The worker fails it at once.</summary>
    Gone,
    /// <summary>This Hub cannot tell which tenant it serves, or cannot reach its database. The worker retries.</summary>
    Unavailable,
}