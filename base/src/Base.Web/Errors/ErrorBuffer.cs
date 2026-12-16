using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Base.Web;

/// <summary>One group of the buffer as it is sent: what <see cref="ErrorBuffer"/> holds for one fingerprint at the moment of the take.</summary>
public sealed record ErrorGroup(ErrorReport Report, int Count, DateTimeOffset First, DateTimeOffset Last);

/// <summary>
/// The memory of the error reports (decision 784): what the catch points give (<see cref="Request"/>, <see cref="Status"/>, <see cref="Worker"/>) is grouped by fingerprint with its count and its first and last time, at most
/// <see cref="MaxGroups"/> groups (a new fingerprint beyond that is dropped), and waits for <see cref="ErrorSender"/>. It lives in memory only and is never written to a disk. It takes nothing while the app is off
/// (<see cref="BaseAppOptions.ErrorReports"/>) or has no hub that holds the right <c>report</c> (<see cref="Linked"/>, set by the sender at the start and at every round): an app with no hub link keeps nothing. No call throws.
/// </summary>
public sealed class ErrorBuffer(BaseAppOptions options, TimeProvider clock)
{
    public const int MaxGroups = 500;

    /// <summary>How many sends a group may fail before it is dropped.</summary>
    public const int MaxTries = 3;

    /// <summary>Set in <c>HttpContext.Items</c> once an error of the request is reported, so the status of its answer is not reported a second time.</summary>
    internal const string ReportedKey = "base.error-reported";

    private sealed class Entry(ErrorReport report, DateTimeOffset now)
    {
        public readonly ErrorReport Report = report;
        public int Count;
        public DateTimeOffset First = now, Last = now;
        public int Tries;
        public long Seq;
    }

    private readonly object _lock = new();
    private readonly Dictionary<string, Entry> _groups = new(StringComparer.Ordinal);
    private volatile bool _linked;
    private long _seq;

    /// <summary>The app is on and linked to a hub that holds the right <c>report</c>: reports are taken.</summary>
    public bool On => options.ErrorReports && _linked;

    /// <summary>Whether a hub that holds the right <c>report</c> is linked. Set by the sender; false drops everything that waits.</summary>
    internal bool Linked
    {
        get => _linked;
        set
        {
            lock (_lock)
            {
                _linked = value;
                if (!value) _groups.Clear();
            }
        }
    }

    /// <summary>How many groups wait.</summary>
    public int Pending { get { lock (_lock) return _groups.Count; } }

    /// <summary>An exception of a request (the route template, never the path). Never throws.</summary>
    public void Request(Exception e, string? route, int status = StatusCodes.Status500InternalServerError)
    {
        if (!On) return;
        try { AddException(e, route, status, null); }
        catch (Exception) { /* a report never breaks the request */ }
    }

    /// <summary>An answer with a status of 500 or more that no exception explains. Never throws.</summary>
    public void Status(int status, string? route)
    {
        if (!On) return;
        try { Add(ErrorScrub.FromStatus(status, route, clock.GetUtcNow())); }
        catch (Exception) { /* a report never breaks the request */ }
    }

    /// <summary>An exception of a hosted worker, <paramref name="source"/> the type name of the worker. A stop of the server is no error. Never throws.</summary>
    public void Worker(string source, Exception e)
    {
        if (!On || e is OperationCanceledException) return;
        try { AddException(e, null, null, source); }
        catch (Exception) { /* a report never breaks the worker */ }
    }

    /// <summary>The request of this context, an exception: reports it (once) with the route template.</summary>
    internal static void OfRequest(HttpContext ctx, Exception e)
    {
        if (ctx.Items.ContainsKey(ReportedKey)) return;
        ctx.Items[ReportedKey] = true;
        if (ctx.RequestServices?.GetService(typeof(ErrorBuffer)) is ErrorBuffer buffer) buffer.Request(e, RouteOf(ctx));
    }

    /// <summary>The route template of the endpoint that answers, or null: never the path and never the query.</summary>
    internal static string? RouteOf(HttpContext ctx) => (ctx.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;

    private void AddException(Exception e, string? route, int? status, string? source)
    {
        var report = ErrorScrub.FromException(e, route, status, source, clock.GetUtcNow());
        if (!ErrorScrub.IsClientAbort(e, report)) Add(report);       // a client that went away is no mistake of ours
    }

    internal void Add(ErrorReport report)
    {
        lock (_lock)
        {
            if (!_linked || !options.ErrorReports) return;       // looked at again under the lock: nothing added after an unlink goes to another hub
            if (_groups.TryGetValue(report.Fingerprint, out var entry))
            {
                entry.Count++;
                entry.Last = report.Time;
                return;
            }
            if (_groups.Count >= MaxGroups)
            {
                // a new mistake is worth more than an old one that has waited: the oldest group goes
                var oldest = _groups.Values.MinBy(e => e.Seq)!;
                _groups.Remove(oldest.Report.Fingerprint);
            }
            _groups[report.Fingerprint] = new Entry(report, report.Time) { Count = 1, Seq = ++_seq };
        }
    }

    /// <summary>The oldest <paramref name="max"/> groups as they are now (a copy; the buffer keeps counting).</summary>
    internal List<ErrorGroup> Take(int max)
    {
        lock (_lock) return [.. _groups.Values.OrderBy(e => e.Seq).Take(max).Select(e => new ErrorGroup(e.Report, e.Count, e.First, e.Last))];
    }

    /// <summary>These groups were taken by the hub: what was counted in them is gone from the buffer, what came since stays.</summary>
    internal void Sent(IEnumerable<ErrorGroup> sent)
    {
        lock (_lock)
            foreach (var g in sent)
            {
                if (!_groups.TryGetValue(g.Report.Fingerprint, out var e)) continue;
                e.Count -= g.Count;
                if (e.Count <= 0) _groups.Remove(g.Report.Fingerprint);
                else { e.First = g.Last; e.Tries = 0; }       // what came while the send ran is a group of its own, from the moment of the last one sent
            }
    }

    /// <summary>The send of these groups failed in a way that may pass: each has one try less, and one that has used up its <see cref="MaxTries"/> is dropped.</summary>
    internal void Failed(IEnumerable<ErrorGroup> failed)
    {
        lock (_lock)
            foreach (var g in failed)
                if (_groups.TryGetValue(g.Report.Fingerprint, out var e) && ++e.Tries >= MaxTries) _groups.Remove(g.Report.Fingerprint);
    }

    /// <summary>These groups are refused for good (the hub says no): dropped at once.</summary>
    internal void Drop(IEnumerable<ErrorGroup> dropped)
    {
        lock (_lock)
            foreach (var g in dropped) _groups.Remove(g.Report.Fingerprint);
    }
}
