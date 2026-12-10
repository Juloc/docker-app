using Base.Core;
using DockerApp.Machine;
using DockerApp.Stacks;

namespace DockerApp.Schedules;

/// <summary>A schedule as the pages show it: what it does (<see cref="Kind"/> with its <see cref="Target"/> stack or container), when, and whether it is paused. <see cref="NextRunAt"/> is null while it is paused.</summary>
public sealed record ScheduleRow(Guid Id, string Name, string Kind, string? Target, ScheduleWhen When, bool Paused, DateTimeOffset CreatedAt, string CreatedBy, DateTimeOffset? NextRunAt, string? NextZone);

/// <summary>One run of a schedule. <see cref="Result"/> is <c>running</c>, <c>ok</c> or the fixed word it failed with; <see cref="HistoryId"/> is the line of the history of the work itself (the page links to it).</summary>
public sealed record ScheduleRun(long Id, Guid ScheduleId, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, string Result, bool ByHand, long? Freed, long? HistoryId)
{
    public bool Running => Result == "running";
    public bool Failed => !Running && Result != "ok";
    public int Seconds => FinishedAt is { } end ? (int)Math.Max(0, Math.Round((end - StartedAt).TotalSeconds)) : 0;
}

/// <summary>A row of the list: the schedule and its last run (null when it never ran).</summary>
public sealed record ScheduleLine(ScheduleRow Row, ScheduleRun? Last);

/// <summary>What the list shows.</summary>
public sealed record SchedulesView(IReadOnlyList<ScheduleLine> Lines, bool CanAddMore, string Zone)
{
    public static readonly SchedulesView None = new([], true, "UTC");
}

/// <summary>What a schedule's page shows: the schedule and its last runs, newest first.</summary>
public sealed record ScheduleDetail(ScheduleRow Row, IReadOnlyList<ScheduleRun> Runs, string Zone);

/// <summary>The names the form of a schedule offers for a stack or a container (the machine as it was last seen; the checks at the start look again), and the schedule itself when it is edited.</summary>
public sealed record ScheduleForm(ScheduleRow? Row, IReadOnlyList<string> Stacks, IReadOnlyList<string> Containers, string Zone);

/// <summary>The id of a schedule: a service input.</summary>
public sealed record ScheduleKey(Guid? Id);

/// <summary>Pause or go on.</summary>
public sealed record SchedulePause(Guid Id, bool Paused);

/// <summary>A schedule that was asked to run now: where its page is and the run that was made.</summary>
public sealed record ScheduleStarted(Guid Id, long Run);

/// <summary>
/// What a person (or a tool) sends to make or change a schedule. The checks are the pure ones of <see cref="ScheduleRules"/>; whether a stack or a container named here exists is the service's look at the machine.
/// </summary>
public sealed record ScheduleInput(Guid? Id, string Name, string Kind, string? Target, string Freq, int? Weekday, int? MonthDay, int Hour, int Minute)
{
    public ScheduleWhen When => new(Freq, Weekday, MonthDay, Hour, Minute);

    public Error? Check()
    {
        var v = new Validator();
        if (!ScheduleRules.ValidName(Name)) v.Fail("name", Validator.NotValid);
        if (!ScheduleRules.IsKind(Kind)) v.Fail("kind", Validator.NotValid);
        else if (ScheduleRules.NeedsTarget(Kind) ? Target is null || !(Kind == ScheduleRules.RestartContainer ? EngineNames.IsPlain(Target) : StackNames.IsValid(Target)) : Target is not null) v.Fail("target", Validator.NotValid);
        if (!ScheduleRules.ValidWhen(When)) v.Fail("when", Validator.NotValid);
        return v.Error;
    }
}

/// <summary>The lean list a tool gives: what each schedule does and when, in the plain parts; no id of a person, no text of Docker.</summary>
public sealed record ScheduleSummary(Guid Id, string Name, string Kind, string? Target, string Freq, int? Weekday, int? MonthDay, int Hour, int Minute, bool Paused, DateTimeOffset? NextRunAt, DateTimeOffset? LastRunAt, string? LastResult);

/// <summary>The answer of the list tool.</summary>
public sealed record ScheduleList(IReadOnlyList<ScheduleSummary> Schedules);
