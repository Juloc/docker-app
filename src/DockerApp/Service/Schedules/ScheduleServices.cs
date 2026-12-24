using Base.Core;
using Base.Service;
using DockerApp.Docker;
using DockerApp.Machine;
using DockerApp.Stacks;

namespace DockerApp.Schedules;

// The schedules (decision 91). Reading needs docker.read, changing and running docker.write. The work of a run is the existing jobs (ScheduleDesk), so a schedule has no power that a person's click does not have.

/// <summary>The list of the schedules, each with its last run, for the page.</summary>
[NoTool("it only feeds the page; a model has list_schedules")]
public sealed class ReadSchedules(ScheduleStore store, Zones zones) : Service<None, SchedulesView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override async ValueTask<Result<SchedulesView>> Run(Call<None> c)
    {
        var lines = await store.ListAsync(c.Sql, c.Ct);
        return new SchedulesView(lines, lines.Count < ScheduleRules.MaxSchedules, zones.Default.Id);
    }
}

/// <summary>One schedule with its last runs, for its page.</summary>
[NoTool("it only feeds the page; a model has list_schedules")]
public sealed class ReadSchedule(ScheduleStore store, Zones zones) : Service<Guid, ScheduleDetail>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override Error? Validate(Guid input) => input == Guid.Empty ? Error.NotFound() : null;

    protected override async ValueTask<Result<ScheduleDetail>> Run(Call<Guid> c) =>
        await store.FindAsync(c.Sql, c.In, c.Ct) is { } row ? new ScheduleDetail(row, await store.RunsAsync(c.Sql, c.In, ScheduleRules.KeepRuns, c.Ct), zones.Default.Id) : Error.NotFound();
}

/// <summary>
/// What the form of a schedule offers: the stacks and containers it may name (the machine as it was last seen and the stacks the app keeps, without those the core's or this app's own, which the app does not touch) and, for a change, the schedule itself.
/// </summary>
[NoTool("it only feeds the form of a schedule")]
public sealed class ReadScheduleForm(ScheduleStore store, MachineSnapshot machine, StackStore stacks, DockerAccess docker, Zones zones) : Service<ScheduleKey, ScheduleForm>
{
    public override ServiceInfo Info => new(Op.Read, "docker.write");

    protected override async ValueTask<Result<ScheduleForm>> Run(Call<ScheduleKey> c)
    {
        ScheduleRow? row = null;
        if (c.In.Id is { } id && (row = await store.FindAsync(c.Sql, id, c.Ct)) is null) return Error.NotFound();
        var view = machine.Current;
        var shielded = docker.Shielded(view);
        var shown = view.Stacks.Where(s => s.Name != StackMath.Apps && !shielded.Contains(s.Name)).Select(s => s.Name);
        var kept = (await stacks.ListAsync(c.Sql, c.Ct)).Where(s => s.Kind != "core" && !shielded.Contains(s.Name)).Select(s => s.Name);
        var containers = view.Stacks.SelectMany(s => s.Containers).Where(x => !Protection.Covers(shielded, x.Name, x.Stack)).Select(x => x.Name);
        return new ScheduleForm(row, [.. shown.Concat(kept).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)], [.. containers.Order(StringComparer.Ordinal)], zones.Default.Id);
    }
}

/// <summary>
/// Makes a schedule or changes one (the input has an id): the checks are the pure ones, the stack or container must be known to the machine and not protected, the name is not taken, and at most 100 schedules exist. The next run is
/// worked out here, in the installation's zone, so the page can say it at once. A tool too (decision 202, the owner's answer of 22 Dec): a schedule only does what a person's click does, and delete_schedule is the way back.
/// </summary>
[Tool]
public sealed class SaveSchedule(ScheduleStore store, MachineSnapshot machine, StackStore stacks, DockerAccess docker, Zones zones, TimeProvider time) : Service<ScheduleInput, ScheduleRow>
{
    public override ServiceInfo Info => new(Op.Write, "docker.write") { GoesOut = true };      // Routine: a schedule only does what a click does, and delete_schedule takes it away

    protected override Error? Validate(ScheduleInput input) => input.Check();

