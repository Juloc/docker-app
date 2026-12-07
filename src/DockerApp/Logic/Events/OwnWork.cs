using DockerApp.History;

namespace DockerApp.Events;

/// <summary>
/// What this app itself is doing to the machine (slice 7, decision 75), so that its own stops, restarts and updates do not alarm: every job that writes a line of the history ("running" until it ends) is entered here by <see cref="JobHistory"/>.
/// A container is covered while a job of its stack runs, or of that container by name, and for <see cref="Grace"/> after the job ended (the engine's events come a moment after the call returned). A job that never ends (the app stopped in the middle, a
/// history line that could not be written) covers for at most <see cref="MaxOpen"/>. A job without a stack (a clean-up) covers only the container it names.
/// </summary>
public sealed class OwnWork(TimeProvider time)
{
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(45), MaxOpen = TimeSpan.FromHours(2);

    private sealed record Job(string? Stack, string? Target, DateTimeOffset Began, DateTimeOffset? Ended);

    private readonly object _gate = new();
    private readonly Dictionary<long, Job> _jobs = [];
    private long _next;

    /// <summary>A job began on this stack or container; the key goes to <see cref="Ended"/>.</summary>
    public long Began(string? stack, string? target)
    {
        lock (_gate)
        {
            var key = ++_next;
            _jobs[key] = new Job(stack, target, time.GetUtcNow(), null);
            Prune();
            return key;
        }
    }

    public void Ended(long key)
    {
        lock (_gate)
            if (_jobs.TryGetValue(key, out var job)) _jobs[key] = job with { Ended = time.GetUtcNow() };
    }

    /// <summary>Whether a job of this app covered the container at <paramref name="at"/> (the moment the engine gave the event).</summary>
    public bool Covers(string? stack, string container, DateTimeOffset at)
    {
        lock (_gate)
            foreach (var job in _jobs.Values)
            {
                var from = job.Began - TimeSpan.FromSeconds(2);
                var to = job.Ended is { } end ? end + Grace : job.Began + MaxOpen;
                if (at < from || at > to) continue;
                if (job.Stack is not null && job.Stack == stack || job.Target is not null && job.Target == container) return true;
            }
        return false;
    }

    private void Prune()
    {
        var now = time.GetUtcNow();
        foreach (var (key, job) in _jobs.Where(p => (p.Value.Ended is { } e ? now - e > Grace * 4 : now - p.Value.Began > MaxOpen)).ToList()) _jobs.Remove(key);
    }
}
