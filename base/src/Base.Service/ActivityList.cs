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

/// <summary>One running activity as the shell shows it: a short label and, when it knows, how far it is (0 to 1).</summary>
public sealed record ActivityView(string Label, double? Fraction)
{
    /// <summary>Whole percent, 0 to 100; null when the activity does not know its progress.</summary>
    public int? Percent => Fraction is { } f ? (int)Math.Round(f * 100, MidpointRounding.AwayFromZero) : null;

    /// <summary>"Update Calendar, 40 %" (the label alone without progress).</summary>
    public override string ToString() => Percent is { } p ? Label + ", " + p.ToString(CultureInfo.InvariantCulture) + " %" : Label;
}

/// <summary>
/// What the app is doing right now, for the ring at the person button of the shell (decision 775): an update, an import, a long job. In this process only and in memory (like the live channel): nothing is stored, a restart starts empty.
/// An app takes the list from its services and writes <c>using var run = activity.Begin(ActivityScope.Of(caller.UserId), "Update Calendar"); run.Report(0.4);</c>; disposing the handle ends it (also when the job throws).
/// <see cref="ActivityScope.Everyone"/> shows it to every signed-in person, <see cref="ActivityScope.Of"/> to one. <see cref="Changed"/> fires when the list a scope sees changes, but not for a report that keeps the same whole percent,
/// so a job that reports every item never floods the live channel. At most <see cref="Most"/> activities are held; beyond that <c>Begin</c> returns a handle that shows nothing.
/// </summary>
public sealed class ActivityList
{
    public const int Most = 50, LabelLength = 80;

    private readonly object _gate = new();
    private readonly List<Entry> _items = [];

    /// <summary>Told after every change a person could see: the scope of the changed activity. Called outside the lock; a handler must not throw (an exception is swallowed so a job is never broken by the shell).</summary>
    public event Action<ActivityScope>? Changed;

    internal sealed class Entry(ActivityScope scope, string label)
    {
        public readonly ActivityScope Scope = scope;
        public readonly string Label = label;
        public double? Fraction;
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
            foreach (var e in _items) if (e.Scope.IsEveryone || e.Scope.Person == person) list.Add(new ActivityView(e.Label, e.Fraction));
            return list;
        }
    }

    /// <summary>How many activities run now.</summary>
    public int Count { get { lock (_gate) return _items.Count; } }

    internal void Report(Entry? entry, double? fraction)
    {
        if (entry is null) return;
        var clean = Clamp(fraction);
        lock (_gate)
        {
            if (!_items.Contains(entry)) return;
            var before = new ActivityView(entry.Label, entry.Fraction).Percent;
            entry.Fraction = clean;
            if (before == new ActivityView(entry.Label, clean).Percent) return;
        }
        Tell(entry.Scope);
    }

    internal void End(Entry? entry)
    {
        if (entry is null) return;
        lock (_gate) { if (!_items.Remove(entry)) return; }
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

    public void Dispose() => _list.End(Entry);
}
