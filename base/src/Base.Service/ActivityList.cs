using System.Globalization;

namespace Base.Service;

/// <summary>Who sees a running activity: one person (the one who started it, or the one it is done for), or every signed-in person.</summary>
public readonly record struct ActivityScope
{
    private ActivityScope(Guid? person) { Person = person; }

    /// <summary>The person this scope names; null for <see cref="Everyone"/>.</summary>
    public Guid? Person { get; }

    public bool IsEveryone => Person is null;

    public static ActivityScope Of(Guid person) => new(person);

    public static ActivityScope Everyone => new(null);
}

/// <summary>
/// One running activity as the shell shows it: a short label and, when it knows, how far it is (0 to 1). An activity that counts its items (4 of 12 pictures) also gives <see cref="Done"/> and <see cref="Total"/>; the profile row says them in words.
/// </summary>
public sealed record ActivityView(string Label, double? Fraction, int? Done = null, int? Total = null)
{
    /// <summary>Whole percent, 0 to 100; null when the activity does not know its progress.</summary>
    public int? Percent => Fraction is { } f ? (int)Math.Round(f * 100, MidpointRounding.AwayFromZero) : null;

    /// <summary>"Update Calendar, 40 %" (the label alone without progress).</summary>
    public override string ToString() => Percent is { } p ? Label + ", " + p.ToString(CultureInfo.InvariantCulture) + " %" : Label;
}

/// <summary>How an activity of a person ended and is waiting to be seen: <see cref="Failed"/> false is "finished" (green), true is "failed" (red). <see cref="Seen"/> is set when the person opened their profile page; it is shown there once more and goes at the next opening.</summary>
public sealed record ActivityResult(long Id, string Label, bool Failed, bool Seen, DateTimeOffset At);

/// <summary>
/// What the app is doing right now, for the ring at the person button of the shell (decision 775): an update, an import, a long job. In this process only and in memory (like the live channel): nothing is stored, a restart starts empty.
/// An app takes the list from its services and writes <c>using var run = activity.Begin(ActivityScope.Of(caller.UserId), "Update Calendar"); run.Report(0.4);</c>; disposing the handle ends it (also when the job throws).
/// <see cref="ActivityScope.Everyone"/> shows it to every signed-in person, <see cref="ActivityScope.Of"/> to one. <see cref="Changed"/> fires when the list a scope sees changes, but not for a report that keeps the same whole percent,
/// so a job that reports every item never floods the live channel. At most <see cref="Most"/> activities are held; beyond that <c>Begin</c> returns a handle that shows nothing.
/// </summary>
public sealed class ActivityList
{
    public const int Most = 50, LabelLength = 80;

    /// <summary>The results kept per person: the newest this many (an older one goes first).</summary>
    public const int MostResults = 5;

    private readonly object _gate = new();
    private readonly List<Entry> _items = [];
    private readonly Dictionary<Guid, List<ActivityResult>> _results = [];
    private readonly TimeProvider _clock;
    private long _resultId;

    public ActivityList(TimeProvider? clock = null) { _clock = clock ?? TimeProvider.System; }

    /// <summary>Told after every change a person could see: the scope of the changed activity. Called outside the lock; a handler must not throw (an exception is swallowed so a job is never broken by the shell).</summary>
    public event Action<ActivityScope>? Changed;

    internal sealed class Entry(ActivityScope scope, string label)
    {
        public readonly ActivityScope Scope = scope;
        public readonly string Label = label;
        public double? Fraction;
        public int? Done, Total;
        public bool Failed, Finished;
    }

    /// <summary>Starts an activity. The label is plain text (the shell encodes it), at most <see cref="LabelLength"/> characters (longer is cut), never empty.</summary>
    public ActivityHandle Begin(ActivityScope scope, string label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        label = label.Trim();
        if (label.Length > LabelLength) label = label[..LabelLength];
        Entry entry = new(scope, label);
        lock (_gate)
        {
            if (_items.Count >= Most) return new ActivityHandle(this, null);
            _items.Add(entry);
            // a new job of the person takes the "finished" lines away (a failure stays until the person has seen it)
            if (scope.Person is { } who && _results.TryGetValue(who, out var kept)) { kept.RemoveAll(r => !r.Failed); if (kept.Count == 0) _results.Remove(who); }
        }
        Tell(scope);
        return new ActivityHandle(this, entry);
    }

    /// <summary>What a person sees now, oldest first: their own activities and those of everyone.</summary>
    public IReadOnlyList<ActivityView> For(Guid person)
    {
        lock (_gate)
        {
            if (_items.Count == 0) return [];
            List<ActivityView> list = [];
            foreach (var e in _items) if (e.Scope.IsEveryone || e.Scope.Person == person) list.Add(new ActivityView(e.Label, e.Fraction, e.Done, e.Total));
            return list;
        }
    }

    /// <summary>What ended for a person and has not been seen: first the failed ones, newest first within each. These show at the avatar and in the line of the profile row until the person opens the profile page.</summary>
    public IReadOnlyList<ActivityResult> Unseen(Guid person) => Results(person, seen: false);

    /// <summary>All results of a person that the notifications page shows: those not seen yet, and those it showed at the last opening.</summary>
    public IReadOnlyList<ActivityResult> ResultsFor(Guid person) => Results(person, seen: null);