    protected override async ValueTask<Result<ScheduleRow>> Run(Call<ScheduleInput> c)
    {
        var i = c.In;
        var view = machine.Current;
        var shielded = docker.Shielded(view);
        // a name the machine does not know, and what the app never touches, is refused here and not only when the run fails at night
        var known = i.Kind switch
        {
            ScheduleRules.RestartStack => StackMath.Find(view, i.Target!) is not null && i.Target != StackMath.Apps && !shielded.Contains(i.Target!),
            ScheduleRules.RestartContainer => StackMath.FindContainer(view, i.Target!) is { } f && !Protection.Covers(shielded, f.Row.Name, f.Stack.Name == StackMath.Apps ? null : f.Stack.Name),
            ScheduleRules.UpdateStack => await stacks.FindAsync(c.Tx, i.Target!, c.Ct) is { } s && s.Kind != "core" && !shielded.Contains(s.Name),
            _ => true,
        };
        if (!known) return Error.Invalid("schedule_target", "That stack or container cannot be scheduled.");
        if (await store.NameTakenAsync(c.Tx, i.Name, i.Id, c.Ct)) return Error.Conflict("schedule_name_taken", "A schedule with that name exists.");
        var now = time.GetUtcNow();
        var zone = zones.Default;
        if (i.Id is { } id)
        {
            if (await store.FindAsync(c.Tx, id, c.Ct) is not { } old) return Error.NotFound();
            var changed = old with { Name = i.Name, Kind = i.Kind, Target = i.Target, When = i.When, NextRunAt = old.Paused ? null : ScheduleRules.NextRun(i.When, zone, now), NextZone = old.Paused ? null : zone.Id };
            await store.UpdateAsync(c.Tx, changed, c.Ct);
            return changed;
        }
        if (await store.CountAsync(c.Tx, c.Ct) >= ScheduleRules.MaxSchedules) return Error.Conflict("schedule_too_many", "There are too many schedules.");
        var row = new ScheduleRow(Ids.New(), i.Name, i.Kind, i.Target, i.When, false, now, c.Caller.Name.Length > 64 ? c.Caller.Name[..64] : c.Caller.Name, ScheduleRules.NextRun(i.When, zone, now), zone.Id);
        await store.InsertAsync(c.Tx, row, c.Ct);
        return row;
    }
}

/// <summary>Pauses a schedule or lets it go on. A paused one has no next run; going on works it out from now (a run that was missed meanwhile is not made up). Routine: nothing is lost and one click undoes it.</summary>
[Tool(Main = true)]
public sealed class SetSchedulePaused(ScheduleStore store, Zones zones, TimeProvider time) : Service<SchedulePause, ScheduleRow>
{
    public override ServiceInfo Info => new(Op.Write, "docker.write") { GoesOut = true };

    protected override Error? Validate(SchedulePause input) => input.Id == Guid.Empty ? Error.NotFound() : null;

    protected override async ValueTask<Result<ScheduleRow>> Run(Call<SchedulePause> c)
    {
        if (await store.FindAsync(c.Tx, c.In.Id, c.Ct) is not { } row) return Error.NotFound();
        var zone = zones.Default;
        var next = c.In.Paused ? null : (DateTimeOffset?)ScheduleRules.NextRun(row.When, zone, time.GetUtcNow());
        await store.SetPausedAsync(c.Tx, row.Id, c.In.Paused, next, c.In.Paused ? null : zone.Id, c.Ct);
        return row with { Paused = c.In.Paused, NextRunAt = next, NextZone = c.In.Paused ? null : zone.Id };
    }
}

/// <summary>Deletes a schedule with its runs. The history lines that its runs wrote stay. Dangerous for a model (SVC-02, TOOL-03): the schedule cannot be brought back, so it runs only when the person approves this very call.</summary>
[Tool(Main = true)]
public sealed class DeleteSchedule(ScheduleStore store) : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Write, "docker.write") { GoesOut = false, Danger = Danger.Dangerous };

    protected override Error? Validate(Guid input) => input == Guid.Empty ? Error.NotFound() : null;

    protected override async ValueTask<Result<None>> Run(Call<Guid> c) => await store.DeleteAsync(c.Tx, c.In, c.Ct) ? default(None) : Error.NotFound();
}

/// <summary>Runs a schedule now, once, as it would run at its time (its job, its guard, its history line "Zeitplan name"); the answer is the run, which the schedule's page shows. When it ends, the next run is worked out from that moment, so the day's run is not made a second time.</summary>
[Tool(Main = true)]
public sealed class RunSchedule(ScheduleDesk desk) : Service<Guid, ScheduleStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true };

    protected override Error? Validate(Guid input) => input == Guid.Empty ? Error.NotFound() : null;

    protected override async ValueTask<Result<ScheduleStarted>> Run(Call<Guid> c) =>
        await desk.StartAsync(c.In, c.Ct) is { } run ? new ScheduleStarted(c.In, run) : Error.NotFound();
}

/// <summary>The schedules for a model: what each does, when, whether it is paused, when it runs next and how its last run ended. Read only.</summary>
[Tool(Main = true)]
public sealed class ListSchedules(ScheduleStore store) : Service<None, ScheduleList>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false };

    protected override async ValueTask<Result<ScheduleList>> Run(Call<None> c) =>
        new ScheduleList([.. (await store.ListAsync(c.Sql, c.Ct)).Select(l => new ScheduleSummary(l.Row.Id, l.Row.Name, l.Row.Kind, l.Row.Target, l.Row.When.Freq, l.Row.When.Weekday, l.Row.When.MonthDay, l.Row.When.Hour, l.Row.When.Minute,
            l.Row.Paused, l.Row.NextRunAt, l.Last?.StartedAt, l.Last?.Result))]);
}
