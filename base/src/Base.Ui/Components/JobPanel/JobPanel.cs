using System.Globalization;
using Base.Service;

namespace Base.Ui;

/// <summary>What a page reads of a long job (decision 679): <paramref name="State"/> is <c>running</c>, <c>done</c> or <c>failed</c> (anything else is shown as gone); the step it is on (a word the app has a text for) and how far it is
/// (<paramref name="Done"/> of <paramref name="Total"/>; a total of 0 when it cannot say); the code of the error when it failed. The registry of jobs is the app's.</summary>
public readonly record struct JobProgress(string State, string? Step, long Done, long Total, string? Error);

/// <summary>
/// "While a plain page cannot refresh itself": without script the page asks again by a refresh of the browser every few seconds while a job runs (PAGE-01); with script the live region does it, and this does nothing (it is inside
/// <c>noscript</c>). The refresh is the page's own address, so a reload shows where the job is, and the page that follows when it ended. <paramref name="seconds"/> is 2 to 60.
/// </summary>
public sealed class NoScriptRefresh(int seconds) : IComponent
{
    private static readonly Attr HttpEquiv = Attr.Of("http-equiv"), Content = Attr.Of("content");
    private readonly int _seconds = seconds is >= 2 and <= 60 ? seconds : throw new ArgumentOutOfRangeException(nameof(seconds), "A refresh is 2 to 60 seconds.");

    public void Write(ref Html h)
    {
        h.Open(Tag.Noscript);
        h.Open(Tag.Meta); h.Set(HttpEquiv, "refresh"); h.Set(Content, _seconds.ToString(CultureInfo.InvariantCulture));
        h.Close(Tag.Noscript);
    }
}

/// <summary>
/// What a long job looks like on its page (decision 679; every wait shows live progress, every end is visible): while it runs the step it is on in words and how far it is (a bar when it can say, "3 of 5"), when it ended the way on, when it failed
/// the reason in words and a way to try again, when it is gone (dropped, or never the person's) a way to start again. The same markup is the page's own state and the answer of the app's part, so the live region swaps only what changed
/// (<see cref="Region"/>). <c>data-job</c> says <c>running</c>, <c>done</c>, <c>failed</c> or <c>gone</c>; <c>JobPanel.js</c> reads the page again when it says <c>done</c> and asks the region every 3 seconds while it runs.
/// </summary>
/// <param name="job">The job as the app's registry has it; null when it is gone.</param>
/// <param name="then">The page the person goes on to when it ended (a path of this server).</param>
/// <param name="retry">Where "try again" leads (a path of this server).</param>
public sealed class JobPanel(JobProgress? job, string then, string retry) : IComponent
{
    private static readonly Attr DataJob = Attr.Data("job"), DataPoll = Attr.Data("poll"), DataSeq = Attr.Data("seq"), DataStep = Attr.Data("step"), DataWeight = Attr.Data("weight"), DataState = Attr.Data("state"),
        DataDone = Attr.Data("done"), DataTotal = Attr.Data("total"), DataGap = Attr.Data("t-gap"), DataSoon = Attr.Data("t-soon"), DataPart = Attr.Data("t-part"), DataRun = Attr.Data("t-run"), DataOk = Attr.Data("t-ok"),
        DataWait = Attr.Data("t-wait"), DataFail = Attr.Data("t-fail"), DataSkip = Attr.Data("t-skip"), DataCheck = Attr.Data("check"), DataAlert = Attr.Data("alert");
    private readonly string _then = Local(then, nameof(then)), _retry = Local(retry, nameof(retry));
    /// <summary>False: the panel shows the view as it is and asks nothing (a picture of a state, as in the catalogue). Default true.</summary>
    /// <summary>The time the page is written, from the app's TimeProvider (CODE-05): the gap line says what is left of the gap; null says the whole gap (the script counts down).</summary>
    public DateTimeOffset? Now { get; init; }

    public bool Live { get; init; } = true;

    private readonly StepJobView? _view;
    private readonly string? _poll;

    /// <summary>
    /// A job with steps (decision 785): the steps with their state, one bar from the real progress of the steps (<see cref="StepJobView.Fraction"/>), and, while the app is away for a moment, the line "{what} – back in about N s" with a running clock
    /// (the bar stands still). With script the panel asks <paramref name="pollAddress"/> by itself: <c>?since=&lt;seq&gt;&amp;wait=25</c>, which the app's part answers with the events after that seq (<c>JobRuns.AnswerAsync</c>); it asks again at once, and every 2 seconds
    /// during a gap or after a lost connection, so it picks the job up exactly where it is; when the job ended the page reads itself again and shows the end: green when it is ok, the reason (<c>err.&lt;outcome&gt;</c>) when it failed. The way back
    /// (a button) is the app's own, written below the panel when it ended. The step names are the texts <see cref="StepPrefix"/> + key. Without script the panel refreshes the page every 3 seconds while the job runs.
    /// </summary>
    /// <param name="view">The job as the store has it (<c>JobRuns.ReadViewAsync</c>).</param>
    /// <param name="pollAddress">The address of the app's part that answers the poll (a path of this server).</param>
    public JobPanel(StepJobView view, string pollAddress) : this(null, "/", "/")
    {
        _view = view ?? throw new ArgumentNullException(nameof(view));
        _poll = Local(pollAddress, nameof(pollAddress));
    }

