using Base.Core;
using Base.Data;
using DockerApp.Actions;
using DockerApp.Adopt;
using DockerApp.Docker;
using DockerApp.Drift;
using DockerApp.Machine;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.Deploy;

/// <summary>A service that runs another image than the stored current version names (decision 214).</summary>
public sealed record ImageGap(string Service, string Stored, string Runs);

/// <summary>What a drift check found: <c>none</c> (stored and running agree, or nothing runs), <c>adopted</c> (the running state is now the stored current version <see cref="Version"/>), <c>unreadable</c> (it differs or cannot be compared and cannot be read into a file faithfully), <c>off</c>.</summary>
public sealed record DriftResult(string Code, int? Version = null, string? Text = null, IReadOnlyList<ImageGap>? Gaps = null)
{
    public static readonly DriftResult None = new("none");

    /// <summary>The line a job shows for this result, or null when there is nothing to say.</summary>
    public string? JobLine => Code switch
    {
        "adopted" => "adopted the running state as version " + Version + " (" + Text + ")",
        "unreadable" => "running state not readable, rollout from the stored version",
        _ => null,
    };
}

/// <summary>
/// "One truth" (decision 185): the docker app keeps the one list of apps, versions and settings, and what runs is the truth of the machine. Before every roll-out the stored current version is compared with what runs (<see cref="DriftRules"/>);
/// on a difference the running state becomes a new stored version (no question) and the roll-out goes on from it. A running state that cannot be read into a Compose text faithfully (a service missing, a value that cannot be written whole, a
/// start command that is not the image's) never blocks: the result is <c>unreadable</c> and the roll-out runs from the stored version as before. At start the app takes the core projects it does not know yet over, with no redeploy. Switched off
/// by <c>DOCKER_DRIFT=off</c> (the tests of other things use it).
/// </summary>
public sealed class DriftDesk(DockerAccess docker, ComposeCli compose, StackFiles files, StackStore stacks, HistoryLog history, AdoptDesk adopt, ExceptionStore exceptions, NpgsqlDataSource db, IConfiguration configuration, ILogger<DriftDesk> log)
{
    /// <summary>The projects the start adopts when the app does not know them (the same names DOCKER_PROTECTED lists on the machine).</summary>
    public static readonly string[] StartNames = ["julos", "docker-app", "caddy", "db"];

    public static readonly Actor Start = new("docker", "start", null);

    private bool Off => string.Equals(configuration["DOCKER_DRIFT"], "off", StringComparison.OrdinalIgnoreCase);

    private sealed record Running(IReadOnlyList<RebuildService> Services, IReadOnlyDictionary<string, string> Digests);

    /// <summary>The running containers of a project as engine facts, one per service (a running one first); null: nothing runs, or Docker cannot say. <c>Error</c> is true when the state could not be read.</summary>
    private async Task<(Running? Running, bool Error)> ReadRunningAsync(string stack, CancellationToken ct)
    {
        var all = await docker.ContainersAsync(ct);
        if (!all.Ok) return (null, true);
        var mine = all.Value!.Where(c => c.Stack == stack).ToList();
        if (!mine.Any(c => c.Running)) return (null, false);
        var services = new List<RebuildService>();
        foreach (var group in mine.Where(c => c.Service is not null).GroupBy(c => c.Service!).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var pick = group.OrderByDescending(c => c.Running).ThenBy(c => c.Name, StringComparer.Ordinal).First();
            var one = await docker.RebuildAsync(pick.Name, ct);
            if (!one.Ok) return (null, true);
            services.Add(one.Value!);
        }
        if (services.Count == 0 || mine.Any(c => c.Service is null)) return (null, true);
        var digests = mine.Where(c => c.Service is not null && c.Fingerprints.Count > 0).GroupBy(c => c.Service!).ToDictionary(g => g.Key, g => g.First().Fingerprints[0]);
        return (new Running(services, digests), false);
    }

    private async Task<IReadOnlyList<ServiceFacts>?> RenderFactsAsync(string stack, string text, string env, CancellationToken ct)
    {
        try
        {
            using var scratch = files.Scratch(stack, text, env);
            var config = await compose.ConfigAsync(stack, scratch.Paths.Compose, ct);
            return config.Ok ? DriftRules.FromConfig(config.Output, stack) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.LogWarning("A file for the drift check could not be written: {Reason}", e.GetType().Name); return null; }
    }

