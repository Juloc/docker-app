using Base.Core;
using Base.Service;
using Base.Web.Settings;
using DockerApp.Actions;
using DockerApp.Copies;
using DockerApp.Docker;
using DockerApp.Install;
using DockerApp.Machine;
using DockerApp.Stacks;

namespace DockerApp.Updates;

/// <summary>
/// What the page "Updates" shows (slice 6, decision 74): the last check (in memory: <see cref="UpdateScanner.Current"/>), every candidate with the state it is in (ready, waiting for the catalog's days, a major version a person must take, a file that cannot be rewritten, the core,
/// held because auto-update is off, or failed and held back by the window, or <c>runs_other</c> with no update at all), what was done lately (the history's <c>update.run</c> lines), the window with its next start in the installation's time zone, and what the core program and JulOS said. Three reads of the
/// database in one connection (the marks, the lines of the history, the settings), nothing asks Docker or a registry. The check may be older than the stored versions, so a row whose image is no longer the stored one is left out (decision 219; one more read, when the check found anything).
/// </summary>
[Tool(Main = true)]
public sealed class ReadUpdates(UpdateScanner scanner, StackStore stacks, UpdateStore store, CoreRequests core, UpdateRunner runner, SettingRules rules, Zones zones, TimeProvider time, CatalogFile catalog, DockerApp.Install.SourceStore sources, CatalogPictures pictures) : Service<None, UpdatesView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };

    protected override async ValueTask<Result<UpdatesView>> Run(Call<None> c)
    {
        var scan = scanner.Current;
        var failures = scanner.Failures;
        var done = await store.DoneAsync(c.Sql, 12, c.Ct);
        var window = UpdateRules.Read(await c.Sql.InstanceAsync(rules, c.Ct));
        var now = time.GetUtcNow();
        var composes = scan.Candidates.Count + scan.Others.Count + scan.Skipped.Count > 0 ? await stacks.CurrentComposesAsync(c.Sql, c.Ct) : [];
        // a stack's rows that are no update come first: the panel of a stack opens on its first row
        // a stack one of whose services cannot be updated is not ready for any of them (decisions 246, 248, 251)
        var rows = UpdateRules.Fitting(scan.Candidates, composes).Select(x => !x.Core && scan.Blocked(x.Stack) is { } hold ? new UpdateRow(x with { Runs = hold.Detail }, hold.State, null, null) : Row(x, failures, now, core)).Concat(UpdateRules.Fitting(scan.Others, composes))
            .OrderBy(r => r.Candidate.Stack, StringComparer.Ordinal).ThenBy(r => r.Candidate.IsUpdate).ThenBy(r => r.Candidate.Service, StringComparer.Ordinal).ToList();
        var local = TimeZoneInfo.ConvertTime(now, zones.Default).DateTime;
        var said = core.Activity();
        // the pictures: the family's own of the base, else the icon the catalog or a source of apps stored for this app (served to a signed-in person by StoreImageDoors)
        var stored = (await pictures.ListAsync(c.Sql, c.Ct)).Where(p => p.Kind == DockerApp.Install.SourceImages.Icon).Select(p => p.App)
            .Concat((await sources.ListedAsync(c.Sql, c.Ct)).Where(f => f.HasIcon).Select(f => f.AppId)).ToHashSet(StringComparer.Ordinal);
        var images = rows.Select(r => r.Candidate.Stack).Concat(done.Select(d => d.Stack)).Concat(scan.Skipped.Select(s => s.Stack)).Distinct(StringComparer.Ordinal)
            .Select(name => (Name: name, Path: Base.Web.FamilyIcons.Path(name) ?? (stored.Contains(name) ? DockerApp.Install.StoreImageDoors.PagePath(name) : null)))
            .Where(x => x.Path is not null).ToDictionary(x => x.Name, x => x.Path!, StringComparer.Ordinal);
        var running = runner.Running;
        var last = runner.Latest;
        if (last is { Finished: { } ended } && now - ended > TimeSpan.FromMinutes(1)) last = null;      // its keys have said how it ended
        return new UpdatesView(scan.Made ? scan.At : null, rows, scan.Problems, done, window, UpdateRules.NextStart(local, window), zones.Default, said is not null, UpdateRules.JulosInUse(said, now), running is null ? null : new UpdateRunLink(running.Id, running.Window)) { Run = last, Skipped = UpdateRules.Fitting(scan.Skipped, composes), Pictures = images, Symbols = catalog.Read().Installs.Where(i => i.Symbol is not null).ToDictionary(i => i.AppId, i => i.Symbol!, StringComparer.Ordinal) };
    }

    public static UpdateRow Row(UpdateCandidate c, IReadOnlyList<UpdateFailure> failures, DateTimeOffset now, CoreRequests core)
    {
        var failed = failures.FirstOrDefault(f => UpdateRules.Marked(f, c));
        if (c.Core) return new UpdateRow(c, failed is not null ? "failed" : "core", failed?.Result, core.Of(c.Stack));
        if (!c.Rewritable) return new UpdateRow(c, "manual", null, null);
        if (c.MayRunFrom is not null) return new UpdateRow(c, "waiting", null, null);
        if (failed is not null) return new UpdateRow(c, "failed", failed.Result, null);
        if (c.Major) return new UpdateRow(c, "major", null, null);
        return new UpdateRow(c, c.AutoUpdate ? "ready" : "held", null, null);
    }
}