    /// <summary>The text key of a step is this prefix and the step (<c>job.step.reading</c>), and with a total <c>.n</c> after it (<c>{done}</c> and <c>{total}</c>). The texts are the app's.</summary>
    public string StepPrefix { get; init; } = "job.step.";

    private static string Local(string path, string name) => RequestChecks.LocalOrNull(path) ?? throw new ArgumentException("A job panel leads only to a path of this server.", name);

    /// <summary>The live part of a job page: the panel inside a region named <paramref name="name"/> that asks <paramref name="partAddress"/> (the app's part, which answers a <see cref="JobPanel"/>) when the stream names it.</summary>
    public static LiveRegion Region(string name, string partAddress, string? stream, JobProgress? job, string then, string retry) =>
        string.IsNullOrEmpty(stream) ? throw new ArgumentException("A job region follows a stream; without one it would never update.", nameof(stream))
            : new(name, partAddress, stream, new JobPanel(job, then, retry));

    public void Write(ref Html h)
    {
        h.Use("c/JobPanel.js");
        if (_view is not null) { WriteSteps(ref h, _view); return; }
        var state = job?.State is "running" or "done" or "failed" ? job.Value.State : "gone";
        h.Open(Tag.BJob);
        h.Open(Tag.Section); h.Class("card"u8); h.Class("stack"u8); h.Class("job"u8); h.Set(DataJob, state); h.Set(Attr.Role, state == "failed" ? "alert" : "status");
        switch (state)
        {
            case "running": Running(ref h, job!.Value); break;
            case "done":
                h.Open(Tag.P); h.T("jobpanel.done"); h.Close(Tag.P);
                new LinkButton(_then, "jobpanel.go_on", true) { IconName = Ic.Right }.Write(ref h);
                break;
            case "failed":
                h.Open(Tag.Div); h.Class("line-error"u8); h.Class("job-error"u8); Icon.WriteSmall(ref h, Ic.Alert);
                h.Open(Tag.Span); if (job!.Value.Error is null || !h.TryT("err." + job.Value.Error)) h.T("err.failed"); h.Close(Tag.Span);
                new LinkButton(_retry, "jobpanel.retry") { IconName = Ic.Refresh, Mini = true }.Write(ref h);
                h.Close(Tag.Div);
                break;
            default:
                h.Open(Tag.P); h.T("jobpanel.gone"); h.Close(Tag.P);
                new LinkButton(_retry, "jobpanel.retry", true) { IconName = Ic.Refresh }.Write(ref h);
                break;
        }
        h.Close(Tag.Section);
        h.Close(Tag.BJob);
    }

    private void Running(ref Html h, JobProgress job)
    {
        var key = job.Step is null ? "job.step.starting" : StepPrefix + job.Step;     // no step yet: the base's own words, whatever the prefix
        var done = (int)Math.Clamp(job.Done, 0, int.MaxValue);
        var total = (int)Math.Clamp(job.Total, 0, int.MaxValue);
        h.Open(Tag.P); h.Class("job-step"u8);
        if (total > 0 && job.Step is not null) h.T(key + ".n", ("done", done.ToString(CultureInfo.InvariantCulture)), ("total", total.ToString(CultureInfo.InvariantCulture)));
        else h.T(key);
        h.Close(Tag.P);
        if (total > 0) new Meter(Math.Min(done, total), total) { LabelKey = "jobpanel.progress", TextKey = "jobpanel.meter" }.Write(ref h);
        h.Open(Tag.P); h.Class("muted"u8); h.T("jobpanel.leave"); h.Close(Tag.P);
        new NoScriptRefresh(3).Write(ref h);
    }

