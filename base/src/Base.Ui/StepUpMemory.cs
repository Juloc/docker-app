using System.Collections.Concurrent;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Base.Ui;

/// <summary>
/// What a person typed into a form when its post was answered with "confirm it is you first" (AUTH-15), kept for the round trip through the confirm page, so the form is not empty when they come back (and when they cancel).
/// Nothing is kept unless the page names the field on purpose (<see cref="PageAttribute.KeepOnStepUp"/>: an allowlist, no guess by name); a password, a control that shows no value and a hidden field can never be named, the page fails when
/// it is written. Where it lives: in the memory of this server process only, never in the address, a cookie or the browser's storage, and never written to a log or the database. Whose it is: bound to the session (a second session, or a person who
/// signs in again, finds nothing) and to the address of the page. How long: ten minutes, and taken once (the next visit of that page by that session removes it). How much: at most 30 fields of 2000 characters, and the whole memory is capped, so a caller
/// cannot grow it by repeating posts.
/// </summary>
internal sealed class StepUpMemory(TimeProvider? clock = null)
{
    internal static readonly TimeSpan Life = TimeSpan.FromMinutes(10);
    internal const int MaxFields = 30, MaxLength = 2000, MaxEntries = 1000;

    private readonly ConcurrentDictionary<(Guid Session, string Path), (DateTimeOffset Until, Dictionary<string, string> Values)> _kept = new();

    private DateTimeOffset Now => (clock ?? TimeProvider.System).GetUtcNow();

    /// <summary>Whether a field name is on the list: exactly, or by a prefix when an entry ends with <c>*</c> (<c>want_hub_*</c>), for a form whose fields come from the app's own list.</summary>
    internal static bool Allows(IReadOnlySet<string> allowed, string name)
    {
        if (allowed.Contains(name)) return true;
        foreach (var entry in allowed) if (entry.Length > 1 && entry[^1] == '*' && name.StartsWith(entry.AsSpan(0, entry.Length - 1), StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>Keeps the named fields of a post (and only those), for this session and this page. Nothing is kept when none qualifies.</summary>
    public void Keep(Guid session, string path, IFormCollection form, IReadOnlySet<string> allowed)
    {
        var values = new Dictionary<string, string>();
        foreach (var (name, raw) in form)
        {
            if (values.Count >= MaxFields) break;
            if (!Allows(allowed, name) || name.Length > 100 || raw.Count != 1 || raw[0] is not { } text || text.Length > MaxLength) continue;
            values[name] = text;
        }
        if (values.Count == 0) return;
        var now = Now;
        if (_kept.Count >= MaxEntries)
        {
            foreach (var (key, entry) in _kept) if (entry.Until <= now) _kept.TryRemove(key, out _);
            if (_kept.Count >= MaxEntries) return;                          // still full of live entries: this one is not kept, the form is simply empty after the round trip
        }
        _kept[(session, path)] = (now + Life, values);
    }

    /// <summary>The kept fields of this session and page, once; null when there are none or they are too old.</summary>
    public FormData? Take(Guid session, string path)
    {
        if (!_kept.TryRemove((session, path), out var entry) || entry.Until <= Now) return null;
        return new FormData(new FormCollection(entry.Values.ToDictionary(v => v.Key, v => new StringValues(v.Value))));
    }

    internal int Count => _kept.Count;
}
