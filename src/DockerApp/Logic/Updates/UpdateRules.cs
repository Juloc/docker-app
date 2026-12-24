using System.Globalization;
using System.Text.RegularExpressions;
using DockerApp.Stacks;

namespace DockerApp.Updates;

/// <summary>A tag that reads as a version: an optional <c>v</c>, one to three numbers and a suffix (<c>-alpine</c>); two tags are comparable when their shape (the prefix, how many numbers, the suffix) is the same.</summary>
public sealed record TagVersion(string Tag, bool V, int[] Numbers, string Suffix)
{
    public int Major => Numbers[0];
    public bool SameShape(TagVersion o) => V == o.V && Numbers.Length == o.Numbers.Length && Suffix == o.Suffix;

    public int CompareTo(TagVersion o)
    {
        for (var i = 0; i < Numbers.Length; i++) if (Numbers[i] != o.Numbers[i]) return Numbers[i].CompareTo(o.Numbers[i]);
        return 0;
    }
}

/// <summary>What a registry has that is newer than the tag that runs: the tag, and whether it is another major version (a person decides on those, the window leaves them).</summary>
public sealed record NewerTag(string Tag, bool Major);

/// <summary>The settings of the update window (decision 74), read from the stored installation settings.</summary>
public sealed record WindowSettings(bool On, IReadOnlySet<DayOfWeek> Days, int StartHour, int Hours, int CheckHours)
{
    public static readonly WindowSettings Off = new(false, UpdateRules.AllDays, UpdateRules.DefaultStart, UpdateRules.DefaultHours, UpdateRules.DefaultCheckHours);
}

/// <summary>What JulOS says of itself (slice 6, docs/UPDATES-CONTRACT.md): how many people use it, and when it said so.</summary>
public sealed record JulosActivity(int ActiveSessions, DateTimeOffset At);

/// <summary>
/// The rules of the updates, pure (slice 6, decision 74): which tags count as newer, the kind of a change, when the window is open, what the settings mean and when a core update must wait. Nothing here reads the clock, a file or the network: the callers hand in
/// what is needed, so every rule has a test with a made-up moment.
/// </summary>
public static partial class UpdateRules
{
    public const string WindowOnKey = "updates.window.on", WindowDaysKey = "updates.window.days", WindowStartKey = "updates.window.start", WindowHoursKey = "updates.window.hours", CheckHoursKey = "updates.check.hours";
    public const int DefaultStart = 3, DefaultHours = 2, DefaultCheckHours = 12, MaxHours = 12, MaxCheckHours = 168;

    /// <summary>The choices of the setting "days": every night, the weekdays, the weekend, or one day a week.</summary>
    public static readonly string[] DayWords = ["all", "weekdays", "weekend", "mon", "tue", "wed", "thu", "fri", "sat", "sun"];
    public static readonly IReadOnlySet<DayOfWeek> AllDays = new HashSet<DayOfWeek> { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday };

    /// <summary>How long a failed update is not tried again by the window; a person's own click ignores it.</summary>
    public static readonly TimeSpan FailureHold = TimeSpan.FromDays(3);

    /// <summary>JulOS's word that somebody uses it counts for this long; an older word, or none, is "in use" (we do not know, so we wait).</summary>
    public static readonly TimeSpan ActivityFresh = TimeSpan.FromMinutes(10);

    /// <summary>The codes after which the window tries again at its next look: nothing was done, nothing is wrong with the new version.</summary>
    public static readonly string[] Transient = ["not_healthy", "deploy_busy", "too_many", "no_space", "compose_unavailable", "busy", "julos_in_use", "side_file_missing", "runs_unlike_stored", "docker_unavailable", "not_released"];

    [GeneratedRegex(@"^(v?)(\d{1,6})(?:\.(\d{1,6}))?(?:\.(\d{1,6}))?(?:-([A-Za-z0-9._-]{1,40}))?\z")] private static partial Regex TagPattern();