    /// <summary>
    /// The compose text and settings that say what runs, or null when no faithful text can be made: first the project's own file when the app can read it and it renders to exactly what runs, else a text rebuilt from the containers
    /// with every value of the environment in the settings (not when a start command differs from the image's, or a value cannot be written whole). Either way the text passes the check of the rules.
    /// </summary>
    private async Task<(string Compose, string Env)?> FaithfulAsync(string stack, Running running, IReadOnlyList<ServiceFacts> facts, CancellationToken ct)
    {
        IReadOnlyList<StackException> grants;
        await using (var tx = await SqlTx.BeginAsync(db, ct)) grants = await exceptions.GrantsAsync(tx, stack, ct);
        try
        {
            var (look, error) = await adopt.OneAsync(stack, grants, ct);
            if (error is null && look is { Source.Rebuilt: false, Check.Ok: true, Blockers.Count: 0 } && look.NeedValues.Count == 0
                && await RenderFactsAsync(stack, look.Compose, look.Env, ct) is { } rendered && DriftRules.SameServices(rendered, facts) && DriftRules.Diff(rendered, facts).Count == 0)
                return (look.Compose, look.Env);
        }
        catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning("The file of a project could not be looked at for the drift check: {Reason}", e.GetType().Name); }

        if (running.Services.Any(s => s.CommandDiffers || s.EnvAll is null || s.EnvOwn is null))  return null;
        var own = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var s in running.Services) foreach (var name in s.EnvOwn!) own[name] = s.EnvAll![name];
        // one name with two values in two services cannot be one setting
        foreach (var s in running.Services) foreach (var name in s.EnvOwn!) if (s.EnvAll![name] != own[name]) return null;
        var env = DriftRules.EnvFile(own);
        if (env is null) return null;
        var rebuilt = Rebuild.Build(stack, [.. running.Services.Select(s => s with { EnvNames = s.EnvOwn! })]);
        try
        {
            if (ComposeCheck.Run(rebuilt.ConfigJson, ComposeContext.For(stack, docker.Protected, grants)) is not { Ok: true }) return null;
        }
        catch (System.Text.Json.JsonException) { return null; }
        return (rebuilt.Yaml, env);
    }

    /// <summary>
    /// The check before a roll-out. Never throws for a state it cannot read: that is <c>unreadable</c>. A difference becomes the stack's next version (reason: <see cref="DriftRules.Reason"/>), set as the version that runs, with a line in the history.
    /// </summary>
    public async Task<DriftResult> CheckAsync(Actor actor, string stack, CancellationToken ct)
    {
        if (Off || !StackNames.IsValid(stack)) return new DriftResult("off");
        try
        {
            StackRow row; StackVersion current;
            await using (var tx = await SqlTx.BeginAsync(db, ct))
            {
                if (await stacks.FindAsync(tx, stack, ct) is not { CurrentVersion: { } cv } found || await stacks.VersionAsync(tx, found.Id, cv, ct) is not { } version) return DriftResult.None;
                (row, current) = (found, version);
            }
            var (running, error) = await ReadRunningAsync(stack, ct);
            if (running is null && !error) return DriftResult.None;
            var stored = await RenderFactsAsync(stack, current.Compose, current.Env, ct);
            // a state that cannot be read still says which images run: an edit must not start an older one unnoticed (decision 214)
            async Task<DriftResult> UnreadableAsync() => new("unreadable", Gaps: await GapsAsync(stack, stored, current.Compose, ct));
            if (running is null || stored is null) return await UnreadableAsync();
            var facts = running.Services.Select(s => DriftRules.FromRunning(s, stored)).ToList();
            if (facts.Any(f => f is null) || !DriftRules.SameServices(stored, facts!)) return await UnreadableAsync();
            var differences = DriftRules.Diff(stored, facts!);
            if (differences.Count == 0) return DriftResult.None;
            if (await FaithfulAsync(stack, running, facts!, ct) is not { } text) return await UnreadableAsync();
            if (text.Compose == current.Compose && text.Env == current.Env) return DriftResult.None;          // nothing to take over, though the two do not compare equal

            var reason = DriftRules.Reason(differences);
            await using var write = await SqlTx.BeginAsync(db, ct);
            // another change since we looked: leave it to the caller's own checks
            if (await stacks.CurrentLockedAsync(write, row.Id, ct) != current.Version) return DriftResult.None;
            var number = await stacks.AddVersionAsync(write, row.Id, new NewVersion(text.Compose, text.Env, reason, "adopt", actor.Id, actor.Chat), ct);
            await stacks.SetCurrentAsync(write, row.Id, number, ct);
            await stacks.SetDigestsAsync(write, row.Id, number, running.Digests, ct);
            await history.AddAsync(write, new HistoryEntry(actor.Kind, actor.Id, actor.Chat, "stack.adopt", stack, null, ("drift v" + number + " " + string.Join(", ", differences)) is var line && line.Length > 200 ? line[..200] : "drift v" + number + " " + string.Join(", ", differences)), ct);
            await write.CommitAsync(ct);
            return new DriftResult("adopted", number, string.Join(", ", differences));
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or IOException)
        {
            log.LogWarning("The drift check of a stack failed: {Reason}", e.GetType().Name);
            return new DriftResult("unreadable");
        }
    }

    /// <summary>
    /// The running containers whose image is not the one the stored version names for their service. A service that is missing or stopped is not one of them, so a broken stack can still be repaired. A stored file that Compose cannot render is read
    /// as text for its images.
    /// </summary>
    private async Task<IReadOnlyList<ImageGap>> GapsAsync(string stack, IReadOnlyList<ServiceFacts>? stored, string compose, CancellationToken ct)
    {
        var images = stored is not null
            ? stored.Where(s => s.Image is not null).ToDictionary(s => s.Service, s => s.Image!)
            : ComposeModel.Parse(compose).Model?.Services.Where(s => s.Image.Value.Length > 0).ToDictionary(s => s.Name, s => s.Image.Value) ?? [];
        var all = await docker.ContainersAsync(ct);
        if (!all.Ok) return [];
        var gaps = new List<ImageGap>();
        foreach (var c in all.Value!.Where(c => c.Stack == stack && c.Running && c.Service is not null).OrderBy(c => c.Service, StringComparer.Ordinal))
        {
            if (!images.TryGetValue(c.Service!, out var wanted) || gaps.Any(g => g.Service == c.Service)) continue;
            // the container's own reference; the list shows a bare id once the tag has moved on
            var one = await docker.RebuildAsync(c.Name, ct);
            if ((one.Ok ? one.Value!.Image : c.Image) is { } runs && !DriftRules.SameImage(wanted, runs))
                gaps.Add(new ImageGap(c.Service!, wanted, wanted.Contains('@') ? runs : runs.Split('@')[0]));     // the fingerprint is named only when the stored name has one
        }
        return gaps;
    }

    /// <summary>At start, once: every running project named in <see cref="StartNames"/> that the app does not know is adopted as a core stack, with no redeploy. Returns the names adopted.</summary>
    public async Task<IReadOnlyList<string>> AdoptAtStartAsync(CancellationToken ct)
    {
        var adopted = new List<string>();
        if (Off) return adopted;
        foreach (var name in StartNames)
        {
            try
            {
                await using (var tx = await SqlTx.BeginAsync(db, ct)) if (await stacks.FindAsync(tx, name, ct) is not null) continue;
                var (running, error) = await ReadRunningAsync(name, ct);
                if (running is null) { if (error) log.LogInformation("The running project {Project} could not be read, so it is not taken over at start", name); continue; }
                var temp = running.Services.Select(s => DriftRules.FromRunning(s, [])).ToList();
                if (temp.Any(t => t is null) || await FaithfulAsync(name, running, temp!, ct) is not { } text) { log.LogInformation("The running project {Project} cannot be read into a file, so it is not taken over at start", name); continue; }
                await using var write = await SqlTx.BeginAsync(db, ct);
                if (await stacks.FindAsync(write, name, ct) is not null) continue;
                var id = await stacks.CreateAsync(write, new NewStack(name, "core"), ct);
                var number = await stacks.AddVersionAsync(write, id, new NewVersion(text.Compose, text.Env, "adopted at start", "adopt", Start.Id), ct);
                await stacks.SetCurrentAsync(write, id, number, ct);
                await stacks.SetDigestsAsync(write, id, number, running.Digests, ct);
                await history.AddAsync(write, new HistoryEntry(Start.Kind, Start.Id, null, "stack.adopt", name, null, "start v" + number + " core"), ct);
                await write.CommitAsync(ct);
                files.Write(name, text.Compose, text.Env);
                adopted.Add(name);
            }
            catch (Exception e) when (e is NpgsqlException or InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                log.LogWarning("Taking the project {Project} over at start failed: {Reason}", name, e.GetType().Name);
            }
        }
        return adopted;
    }
}
