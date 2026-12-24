using System.Text.RegularExpressions;
using DockerApp.Install;

namespace DockerApp.Updates;

/// <summary>
/// Whether a tool may apply an offered update without the person (decision 235), pure: only the same registry and repository, only what is provably newer than what RUNS, never another major version. The refusals are fixed words (<c>older</c>,
/// <c>other_source</c>, <c>runs_other</c>, <c>major</c>, <c>waiting</c>, <c>core</c>, <c>cannot_tell</c>); <c>cannot_tell</c> also names what could not be told.
/// </summary>
public static partial class UpdateJudge
{
    /// <summary>What an image cannot say, and that the person may still be asked about (<c>update_unproven</c>): a tag that moved, a running image the catalog does not know, two versions that have no order.</summary>
    public static readonly string[] Askable = ["tag_moved", "running_unknown", "not_ordered"];

    /// <summary>A null <see cref="Word"/> is "provably newer". <c>current</c> is "this is what runs already": nothing to do and nothing wrong.</summary>
    public sealed record Verdict(string? Word, string? Unknown = null)
    {
        public static readonly Verdict Newer = new((string?)null), Current = new("current");
        public static Verdict No(string word) => new(word);
        public static Verdict CannotTell(string what) => new("cannot_tell", what);
    }

    [GeneratedRegex(@"^v?[0-9]{1,6}(\.[0-9]{1,6}){0,3}(-[a-z]{1,8}(\.?[0-9]{1,6})?)?\z")] private static partial Regex Form();

    /// <summary>A version as a tool may say it: digits, dots and one short word. A tag is written by strangers, so anything else is the word <c>other</c>; null stays null.</summary>
    public static string? VersionForm(string? text) => text is null ? null : Form().IsMatch(text) ? text : "other";

    /// <summary><paramref name="running"/> are the running containers of the candidate's service; <paramref name="versions"/> the catalog's.</summary>
    public static Verdict Judge(UpdateCandidate c, IReadOnlyList<RunningImage> running, IReadOnlyList<CatalogVersion> versions)
    {
        if (c.Core) return Verdict.No("core");
        if (c.MayRunFrom is not null) return Verdict.No("waiting");
        if (ImageRef.Parse(c.NewRef) is not { } next || ImageRef.Parse(c.Image) is not { } stored) return Verdict.CannotTell("source_unknown");
        if (!SameSource(next, stored)) return Verdict.No("other_source");
        foreach (var r in running)
        {
            if (ImageRef.Parse(r.Image) is not { } made) return Verdict.CannotTell("source_unknown");
            if (!SameSource(next, made)) return Verdict.No("other_source");
        }
        if (!c.Rewritable) return Verdict.CannotTell("not_rewritable");
        if (running.Count == 0) return Verdict.CannotTell("nothing_runs");
        if (c.Major) return Verdict.No("major");

        Verdict? unknown = null;
        var current = 0;
        foreach (var r in running)
        {
            var made = ImageRef.Parse(r.Image)!;
            var prints = new HashSet<string>(r.Fingerprints, StringComparer.Ordinal);
            if (made.Digest is not null) prints.Add(made.Digest);
            if (next.Digest is not null && prints.Contains(next.Digest)) { current++; continue; }
            var one = c.Source switch
            {
                "catalog" => Catalog(c, made, prints, versions),
                "registry" => Tags(made.Tag, next.Tag),
                _ => Verdict.CannotTell("tag_moved"),
            };
            if (one.Word is "older" or "major") return one;
            if (one.Word is not null) unknown = one;
        }
        return current == running.Count ? Verdict.Current : unknown ?? Verdict.Newer;
    }

    private static bool SameSource(ImageRef a, ImageRef b) => a.Registry == b.Registry && a.Repository == b.Repository;

    private static Verdict Catalog(UpdateCandidate c, ImageRef made, IReadOnlySet<string> prints, IReadOnlyList<CatalogVersion> versions)
    {
        var app = c.App?.Split(' ')[0] ?? c.Stack;
        var known = versions.Where(v => v.AppId == app && (prints.Contains(v.Fingerprint) || v.Images?.Values.Any(prints.Contains) == true)).MaxBy(v => CatalogFile.Order(v.Version))?.Version;
        var have = known ?? (UpdateRules.ParseTag(made.Tag) is null ? null : made.Tag);
        if (have is not null && RunningApp.Older(c.To, have)) return Verdict.No("older");
        if (known is null) return Verdict.CannotTell("running_unknown");
        if (!RunningApp.Older(known, c.To)) return Verdict.CannotTell("not_ordered");
        return UpdateRules.ParseTag(known) is { } from && UpdateRules.ParseTag(c.To) is { } to && from.Major != to.Major ? Verdict.No("major") : Verdict.Newer;
    }

    private static Verdict Tags(string? running, string? offered)
    {
        if (UpdateRules.ParseTag(running) is not { } from) return Verdict.CannotTell("running_unknown");
        if (UpdateRules.ParseTag(offered) is not { } to || !to.SameShape(from)) return Verdict.CannotTell("not_ordered");
        var order = to.CompareTo(from);
        if (order < 0) return Verdict.No("older");
        if (order == 0) return Verdict.CannotTell("tag_moved");
        return to.Major != from.Major ? Verdict.No("major") : Verdict.Newer;
    }

    /// <summary>What one app comes to: <c>ready</c> with the candidates to apply, or the word why not. The worst of its images speaks for it, because they move together.</summary>
    public sealed record AppVerdict(string Word, IReadOnlyList<UpdateCandidate> Apply, IReadOnlyList<string> Unknown)
    {
        public static AppVerdict Of(string word, params string[] unknown) => new(word, [], unknown);
    }

    private static readonly string[] Worst = ["core", "other_source", "older", "major", "waiting", "cannot_tell"];

    /// <summary><paramref name="asked"/>: the person is asked for exactly this app (<c>update_unproven</c>), so what cannot be told may go; everything else stays refused.</summary>
    public static AppVerdict App(IReadOnlyList<(UpdateCandidate Candidate, Verdict Verdict)> judged, bool asked)
    {
        var apply = new List<UpdateCandidate>();
        var unknown = new List<string>();
        var refused = new List<Verdict>();
        foreach (var (candidate, verdict) in judged)
        {
            if (verdict.Word is null) apply.Add(candidate);
            else if (asked && verdict.Word == "cannot_tell" && Askable.Contains(verdict.Unknown)) { apply.Add(candidate); unknown.Add(verdict.Unknown!); }
            else if (verdict.Word != "current") refused.Add(verdict);
        }
        if (refused.Count > 0)
        {
            var worst = refused.MinBy(v => Array.IndexOf(Worst, v.Word))!.Word!;
            return AppVerdict.Of(worst, [.. refused.Select(v => v.Unknown).OfType<string>().Distinct(StringComparer.Ordinal)]);
        }
        return apply.Count == 0 ? AppVerdict.Of("no_update") : new AppVerdict("ready", apply, [.. unknown.Distinct(StringComparer.Ordinal)]);
    }
}