    private IReadOnlyList<ActivityResult> Results(Guid person, bool? seen)
    {
        lock (_gate)
        {
            if (!_results.TryGetValue(person, out var list)) return [];
            return [.. list.Where(r => seen is null || r.Seen == seen).OrderByDescending(r => r.Failed).ThenByDescending(r => r.Id)];
        }
    }

    /// <summary>
    /// The person opened their profile page: the results that were shown there at the last opening go, the ones waiting are now seen (the page shows them this once). With <paramref name="keepShown"/> (a result that arrives while the page is open)
    /// nothing goes: it only marks what arrived as seen. Returns whether anything changed.
    /// </summary>
    public bool Opened(Guid person, bool keepShown = false)
    {
        lock (_gate)
        {
            if (!_results.TryGetValue(person, out var list) || list.Count == 0) return false;
            var changed = false;
            if (!keepShown) changed = list.RemoveAll(r => r.Seen) > 0;
            for (var i = 0; i < list.Count; i++) if (!list[i].Seen) { list[i] = list[i] with { Seen = true }; changed = true; }
            if (list.Count == 0) _results.Remove(person);
            if (!changed) return false;
        }
        Tell(ActivityScope.Of(person));
        return true;
    }

    /// <summary>How many activities run now.</summary>
    public int Count { get { lock (_gate) return _items.Count; } }

    internal void Report(Entry? entry, double? fraction, int? done = null, int? total = null)
    {
        if (entry is null) return;
        var clean = Clamp(fraction);
        lock (_gate)
        {
            if (!_items.Contains(entry)) return;
            var before = new ActivityView(entry.Label, entry.Fraction).Percent;
            var counted = (entry.Done, entry.Total);
            entry.Fraction = clean;
            if (done is not null || total is not null) { entry.Done = done; entry.Total = total; }
            if (before == new ActivityView(entry.Label, clean).Percent && counted == (entry.Done, entry.Total)) return;
        }
        Tell(entry.Scope);
    }

    internal void End(Entry? entry)
    {
        if (entry is null) return;
        lock (_gate)
        {
            if (!_items.Remove(entry)) return;
            // a person's own activity that said how it ended stays as a result until they have seen it; one that said nothing (cancelled, or thrown out of) claims nothing; one for everyone has no one to tell
            if (entry.Scope.Person is { } who && (entry.Finished || entry.Failed))
            {
                if (!_results.TryGetValue(who, out var list)) _results[who] = list = [];
                list.Add(new ActivityResult(++_resultId, entry.Label, entry.Failed, false, _clock.GetUtcNow()));
                while (list.Count > MostResults) list.RemoveAt(0);
            }
        }
        Tell(entry.Scope);
    }

    /// <summary>0 to 1; a number outside is cut to the edge, NaN and infinity mean "unknown".</summary>
    public static double? Clamp(double? fraction) => fraction is { } f && double.IsFinite(f) ? Math.Clamp(f, 0, 1) : null;

    /// <summary>The ring's progress for several activities: the mean when all know theirs, else null (the ring turns).</summary>
    public static double? Combined(IReadOnlyList<ActivityView> list)
    {
        if (list.Count == 0) return null;
        double sum = 0;
        foreach (var a in list) { if (a.Fraction is not { } f) return null; sum += f; }
        return sum / list.Count;
    }

    /// <summary>The words for a tooltip and a screen reader: "Update Calendar, 40 %; Import".</summary>
    public static string Summary(IReadOnlyList<ActivityView> list) => string.Join("; ", list);

    private void Tell(ActivityScope scope)
    {
        try { Changed?.Invoke(scope); }
        catch (Exception e) when (e is not OutOfMemoryException) { /* the shell's news never breaks the job that reports */ }
    }
}

/// <summary>What <see cref="ActivityList.Begin"/> gives back: report how far it is, and dispose when it is over.</summary>
public sealed class ActivityHandle : IDisposable
{
    private readonly ActivityList _list;
    internal ActivityList.Entry? Entry { get; }

    internal ActivityHandle(ActivityList list, ActivityList.Entry? entry) { _list = list; Entry = entry; }

    /// <summary>How far it is, 0 to 1 (a value outside is cut); null: not known, the ring turns.</summary>
    public void Report(double? fraction) => _list.Report(Entry, fraction);

    /// <summary>How far it is in items: "4 of 12 pictures" (the profile row says it so); the bar is <paramref name="done"/> over <paramref name="total"/>.</summary>
    public void Report(int done, int total) => _list.Report(Entry, total > 0 ? (double)Math.Clamp(done, 0, total) / total : null, Math.Max(0, done), Math.Max(0, total));

    /// <summary>Call as the last line of a job that worked: the person sees "finished" until they have opened their profile. Without it nothing is claimed: a job that threw or was cancelled never shows as finished.</summary>
    public void Finish() { if (Entry is { } e) e.Finished = true; }

    /// <summary>Call when the job failed: the person sees it red until they have opened their profile (it wins over <see cref="Finish"/>).</summary>
    public void Fail() { if (Entry is { } e) e.Failed = true; }

    public void Dispose() => _list.End(Entry);
}