    private void WriteSteps(ref Html h, StepJobView view)
    {
        var running = view.State == "running";
        var pct = (int)Math.Round(view.Fraction * 100, MidpointRounding.AwayFromZero);
        h.Open(Tag.BJob);
        var left = view.Gap is { } gap ? Math.Max(1, (int)Math.Ceiling(gap.Seconds - ((Now ?? gap.Since) - gap.Since).TotalSeconds)) : 0;     // what is left of the gap now: the page may be written long after the event
        if (running)
        {
            if (Live) h.Set(DataPoll, _poll!);
            h.Set(DataSeq, view.Seq.ToString(CultureInfo.InvariantCulture));
            if (view.Gap is { } g) { h.Set(Attr.Data("gap-what"), g.What); h.Set(Attr.Data("gap-left"), left.ToString(CultureInfo.InvariantCulture)); }
        }
        h.AttrT(DataGap, "jobpanel.gap", ("what", "{what}"), ("n", "{n}")); h.AttrT(DataSoon, "jobpanel.gap_soon", ("what", "{what}"));
        h.AttrT(DataPart, "jobpanel.part", ("done", "{done}"), ("total", "{total}"), ("unit", "{unit}"));
        h.AttrT(DataRun, "apply.running"); h.AttrT(DataOk, "apply.done"); h.AttrT(DataWait, "apply.waiting"); h.AttrT(DataFail, "apply.failed"); h.AttrT(DataSkip, "jobpanel.skipped");
        h.Open(Tag.Section); h.Class("card"u8); h.Class("stack"u8); h.Class("job"u8); h.Set(DataJob, view.State); h.Set(Attr.Role, view.State == "failed" ? "alert" : "status");
        // the headline: the step that runs, or how it ended
        h.Open(Tag.P); h.Class("job-step"u8);
        switch (view.State)
        {
            case "ok": h.T("jobpanel.done"); break;
            case "cancelled": h.T("jobpanel.cancelled"); break;
            case "failed":
                Icon.Write(ref h, Ic.Alert); h.Text(" ");
                if (view.Outcome is null || !h.TryT("err." + view.Outcome)) h.T("err.failed");
                break;
            default: if (view.Current is { } now) h.T(StepPrefix + now.Key); else h.T("job.step.starting"); break;
        }
        h.Close(Tag.P);
        h.Open(Tag.Ol); h.Class("apply"u8); h.AttrT(Attr.AriaLabel, "jobpanel.steps");
        foreach (var step in view.Steps)
        {
            var (cls, key) = step.State switch { "done" => ("ok", "apply.done"), "skipped" => ("ok", "jobpanel.skipped"), "running" => ("run", "apply.running"), "failed" => ("fail", "apply.failed"), _ => ("wait", "apply.waiting") };
            h.Open(Tag.Li); h.Class("ap-step"u8); h.Class(cls); h.Set(DataStep, step.Key); h.Set(DataWeight, StepJobView.Num(step.Weight)); h.Set(DataState, step.State);
            h.Set(DataDone, step.Done.ToString(CultureInfo.InvariantCulture)); h.Set(DataTotal, step.Total.ToString(CultureInfo.InvariantCulture));
            if (step.State == "running") h.Set(Attr.AriaCurrent, "step");
            h.Open(Tag.Span); h.Class("ap-mark"u8); h.Set(Attr.AriaHidden, "true");
            if (step.State == "running") { h.Open(Tag.I); h.Close(Tag.I); } else if (cls == "ok") Icon.WriteSmall(ref h, Ic.Check); else if (cls == "fail") Icon.WriteSmall(ref h, Ic.Alert);
            h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("ap-body"u8); h.Open(Tag.Span); h.Class("ap-name"u8); h.T(StepPrefix + step.Key); h.Close(Tag.Span); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("ap-state"u8);
            if (step.State == "running" && step.Total > 0) h.T("jobpanel.part", [("done", step.Done.ToString(CultureInfo.InvariantCulture)), ("total", step.Total.ToString(CultureInfo.InvariantCulture)), ("unit", step.Unit ?? "")]);
            else h.T(key);
            h.Close(Tag.Span);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ol);
        h.Open(Tag.Template); h.Flag(DataCheck); Icon.WriteSmall(ref h, Ic.Check); h.Close(Tag.Template);
        h.Open(Tag.Template); h.Flag(DataAlert); Icon.WriteSmall(ref h, Ic.Alert); h.Close(Tag.Template);
        new Meter(pct, 100) { LabelKey = "jobpanel.progress", Tone = view.State == "ok" ? "ok" : view.State == "failed" ? "danger" : "" }.Write(ref h);
        // the gap line: written by the server when the page is made inside a gap, by the script while it polls
        h.Open(Tag.P); h.Class("job-gap"u8); h.Class("muted"u8); h.Set(Attr.Role, "status");
        if (view.Gap is null || !running) h.Flag(Attr.Hidden);
        else h.T("jobpanel.gap", [("what", view.Gap.What), ("n", left.ToString(CultureInfo.InvariantCulture))]);
        h.Close(Tag.P);
        h.Open(Tag.P); h.Class("job-lost"u8); h.Class("muted"u8); h.Flag(Attr.Hidden); h.T("jobpanel.reconnect"); h.Close(Tag.P);
        if (running) { h.Open(Tag.P); h.Class("muted"u8); h.T("jobpanel.leave"); h.Close(Tag.P); new NoScriptRefresh(3).Write(ref h); }
        h.Close(Tag.Section);
        h.Close(Tag.BJob);
    }
}
