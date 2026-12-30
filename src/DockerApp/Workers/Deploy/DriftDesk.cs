using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using Base.Core;
using Base.Data;
using DockerApp.Actions;
using DockerApp.Adopt;
using DockerApp.Docker;
using DockerApp.Drift;
using DockerApp.Install;
using DockerApp.Machine;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.Deploy;

/// <summary>A service that runs another image than the stored current version names (decision 214), or, in <see cref="DriftResult.Rows"/>, that otherwise is not what the stored version says (decision 232: then <see cref="Runs"/> ends with the words).</summary>
public sealed record ImageGap(string Service, string Stored, string Runs);

/// <summary>Who looks: <see cref="Act"/> is right before a roll-out, an edit, a restore or a backup and takes what runs over; <see cref="Check"/> is a check nobody started; <see cref="PersonCheck"/> one a person started (decision 232).</summary>
public enum DriftLook { Act, Check, PersonCheck }

/// <summary>
/// What a drift check found: <c>none</c> (stored and running agree, or nothing runs), <c>behind</c> (the stored current version is a file of a person that says more than what runs; a roll-out brings it), <c>adopted</c> (the running state is now the stored
/// current version <see cref="Version"/>), <c>planned</c> (it would be, at the first look that writes nothing), <c>unreadable</c> (it differs and no file says it faithfully), <c>off</c>.
/// </summary>
public sealed record DriftResult(string Code, int? Version = null, string? Text = null, IReadOnlyList<ImageGap>? Gaps = null)
{
    public static readonly DriftResult None = new("none");

    /// <summary>What no source says of what runs (<c>service word</c>, names only): why nothing is faithful.</summary>
    public IReadOnlyList<string> Missing { get; init; } = [];

    /// <summary>With <c>unreadable</c>: the exceptions that alone keep the app from taking the file of the disk or under an import root (decision 257); with them granted it would be taken. Shown to a person, never logged.</summary>
    public IReadOnlyList<StackException> Needs { get; init; } = [];

    /// <summary>The rows of the updates page beside <see cref="Gaps"/>: what a take-over would change, or what the stored version says more than what runs.</summary>
    public IReadOnlyList<ImageGap> Rows { get; init; } = [];

    /// <summary>What runs has, or has otherwise, than the stored version says and no file says (<c>service word</c>, names only; decision 248): no update is rolled out over it.</summary>
    public IReadOnlyList<string> Unlike { get; init; } = [];

    /// <summary>The engine could not be asked what runs, so nothing was compared.</summary>
    public bool Blind { get; init; }

    /// <summary>The line a job shows for this result, or null when there is nothing to say.</summary>
    public string? JobLine => Code switch
    {
        "adopted" => "adopted the running state as version " + Version + " (" + Text + ")",
        "behind" => "the stored version says more than what runs, this roll-out brings it: " + Text,
        "unreadable" => "running state not readable, rollout from the stored version" + (Missing.Count > 0 ? "; no file says: " + string.Join(", ", Missing.Take(20)) : ""),
        _ => null,
    };
}

/// <summary>
/// "One truth" (decision 185): the docker app keeps the one list of apps, versions and settings, and what runs is the truth of the machine. Before every roll-out the stored current version is compared with what runs (<see cref="DriftRules"/>); on a
/// difference the running state becomes a new stored version and the roll-out goes on from it. The new version is never one that would start something else than what runs (decision 229): a file written by hand or by the store is the source
/// (the app's own on the disk, the one under an import root, the newest stored one the app did not rebuild, the catalog's recipe), with only the images and environment entries drawn after what runs, and it is compared in full (<see cref="Traits"/>). A text
/// is rebuilt from the containers only when there is no such file at all, and then refused over anything it does not say. A running state nothing says faithfully never blocks: the result is <c>unreadable</c> and the roll-out runs from the stored version.
/// At start the app takes the core projects it does not know yet over, with no redeploy. Switched off by <c>DOCKER_DRIFT=off</c> (the tests of other things use it).
/// </summary>
public sealed partial class DriftDesk(DockerAccess docker, ComposeCli compose, StackFiles files, StackStore stacks, HistoryLog history, AdoptDesk adopt, ExceptionStore exceptions, NpgsqlDataSource db, IConfiguration configuration, CatalogFile catalog, SharedDbNetwork dbNetwork, SideCarry side, ILogger<DriftDesk> log)
{
    /// <summary>The projects the start adopts when the app does not know them (the same names DOCKER_PROTECTED lists on the machine).</summary>
    public static readonly string[] StartNames = ["julos", "docker-app", "caddy", "db"];

    public static readonly Actor Start = new("docker", "start", null);

    /// <summary>How many earlier versions are looked through for one the app did not rebuild.</summary>
    public const int Earlier = 20;

    /// <summary>In the note of a version that says more than what runs: it is compared in full until it is rolled out.</summary>
    private const string NotYet = "[not yet rolled out: ";

