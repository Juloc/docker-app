using System.Collections.Concurrent;

namespace Base.Accounts;

/// <summary>
/// Limits the passkey doors per address (asking for options and checking answers): at most <see cref="PasskeyRules.RequestsPerMinute"/> a minute. Apart from the lock after wrong tries (<see cref="LoginLimiter"/>), which counts only failures:
/// this one counts requests that succeed too, because asking for options already writes a row. In memory, like the lock; a restart clears it.
/// </summary>
public sealed class PasskeyThrottle(TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, Queue<DateTimeOffset>> _hits = new();

    /// <summary>True: the request may go on and is counted. False: too many; the seconds to wait are in <paramref name="retryAfter"/>.</summary>
    public bool Allow(string key, out int retryAfter)
    {
        var now = _clock.GetUtcNow();
        var q = _hits.GetOrAdd(key, _ => new Queue<DateTimeOffset>());
        lock (q)
        {
            while (q.Count > 0 && now - q.Peek() >= TimeSpan.FromMinutes(1)) q.Dequeue();
            if (q.Count >= PasskeyRules.RequestsPerMinute) { retryAfter = Math.Max(1, (int)Math.Ceiling((q.Peek() + TimeSpan.FromMinutes(1) - now).TotalSeconds)); return false; }
            q.Enqueue(now);
        }
        retryAfter = 0;
        if (_hits.Count > 5000) Sweep(now);
        return true;
    }

    private void Sweep(DateTimeOffset now)
    {
        foreach (var (k, q) in _hits) lock (q) if (q.Count == 0 || now - q.Peek() >= TimeSpan.FromMinutes(1)) _hits.TryRemove(k, out _);
    }
}
