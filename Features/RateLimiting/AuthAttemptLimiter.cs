using System.Collections.Concurrent;

namespace Hub.Features.RateLimiting;

/// <summary>
/// Per-account counters for sign-in, forgot-password and reset-code attempts. The per-IP limit is a separate limiter
/// (HubRateLimiting); the two are never combined into one bucket, so one address cannot hide an attack on an account
/// and an attacker cannot lock an account out by spreading across addresses.
/// </summary>
public interface IAuthAttemptLimiter
{
    /// <summary>The time to wait when the key already holds <paramref name="limit"/> counted attempts in the window; null when allowed.</summary>
    TimeSpan? RetryAfter(string bucket, string key, int limit, TimeSpan window);

    void Record(string bucket, string key, TimeSpan window);

    void Reset(string bucket, string key);
}

public sealed class AuthAttemptLimiter(TimeProvider? clock = null) : IAuthAttemptLimiter
{
    private const int PruneThreshold = 20_000;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, Queue<DateTimeOffset>> _attempts = new(StringComparer.Ordinal);

    public static string Normalise(string? key) => (key ?? string.Empty).Trim().ToLowerInvariant();

    public TimeSpan? RetryAfter(string bucket, string key, int limit, TimeSpan window)
    {
        if (!_attempts.TryGetValue(Id(bucket, key), out var queue)) return null;

        lock (queue)
        {
            var now = _clock.GetUtcNow();
            Trim(queue, now, window);
            return queue.Count >= limit ? queue.Peek() + window - now : null;
        }
    }

    public void Record(string bucket, string key, TimeSpan window)
    {
        if (_attempts.Count > PruneThreshold) Prune(window);

        var queue = _attempts.GetOrAdd(Id(bucket, key), _ => new Queue<DateTimeOffset>());
        lock (queue)
        {
            var now = _clock.GetUtcNow();
            Trim(queue, now, window);
            queue.Enqueue(now);
        }
    }

    public void Reset(string bucket, string key) => _attempts.TryRemove(Id(bucket, key), out _);

    private static string Id(string bucket, string key) => bucket + "|" + Normalise(key);

    private static void Trim(Queue<DateTimeOffset> queue, DateTimeOffset now, TimeSpan window)
    {
        while (queue.Count > 0 && queue.Peek() + window <= now) queue.Dequeue();
    }

    private void Prune(TimeSpan window)
    {
        var now = _clock.GetUtcNow();
        foreach (var (id, queue) in _attempts)
        {
            lock (queue)
            {
                Trim(queue, now, window);
                if (queue.Count == 0) _attempts.TryRemove(id, out _);
            }
        }
    }
}
