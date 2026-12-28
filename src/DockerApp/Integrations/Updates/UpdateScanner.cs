using System.Collections.Concurrent;
using Base.Data;
using Base.Service;
using Microsoft.Extensions.Hosting;
using Base.Web;
using DockerApp.Actions;
using DockerApp.Deploy;
using DockerApp.Docker;
using DockerApp.Machine;
using DockerApp.Registry;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.Updates;

/// <summary>
/// The check for newer images (slice 6, decision 74): for every stack the app keeps, each image of its current Compose file. A family app (its running fingerprint is one the catalog knows) is compared with the catalog: the newest version that is not vetoed,
/// with the catalog's notes. Anything else is asked of its registry: a newer tag of the same shape (the highest of the same major version, else a higher major, which the window leaves to a person), and for a tag that is not a version (<c>latest</c>, <c>1.2</c>)
/// whether the fingerprint behind the tag moved. A registry is asked once for each repository and tag and the answer is kept for ten minutes (two for "fetch the newest"), the check as a whole at most as often as the setting says
/// (<see cref="UpdateRules.CheckHoursKey"/>, the worker keeps it), a registry that says "wait" is left alone for the rest of the check, and nothing here uses the network in a test (the registry stand-in is put in <see cref="RegistryRoutes"/>).
/// The result is the last check, kept in memory (<see cref="Current"/>); a page only reads it.
/// A database is offered nothing of another major (decision 221, <see cref="DatabaseImage"/>).
/// Before a kept stack that is not core is looked at, what runs is taken over (decision 219): the check compares from what runs, and where that cannot be read, the service gets no candidate but a row that says so.
/// </summary>
public sealed class UpdateScanner(StackStore stacks, UpdateStore store, DockerAccess docker, DeployDesk deploy, CatalogFile catalogFile, RegistryClient registry, NpgsqlDataSource db, TimeProvider time, ILogger<UpdateScanner> log, DockerApp.Install.InstallDesk installs, LiveHub hub, IHostApplicationLifetime lifetime)
{
    public const int MaxRegistryCalls = 200;
    public static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(10), CacheForced = TimeSpan.FromMinutes(2);
    /// <summary>Who takes what runs over when the check does it.</summary>
    public static readonly Actor Check = new("docker", "update check", null);

    private volatile UpdateScan _scan = UpdateScan.Never;
    private volatile UpdateScan? _partial;                 // what a search that runs has found so far, over what the last one said
    private volatile SearchProgress? _searching;
    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly ConcurrentDictionary<string, (DateTimeOffset At, IReadOnlyList<string>? Tags, string? Digest, string? Code)> _cache = new();

    /// <summary>The last check (never: no candidates, <see cref="UpdateScan.Made"/> false).</summary>
    public UpdateScan Current => UpdateRules.Without(Shown.Candidates.Count == 0 ? Shown : Shown with { Candidates = [.. Shown.Candidates.Where(catalogFile.Read().Offers)] }, _skips);

    private UpdateScan Shown => _partial ?? _scan;

    /// <summary>The search a person started and how far it is (stacks looked at, of how many); null when none runs.</summary>
    public SearchProgress? Searching => _searching;

