using System.Collections.Concurrent;
using Base.Core;
using Base.Data;
using DockerApp.Adopt;
using DockerApp.Docker;
using DockerApp.Machine;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp;

/// <summary>
/// What the take-over looks at (slice 2, decision 68): finds the Compose projects of the machine that the app does not keep yet, reads each one's file under the roots that the machine mounts read only (<see cref="ImportFiles"/>) or, when that is
/// not possible, rebuilds one from what runs (<see cref="Rebuild"/>), and checks the file as any file is checked (<see cref="ComposeCheck"/>: through <c>docker compose config</c> for a real file, the same shape made in C# for a rebuilt one).
/// Nothing here changes the machine or the tables: it only looks. The settings found beside a file stay in the <see cref="Analysis"/> and never reach a page. A look at the list is kept for <see cref="Fresh"/> (a look runs a Compose process for
/// every real file); the look at one project that a decision rests on is never taken from it.
/// </summary>
public sealed class AdoptDesk(DockerAccess docker, MachineSnapshot machine, ImportFiles import, ComposeCli compose, StackFiles files, StackStore stacks, ExceptionStore exceptions, HistoryLog history, TimeProvider time, ILogger<AdoptDesk> log, SideCarry side)
{
    public static readonly TimeSpan Fresh = TimeSpan.FromSeconds(20);
    public const int MaxProjects = 60;

    /// <summary>The longest file the page shows whole (a file is taken over only after it was seen in full).</summary>
    public const int MaxLines = 700;

    private readonly ConcurrentDictionary<string, (DateTimeOffset At, Analysis Analysis)> _kept = new();
    private readonly SemaphoreSlim _one = new(1, 1);

    /// <summary>The projects that are not in <paramref name="adopted"/>, each looked at. <c>Error</c> is the code of Docker not answering.</summary>
    public async Task<(IReadOnlyList<Analysis> Items, string? Error)> ListAsync(IReadOnlySet<string> adopted, IReadOnlyDictionary<string, IReadOnlyList<StackException>> grants, CancellationToken ct)
    {
        var projects = await docker.ProjectsAsync(ct);
        if (!projects.Ok) return ([], projects.Code);
        var open = projects.Value!.Where(p => !adopted.Contains(p.Name)).Take(MaxProjects).ToList();
        var items = new List<Analysis>();
        var looked = new MachineUseLook(docker);
        await _one.WaitAsync(ct);
        try
        {
            foreach (var key in _kept.Keys.Where(k => open.All(p => p.Name != k))) _kept.TryRemove(key, out _);
            foreach (var p in open)
            {
                if (_kept.TryGetValue(p.Name, out var hit) && time.GetUtcNow() - hit.At < Fresh) { items.Add(hit.Analysis with { Project = p }); continue; }
                var look = await AnalyzeAsync(p, grants.GetValueOrDefault(p.Name), looked, ct);
                _kept[p.Name] = (time.GetUtcNow(), look);
                items.Add(look);
            }
        }
        finally { _one.Release(); }
        return (items, null);
    }

    /// <summary>One project looked at now (never from the kept look), with the exceptions the owner granted it; null when it is not on the machine.</summary>
    public async Task<(Analysis? Item, string? Error)> OneAsync(string name, IReadOnlyList<StackException> grants, CancellationToken ct, IReadOnlyList<string>? ownNetworks = null)
    {
        var projects = await docker.ProjectsAsync(ct);
        if (!projects.Ok) return (null, projects.Code);
        if (projects.Value!.FirstOrDefault(p => p.Name == name) is not { } project) return (null, null);
        await _one.WaitAsync(ct);
        try
        {
            var look = await AnalyzeAsync(project, grants, new MachineUseLook(docker), ct, ownNetworks);
            _kept[name] = (time.GetUtcNow(), look);
            return (look, null);
        }
        finally { _one.Release(); }
    }

    /// <summary>A project that was taken over is not looked at again from the kept look.</summary>
    public void Forget(string name) => _kept.TryRemove(name, out _);

    // ---- the take-over itself (decision 103)

