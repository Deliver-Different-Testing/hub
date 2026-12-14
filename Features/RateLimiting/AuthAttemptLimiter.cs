using System.Security.Cryptography;
using System.Text;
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

public sealed class AuthAttemptLimiter(TimeProvider? clock = null, int maxEntries = AuthAttemptLimiter.DefaultMaxEntries) : IAuthAttemptLimiter
{
    public const int DefaultMaxEntries = 50_000;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly int _maxEntries = Math.Max(maxEntries, 1);
    private readonly object _evictLock = new();
    private readonly ConcurrentDictionary<string, Queue<DateTimeOffset>> _attempts = new(StringComparer.Ordinal);

    public int EntryCount => _attempts.Count;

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
        var id = Id(bucket, key);
        if (!_attempts.ContainsKey(id) && _attempts.Count >= _maxEntries) MakeRoom(window);

        var queue = _attempts.GetOrAdd(id, _ => new Queue<DateTimeOffset>());
        lock (queue)
        {
            var now = _clock.GetUtcNow();
            Trim(queue, now, window);
            queue.Enqueue(now);
        }
    }

    public void Reset(string bucket, string key) => _attempts.TryRemove(Id(bucket, key), out _);

    private static string Id(string bucket, string key) =>
        bucket + "|" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Normalise(key))));

    private static void Trim(Queue<DateTimeOffset> queue, DateTimeOffset now, TimeSpan window)
    {
        while (queue.Count > 0 && queue.Peek() + window <= now) queue.Dequeue();
    }

    private void MakeRoom(TimeSpan window)
    {
        lock (_evictLock)
        {
            if (_attempts.Count < _maxEntries) return;

            var now = _clock.GetUtcNow();
            var live = new List<(string Id, int Count, DateTimeOffset Last)>();
            foreach (var (id, queue) in _attempts)
            {
                lock (queue)
                {
                    Trim(queue, now, window);
                    if (queue.Count == 0) _attempts.TryRemove(id, out _);
                    else live.Add((id, queue.Count, queue.Last()));
                }
            }

            var excess = _attempts.Count - _maxEntries * 9 / 10;
            if (excess <= 0) return;

            // Fewest attempts first, then least recent, so keys that have reached a limit are the last to go.
            foreach (var victim in live.OrderBy(e => e.Count).ThenBy(e => e.Last).Take(excess))
                _attempts.TryRemove(victim.Id, out _);
        }
    }
}
