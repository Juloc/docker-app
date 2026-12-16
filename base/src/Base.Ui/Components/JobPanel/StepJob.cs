using System.Globalization;

namespace Base.Ui;

/// <summary>One step a job with steps is started with: its key (a word the app has a text for, <c>job.step.&lt;key&gt;</c>) and its weight on the bar (a step that takes three times as long has three times the weight).</summary>
public readonly record struct JobStepDef(string Key, double Weight = 1);

/// <summary>
/// One event of a job with steps (decision 785), as the store keeps it and the poll answers it. <paramref name="Kind"/> is <c>step</c> (the step <paramref name="Step"/> is now <paramref name="StepState"/>: running, done, failed or skipped),
/// <c>progress</c> (<paramref name="Done"/> of <paramref name="Total"/> <paramref name="Unit"/> of the step), <c>gap</c> (the app is away for about <paramref name="GapSeconds"/> seconds: <paramref name="GapWhat"/> restarts) or <c>end</c>
/// (<paramref name="Outcome"/> is <c>ok</c>, <c>cancelled</c> or the code of the reason it failed). <paramref name="Seq"/> counts from 1 within the job.
/// </summary>
public sealed record JobEvent(long Seq, DateTimeOffset At, string Kind, string? Step = null, string? StepState = null, long? Done = null, long? Total = null, string? Unit = null, string? GapWhat = null, int? GapSeconds = null, string? Outcome = null);

/// <summary>One step as the panel shows it.</summary>
public sealed class JobStepView(string key, double weight)
{
    public string Key { get; } = key;
    public double Weight { get; } = weight;

    /// <summary><c>waiting</c>, <c>running</c>, <c>done</c>, <c>failed</c> or <c>skipped</c>.</summary>
    public string State { get; internal set; } = "waiting";
    public long Done { get; internal set; }
    public long Total { get; internal set; }
    public string? Unit { get; internal set; }

    /// <summary>How far this step is, 0 to 1: a finished or skipped step is whole, a running one is its part-progress (0 when it cannot say).</summary>
    public double Fraction => State is "done" or "skipped" ? 1 : State == "running" && Total > 0 ? Math.Clamp((double)Done / Total, 0, 1) : 0;
}

/// <summary>The gap a job announced: it is away for about <paramref name="Seconds"/> seconds from <paramref name="Since"/>.</summary>
public sealed record JobGapView(string What, int Seconds, DateTimeOffset Since);

/// <summary>
/// What a job with steps looks like at a seq: the steps with their state, the gap while one stands, and the end. The ONE fold of events into a view: the store's reader and the page both use <see cref="Apply"/>, and <c>JobPanel.js</c> does the same by hand,
/// so a page written at seq 5 and the events 6, 7 ... give the view of the job. A new event of any kind but <c>gap</c> ends a gap (the app is back). The bar is <see cref="Fraction"/>: the weighted share of the steps.
/// </summary>
public sealed class StepJobView
{
    private readonly List<JobStepView> _steps;

    public StepJobView(IEnumerable<JobStepDef> steps) => _steps = [.. steps.Select(s => new JobStepView(s.Key, s.Weight > 0 && double.IsFinite(s.Weight) ? s.Weight : 1))];

    public IReadOnlyList<JobStepView> Steps => _steps;

    /// <summary><c>running</c>, <c>ok</c>, <c>failed</c> or <c>cancelled</c>.</summary>
    public string State { get; private set; } = "running";

    public string? Outcome { get; private set; }
    public JobGapView? Gap { get; private set; }

    /// <summary>The seq of the newest event this view has seen (0: none).</summary>
    public long Seq { get; private set; }

    /// <summary>The step that runs now (the last one that started and has not ended), or null.</summary>
    public JobStepView? Current => _steps.LastOrDefault(s => s.State == "running");

    /// <summary>How far the whole job is, 0 to 1, from the real progress of the steps; 1 when it ended ok.</summary>
    public double Fraction
    {
        get
        {
            if (State == "ok") return 1;
            var all = _steps.Sum(s => s.Weight);
            return all <= 0 ? 0 : Math.Clamp(_steps.Sum(s => s.Weight * s.Fraction) / all, 0, 1);
        }
    }

    public void Apply(JobEvent e)
    {
        if (e.Seq <= Seq) return;           // an event seen twice (a poll that overlaps) changes nothing
        Seq = e.Seq;
        if (e.Kind == "gap") { Gap = new JobGapView(e.GapWhat ?? "", Math.Max(0, e.GapSeconds ?? 0), e.At); return; }
        Gap = null;
        var step = e.Step is null ? null : _steps.FirstOrDefault(s => s.Key == e.Step);
        switch (e.Kind)
        {
            case "step" when step is not null && e.StepState is not null:
                step.State = e.StepState;
                if (e.StepState == "done" && step.Total > 0) step.Done = step.Total;
                break;
            case "progress" when step is not null:
                if (step.State == "waiting") step.State = "running";
                step.Done = Math.Max(0, e.Done ?? 0); step.Total = Math.Max(0, e.Total ?? 0); step.Unit = e.Unit;
                break;
            case "end":
                Outcome = e.Outcome;
                State = e.Outcome == "ok" ? "ok" : e.Outcome == "cancelled" ? "cancelled" : "failed";
                break;
        }
    }

    public static string Num(double n) => n.ToString("0.###", CultureInfo.InvariantCulture);
}