    /// <summary>
    /// Takes one project over: the owner has looked at its file and says yes (<paramref name="input"/>.Seen is the fingerprint of what was shown), or the edit path takes it over by itself on the first edit
    /// (<paramref name="automatic"/>: what is seen now is taken, with the kind the look proposes, no exception is granted). A core stack only by a person (<c>person_only</c>), never the app's own stack (<c>protected</c>). One write
    /// in the transaction <paramref name="tx"/>: the row, version 1, the history line; the files of the version last, so a file that cannot be written takes the rows back with it when the caller rolls back. Nothing is started,
    /// stopped or redeployed.
    /// </summary>
    public async Task<Result<Adopted>> TakeOverAsync(SqlTx tx, Actor actor, bool byPerson, AdoptInput input, bool automatic, CancellationToken ct, IReadOnlyList<string>? ownNetworks = null)
    {
        var name = input.Name;
        if (await stacks.FindAsync(tx, name, ct) is not null) return Error.Conflict("already_adopted", "This stack is already taken over.");
        if (await docker.OwnNamesAsync(ct) is not { } own) return Error.Conflict("self_unknown", "The app cannot tell which container is its own, so it changes nothing.");
        if (own.Contains(name) || name == ComposeContext.SelfStack) return Error.Conflict("protected", "The docker app does not take its own stack over.");
        if (!byPerson && StackReach.KindOf(name, docker.Protected, false) == "core") return Error.Forbidden("person_only", "Only a person can take a core stack over.");
        // a fresh look at the machine, then at the project: what is taken is what runs and what the file says now
        if (!input.MachineFresh)
            try { await machine.RefreshAsync(ct); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "Looking at the machine before a take-over failed"); }
        var (look, error) = await OneAsync(name, await exceptions.GrantsAsync(tx, name, ct), ct, ownNetworks);
        if (error is not null) return Error.Conflict("docker_unavailable", "Docker cannot be asked now.");
        if (look is null) return Error.NotFound();
        if (!automatic && look.Seen != input.Seen) return Error.Conflict("changed", "The file changed since it was shown.");
        if (look.Blockers.Count > 0) return Error.Conflict("adopt_blocked", "This stack cannot be taken over now: " + string.Join(", ", look.Blockers) + ".");
        // taken over by itself (the first edit, the store) it becomes version 1 with the settings the look has: a rebuilt file or an unreadable settings file has none, and the next roll-out would start the stack without them
        if (automatic && (look.NeedValues.Count > 0 || look.Notes.Any(n => n.Code == "env_unreadable")))
            return Error.Conflict("values_missing", "The settings of this stack are not known to the app, so it is not taken over by itself.");
        if (automatic && look.Notes.Any(n => n.Code == "not_said"))
            return Error.Conflict("adopt_blocked", "This stack cannot be taken over by itself: a file made from what runs would not say everything its containers have.");
        if (!automatic && input.WithExceptions && look.Check is { Ok: false } refused)
        {
            // decision 80: one click grants what the owner saw and takes the stack over, in this one transaction (a failure below rolls the grants back too); a refusal no exception can allow still stops it
            if (!byPerson) return Error.Forbidden("person_only", "Only a person can allow an exception.");
            if (refused.Refusals.Any(f => f.Needs is null)) return Error.Conflict("unsafe_compose", "The compose file of this stack breaks a rule: " + string.Join(", ", refused.Refusals.Where(f => f.Needs is null).Take(10).Select(f => f.Code)) + ".");
            var at = time.GetUtcNow();
            foreach (var need in refused.Refusals.Select(f => f.Needs!).DistinctBy(n => n.WithImage))
            {
                if (!await exceptions.AddAsync(tx, Ids.New(), name, need, actor.Id, at, input.Note.Trim(), ct)) continue;
                await history.AddAsync(tx, new HistoryEntry(actor.Kind, actor.Id, actor.Chat, "stack.exception_grant", name, need.WithImage, "ok"), ct);
            }
            (look, error) = await OneAsync(name, await exceptions.GrantsAsync(tx, name, ct), ct, ownNetworks);
            if (error is not null) return Error.Conflict("docker_unavailable", "Docker cannot be asked now.");
            if (look is null) return Error.NotFound();
        }
        if (look.Check is not { Ok: true } check) return Error.Conflict("unsafe_compose", "The compose file of this stack breaks a rule: " + string.Join(", ", look.Check?.Refusals.Take(10).Select(f => f.Code) ?? []) + ".");

