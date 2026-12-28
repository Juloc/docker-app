using Base.Data;
using DockerApp.Deploy;
using DockerApp.Docker;
using DockerApp.Install;
using DockerApp.Machine;
using DockerApp.Registry;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.Updates;

/// <summary>
/// The updates an AI may run (decision 235): it looks at the registries and the catalog now, judges every app by <see cref="UpdateJudge"/> against what runs now, pins each new image by its fingerprint and hands exactly that to <see cref="UpdateRunner"/>,
/// which goes the same way as a click (copy, guard, way back). One app that cannot be taken never stops the others.
/// </summary>
public sealed class UpdatePlanner(UpdateScanner scanner, UpdateRunner runner, StackStore stacks, DockerAccess docker, CatalogFile catalog, RegistryClient registry, NpgsqlDataSource db, TimeProvider time)
{
    public const int MaxRun = 50;

    /// <summary>The verdict of one app of a check, without pinning anything.</summary>
    public static UpdateJudge.AppVerdict Verdict(string stack, UpdateScan scan, IReadOnlyList<UpdateCandidate> candidates, Func<string, IReadOnlyList<RunningImage>> running, IReadOnlyList<CatalogVersion> versions,
        IReadOnlyList<UpdateFailure> failures, DateTimeOffset now, bool asked)
    {
        if (scan.Held.TryGetValue(stack, out var hold)) return UpdateJudge.AppVerdict.Of(hold.State);
        if (scan.Others.Any(r => r.Candidate.Stack == stack && r.State == "runs_other")) return UpdateJudge.AppVerdict.Of("runs_other");
        var mine = candidates.Where(c => c.Stack == stack).ToList();
        if (mine.Count == 0)
            return scan.Problems.Any(p => p.Stack == stack) || scan.Others.Any(r => r.Candidate.Stack == stack) ? UpdateJudge.AppVerdict.Of("cannot_tell", "not_looked_up") : UpdateJudge.AppVerdict.Of("no_update");
        var verdict = UpdateJudge.App([.. mine.Select(c => (c, UpdateJudge.Judge(c, running(c.Service), versions)))], asked);
        // what the person switched off or what failed lately is left alone when nobody is asked
        if (verdict.Word != "ready" || asked) return verdict;
        if (!mine[0].AutoUpdate) return UpdateJudge.AppVerdict.Of("held");
        return verdict.Apply.Any(c => UpdateRules.Held(failures, c, now)) ? UpdateJudge.AppVerdict.Of("failed_lately") : verdict;
    }

    private bool IsCore(string name, string kind) => kind == "core" || Core.Names.Contains(name) || docker.Protected.Contains(name) || name == ComposeContext.SelfStack;

    /// <summary>
    /// Looks, judges and starts. <paramref name="apps"/> null: every kept app, of which the answer names those that have something to say. The error is <c>check_busy</c> or <c>update_busy</c> (one run at a time).
    /// </summary>
    public async Task<(UpdateAppsAnswer? Answer, string? Error)> RunAsync(Actor actor, string? address, IReadOnlyList<string>? apps, bool asked, CancellationToken ct)
    {
        if (runner.Running is not null) return (null, "update_busy");
        if (await scanner.ScanAsync(true, ct) is not { } scan) return (null, "check_busy");
        var containers = await docker.ContainersAsync(ct);
        if (!containers.Ok) return (null, "unreachable");
        List<StackRow> kept;
        Dictionary<string, string> composes;
        await using (var tx = await SqlTx.BeginAsync(db, ct))
        {
            kept = await stacks.WithCurrentVersionAsync(tx, ct);
            composes = await stacks.CurrentComposesAsync(tx, ct);
        }
        var candidates = UpdateRules.Fitting(scan.Candidates, composes);
        var data = catalog.Read();
        var now = time.GetUtcNow();
        var results = new List<UpdateAppResult>();
        var planned = new Dictionary<string, IReadOnlyList<UpdateCandidate>>(StringComparer.Ordinal);
        var unknowns = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var stack in apps ?? [.. kept.Select(k => k.Name).Order(StringComparer.Ordinal)])
        {
            if (kept.FirstOrDefault(k => k.Name == stack) is not { } row) { results.Add(new UpdateAppResult(stack, "not_found")); continue; }
            if (scan.Skipped.Any(c => c.Stack == stack) && candidates.All(c => c.Stack != stack)) { results.Add(new UpdateAppResult(stack, "skipped")); continue; }
            var verdict = IsCore(row.Name, row.Kind) ? UpdateJudge.AppVerdict.Of("core")
                : Verdict(stack, scan, candidates, service => [.. containers.Value!.Where(f => f.Stack == stack && f.Service == service && f.Running).Select(f => new RunningImage(f.Service, f.Image, f.Fingerprints))], data.Versions, scanner.Failures, now, asked);
            var unknown = verdict.Unknown.Count > 0 ? verdict.Unknown : null;
            if (verdict.Word != "ready")
            {
                // "all" speaks of the apps that have something to say
                if (apps is not null || verdict.Word is not ("no_update" or "core")) results.Add(new UpdateAppResult(stack, verdict.Word, unknown));
                continue;
            }
            if (planned.Count >= MaxRun) { results.Add(new UpdateAppResult(stack, "later")); continue; }
            if (await PinAsync(verdict.Apply, ct) is not { } pinned) { results.Add(new UpdateAppResult(stack, "cannot_tell", ["no_fingerprint"])); continue; }
            planned[stack] = pinned;
            if (unknown is not null) unknowns[stack] = unknown;
        }
        if (planned.Count == 0) return (new UpdateAppsAnswer(null, results), null);
        var (id, code) = runner.Start(actor, address, [.. planned.Keys], false, planned);
        if (id is null) return (null, code == "busy" ? "update_busy" : code);
        results.AddRange(planned.Keys.Select(app => new UpdateAppResult(app, "started", unknowns.GetValueOrDefault(app))));
        return (new UpdateAppsAnswer(id, [.. results.OrderBy(r => r.App, StringComparer.Ordinal)]), null);
    }

    /// <summary>Every new reference with a fingerprint; null when one cannot be had, so nothing of the app is taken.</summary>
    private async Task<IReadOnlyList<UpdateCandidate>?> PinAsync(IReadOnlyList<UpdateCandidate> candidates, CancellationToken ct)
    {
        var pinned = new List<UpdateCandidate>();
        foreach (var c in candidates)
        {
            if (ImageRef.Parse(c.NewRef) is not { } next) return null;
            if (next.Digest is not null) { pinned.Add(c with { Listed = c.NewRef }); continue; }
            var tag = next.Tag ?? "latest";
            var digest = await registry.DigestAsync(next, tag, ct);
            if (!digest.Ok || !ImageRef.IsDigest(digest.Value)) return null;
            pinned.Add(c with { NewRef = next.With(tag, digest.Value), Listed = c.NewRef });
        }
        return pinned;
    }
}