    /// <summary>Starts "fetch the newest" behind the request (a registry may take minutes); false when a check already runs. The page hears of every stack on <see cref="LiveNames.CheckStream"/>.</summary>
    public bool StartSearch()
    {
        if (_one.CurrentCount == 0 || _searching is not null) return false;
        _searching = new SearchProgress(0, 0);
        _ = Task.Run(async () =>
        {
            try { await ScanAsync(true, lifetime.ApplicationStopping, byPerson: true); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "The search for updates did not end"); }
            finally { _searching = null; _partial = null; Tell(); }
        });
        return true;
    }

    private void Tell() => hub.PublishRegion(LiveNames.UpdateTopic(LiveNames.CheckId), LiveNames.RegionUpdate);

    private volatile IReadOnlyList<UpdateSkip> _skips = [];

    /// <summary>What a person skipped, kept in memory as the marks of failed updates are (the table is the truth).</summary>
    public void SetSkips(IReadOnlyList<UpdateSkip> skips) => _skips = skips;

    /// <summary>The last check as it was made, with what a mark withholds since (decision 253): for the start of an update, which says so.</summary>
    public UpdateScan Unfiltered => _scan;

    /// <summary>The last check for a person's click: with what a mark withholds, so that it says so, but never what was skipped (decision 260).</summary>
    public UpdateScan Clickable => UpdateRules.Without(_scan, _skips);

    private volatile IReadOnlyList<UpdateFailure> _failures = [];

    /// <summary>The marks of failed updates, kept in memory so that a page needs no read of them (the table is the truth: every check and every mark and clear writes this again).</summary>
    public IReadOnlyList<UpdateFailure> Failures => _failures;

    public void SetFailures(IReadOnlyList<UpdateFailure> failures) => _failures = failures;

    /// <summary>The check is due when it was never made or the setting's hours are over.</summary>
    public bool Due(int hours) => !_scan.Made || time.GetUtcNow() - _scan.At >= TimeSpan.FromHours(hours);

    /// <summary>Waits until no check runs: a check takes each stack's deploy lock while it looks, and a run must not take the next stack into that.</summary>
    public async Task IdleAsync(CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        _one.Release();
    }

    /// <summary>
    /// Makes a check. <paramref name="forced"/> is "fetch the newest" (a short cache). Null when another check is running. A check that cannot read the stacks or ask Docker keeps the last one.
    /// </summary>
    public async Task<UpdateScan?> ScanAsync(bool forced, CancellationToken ct, bool byPerson = false)
    {
        if (!await _one.WaitAsync(0, CancellationToken.None)) return null;
        try
        {
            var shown = await docker.ContainersAsync(ct);
            var facts = shown.Ok ? shown.Value! : [];
            var catalog = catalogFile.Read();
            List<StackRow> kept;
            try
            {
                await using var tx = await SqlTx.BeginAsync(db, ct);
                kept = await stacks.WithCurrentVersionAsync(tx, ct);
                _failures = await store.FailuresAsync(tx, ct);
                _skips = await store.SkipsAsync(tx, ct);
            }
            catch (Exception e) when (e is NpgsqlException or InvalidOperationException)
            {
                log.LogError(e, "The stacks cannot be read for the update check");
                return null;
            }

            var now = time.GetUtcNow();
            var ttl = forced ? CacheForced : CacheFor;
            var found = new List<UpdateCandidate>();
            var others = new List<UpdateRow>();
            var held = new Dictionary<string, UpdateHold>(StringComparer.Ordinal);
            var problems = new List<UpdateProblem>();
            var images = 0;
            var calls = 0;
            var blocked = new HashSet<string>(StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var listed in kept)
            {
                if (_searching is not null)
                {
                    // the stacks looked at show what was found now, the others what the last check said
                    _searching = new SearchProgress(seen.Count, kept.Count);
                    _partial = new UpdateScan(now, [.. found, .. _scan.Candidates.Where(c => !seen.Contains(c.Stack))], [.. problems, .. _scan.Problems.Where(p => !seen.Contains(p.Stack))], images)
                    { Others = [.. others, .. _scan.Others.Where(r => !seen.Contains(r.Candidate.Stack))], Held = held };
                    Tell();
                }
                seen.Add(listed.Name);
                var mine = facts.Where(f => f.Stack == listed.Name).ToList();
                var core = listed.Kind == "core" || Core.Names.Contains(listed.Name) || docker.Protected.Contains(listed.Name) || listed.Name == ComposeContext.SelfStack;
                IReadOnlyList<ImageGap> gaps = [];
                IReadOnlyList<ImageGap> differs = [];
                if (!core)
                {
                    // (decision 232) only a check a person started takes a stack over the first time
                    var taken = await deploy.TakeRunningAsync(Check, listed.Name, ct, byPerson ? DriftLook.PersonCheck : DriftLook.Check);
                    if (taken.Code == "busy")
                    {
                        // a deploy or a guard works on the stack: what the last check said of it stays (a candidate that no longer fits is never written) and the next check looks again
                        found.AddRange(_scan.Candidates.Where(c => c.Stack == listed.Name));
                        others.AddRange(_scan.Others.Where(r => r.Candidate.Stack == listed.Name));
                        problems.AddRange(_scan.Problems.Where(p => p.Stack == listed.Name));
                        if (_scan.Held.TryGetValue(listed.Name, out var before)) held[listed.Name] = before;
                        continue;
                    }
                    gaps = taken.Gaps ?? [];
                    // (decision 248) something runs that no file says (an image that differs has its own row)
                    if (gaps.Count == 0 && taken.Unlike.Count > 0) held[listed.Name] = new UpdateHold("runs_unlike_stored", string.Join(", ", taken.Unlike.Take(8)));
                    differs = taken.Rows;
                }
                // read again: the take-over may have made a new version
                StackRow row; StackVersion version;
                try
                {
                    await using var tx = await SqlTx.BeginAsync(db, ct);
                    if (await stacks.FindAsync(tx, listed.Name, ct) is not { CurrentVersion: { } current } again || await stacks.VersionAsync(tx, again.Id, current, ct) is not { } stored) continue;
                    (row, version) = (again, stored);
                }
                catch (Exception e) when (e is NpgsqlException or InvalidOperationException)
                {
                    log.LogError(e, "A stack cannot be read for the update check");
                    return null;
                }
                // (decision 246) a file the stack needs beside it is not there: nothing of it is ready
                if (!core && await deploy.MissingSideFileAsync(row.Name, version.Compose, version.Env, ct) is { } file) held[row.Name] = new UpdateHold("side_file_missing", file);
                var model = ComposeModel.Parse(version.Compose).Model;
                others.AddRange(gaps.Concat(differs).Select(g => RunsOther(row, core, model, g)));
                var apart = gaps.Concat(differs).Select(g => g.Service).ToHashSet(StringComparer.Ordinal);
                var services = new List<Looked>();
                foreach (var (service, image, editable) in ServiceImages(model, mine))
                    if (ImageRef.Parse(image) is { } parsed) services.Add(new Looked(service, image, parsed, editable, RunningDigests(parsed, mine.Where(f => f.Service == service))));
                images += services.Count;
                var (apps, stuck, known) = FromCatalog(catalog, row, core, services, now);
                // (decision 221) the database of an app never moves to another major: its part falls away, the app's part goes on
                apps = [.. apps.Where(c => DatabaseImage.Keeps(c.Image, c.NewRef))];
                // a service that runs another image than stored gets no candidate, and neither does the rest of its app
                found.AddRange(UpdateRules.Together(apps, c => !apart.Contains(c.Service)));
                others.AddRange(stuck.Where(r => !apart.Contains(r.Candidate.Service)));
                foreach (var s in services.Where(s => !known.Contains(s.Service) && !apart.Contains(s.Service)))
                {
                    var (made, problem) = await FromRegistryAsync(row, core, s.Service, s.Image, s.Parsed, mine.Where(f => f.Service == s.Service), s.Running, s.Editable, ttl, blocked, () => calls++ < MaxRegistryCalls, now, ct);
                    if (made is not null) found.Add(made);
                    if (problem is not null) problems.Add(new UpdateProblem(row.Name, s.Parsed.Name, problem));
                }
            }
            var scan = new UpdateScan(now, found, problems, images) { Others = others, Held = held };
            _scan = scan;
            await installs.LookRenewalsAsync(ct);       // (decision 252) for the store's list
            return UpdateRules.Without(scan, _skips);
        }
        finally { _one.Release(); }
    }

    /// <summary>The row of a service whose running image is not the stored one and cannot be taken over: it names both and is no update.</summary>
    private static UpdateRow RunsOther(StackRow row, bool core, ComposeModel? model, ImageGap gap)
    {
        // the image as the stored file writes it, so that the row goes away when the file no longer says so
        var stored = model?.Services.FirstOrDefault(s => s.Name == gap.Service)?.Image.Value ?? gap.Stored;
        var (from, to) = Words(gap.Stored, gap.Runs);
        return new UpdateRow(new UpdateCandidate(row.Name, row.Kind, gap.Service, stored, "", from, to, "runs_other", "", null, null, null, false, false, core, row.AutoUpdate) { Runs = gap.Runs }, "runs_other", null, null);
    }

    /// <summary>The short words for two images: the tags (or fingerprints) when they are one image, else the whole references.</summary>
    private static (string Stored, string Runs) Words(string stored, string runs)
    {
        if (ImageRef.Parse(stored) is not { } a || ImageRef.Parse(runs) is not { } b || a.Registry != b.Registry || a.Repository != b.Repository) return (stored, runs);
        static string Of(ImageRef r) => r.Tag ?? (r.Digest is null ? "latest" : Short(r.Digest));
        if (Of(a) != Of(b)) return (Of(a), Of(b));
        static string Full(ImageRef r) => Of(r) + (r.Digest is null ? "" : " " + Short(r.Digest));
        return (Full(a), Full(b));
    }

    /// <summary>Whether a container was made with this tag of this image (its own reference; no tag and no fingerprint is <c>latest</c>).</summary>
    private static bool UsesTag(string? reference, ImageRef tag) =>
        ImageRef.Parse(reference) is { } own && own.Registry == tag.Registry && own.Repository == tag.Repository && (own.Tag ?? (own.Digest is null ? "latest" : null)) == tag.Tag;

    /// <summary>The services of a stack with the image written for each: the file's own, or (a file the form cannot hold) what the containers run, which cannot be changed by a rewrite.</summary>
    private static IEnumerable<(string Service, string Image, bool Editable)> ServiceImages(ComposeModel? model, IReadOnlyList<ContainerFacts> containers)
    {
        if (model is not null) return model.Services.Where(s => s.Image.Value.Length > 0).Select(s => (s.Name, s.Image.Value, s.Image.Editable));
        return containers.Where(c => c.Service is not null && c.Image is not null).GroupBy(c => c.Service!).Select(g => (g.Key, g.First().Image!, false));
    }

    private static HashSet<string> RunningDigests(ImageRef parsed, IEnumerable<ContainerFacts> containers)
    {
        var all = new HashSet<string>(StringComparer.Ordinal);
        if (parsed.Digest is not null) all.Add(parsed.Digest);
        foreach (var f in containers) foreach (var d in f.Fingerprints) all.Add(d);
        return all;
    }

    /// <summary>One service of a stack as the check looks at it: the image of the stored file and the fingerprints that run (or that the file names).</summary>
    private sealed record Looked(string Service, string Image, ImageRef Parsed, bool Editable, HashSet<string> Running);

    /// <summary>
    /// What the catalog says of a stack. An app is known by the version its main image runs; the services whose image is a further image of that version (<c>images</c> of the catalog) belong to it and move with it, all or none (decision 219): when the newest
    /// version has no fingerprint for one of them, the app gets no candidate and one row says why. <c>Known</c> are the services the catalog speaks for (no registry is asked for them).
    /// </summary>
    private static (List<UpdateCandidate> Found, List<UpdateRow> Stuck, HashSet<string> Known) FromCatalog(CatalogData catalog, StackRow row, bool core, IReadOnlyList<Looked> services, DateTimeOffset now)
    {
        var found = new List<UpdateCandidate>();
        var stuck = new List<UpdateRow>();
        var known = new HashSet<string>(StringComparer.Ordinal);
        if (catalog.State != CatalogState.Ok) return (found, stuck, known);
        var mains = services.Select(s => (Service: s, Mine: catalog.Versions.FirstOrDefault(v => s.Running.Contains(v.Fingerprint)))).Where(x => x.Mine is not null).Select(x => (x.Service, Mine: x.Mine!)).ToList();
        foreach (var (s, _) in mains) known.Add(s.Service);
        // one group for each app at the version it runs: its main services, and the services that run a further image of that version
        foreach (var group in mains.GroupBy(x => x.Mine))
        {
            var mine = group.Key;
            // each service of the group, with the name of the further image it runs (null: the main image)
            var parts = group.Select(x => (x.Service, Name: (string?)null)).ToList();
            foreach (var s in services)
                if (!known.Contains(s.Service) && mine.Images?.Where(i => s.Running.Contains(i.Value)).Select(i => i.Key).FirstOrDefault() is { } name) { known.Add(s.Service); parts.Add((s, name)); }
            if (catalog.Offered(mine.AppId, mine.Version, now) is not { } newest) continue;
            var waiting = CatalogData.MayRun(newest, now) ? null : newest.MayRunFrom;
            var change = UpdateRules.Change(mine.Version, newest.Version);
            UpdateCandidate Make(Looked s, string newRef, bool rewritable) =>
                new(row.Name, row.Kind, s.Service, s.Image, newRef, mine.Version, newest.Version, "catalog", change, newest.Notes, null, waiting, change == "major", rewritable, core, row.AutoUpdate) { App = mine.AppId + " " + mine.Version };
            if (parts.Any(p => p.Name is not null && newest.Images?.ContainsKey(p.Name) != true))
            {
                stuck.Add(new UpdateRow(Make(parts[0].Service, "", false), "manual", "unpinned", null));
                continue;
            }
            // a further image that did not change has nothing to write
            var moving = parts.Where(p => p.Name is null || newest.Images![p.Name] != mine.Images![p.Name]).ToList();
            var editable = moving.All(p => p.Service.Editable);
            found.AddRange(moving.Select(p => Make(p.Service, p.Service.Parsed.Pinned(p.Name is null ? newest.Fingerprint : newest.Images![p.Name]), editable)));
        }
        return (found, stuck, known);
    }

    private async Task<(UpdateCandidate? Candidate, string? Problem)> FromRegistryAsync(StackRow row, bool core, string service, string image, ImageRef parsed, IEnumerable<ContainerFacts> containers, HashSet<string> running, bool editable, TimeSpan ttl, HashSet<string> blocked, Func<bool> mayCall, DateTimeOffset now, CancellationToken ct)
    {
        if (parsed.Tag is null || blocked.Contains(parsed.ApiHost)) return (null, null);
        var link = parsed.ReleasePage();
        var database = DatabaseImage.Of(image);
        if (UpdateRules.ParseTag(parsed.Tag) is not null)
        {
            var tags = await TagsOfAsync(parsed, ttl, mayCall, now, ct);
            if (tags.Code is not null) { Note(blocked, parsed, tags.Code); return (null, tags.Code); }
            // (decision 221) a database is offered a tag of its own major only; a higher major alone is no candidate
            // (decision 253) an image of a catalog app is offered only the tags the catalog knows and that count, so the next one stands in for a held one
            var released = catalogFile.Read();
            var allowed = (database is null ? tags.Tags! : tags.Tags!.Where(t => DatabaseImage.Keeps(image, parsed.With(t, null))))
                .Where(t => released.Offers(new UpdateCandidate(row.Name, row.Kind, service, image, parsed.With(t, null), parsed.Tag, t, "registry", "", null, null, null, false, editable, core, row.AutoUpdate)));
            if (UpdateRules.Newest(parsed.Tag, allowed) is { } newer)
            {
                // an image that is pinned by a fingerprint keeps being pinned: the new tag comes with its own
                string? digest = null;
                if (parsed.Digest is not null)
                {
                    var d = await DigestOfAsync(parsed, newer.Tag, ttl, mayCall, now, ct);
                    if (d.Code is not null) { Note(blocked, parsed, d.Code); return (null, d.Code); }
                    digest = d.Digest;
                }
                return (new UpdateCandidate(row.Name, row.Kind, service, image, parsed.With(newer.Tag, digest), parsed.Tag, newer.Tag, "registry", newer.Major ? "major" : UpdateRules.Change(parsed.Tag, newer.Tag), null, link, null, newer.Major, editable, core, row.AutoUpdate), null);
            }
        }
        // a tag that is no version, or has nothing newer: has the tag itself moved? Only for the tag that runs: the tag of a version that does not run (a stored version older than what runs) says nothing (decision 219)
        if (database is { Major: null }) return (null, null);          // (decision 221) "latest" of a database may have moved to another major
        var own = containers.Where(f => f.Running && UsesTag(f.Image, parsed)).ToList();
        if (own.Count == 0 || (parsed.Digest ?? own.SelectMany(f => f.Fingerprints).FirstOrDefault()) is not { } from) return (null, null);
        var moved = await DigestOfAsync(parsed, parsed.Tag, ttl, mayCall, now, ct);
        if (moved.Code is not null) { Note(blocked, parsed, moved.Code); return (null, moved.Code); }
        if (running.Contains(moved.Digest!)) return (null, null);
        var newRef = parsed.Digest is not null ? parsed.With(parsed.Tag, moved.Digest) : parsed.ToString();
        return (new UpdateCandidate(row.Name, row.Kind, service, image, newRef, parsed.Tag + " " + Short(from), parsed.Tag + " " + Short(moved.Digest!), "moved", "moved", null, link, null, false, editable, core, row.AutoUpdate), null);
    }

    private static string Short(string digest) => digest.Replace("sha256:", "")[..12];

    private static void Note(HashSet<string> blocked, ImageRef parsed, string code)
    {
        if (code == "registry_rate_limited") blocked.Add(parsed.ApiHost);
    }

    private async Task<(IReadOnlyList<string>? Tags, string? Code)> TagsOfAsync(ImageRef image, TimeSpan ttl, Func<bool> mayCall, DateTimeOffset now, CancellationToken ct)
    {
        var key = "tags " + image.ApiHost + "/" + image.Repository;
        if (_cache.TryGetValue(key, out var hit) && now - hit.At < ttl) return (hit.Tags, hit.Code);
        if (!mayCall()) return (null, "registry_rate_limited");
        var reply = await registry.TagsAsync(image, ct);
        var entry = (now, reply.Ok ? reply.Value : null, (string?)null, reply.Ok ? null : reply.Error!.Code);
        _cache[key] = entry;
        return (entry.Item2, entry.Item4);
    }

    private async Task<(string? Digest, string? Code)> DigestOfAsync(ImageRef image, string tag, TimeSpan ttl, Func<bool> mayCall, DateTimeOffset now, CancellationToken ct)
    {
        var key = "digest " + image.ApiHost + "/" + image.Repository + ":" + tag;
        if (_cache.TryGetValue(key, out var hit) && now - hit.At < ttl) return (hit.Digest, hit.Code);
        if (!mayCall()) return (null, "registry_rate_limited");
        var reply = await registry.DigestAsync(image, tag, ct);
        var entry = (now, (IReadOnlyList<string>?)null, reply.Ok ? reply.Value : null, reply.Ok ? null : reply.Error!.Code);
        _cache[key] = entry;
        return (entry.Item3, entry.Item4);
    }
}