        var kind = automatic ? look.Kind : input.Kind;
        try
        {
            var id = await stacks.CreateAsync(tx, new NewStack(name, kind), ct);
            var version = await stacks.AddVersionAsync(tx, id, new NewVersion(look.Compose, look.Env, input.Note.Trim(), "adopt", actor.Id, actor.Chat), ct);
            await stacks.SetCurrentAsync(tx, id, version, ct);
            await stacks.SetDigestsAsync(tx, id, version, look.Digests, ct);
            await history.AddAsync(tx, new HistoryEntry(actor.Kind, actor.Id, actor.Chat, "stack.adopt", name, null, (look.Source.Rebuilt ? "rebuilt" : "file") + " v" + version + " " + kind), ct);
            // last, so a file that cannot be written takes the rows back with it (the write is rolled back when this returns an error)
            files.Write(name, look.Compose, look.Env);
            await side.MissingOfAsync(name, look.Compose, look.Env, ct);       // (decision 246) what the text needs beside it comes along
            Forget(name);
            return new Adopted(name, version);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { return Error.Conflict("already_adopted", "This stack is already taken over."); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning("The files of a taken-over stack could not be written: {Reason}", e.GetType().Name);
            return Error.Conflict("files_failed", "The files of the stack could not be written.");
        }
    }

    /// <summary>What the edit path calls on the first edit of a stack that is not kept (decision 103): the stack is taken over as it runs, with the kind the look proposes, and the edit goes on from version 1. A core stack only by a person.</summary>
    public Task<Result<Adopted>> TakeOverForEditAsync(SqlTx tx, Actor actor, bool byPerson, string name, CancellationToken ct) =>
        TakeOverAsync(tx, actor, byPerson, new AdoptInput(name, "foreign", "Taken over by the first edit", new string('0', 32)), automatic: true, ct);

    // ---- one project

    private string KindFor(FoundProject p) => StackReach.KindOf(p.Name, docker.Protected, p.FamilyLabel);

    /// <summary>The fingerprint of the image every service runs now (the first one a container has), from the last look at the machine.</summary>
    private IReadOnlyDictionary<string, string> DigestsOf(FoundProject p) =>
        machine.Current.Stacks.FirstOrDefault(s => s.Name == p.Name)?.Containers
            .Where(c => c.Fingerprints.Count > 0).GroupBy(c => c.Service ?? c.Name).ToDictionary(g => g.Key, g => g.First().Fingerprints[0], StringComparer.Ordinal) ?? [];

    private async Task<Analysis> AnalyzeAsync(FoundProject p, IReadOnlyList<StackException>? grants, MachineUseLook looked, CancellationToken ct, IReadOnlyList<string>? ownNetworks = null)
    {
        var kind = KindFor(p);
        var digests = DigestsOf(p);
        if (!StackNames.IsValid(p.Name)) return new Analysis(p, new AdoptSource("rebuilt", Reason: "name"), "", "", 0, [], null, ["name_invalid"], [new AdoptNote("reason_name")], digests, kind);

        var (file, env, source, notes) = ReadFile(p);
        var context = ComposeContext.For(p.Name, docker.Protected, grants, ownNetworks);
        if (file is not null)
        {
            var (check, blocker) = await CheckFileAsync(p.Name, file, env, context, looked, ct);
            var given = EnvText.Names(env);
            var blocked = new List<string>();
            if (blocker is not null) blocked.Add(blocker);
            if (file.Count(ch => ch == '\n') >= MaxLines) blocked.Add("too_long");
            return new Analysis(p, source, file, env, given.Count, EnvText.Missing(file, given), check, blocked, notes, digests, kind);
        }

        var services = new List<RebuildService>();
        var blockers = new List<string>();
        foreach (var c in p.Containers.GroupBy(c => c.Service ?? c.Name).Select(g => g.First()))
        {
            var one = await docker.RebuildAsync(c.Name, ct);
            if (one.Ok) services.Add(one.Value!);
            else if (!blockers.Contains("inspect_failed")) blockers.Add("inspect_failed");
        }
        if (services.Count == 0) return new Analysis(p, source, "", "", 0, [], null, blockers.Count == 0 ? ["inspect_failed"] : blockers, notes, digests, kind);
        var rebuilt = Rebuild.Build(p.Name, services);
        if (await looked.ReadAsync(p.Name, ComposeCheck.Named(rebuilt.ConfigJson, p.Name), [], ct) is not { } machineUse) return new Analysis(p, source, "", "", 0, [], null, ["docker_unavailable"], notes, digests, kind);
        var result = ComposeCheck.Run(rebuilt.ConfigJson, context with { Machine = machineUse });
        var all = new List<AdoptNote>(notes) { new("rebuilt"), new("reason_" + source.Reason) };
        all.AddRange(rebuilt.CommandDiffers.Select(s => new AdoptNote("command_differs", s)));
        // (decision 230) what the containers carry and this text does not say: the person sees it before the yes
        using (var made = System.Text.Json.JsonDocument.Parse(rebuilt.ConfigJson))
        {
            var usual = await docker.EngineDefaultsAsync(ct);
            foreach (var s in services.DistinctBy(s => s.Service))
                if (made.RootElement.GetProperty("services").TryGetProperty(s.Service, out var said) && DockerApp.Drift.Traits.Unsaid(said, s, usual) is { Count: > 0 } words)
                    all.Add(new AdoptNote("not_said", s.Service + ": " + string.Join(", ", words)));
        }
        return new Analysis(p, source, rebuilt.Yaml, "", 0, rebuilt.EnvNames, result, blockers, all, digests, kind);
    }