/// <summary>The question before a run: for every stack what changes, which volumes are copied first and how big they are, and why a stack is left out.</summary>
[NoTool("it only feeds the question page")]
public sealed class ReadUpdateAsk(UpdateScanner scanner, StackStore stacks, MachineSnapshot machine, VolumeCopies copies, SettingRules rules) : Service<UpdateNow, UpdateAsk>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override Error? Validate(UpdateNow input) =>
        input.Stacks is { Count: > 0 and <= 50 } s && s.All(StackNames.IsValid) && s.Distinct().Count() == s.Count ? null : Error.Invalid("invalid", "That is not a list of stacks.");

    protected override async ValueTask<Result<UpdateAsk>> Run(Call<UpdateNow> c)
    {
        var view = machine.Current;
        var all = UpdateRules.Fitting(scanner.Current.Candidates, await stacks.CurrentComposesAsync(c.Sql, c.Ct));
        var items = new List<UpdateAskItem>();
        var stopped = false;
        foreach (var stack in c.In.Stacks)
        {
            var mine = all.Where(x => x.Stack == stack).ToList();
            var ready = UpdateDesk.Applicable(all, stack, false);
            string? refusal = scanner.Current.Held.TryGetValue(stack, out var hold) ? hold.State : mine.Count == 0 ? "not_found" : mine.Any(x => x.Core) ? "core_by_window" : ready.Count > 0 ? null : mine.Any(x => !x.Rewritable) ? "manual" : "waiting";
            var volumes = StackMath.Find(view, stack)?.Containers.SelectMany(x => x.Volumes ?? []).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList() ?? [];
            var size = volumes.Sum(v => view.Storage?.Volumes.FirstOrDefault(x => x.Name == v)?.Size is { } s and > 0 ? s : 0);
            if (refusal is null && volumes.Count > 0 && Stacks.ComposeCheck.HasDatabase(mine.Select(x => x.Image).Concat(StackMath.Find(view, stack)?.Containers.Select(x => x.Image ?? "") ?? []))) stopped = true;
            items.Add(new UpdateAskItem(stack, mine.FirstOrDefault()?.Kind ?? "family", ready, volumes, size, refusal));
        }
        return new UpdateAsk(items, copies.Space(), CopyRules.KeepDays(await c.Sql.InstanceAsync(rules, c.Ct)), stopped);
    }
}

/// <summary>Starts a run of updates for the stacks a person chose; the answer is the id of the run, whose page shows each stack. Core stacks are refused (the window asks the core program, decision 63). Permission <c>docker.write</c>; not a tool.</summary>
[NoTool("it is the answer of the Updates page's button; a model has the single tools")]
public sealed class StartUpdates(UpdateRunner runner) : Service<UpdateNow, ActionId>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(UpdateNow input) =>
        input.Stacks is { Count: > 0 and <= 50 } s && s.All(StackNames.IsValid) && s.Distinct().Count() == s.Count ? null : Error.Invalid("invalid", "That is not a list of stacks.");

    protected override ValueTask<Result<ActionId>> Run(Call<UpdateNow> c)
    {
        var (id, code) = runner.Start(Actor.Of(c.Caller), c.Client.Address, c.In.Stacks, false);
        return ValueTask.FromResult<Result<ActionId>>(id is not null ? new ActionId(id) : code == "busy" ? Error.Conflict("update_busy", "Another run of updates is going on.") : Error.Invalid("invalid", "That cannot be done."));
    }
}

/// <summary>"Fetch the newest": the check now (registries asked, answers kept for two minutes). Answers whether a check was made; one that is already running is <c>check_busy</c>. Permission <c>docker.write</c>. A tool too (decision 202): a check only asks registries and writes nothing that matters.</summary>
[Tool]
public sealed class CheckUpdates(UpdateScanner scanner) : Service<None, None>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false };

    protected override async ValueTask<Result<None>> Run(Call<None> c) =>
        await scanner.ScanAsync(true, c.Ct, byPerson: c.Caller.Via == Via.Browser) is null ? Error.Conflict("check_busy", "A check is already running, or the stacks cannot be read.") : default(None);
}

/// <summary>One run as its page shows it. From memory; nothing here asks Docker.</summary>
[NoTool("it only feeds the page of a run")]
public sealed class ReadUpdateRun(UpdateRunner runner) : Service<ActionId, UpdateRunView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override Error? Validate(ActionId input) => input.Id is { Length: 32 } id && id.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f') ? null : Error.NotFound();

    protected override ValueTask<Result<UpdateRunView>> Run(Call<ActionId> c) => ValueTask.FromResult<Result<UpdateRunView>>(runner.Find(c.In.Id) is { } view ? view : Error.NotFound());
}
