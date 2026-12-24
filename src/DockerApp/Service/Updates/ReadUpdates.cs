using Base.Core;
using Base.Service;
using Base.Web.Settings;
using DockerApp.Actions;
using DockerApp.Copies;
using DockerApp.Docker;
using DockerApp.Machine;
using DockerApp.Stacks;

namespace DockerApp.Updates;

/// <summary>
/// What the page "Updates" shows (slice 6, decision 74): the last check (in memory: <see cref="UpdateScanner.Current"/>), every candidate with the state it is in (ready, waiting for the catalog's days, a major version a person must take, a file that cannot be rewritten, the core,
/// held because auto-update is off, or failed and held back by the window, or <c>runs_other</c> with no update at all), what was done lately (the history's <c>update.run</c> lines), the window with its next start in the installation's time zone, and what the core program and JulOS said. Three reads of the
/// database in one connection (the marks, the lines of the history, the settings), nothing asks Docker or a registry. The check may be older than the stored versions, so a row whose image is no longer the stored one is left out (decision 219; one more read, when the check found anything).
/// </summary>
[Tool(Main = true)]
public sealed class ReadUpdates(UpdateScanner scanner, StackStore stacks, UpdateStore store, CoreRequests core, UpdateRunner runner, SettingRules rules, Zones zones, TimeProvider time) : Service<None, UpdatesView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override async ValueTask<Result<UpdatesView>> Run(Call<None> c)
    {
        var scan = scanner.Current;
        var failures = scanner.Failures;
        var done = await store.DoneAsync(c.Sql, 12, c.Ct);
        var window = UpdateRules.Read(await c.Sql.InstanceAsync(rules, c.Ct));
        var now = time.GetUtcNow();
        var composes = scan.Candidates.Count + scan.Others.Count > 0 ? await stacks.CurrentComposesAsync(c.Sql, c.Ct) : [];
        // a stack's rows that are no update come first: the panel of a stack opens on its first row
        var running = runner.Running;
        var rows = UpdateRules.Fitting(scan.Candidates, composes).Select(x => InRun(Row(x, failures, now, core), running)).Concat(UpdateRules.Fitting(scan.Others, composes))
            .OrderBy(r => r.Candidate.Stack, StringComparer.Ordinal).ThenBy(r => r.Candidate.IsUpdate).ThenBy(r => r.Candidate.Service, StringComparer.Ordinal).ToList();
        var local = TimeZoneInfo.ConvertTime(now, zones.Default).DateTime;
        var said = core.Activity();
        return new UpdatesView(scan.Made ? scan.At : null, rows, scan.Problems, done, window, UpdateRules.NextStart(local, window), zones.Default, said is not null, UpdateRules.JulosInUse(said, now), running is null ? null : new UpdateRunLink(running.Id, running.Window));
    }

    /// <summary>A row of a stack that a run still works on: <c>running</c>, with the step of now as its code (null: it waits for its turn).</summary>
    public static UpdateRow InRun(UpdateRow row, UpdateRunView? run)
    {
        if (run?.Items.FirstOrDefault(i => i.Stack == row.Candidate.Stack && i.State is StepState.Wait or StepState.Run) is not { } item) return row;
        if (item.State == StepState.Wait) return row with { State = "running", Code = null };
        var step = item.Steps.FirstOrDefault(s => s.State == StepState.Run)?.Key ?? item.Steps.LastOrDefault(s => s.State == StepState.Done)?.Key ?? "copy";
        return row with { State = "running", Code = step };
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
            string? refusal = mine.Count == 0 ? "not_found" : mine.Any(x => x.Core) ? "core_by_window" : ready.Count > 0 ? null : mine.Any(x => !x.Rewritable) ? "manual" : "waiting";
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
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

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