    /// <summary>The file of a project and the settings beside it, or why the file could not be read (then the project is rebuilt).</summary>
    private (string? File, string Env, AdoptSource Source, List<AdoptNote> Notes) ReadFile(FoundProject p)
    {
        var notes = new List<AdoptNote>();
        ImportRead? read = null;
        string? path = null;
        string? reason = null;
        if (p.ConfigFiles.Count > 1) reason = "multiple_files";
        else if (p.ConfigFiles.Count == 1) { path = p.ConfigFiles[0]; read = import.Read(path, NewVersion.MaxCompose); }
        else if (ImportPaths.Clean(p.WorkingDir) is { } folder)
            foreach (var name in ImportPaths.DefaultNames)
            {
                path = folder + "/" + name;
                read = import.Read(path, NewVersion.MaxCompose);
                if (read.Ok || read.Code is not "missing") break;
            }
        else reason = "no_label";
        if (read is { Ok: true } good)
        {
            var env = "";
            if (ImportPaths.FolderOf(path!) is { } dir)
            {
                var beside = import.Read(dir + "/.env", NewVersion.MaxEnv);
                if (beside.Ok) env = beside.Text!;
                else if (beside.Code is not "missing") notes.Add(new AdoptNote("env_unreadable"));
            }
            return (good.Text, env, new AdoptSource("file", good.Root, good.Relative), notes);
        }
        return (null, "", new AdoptSource("rebuilt", Reason: reason ?? read?.Code ?? "missing"), notes);
    }

    /// <summary>The check of a real file: its words as written, then, when none of them refuses it, the file as Compose renders it.</summary>
    private async Task<(CheckResult? Check, string? Blocker)> CheckFileAsync(string name, string text, string env, ComposeContext context, MachineUseLook looked, CancellationToken ct)
    {
        if (ComposeCheck.Source(text) is { Count: > 0 } words) return (new CheckResult(words, []), null);
        var folder = files.FolderOf(name);
        var existed = Directory.Exists(folder);
        try
        {
            using var scratch = files.Scratch(name, text, env);
            var config = await compose.ConfigAsync(name, scratch.Paths.Compose, ct);
            if (config.Code is "unavailable" or "timeout") return (null, "compose_" + config.Code);
            if (!config.Ok) return (null, "compose_unreadable");
            // the copy is rendered in a folder of its own: a path that came out under it was relative in the file, and would point elsewhere once the file is the app's own, so no exception could cover it
            if (config.Output.Contains(Path.GetDirectoryName(scratch.Paths.Compose)!, StringComparison.Ordinal)) return (null, "relative_path");
            if (await looked.ReadAsync(name, ComposeCheck.Named(config.Output, name), [], ct) is not { } use) return (null, "docker_unavailable");
            var check = ComposeCheck.Run(config.Output, context with { Machine = use });
            return (check, null);
        }
        catch (System.Text.Json.JsonException) { return (null, "compose_unreadable"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning("A file to be checked could not be written to a scratch folder: {Reason}", e.GetType().Name);
            return (null, "compose_unavailable");
        }
        finally
        {
            // a stack that is not taken over has no folder of its own: the one the scratch made is removed when it is empty
            if (!existed) try { Directory.Delete(folder); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