    [GeneratedRegex(@"^\$\{?([A-Za-z_][A-Za-z0-9_]*)\}?\z")] private static partial Regex Reference();

    private bool Off => string.Equals(configuration["DOCKER_DRIFT"], "off", StringComparison.OrdinalIgnoreCase);

    // what the last check of a stack ended with, and what it looked at (in memory only)
    private readonly ConcurrentDictionary<string, (string Key, DriftResult Result)> _seen = new();
    private readonly ConcurrentDictionary<string, bool> _told = new();

    private sealed record Running(IReadOnlyList<RebuildService> Services, IReadOnlyDictionary<string, string> Digests);

    private sealed record Rendered(IReadOnlyList<ServiceFacts> Facts, IReadOnlyDictionary<string, JsonElement> Services, string Output, string Folder, string Every);

    private sealed record Source(string Kind, string From, string Compose, string Env);

    /// <summary>A source held against what runs: <see cref="FileMore"/> is what it says more, <see cref="ContainerMore"/> what runs has and it does not say (<c>service word</c>).</summary>
    private sealed record Judged(Source Source, SortedSet<string> FileMore, SortedSet<string> ContainerMore)
    {
        public bool Exact => FileMore.Count == 0 && ContainerMore.Count == 0;
        public bool Holds => ContainerMore.Count == 0;
    }

    private sealed record Context(string Stack, Running Running, IReadOnlyList<StackException> Grants, IReadOnlyList<string> OwnNetworks, bool SharedDb, IReadOnlyList<IReadOnlySet<string>> Defaults);

    private static async Task<string> ReadFileAsync(string path, int max, CancellationToken ct) =>
        new FileInfo(path) is { Exists: true } info && info.Length <= max * 4L ? await File.ReadAllTextAsync(path, ct) : "";

    /// <summary>The app's own files of the stack as they are on the disk; empty texts when there are none.</summary>
    private async Task<(string Compose, string Env)> OnDiskAsync(string stack, CancellationToken ct)
    {
        try
        {
            var folder = files.FolderOf(stack);
            return (await ReadFileAsync(Path.Combine(folder, "compose.yml"), NewVersion.MaxCompose, ct), await ReadFileAsync(Path.Combine(folder, ".env"), NewVersion.MaxEnv, ct));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ("", ""); }
    }

    /// <summary>The running containers of a project as engine facts, one per service (a running one first); null: nothing runs, or Docker cannot say. <c>Error</c> is true when the state could not be read.</summary>
    private async Task<(Running? Running, bool Error)> ReadRunningAsync(IReadOnlyList<ContainerFacts> mine, CancellationToken ct)
    {
        var (running, error, _) = await LookRunningAsync(mine, ct);
        return (running, error);
    }

    /// <summary>The same, and whether the engine could not be asked (<c>Blind</c>).</summary>
    private async Task<(Running? Running, bool Error, bool Blind)> LookRunningAsync(IReadOnlyList<ContainerFacts> mine, CancellationToken ct)
    {
        if (!mine.Any(c => c.Running)) return (null, false, false);
        var services = new List<RebuildService>();
        foreach (var group in mine.Where(c => c.Service is not null).GroupBy(c => c.Service!).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var pick = group.OrderByDescending(c => c.Running).ThenBy(c => c.Name, StringComparer.Ordinal).First();
            var one = await docker.RebuildAsync(pick.Name, ct);
            if (!one.Ok) return (null, true, true);
            services.Add(one.Value!);
        }
        if (services.Count == 0 || mine.Any(c => c.Service is null)) return (null, true, false);
        var digests = mine.Where(c => c.Service is not null && c.Fingerprints.Count > 0).GroupBy(c => c.Service!).ToDictionary(g => g.Key, g => g.First().Fingerprints[0]);
        return (new Running(services, digests), false, false);
    }

    private async Task<IReadOnlyList<ContainerFacts>?> ContainersOfAsync(string stack, CancellationToken ct)
    {
        var all = await docker.ContainersAsync(ct);
        return all.Ok ? all.Value!.Where(c => c.Stack == stack).ToList() : null;
    }

    /// <summary>The facts are of what <c>up</c> starts (<paramref name="rendered"/>); the rules are asked about <paramref name="every"/> service, behind a profile too.</summary>
    private static Rendered? Read(string rendered, string every, string stack, string folder)
    {
        // Compose writes a `$` of a value as `$$`, so its output can be read again as a file: what a container holds is the one `$`
        var output = rendered.Replace("$$", "$", StringComparison.Ordinal);
        if (DriftRules.FromConfig(output, stack) is not { } facts) return null;
        using var doc = JsonDocument.Parse(output);
        return new Rendered(facts, doc.RootElement.GetProperty("services").EnumerateObject().ToDictionary(s => s.Name, s => s.Value.Clone(), StringComparer.Ordinal), output, folder, every.Replace("$$", "$", StringComparison.Ordinal));
    }

