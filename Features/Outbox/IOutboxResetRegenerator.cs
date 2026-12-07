namespace Hub.Features.Outbox;

public interface IOutboxResetRegenerator
{
    Task<OutboxRegenerationResult> RegenerateAsync(long outboxId, CancellationToken ct);
}