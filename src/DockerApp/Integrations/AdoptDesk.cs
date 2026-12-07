using System.Collections.Concurrent;
using DockerApp.Adopt;
using DockerApp.Docker;
using DockerApp.Machine;
using DockerApp.Stacks;

namespace DockerApp;

/// <summary>
/// What the take-over looks at (slice 2, decision 68): finds the Compose projects of the machine that the app does not keep yet, reads each one's file under the roots that the machine mounts read only (<see cref="ImportFiles"/>) or, when that is
/// not possible, rebuilds one from what runs (<see cref="Rebuild"/>), and checks the file as any file is checked (<see cref="ComposeCheck"/>: through <c>docker compose config</c> for a real file, the same shape made in C# for a rebuilt one).
/// Nothing here changes the machine or the tables: it only looks. The settings found beside a file stay in the <see cref="Analysis"/> and never reach a page. A look at the list is kept for <see cref="Fresh"/> (a look runs a Compose process for
/// every real file); the look at one project that a decision rests on is never taken from it.
/// </summary>
public sealed class AdoptDesk(DockerAccess docker, MachineSnapshot machine, ImportFiles import, ComposeCli compose, StackFiles files, TimeProvider time, ILogger<AdoptDesk> log)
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
        await _one.WaitAsync(ct);
        try
        {
            foreach (var key in _kept.Keys.Where(k => open.All(p => p.Name != k))) _kept.TryRemove(key, out _);
            foreach (var p in open)
            {
                if (_kept.TryGetValue(p.Name, out var hit) && time.GetUtcNow() - hit.At < Fresh) { items.Add(hit.Analysis with { Project = p }); continue; }
                var look = await AnalyzeAsync(p, grants.GetValueOrDefault(p.Name), ct);
                _kept[p.Name] = (time.GetUtcNow(), look);
                items.Add(look);
            }
        }
        finally { _one.Release(); }
        return (items, null);
    }

    /// <summary>One project looked at now (never from the kept look), with the exceptions the owner granted it; null when it is not on the machine.</summary>
    public async Task<(Analysis? Item, string? Error)> OneAsync(string name, IReadOnlyList<StackException> grants, CancellationToken ct)
    {
        var projects = await docker.ProjectsAsync(ct);
        if (!projects.Ok) return (null, projects.Code);
        if (projects.Value!.FirstOrDefault(p => p.Name == name) is not { } project) return (null, null);
        await _one.WaitAsync(ct);
        try
        {
            var look = await AnalyzeAsync(project, grants, ct);
            _kept[name] = (time.GetUtcNow(), look);
            return (look, null);
        }
        finally { _one.Release(); }
    }

    /// <summary>A project that was taken over is not looked at again from the kept look.</summary>
    public void Forget(string name) => _kept.TryRemove(name, out _);

    // ---- one project

    private string KindFor(FoundProject p) =>
        Core.Names.Contains(p.Name) || docker.Protected.Contains(p.Name) ? "core" : p.FamilyLabel ? "family" : "foreign";

    /// <summary>The fingerprint of the image every service runs now (the first one a container has), from the last look at the machine.</summary>
    private IReadOnlyDictionary<string, string> DigestsOf(FoundProject p) =>
        machine.Current.Stacks.FirstOrDefault(s => s.Name == p.Name)?.Containers
            .Where(c => c.Fingerprints.Count > 0).GroupBy(c => c.Service ?? c.Name).ToDictionary(g => g.Key, g => g.First().Fingerprints[0], StringComparer.Ordinal) ?? [];

    private async Task<Analysis> AnalyzeAsync(FoundProject p, IReadOnlyList<StackException>? grants, CancellationToken ct)
    {
        var kind = KindFor(p);
        var digests = DigestsOf(p);
        if (!StackNames.IsValid(p.Name)) return new Analysis(p, new AdoptSource("rebuilt", Reason: "name"), "", "", 0, [], null, ["name_invalid"], [new AdoptNote("reason_name")], digests, kind);

        var (file, env, source, notes) = ReadFile(p);
        var context = ComposeContext.For(p.Name, docker.Protected, grants);
        if (file is not null)
        {
            var (check, blocker) = await CheckFileAsync(p.Name, file, env, context, ct);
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
        var result = ComposeCheck.Run(rebuilt.ConfigJson, context);
        var all = new List<AdoptNote>(notes) { new("rebuilt"), new("reason_" + source.Reason) };
        all.AddRange(rebuilt.CommandDiffers.Select(s => new AdoptNote("command_differs", s)));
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

    /// <summary>The check of a real file: its words as written, then the file as Compose renders it.</summary>
    private async Task<(CheckResult? Check, string? Blocker)> CheckFileAsync(string name, string text, string env, ComposeContext context, CancellationToken ct)
    {
        var words = ComposeCheck.Source(text);
        var folder = files.FolderOf(name);
        var existed = Directory.Exists(folder);
        try
        {
            using var scratch = files.Scratch(name, text, env);
            var config = await compose.ConfigAsync(name, scratch.Paths.Compose, ct);
            if (config.Code is "unavailable" or "timeout") return (null, "compose_" + config.Code);
            if (!config.Ok) return (null, "compose_unreadable");
            var check = ComposeCheck.Run(config.Output, context);
            return (new CheckResult([.. words, .. check.Refusals], check.Warnings, check.Allowed), null);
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