    private async Task<Rendered?> RenderAsync(string stack, string text, string env, CancellationToken ct, bool kept = false)
    {
        try
        {
            using var scratch = files.Scratch(stack, text, env);
            var config = await compose.ConfigAsync(stack, scratch.Paths.Compose, ct, kept);
            return config.Ok ? Read(config.Active, config.Output, stack, Path.GetDirectoryName(scratch.Paths.Compose)!) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.LogWarning("A file for the drift check could not be written: {Reason}", e.GetType().Name); return null; }
    }

    private async Task<Context> ContextAsync(string stack, Running running, CancellationToken ct)
    {
        await using var tx = await SqlTx.BeginAsync(db, ct);
        return new Context(stack, running, await exceptions.GrantsAsync(tx, stack, ct), await stacks.OwnNetworksAsync(tx, stack, ct), await stacks.SharedDbAsync(tx, stack, ct), await docker.EngineDefaultsAsync(ct));
    }

    /// <summary>Whether a rendered file breaks a rule of the check (with the stack's exceptions), or names a path beside itself.</summary>
    private bool Refused(Context c, string text, Rendered rendered)
    {
        if (ComposeCheck.Source(text).Count > 0 || rendered.Every.Contains(rendered.Folder, StringComparison.Ordinal)) return true;
        try { return ComposeCheck.Run(rendered.Every, ComposeContext.For(c.Stack, docker.Protected, c.Grants, c.OwnNetworks, c.SharedDb ? dbNetwork.Name : null)) is not { Ok: true }; }
        catch (JsonException) { return true; }
    }

    /// <summary>The exceptions that would let a refused file through; empty when something refuses it that no exception can allow.</summary>
    private List<StackException> Allowable(Context c, string text, Rendered rendered)
    {
        if (ComposeCheck.Source(text).Count > 0 || rendered.Every.Contains(rendered.Folder, StringComparison.Ordinal)) return [];
        try
        {
            var check = ComposeCheck.Run(rendered.Every, ComposeContext.For(c.Stack, docker.Protected, c.Grants, c.OwnNetworks, c.SharedDb ? dbNetwork.Name : null));
            return check.Refusals.All(f => f.Needs is not null) ? [.. check.Refusals.Select(f => f.Needs!).Distinct()] : [];
        }
        catch (JsonException) { return []; }
    }

    private static List<ServiceFacts>? Facts(Running running, IReadOnlyList<ServiceFacts> stored)
    {
        var found = running.Services.Select(s => DriftRules.FromRunning(s, stored)).ToList();
        return found.Any(f => f is null) ? null : [.. found.Select(f => f!)];
    }

    private static bool ImageOrEnvironment(string difference) => difference.EndsWith(" image", StringComparison.Ordinal) || difference.Contains(" env ", StringComparison.Ordinal);

