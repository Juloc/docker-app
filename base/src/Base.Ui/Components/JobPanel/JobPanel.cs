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
    private static readonly Attr DataJob = Attr.Data("job");
    private readonly string _then = Local(then, nameof(then)), _retry = Local(retry, nameof(retry));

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
                h.Open(Tag.P); h.Class("job-error"u8); Icon.Write(ref h, Ic.Alert);
                h.Open(Tag.Span); if (job!.Value.Error is null || !h.TryT("err." + job.Value.Error)) h.T("err.failed"); h.Close(Tag.Span);
                h.Close(Tag.P);
                new LinkButton(_retry, "jobpanel.retry", true) { IconName = Ic.Refresh }.Write(ref h);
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
}