    public static TagVersion? ParseTag(string? tag)
    {
        if (tag is null || TagPattern().Match(tag) is not { Success: true } m) return null;
        var numbers = new List<int> { int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) };
        if (m.Groups[3].Success) numbers.Add(int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture));
        if (m.Groups[4].Success) numbers.Add(int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture));
        return new TagVersion(tag, m.Groups[1].Length > 0, [.. numbers], m.Groups[5].Success ? m.Groups[5].Value : "");
    }

    /// <summary>
    /// The newest tag of the same shape that is higher than the running one: the highest of the same major version, else the highest of a higher major (marked, the window leaves it). Null when the running tag is no version, or nothing is higher.
    /// </summary>
    public static NewerTag? Newest(string? running, IEnumerable<string> tags)
    {
        if (ParseTag(running) is not { } current) return null;
        var higher = tags.Select(ParseTag).OfType<TagVersion>().Where(t => t.SameShape(current) && t.CompareTo(current) > 0).ToList();
        if (higher.Count == 0) return null;
        TagVersion? best = null;
        foreach (var t in higher.Where(t => t.Major == current.Major)) if (best is null || t.CompareTo(best) > 0) best = t;
        if (best is not null) return new NewerTag(best.Tag, false);
        foreach (var t in higher) if (best is null || t.CompareTo(best) > 0) best = t;
        return new NewerTag(best!.Tag, true);
    }

    /// <summary><c>patch</c>, <c>minor</c> or <c>major</c> between two versions written as numbers with dots (a tag or a catalog version); <c>change</c> when they cannot be told.</summary>
    public static string Change(string? from, string? to)
    {
        if (ParseTag(from) is not { } a || ParseTag(to) is not { } b) return "change";
        if (a.Major != b.Major) return "major";
        var minorA = a.Numbers.Length > 1 ? a.Numbers[1] : 0;
        var minorB = b.Numbers.Length > 1 ? b.Numbers[1] : 0;
        return minorA != minorB ? "minor" : "patch";
    }

    /// <summary>How many updates are on offer, as the rows count them: one for each stack, and a stack that is kept back never counts.</summary>
    public static int Offered(IEnumerable<UpdateCandidate> fitting, Func<string, bool> keptBack) => fitting.Where(c => c.IsUpdate && !keptBack(c.Stack)).Select(c => c.Stack).Distinct(StringComparer.Ordinal).Count();

    // ---- what a person skipped (decision 257)

    /// <summary>What a skip names: the new reference and the version's word, so that a tag without a fingerprint that moves again is offered again.</summary>
    public static string SkipKey(UpdateCandidate c) => (c.Listed ?? c.NewRef) + "|" + c.To;

    public static bool IsSkipped(IReadOnlyList<UpdateSkip> skips, UpdateCandidate c) => skips.Any(s => s.Stack == c.Stack && s.Target == SkipKey(c));

    /// <summary>A scan without what was skipped: the skipped candidates stand apart, so that the page can show them.</summary>
    public static UpdateScan Without(UpdateScan scan, IReadOnlyList<UpdateSkip> skips) => skips.Count == 0 || scan.Candidates.Count == 0 ? scan : scan with
    {
        Candidates = [.. scan.Candidates.Where(c => !IsSkipped(skips, c))],
        Skipped = [.. scan.Candidates.Where(c => IsSkipped(skips, c))],
    };

    // ---- the window

    /// <summary>
    /// The day the window of this moment started on (a window that crosses midnight belongs to the day it started), or null when it is closed. <paramref name="local"/> is the installation's local time.
    /// </summary>
    public static DateOnly? WindowDay(DateTime local, WindowSettings w)
    {
        if (!w.On) return null;
        foreach (var back in new[] { 0, 1 })
        {
            var day = DateOnly.FromDateTime(local).AddDays(-back);
            if (!w.Days.Contains(day.DayOfWeek)) continue;
            var start = day.ToDateTime(new TimeOnly(w.StartHour, 0));
            if (local >= start && local < start.AddHours(w.Hours)) return day;
        }
        return null;
    }

    /// <summary>The next moment (local) the window opens, from <paramref name="local"/> on, within the next eight days; null when it is off or no day is chosen.</summary>
    public static DateTime? NextStart(DateTime local, WindowSettings w)
    {
        if (!w.On || w.Days.Count == 0) return null;
        for (var ahead = 0; ahead <= 8; ahead++)
        {
            var day = DateOnly.FromDateTime(local).AddDays(ahead);
            if (!w.Days.Contains(day.DayOfWeek)) continue;
            var start = day.ToDateTime(new TimeOnly(w.StartHour, 0));
            if (start > local) return start;
        }
        return null;
    }

    public static IReadOnlySet<DayOfWeek> DaysOf(string word) => word switch
    {
        "weekdays" => new HashSet<DayOfWeek> { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday },
        "weekend" => new HashSet<DayOfWeek> { DayOfWeek.Saturday, DayOfWeek.Sunday },
        "mon" => new HashSet<DayOfWeek> { DayOfWeek.Monday }, "tue" => new HashSet<DayOfWeek> { DayOfWeek.Tuesday }, "wed" => new HashSet<DayOfWeek> { DayOfWeek.Wednesday },
        "thu" => new HashSet<DayOfWeek> { DayOfWeek.Thursday }, "fri" => new HashSet<DayOfWeek> { DayOfWeek.Friday }, "sat" => new HashSet<DayOfWeek> { DayOfWeek.Saturday }, "sun" => new HashSet<DayOfWeek> { DayOfWeek.Sunday },
        _ => AllDays,
    };

    /// <summary>The settings from the stored installation settings (JSON by key); anything missing or unreadable is the default, and a wrong number is clamped.</summary>
    public static WindowSettings Read(IReadOnlyDictionary<string, string> stored)
    {
        var on = stored.TryGetValue(WindowOnKey, out var j) && j.Trim() == "true";
        var days = stored.TryGetValue(WindowDaysKey, out var d) ? DaysOf(d.Trim().Trim('"')) : AllDays;
        return new WindowSettings(on, days, Int(stored, WindowStartKey, 0, 23, DefaultStart), Int(stored, WindowHoursKey, 1, MaxHours, DefaultHours), Int(stored, CheckHoursKey, 1, MaxCheckHours, DefaultCheckHours));
    }

    private static int Int(IReadOnlyDictionary<string, string> stored, string key, int min, int max, int fallback) =>
        stored.TryGetValue(key, out var json) && int.TryParse(json, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? Math.Clamp(n, min, max) : fallback;

    // ---- the core

    /// <summary>
    /// Whether somebody uses JulOS (decision 63): yes when it says so, and also when it has not said anything lately or at all (no word is "we do not know", and an update must not cut somebody off, so it waits).
    /// </summary>
    public static bool JulosInUse(JulosActivity? said, DateTimeOffset now) => said is null || now - said.At > ActivityFresh || said.At - now > ActivityFresh || said.ActiveSessions > 0;

    /// <summary>A failed update is held back by the window while its mark is younger than <see cref="FailureHold"/>.</summary>
    public static bool Held(DateTimeOffset failedAt, DateTimeOffset now) => now - failedAt < FailureHold;

    /// <summary>Whether a mark names this candidate's new image: the target of a mark is one reference or, for marks of older versions, references joined by <c>;</c>; the compare is exact, never a part of a name.</summary>
    public static bool Marked(UpdateFailure mark, UpdateCandidate c) => mark.Stack == c.Stack && mark.Target.Split(';').Contains(c.Listed ?? c.NewRef, StringComparer.Ordinal);

    /// <summary>Whether the window must leave this candidate alone: a mark of its stack names its new image and is younger than <see cref="FailureHold"/>.</summary>
    public static bool Held(IEnumerable<UpdateFailure> marks, UpdateCandidate c, DateTimeOffset now) => marks.Any(m => Marked(m, c) && Held(m.FailedAt, now));

    public static bool IsTransient(string code) => Transient.Contains(code);

    // ---- the list against the stored version

    /// <summary>
    /// Whether a candidate still fits the stored current version of its stack (decision 219): the version names, for the candidate's service, the image the candidate was made for. A file the form cannot hold (<paramref name="model"/> null) names none;
    /// nothing is ever written into it, so only a row that says so stays.
    /// </summary>
    public static bool Fits(UpdateCandidate c, ComposeModel? model) =>
        model is null ? !c.Rewritable : model.Services.FirstOrDefault(s => s.Name == c.Service)?.Image.Value == c.Image;

    /// <summary>The candidates that pass <paramref name="keep"/>. The images of one app that move together (<see cref="UpdateCandidate.App"/>) pass all or none.</summary>
    public static List<UpdateCandidate> Together(IReadOnlyList<UpdateCandidate> all, Func<UpdateCandidate, bool> keep)
    {
        var passed = all.Select(c => (Candidate: c, Ok: keep(c))).ToList();
        var broken = passed.Where(p => !p.Ok && p.Candidate.App is not null).Select(p => (p.Candidate.Stack, p.Candidate.App)).ToHashSet();
        return [.. passed.Where(p => p.Ok && !broken.Contains((p.Candidate.Stack, p.Candidate.App))).Select(p => p.Candidate)];
    }

    /// <summary>The candidates that still fit the stored current versions (<paramref name="composes"/>: the Compose text of each stack's version by name; a stack that is not there keeps none).</summary>
    public static List<UpdateCandidate> Fitting(IReadOnlyList<UpdateCandidate> all, IReadOnlyDictionary<string, string> composes)
    {
        var models = all.Select(c => c.Stack).Distinct(StringComparer.Ordinal).Where(composes.ContainsKey).ToDictionary(s => s, s => ComposeModel.Parse(composes[s]).Model, StringComparer.Ordinal);
        return Together(all, c => models.TryGetValue(c.Stack, out var model) && Fits(c, model));
    }

    /// <summary>The rows that are no update and still fit: the same rule as for a candidate, so a row goes away when the stored file no longer names the image it speaks of.</summary>
    public static List<UpdateRow> Fitting(IReadOnlyList<UpdateRow> rows, IReadOnlyDictionary<string, string> composes)
    {
        var fit = Fitting([.. rows.Select(r => r.Candidate)], composes).ToHashSet();
        return [.. rows.Where(r => fit.Contains(r.Candidate))];
    }
}