    /// <summary>
    /// The text with the images and environment entries of what runs, and nothing else changed (decision 229): an entry that differs becomes a reference to a setting of the stack and the value stands in the settings, so no value is written into the file.
    /// Null when the file cannot be written that way.
    /// </summary>
    private static (string Compose, string Env)? Patch(string text, string env, IReadOnlyList<ServiceFacts> file, IReadOnlyList<ServiceFacts> running)
    {
        if (ComposeModel.Parse(text).Model is not { } model) return null;
        var edits = new List<ServiceEdit>();
        var set = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var f in file)
        {
            var r = running.First(x => x.Service == f.Service);
            string? image = null;
            if (!DriftRules.SameImage(f.Image, r.Image) && r.Image is not null) image = f.Image?.Contains('@') == true ? r.Image : r.Image.Split('@')[0];
            var changed = f.Env.Where(e => !r.Env.TryGetValue(e.Key, out var now) || now != e.Value).Select(e => e.Key).Concat(r.OwnEnv.Where(n => !f.Env.ContainsKey(n))).Distinct().Order(StringComparer.Ordinal).ToList();
            List<EnvEntry>? entries = null;
            if (changed.Count > 0)
            {
                if (model.Services.FirstOrDefault(s => s.Name == f.Service) is not { Environment.Editable: true } found) return null;
                entries = [.. found.Environment.Value];
                foreach (var name in changed)
                {
                    var at = entries.FindIndex(x => x.Name == name);
                    if (!r.Env.TryGetValue(name, out var value)) { if (at >= 0) entries.RemoveAt(at); continue; }
                    var setting = at >= 0 && entries[at].Value is { } now && Reference().Match(now) is { Success: true } m ? m.Groups[1].Value : name;
                    if (set.TryGetValue(setting, out var other) && other != value) return null;          // two services want two values under one name
                    set[setting] = value;
                    if (EnvFile.Set(env, setting, value) is not { } next) return null;
                    env = next;
                    var entry = new EnvEntry(name, "${" + setting + "}");
                    if (at >= 0) entries[at] = entry; else entries.Add(entry);
                }
            }
            if (image is not null || entries is not null) edits.Add(new ServiceEdit(f.Service, Image: image, Environment: entries));
        }
        return edits.Count == 0 ? (text, env) : model.Apply(edits).Text is { } made ? (made, env) : null;
    }

    private static void Both(SortedSet<string> fileMore, SortedSet<string> containerMore, string word, IEnumerable<string> file, IEnumerable<string> container)
    {
        var (a, b) = (file.ToHashSet(StringComparer.Ordinal), container.ToHashSet(StringComparer.Ordinal));
        if (a.Except(b).Any()) fileMore.Add(word);
        if (b.Except(a).Any()) containerMore.Add(word);
    }

    /// <summary>
    /// A rendered file against what runs, service by service, beside images and environment: networks with their aliases and fixed addresses, ports, volumes, labels, and everything else (<see cref="Traits"/>). <paramref name="unknown"/>: fields of an inspect
    /// the app does not know count against the file (a rebuilt one).
    /// </summary>
    private static (SortedSet<string> FileMore, SortedSet<string> ContainerMore) Compare(Context c, Rendered file, IReadOnlyList<ServiceFacts> running, bool unknown)
    {
        var (mine, theirs) = (new SortedSet<string>(StringComparer.Ordinal), new SortedSet<string>(StringComparer.Ordinal));
        foreach (var f in file.Facts.Where(x => running.Any(y => y.Service == x.Service)))
        {
            var r = running.First(x => x.Service == f.Service);
            var s = c.Running.Services.First(x => x.Service == f.Service);
            var name = f.Service + " ";
            if (f.NetworkMode != r.NetworkMode) { mine.Add(name + "networks"); theirs.Add(name + "networks"); }
            else if (f.NetworkMode is null) Both(mine, theirs, name + "networks", f.Networks, r.Networks);
            Both(mine, theirs, name + "aliases", f.Aliases ?? new HashSet<string>(), r.Aliases ?? new HashSet<string>());
            Both(mine, theirs, name + "fixed_address", f.Addresses ?? new HashSet<string>(), r.Addresses ?? new HashSet<string>());
            Both(mine, theirs, name + "ports", f.Ports, r.Ports);
            Both(mine, theirs, name + "volumes", f.Mounts, r.Mounts);
            if (f.Labels.Any(l => !r.Labels.TryGetValue(l.Key, out var v) || v != l.Value)) mine.Add(name + "labels");
            if (r.OwnLabels.Any(l => !f.Labels.ContainsKey(l)) || f.Labels.Any(l => r.Labels.TryGetValue(l.Key, out var v) && v != l.Value)) theirs.Add(name + "labels");
            var image = s.ImageTraits ?? new HashSet<string>();
            var stated = Traits.OfFile(file.Services[f.Service], image);
            var has = s.Traits ?? new HashSet<string>();
            var (a, b) = (Traits.WithoutDefaults(stated, c.Defaults), Traits.WithoutDefaults(has, c.Defaults));
            foreach (var item in a.Where(i => !b.Contains(i))) mine.Add(name + Traits.Word(item));
            foreach (var item in b.Where(i => !a.Contains(i))) theirs.Add(name + Traits.Word(item));
            if (unknown) foreach (var field in s.Unknown ?? []) theirs.Add(name + field);
        }
        return (mine, theirs);
    }

    /// <summary>
    /// What runs has that the stored version does not say, or says otherwise (<c>service word</c> and <c>service env NAME</c>): everything <see cref="Compare"/> looks at, the settings of the environment and a service the file does not name. The
    /// image is not one (that is <c>running_newer</c>'s), and what the file says more than what runs is not one either.
    /// </summary>
    private static SortedSet<string> MoreThan(Context c, Rendered stored, IReadOnlyList<ServiceFacts> running)
    {
        var (_, more) = Compare(c, stored, running, unknown: false);
        foreach (var r in running)
        {
            if (stored.Facts.FirstOrDefault(f => f.Service == r.Service) is not { } file) { more.Add(r.Service + " service"); continue; }
            foreach (var (name, value) in r.Env)
                if (file.Env.TryGetValue(name, out var said) ? said != value : r.OwnEnv.Contains(name)) more.Add(r.Service + " env " + name);
        }
        return more;
    }

    /// <summary>A source held against what runs, its images and environment entries drawn after it; null when it cannot be (it does not render, breaks a rule, names other services, or cannot take the images and entries).</summary>
    private async Task<Judged?> JudgeAsync(Context c, Source source, CancellationToken ct, Rendered? known = null, List<StackException>? needs = null)
    {
        var rendered = known ?? await RenderAsync(c.Stack, source.Compose, source.Env, ct);
        if (rendered is null || Facts(c.Running, rendered.Facts) is not { } running || !DriftRules.SameServices(rendered.Facts, running)) return null;
        if (DriftRules.Diff(rendered.Facts, running).Any(ImageOrEnvironment))
        {
            if (Patch(source.Compose, source.Env, rendered.Facts, running) is not { } made) return null;
            source = source with { Compose = made.Compose, Env = made.Env };
            rendered = await RenderAsync(c.Stack, source.Compose, source.Env, ct);
            if (rendered is null || Facts(c.Running, rendered.Facts) is not { } again || !DriftRules.SameServices(rendered.Facts, again) || DriftRules.Diff(rendered.Facts, again).Any(ImageOrEnvironment)) return null;
            running = again;
        }
        if (Refused(c, source.Compose, rendered))
        {
            // (decision 257) refused only over what exceptions can allow, and faithful with them: those are the one reason
            if (needs is not null && Allowable(c, source.Compose, rendered) is { Count: > 0 } wanted
                && await JudgeAsync(c with { Grants = [.. c.Grants, .. wanted] }, source, ct, rendered) is { Holds: true }) needs.AddRange(wanted);
            return null;
        }
        var (mine, theirs) = Compare(c, rendered, running, unknown: false);
        return new Judged(source, mine, theirs);
    }

    /// <summary>The catalog's recipe of the version that runs, filled; null when the stack is no app of the catalog, what runs is no version of it, or the recipe needs more than the app knows here.</summary>
    private Source? Recipe(Context c, string env, string? stored)
    {
        var data = catalog.Read();
        if (data.State != CatalogState.Ok || data.InstallOf(c.Stack) is not { } entry || entry.Compose.Contains("{{net:", StringComparison.Ordinal)) return null;
        var main = c.Running.Services.FirstOrDefault(s => s.Service == entry.Service);
        var print = main?.Image is { } image && image.IndexOf('@') is var at and >= 0 ? image[(at + 1)..] : null;
        if (main is null || data.Versions.FirstOrDefault(v => v.AppId == c.Stack && (v.Fingerprint == print || v.Fingerprint == c.Running.Digests.GetValueOrDefault(entry.Service))) is not { } version) return null;
        if (InstallRules.UnpinnedImage(entry, version) is not null) return null;
        var trusted = stored is null ? null : InstallRules.ProxyTrustedOf(stored, entry.Service);
        return new Source("recipe", "from the recipe of " + version.Version, InstallRules.Render(entry, version.Fingerprint, version.Images, null, trusted), env);
    }

    /// <summary>The versions the app rebuilt and no person has touched since: their text says it, and no person's edit saved them.</summary>
    private async Task<HashSet<int>> RebuiltAsync(string stack, IReadOnlyList<StackVersion> versions, CancellationToken ct)
    {
        await using var tx = await SqlTx.BeginAsync(db, ct);
        var edited = (await tx.QueryAsync("select target from history where stack = $1 and action = 'stack.edit' and target like 'version %'", r => r.GetString(0), ct, stack)).ToHashSet(StringComparer.Ordinal);
        return versions.Where(v => Rebuild.IsRebuilt(v.Compose) && !edited.Contains("version " + v.Version)).Select(v => v.Version).ToHashSet();
    }

    /// <summary>Whether the app wrote this version by itself from what ran (rebuilt), and no person saved it (decision 231).</summary>
    public async Task<bool> IsRebuiltAsync(string stack, StackVersion version, CancellationToken ct) => (await RebuiltAsync(stack, [version], ct)).Count > 0;

    /// <summary>A rendered file as the drift check reads it; null when it cannot be rendered.</summary>
    public async Task<IReadOnlyList<ServiceFacts>?> FactsAsync(string stack, string text, string env, CancellationToken ct) => (await RenderAsync(stack, text, env, ct))?.Facts;

    /// <summary>
    /// What a text says more than the running containers and what they have more than it (<c>service word</c>), as the drift check compares them; empty both ways when the text says exactly what runs. Null when nothing runs or the text cannot be rendered.
    /// </summary>
    public async Task<(IReadOnlyList<string> File, IReadOnlyList<string> Runs)?> CompareAsync(string stack, string text, string env, CancellationToken ct)
    {
        if (await ContainersOfAsync(stack, ct) is not { } mine) return null;
        var (running, _) = await ReadRunningAsync(mine, ct);
        if (running is null || await RenderAsync(stack, text, env, ct) is not { } rendered || Facts(running, rendered.Facts) is not { } facts) return null;
        var (file, runs) = Compare(await ContextAsync(stack, running, ct), rendered, facts, unknown: true);
        return ([.. file], [.. runs]);
    }

    /// <summary>What a roll-out of this text would take away from the running containers: rights, hardening, limits, networks, volumes and ports, as <c>service word</c> (decision 233).</summary>
    public async Task<IReadOnlyList<string>> TakesAsync(string stack, string text, string env, CancellationToken ct)
    {
        if (Off || await ContainersOfAsync(stack, ct) is not { } mine) return [];
        var (running, _) = await ReadRunningAsync(mine, ct);
        if (running is null || await RenderAsync(stack, text, env, ct) is not { } rendered || Facts(running, rendered.Facts) is not { } facts) return [];
        var (_, theirs) = Compare(await ContextAsync(stack, running, ct), rendered, facts, unknown: false);
        return [.. theirs.Where(w => w.Split(' ', 2)[1] is var word && (Traits.Guarding.Contains(word) || word is "networks" or "aliases" or "fixed_address" or "volumes" or "ports"))];
    }

    private sealed record Found(Source? Source, SortedSet<string> More, IReadOnlyList<string> Missing)
    {
        public IReadOnlyList<StackException> Needs { get; init; } = [];
    }

    private static readonly IReadOnlyList<string> Nothing = [];

    /// <summary>
    /// The file that says what runs (decision 229). In order: the app's own file on the disk, the one under an import root, the newest stored version the app did not rebuild, the catalog's recipe; the first that says exactly what runs. Else a file that says
    /// everything that runs and more: the stored one first, and when the current version was rebuilt the stored one decides before any other, so that what runs with less never makes it poorer. A rebuild from the containers only when there is no such file at all.
    /// </summary>
    private async Task<Found> FindSourceAsync(Context c, string currentEnv, string? currentText, StackVersion? kept, bool healing, bool anyVersionFile, Rendered? currentRendered, CancellationToken ct)
    {
        var judged = new List<Judged>();
        var exists = anyVersionFile;
        var disk = await OnDiskAsync(c.Stack, ct);
        var needs = new List<StackException>();
        async Task<Judged?> TryAsync(Source source, Rendered? already = null)
        {
            exists = true;
            var j = await JudgeAsync(c, source, ct, already, source.Kind is "disk" or "file" ? needs : null);
            if (j is not null) judged.Add(j);
            return j;
        }
        var stored = kept is null ? null : new Source("stored", "from version " + kept.Version, kept.Compose, kept.Env);
        var known = kept is not null && kept.Compose == currentText && kept.Env == currentEnv ? currentRendered : null;
        static Found Take(Judged j) => new(j.Source, j.FileMore, Nothing);

        if (healing && stored is not null && await TryAsync(stored, known) is { Holds: true } heals) return Take(heals);
        if (disk.Compose.Length > 0 && !Rebuild.IsRebuilt(disk.Compose) && (disk.Compose != currentText || disk.Env != currentEnv))
            if (await TryAsync(new Source("disk", "from disk", disk.Compose, disk.Env)) is { Exact: true } onDisk) return Take(onDisk);
        try
        {
            var (look, error) = await adopt.OneAsync(c.Stack, c.Grants, ct);
            if (error is null && look is { Source.Rebuilt: false, Check: not null, Blockers.Count: 0 } && look.NeedValues.Count == 0 && !Rebuild.IsRebuilt(look.Compose))
            {
                var file = new Source("file", "from the file", look.Compose, look.Env);
                // a refused file is no source (and does not count as one); it is only asked whether an exception is all it lacks
                if (!look.Check.Ok) await JudgeAsync(c, file, ct, null, needs);
                else if (await TryAsync(file) is { Exact: true } imported) return Take(imported);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning("The file of a project could not be looked at for the drift check: {Reason}", e.GetType().Name); }
        if (!healing && stored is not null && await TryAsync(stored, known) is { Exact: true } same) return Take(same);
        if (Recipe(c, currentEnv, currentText) is { } recipe && await TryAsync(recipe) is { Exact: true } asMade) return Take(asMade);

        var holds = judged.FirstOrDefault(j => j.Source.Kind == "stored" && j.Holds) ?? judged.FirstOrDefault(j => j.Holds);
        if (holds is not null) return Take(holds);
        var found = exists
            ? new Found(null, [], [.. (judged.FirstOrDefault(j => j.Source.Kind == "stored") ?? judged.FirstOrDefault())?.ContainerMore ?? []])
            : await RebuiltSourceAsync(c, ct);
        return found.Source is null ? found with { Needs = [.. needs.Distinct()] } : found;
    }

    /// <summary>For a stack with no file at all: the text made from the containers, only when it says everything an inspect of them says (decision 230).</summary>
    private async Task<Found> RebuiltSourceAsync(Context c, CancellationToken ct)
    {
        static Found Not(IEnumerable<string> missing) => new(null, [], [.. missing]);
        var services = c.Running.Services;
        if (services.Any(s => s.EnvAll is null || s.EnvOwn is null)) return Not(services.Where(s => s.EnvAll is null || s.EnvOwn is null).Select(s => s.Service + " environment"));
        var own = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var s in services) foreach (var name in s.EnvOwn!) own[name] = s.EnvAll![name];
        // one name with two values in two services cannot be one setting
        var two = services.SelectMany(s => s.EnvOwn!.Where(n => s.EnvAll![n] != own[n]).Select(_ => s.Service + " environment")).Distinct().ToList();
        if (two.Count > 0 || DriftRules.EnvFile(own) is not { } env) return Not(two.Count > 0 ? two : services.Select(s => s.Service + " environment"));
        var rebuilt = Rebuild.Build(c.Stack, [.. services.Select(s => s with { EnvNames = s.EnvOwn! })]);
        var rendered = await RenderAsync(c.Stack, rebuilt.Yaml, env, ct);
        if (rendered is null || Facts(c.Running, rendered.Facts) is not { } running || !DriftRules.SameServices(rendered.Facts, running)) return Not([]);
        var (_, theirs) = Compare(c, rendered, running, unknown: true);
        foreach (var difference in DriftRules.Diff(rendered.Facts, running)) theirs.Add(difference);
        if (theirs.Count > 0 || Refused(c, rebuilt.Yaml, rendered)) return Not(theirs);
        return new Found(new Source("rebuilt", "rebuilt", rebuilt.Yaml, env), [], Nothing);
    }

    private async Task<bool> TrustedAsync(string stack, CancellationToken ct)
    {
        await using var tx = await SqlTx.BeginAsync(db, ct);
        return (await tx.QueryAsync("select 1 from history where action = 'stack.adopt' and stack = $1 and target is not null limit 1", r => 1, ct, stack)).Count > 0;
    }

    private static List<ImageGap> RowsOf(IReadOnlyList<ServiceFacts> stored, IReadOnlyList<ServiceFacts> running, IEnumerable<string> words) =>
        [.. words.Select(w => w.Split(' ', 2)).Where(w => w.Length == 2).GroupBy(w => w[0], w => w[1]).Select(g =>
        {
            var was = stored.FirstOrDefault(s => s.Service == g.Key)?.Image ?? "";
            var runs = running.FirstOrDefault(s => s.Service == g.Key)?.Image?.Split('@')[0] ?? was;
            var rest = g.Where(x => x != "image").Distinct().ToList();
            return new ImageGap(g.Key, was, rest.Count == 0 ? runs : runs + " · " + string.Join(", ", rest));
        })];

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..max];

    /// <summary>
    /// The check before a roll-out, and of the update check. Never throws for a state it cannot read: that is <c>unreadable</c>. A difference becomes the stack's next version, set as the version that runs, with a line in the history; a check nobody
    /// started only says what it would do until the stack was taken over once (decision 232). Such a check, and a person's, skip a stack whose version and containers are the same as at the last one that ended with nothing to do.
    /// </summary>
    public async Task<DriftResult> CheckAsync(Actor actor, string stack, CancellationToken ct, DriftLook look = DriftLook.Act)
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
            if (await ContainersOfAsync(stack, ct) is not { } mine) return new DriftResult("unreadable", Gaps: []) { Blind = true };
            var disk = await OnDiskAsync(stack, ct);
            var key = current.Version + "|" + string.Join(",", mine.OrderBy(m => m.FullId, StringComparer.Ordinal).Select(m => m.FullId + (m.Running ? "+" : "-") + string.Join(";", m.Fingerprints) + m.Image)) + "|" + (disk.Compose + "\0" + disk.Env).GetHashCode(StringComparison.Ordinal);
            if (look != DriftLook.Act && _seen.TryGetValue(stack, out var seen) && seen.Key == key && (look == DriftLook.Check || seen.Result.Code is "none" or "behind")) return seen.Result;
            var result = await LookAsync(actor, row, current, mine, look, ct);
            if (result.Code is "none" or "behind" or "unreadable" or "planned" && !result.Blind) _seen[stack] = (key, result); else _seen.TryRemove(stack, out _);
            return result;
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or IOException)
        {
            log.LogWarning("The drift check of a stack failed: {Reason}", e.GetType().Name);
            return new DriftResult("unreadable") { Blind = true };
        }
    }

    private async Task<DriftResult> LookAsync(Actor actor, StackRow row, StackVersion current, IReadOnlyList<ContainerFacts> mine, DriftLook look, CancellationToken ct)
    {
        var stack = row.Name;
        var (running, error, blind) = await LookRunningAsync(mine, ct);
        if (running is null && !error) return DriftResult.None;
        var stored = await RenderAsync(stack, current.Compose, current.Env, ct, kept: true);
        // a state that cannot be read still says which images run: an edit must not start an older one unnoticed (decision 214)
        async Task<DriftResult> UnreadableAsync(IReadOnlyList<string> missing, IReadOnlyCollection<string>? unlike = null, IReadOnlyList<StackException>? needs = null) =>
            new("unreadable", Gaps: await GapsAsync(stack, stored?.Facts, current.Compose, ct)) { Missing = missing, Unlike = [.. unlike ?? []], Blind = blind, Needs = needs ?? [] };
        if (running is null || stored is null || Facts(running, stored.Facts) is not { } facts) return await UnreadableAsync([]);
        var same = DriftRules.SameServices(stored.Facts, facts);
        var differences = same ? DriftRules.Diff(stored.Facts, facts) : [];
        List<StackVersion> versions;
        await using (var sql = new SqlScope(db)) versions = (await stacks.WithVersionsAsync(sql, stack, ct)).Versions;
        var rebuilt = await RebuiltAsync(stack, versions, ct);
        var healing = rebuilt.Contains(current.Version) || current.Note.Contains(NotYet, StringComparison.Ordinal);
        var context = await ContextAsync(stack, running, ct);
        // (decision 248) what runs has that the stored version does not say: a right, a limit, a group compare equal to the drift rules and are lost at the next roll-out all the same
        var beyond = MoreThan(context, stored, facts);
        if (same && differences.Count == 0 && !healing && beyond.Count == 0) return DriftResult.None;

        // the newest version the app did not rebuild: the current one, else one of the earlier ones
        var kept = !rebuilt.Contains(current.Version) ? current : versions.Where(v => v.Version < current.Version).OrderByDescending(v => v.Version).Take(Earlier).FirstOrDefault(v => !rebuilt.Contains(v.Version));
        if (same && differences.Count == 0 && kept is null && Compare(context, stored, facts, unknown: true) is { ContainerMore.Count: 0, FileMore.Count: 0 }) return DriftResult.None;
        var found = await FindSourceAsync(context, current.Env, current.Compose, kept, healing, kept is not null, stored, ct);
        if (found.Source is not { } source) return await UnreadableAsync(found.Missing, beyond, found.Needs);

        var more = string.Join(", ", found.More);
        if (source.Compose == current.Compose && source.Env == current.Env)
            return found.More.Count == 0 ? DriftResult.None : new DriftResult("behind", Text: more) { Rows = RowsOf(stored.Facts, facts, found.More) };

        var changes = differences.Count > 0 ? differences : found.More.Count > 0 ? [.. found.More] : (IReadOnlyList<string>)[source.From];
        if (look == DriftLook.Check && !await TrustedAsync(stack, ct))
        {
            var what = source.From + ": " + string.Join(", ", changes);
            if (_told.TryAdd(stack, true))
            {
                log.LogInformation("A take-over of {Stack} is planned, {What}", stack, what);
                await using var note = await SqlTx.BeginAsync(db, ct);
                await history.AddAsync(note, new HistoryEntry(actor.Kind, actor.Id, actor.Chat, "stack.adopt_planned", stack, Cut(what, 200), "ok"), ct);
                await note.CommitAsync(ct);
            }
            return new DriftResult("planned", Text: what) { Rows = RowsOf(stored.Facts, facts, changes) };
        }

        var reason = DriftRules.Reason(changes);
        if (found.More.Count > 0) reason = Cut(reason, 300) + " " + NotYet + Cut(more, 150) + "]";
        await using var write = await SqlTx.BeginAsync(db, ct);
        // another change since we looked: leave it to the caller's own checks
        if (await stacks.CurrentLockedAsync(write, row.Id, ct) != current.Version) return DriftResult.None;
        var number = await stacks.AddVersionAsync(write, row.Id, new NewVersion(source.Compose, source.Env, reason, "adopt", actor.Id, actor.Chat), ct);
        await stacks.SetCurrentAsync(write, row.Id, number, ct);
        await stacks.SetDigestsAsync(write, row.Id, number, running.Digests, ct);
        await history.AddAsync(write, new HistoryEntry(actor.Kind, actor.Id, actor.Chat, "stack.adopt", stack, source.From, Cut("drift v" + number + " " + string.Join(", ", changes), 200)), ct);
        await write.CommitAsync(ct);
        await side.MissingOfAsync(stack, source.Compose, source.Env, ct);       // (decision 246) what the taken-over text needs beside it comes along
        return new DriftResult("adopted", number, string.Join(", ", changes)) { Rows = found.More.Count > 0 ? RowsOf(stored.Facts, facts, found.More) : [] };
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
                if (await ContainersOfAsync(name, ct) is not { } mine) continue;
                var (running, error) = await ReadRunningAsync(mine, ct);
                if (running is null) { if (error) log.LogInformation("The running project {Project} could not be read, so it is not taken over at start", name); continue; }
                var found = await FindSourceAsync(await ContextAsync(name, running, ct), "", null, null, false, false, null, ct);
                if (found.Source is not { } text)
                {
                    log.LogInformation("The running project {Project} cannot be read into a file, so it is not taken over at start: {Missing}", name, string.Join(", ", found.Missing));
                    continue;
                }
                await using var write = await SqlTx.BeginAsync(db, ct);
                if (await stacks.FindAsync(write, name, ct) is not null) continue;
                var id = await stacks.CreateAsync(write, new NewStack(name, "core"), ct);
                var number = await stacks.AddVersionAsync(write, id, new NewVersion(text.Compose, text.Env, "adopted at start", "adopt", Start.Id), ct);
                await stacks.SetCurrentAsync(write, id, number, ct);
                await stacks.SetDigestsAsync(write, id, number, running.Digests, ct);
                await history.AddAsync(write, new HistoryEntry(Start.Kind, Start.Id, null, "stack.adopt", name, text.From, "start v" + number + " core"), ct);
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
