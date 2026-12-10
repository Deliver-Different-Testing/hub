namespace Hub.Features.Outbox;

public sealed record OutboxRegenerationResult(
    OutboxRegenerationStatus Status, string? Subject = null, string? Body = null, bool IsHtml = false, string? Reason = null)
{
    public static OutboxRegenerationResult NotFound { get; } = new(OutboxRegenerationStatus.NotFound);
    public static OutboxRegenerationResult Gone(string reason) => new(OutboxRegenerationStatus.Gone, Reason: reason);
    public static OutboxRegenerationResult Unavailable(string reason) => new(OutboxRegenerationStatus.Unavailable, Reason: reason);
}