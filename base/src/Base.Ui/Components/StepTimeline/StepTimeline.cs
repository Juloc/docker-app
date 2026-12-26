using System.Buffers;
using System.Globalization;
using System.Text.Json;
using Base.Service;

namespace Base.Ui;

/// <summary>One line inside a step of an update ("Datenbank kopiert"): its words (from data) and <see cref="State"/>, <c>wait</c>, <c>done</c> or <c>failed</c>.</summary>
public readonly record struct TimelineLine(string Text, string State = "wait");

/// <summary>How far a step with a size is (the download): <paramref name="Done"/> of <paramref name="Total"/> <paramref name="Unit"/> ("MB").</summary>
public readonly record struct TimelineMeter(long Done, long Total, string Unit);

/// <summary>
/// One of the five steps as the timeline shows it. <paramref name="Key"/> is one of <see cref="StepTimelineView.Keys"/>; <paramref name="State"/> is <c>wait</c>, <c>running</c>, <c>done</c> or <c>failed</c>;
/// <paramref name="What"/> is the one sentence under the title; <paramref name="Lines"/> are ALL the lines the step will have, written from the start; <paramref name="Seconds"/> is the time the step has taken
/// (shown from the moment it runs); <paramref name="Meter"/> is the optional bar of a step that moves a size.
/// </summary>
public sealed record TimelineStep(string Key, string State, string What, IReadOnlyList<TimelineLine>? Lines = null, int Seconds = 0, TimelineMeter? Meter = null)
{
    /// <summary>No time was measured for this step: a dash stands where the time would, also when the step is done (never "0:00"). Default false.</summary>
    public bool Untimed { get; init; }

    /// <summary>The step's title as words of the app (decision 956). When EVERY step of a view has one, the view takes any one to ten steps with keys of the app (an install has other steps than an update); else it is the five of <see cref="StepTimelineView.Keys"/>.</summary>
    public string? Title { get; init; }
}

/// <summary>
/// What the step timeline shows, and the one thing the poll answers (<see cref="ToJson"/>, <see cref="FromJson"/>): the state of the whole update (<c>ready</c>, <c>running</c>, <c>done</c>, <c>failed</c>), exactly the five steps in their fixed order
/// (backup, download, install, restart, check) and the one result line. Made by the app from what its agent or the Docker app reported; the base only draws it and carries it.
/// </summary>
public sealed class StepTimelineView
{
    /// <summary>The five steps in their fixed order.</summary>
    public static readonly IReadOnlyList<string> Keys = ["backup", "download", "install", "restart", "check"];

    private static readonly string[] States = ["ready", "running", "done", "failed"], StepStates = ["wait", "running", "done", "failed"], LineStates = ["wait", "done", "failed"];

    /// <param name="state"><c>ready</c>, <c>running</c>, <c>done</c> or <c>failed</c>.</param>
    /// <param name="steps">Exactly five, in the order of <see cref="Keys"/>.</param>
    /// <param name="result">The line under the steps ("Bereit · etwa 2 Minuten"; room for two lines).</param>
    public StepTimelineView(string state, IReadOnlyList<TimelineStep> steps, string result)
    {
        if (Array.IndexOf(States, state) < 0) throw new ArgumentException("A timeline is ready, running, done or failed.", nameof(state));
        var titled = steps is { Count: > 0 and <= 10 } && steps.All(x => x.Title is not null);
        if (steps is null || !titled && steps.Count != Keys.Count) throw new ArgumentException("A timeline has exactly the five steps, or one to ten steps that all have a title.", nameof(steps));
        if (titled && steps.Select(x => x.Key).Distinct().Count() != steps.Count) throw new ArgumentException("The keys of the steps differ.", nameof(steps));
        for (var i = 0; i < steps.Count; i++)
        {
            var s = steps[i];
            if (!titled && s.Key != Keys[i]) throw new ArgumentException($"Step {i + 1} is '{Keys[i]}', not '{s.Key}'.", nameof(steps));
            if (Array.IndexOf(StepStates, s.State) < 0) throw new ArgumentException($"The step '{s.Key}' is wait, running, done or failed.", nameof(steps));
            foreach (var l in s.Lines ?? []) if (Array.IndexOf(LineStates, l.State) < 0) throw new ArgumentException($"A line of '{s.Key}' is wait, done or failed.", nameof(steps));
        }
        State = state; Steps = steps; Result = result ?? "";
    }

    public string State { get; }
    public IReadOnlyList<TimelineStep> Steps { get; }
    public string Result { get; }

    /// <summary>A step with <see cref="TimelineStep.Untimed"/> also has <c>"untimed":true</c>. The view as the page's poll answers it: <c>{"v":1,"state":..,"result":..,"steps":[{"key","state","what","seconds","meter":{"done","total","unit"}|null,"lines":[{"text","state"}]}]}</c>.</summary>
    public string ToJson()
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteNumber("v", 1); w.WriteString("state", State); w.WriteString("result", Result);
            w.WriteStartArray("steps");
            foreach (var s in Steps)
            {
                w.WriteStartObject();
                w.WriteString("key", s.Key); w.WriteString("state", s.State); w.WriteString("what", s.What); w.WriteNumber("seconds", Math.Max(0, s.Seconds));
                if (s.Untimed) w.WriteBoolean("untimed", true);
                if (s.Title is not null) w.WriteString("title", s.Title);
                if (s.Meter is { } m) { w.WriteStartObject("meter"); w.WriteNumber("done", m.Done); w.WriteNumber("total", m.Total); w.WriteString("unit", m.Unit); w.WriteEndObject(); } else w.WriteNull("meter");
                w.WriteStartArray("lines");
                foreach (var l in s.Lines ?? []) { w.WriteStartObject(); w.WriteString("text", l.Text); w.WriteString("state", l.State); w.WriteEndObject(); }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>The view of a <see cref="ToJson"/> answer (a test, or an app that passes the view on); an answer that is not a timeline throws.</summary>
    public static StepTimelineView FromJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var steps = new List<TimelineStep>();
        foreach (var s in root.GetProperty("steps").EnumerateArray())
        {
            TimelineMeter? meter = s.TryGetProperty("meter", out var m) && m.ValueKind == JsonValueKind.Object ? new(m.GetProperty("done").GetInt64(), m.GetProperty("total").GetInt64(), m.GetProperty("unit").GetString() ?? "") : null;
            var lines = s.GetProperty("lines").EnumerateArray().Select(l => new TimelineLine(l.GetProperty("text").GetString() ?? "", l.GetProperty("state").GetString() ?? "wait")).ToArray();
            steps.Add(new TimelineStep(s.GetProperty("key").GetString() ?? "", s.GetProperty("state").GetString() ?? "", s.GetProperty("what").GetString() ?? "", lines, s.GetProperty("seconds").GetInt32(), meter) { Untimed = s.TryGetProperty("untimed", out var u) && u.ValueKind == JsonValueKind.True, Title = s.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null });
        }
        return new StepTimelineView(root.GetProperty("state").GetString() ?? "", steps, root.GetProperty("result").GetString() ?? "");
    }

    /// <summary>The time of a step as the page and the poll script write it: <c>m:ss</c>, or a dash for a step that has not started or has no measured time.</summary>
    public static string Time(string stepState, int seconds, bool untimed = false) => untimed || stepState == "wait" ? "\u2013" : $"{Math.Max(0, seconds) / 60}:{Math.Max(0, seconds) % 60:00}";
}

/// <summary>
/// The five steps of an update as a vertical timeline (the owner's design of 22 December: every step its own set-in well with ALL its lines from the start, the running one a raised white key with an accent edge, done marks green on a track that fills,
/// a failed one red; nothing changes size between states, the result line has room for two lines). Written by the server from a <see cref="StepTimelineView"/>; with script (<c>StepTimeline.js</c>) the element asks
/// <paramref name="pollAddress"/> (a path of this server, which answers <see cref="StepTimelineView.ToJson"/>) every 2 seconds while the update runs and changes classes and text only (SEC-02, SEC-05: no markup from text). Without script it
/// refreshes the page every 3 seconds while the update runs (<see cref="NoScriptRefresh"/>). Texts: <c>steptimeline.*</c>; the lines and sentences are the data of the view. The app puts it in a card with its own heading.
/// </summary>
public sealed class StepTimeline(StepTimelineView view, string pollAddress) : IComponent
{
    private static readonly Attr DataPoll = Attr.Data("poll"), DataState = Attr.Data("state"), DataStep = Attr.Data("step"), DataPart = Attr.Data("t-part");
    private readonly string _poll = RequestChecks.LocalOrNull(pollAddress) ?? throw new ArgumentException("A timeline asks a path of this server.", nameof(pollAddress));

    /// <summary>False: the timeline shows the view as it is and asks nothing (a picture of a state, as in the catalogue). Default true.</summary>
    public bool Live { get; init; } = true;

    private static string Cls(string state) => state switch { "running" => "run", "done" => "ok", "failed" => "fail", _ => "wait" };

    public void Write(ref Html h)
    {
        h.Use("c/StepTimeline.css");
        h.Use("c/StepTimeline.js");
        var running = view.State == "running";
        h.Open(Tag.BStepTimeline); h.Set(DataState, view.State);
        if (running && Live) h.Set(DataPoll, _poll);
        h.AttrT(DataPart, "steptimeline.part", ("done", "{done}"), ("total", "{total}"), ("unit", "{unit}"));
        h.Open(Tag.Ol); h.Class("ud-steps"u8); h.AttrT(Attr.AriaLabel, "steptimeline.steps");
        for (var i = 0; i < view.Steps.Count; i++)
        {
            var s = view.Steps[i];
            h.Open(Tag.Li); h.Class("ud-step"u8); h.Class(Cls(s.State)); h.Set(DataStep, s.Key); if (s.State == "running") h.Set(Attr.AriaCurrent, "step");
            h.Open(Tag.Span); h.Class("ud-mark"u8); h.Set(Attr.AriaHidden, "true");
            h.Open(Tag.B); h.Text((i + 1).ToString(CultureInfo.InvariantCulture)); h.Close(Tag.B);
            Icon.Write(ref h, Ic.Check); Icon.Write(ref h, Ic.Alert);
            h.Close(Tag.Span);
            h.Open(Tag.Div); h.Class("ud-body"u8);
            h.Open(Tag.Div); h.Class("ud-top"u8);
            h.Open(Tag.Span); h.Class("ud-title"u8); if (s.Title is null) h.T("steptimeline.step." + s.Key); else h.Text(s.Title); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("ud-time"u8); h.Class("muted"u8); h.Text(StepTimelineView.Time(s.State, s.Seconds, s.Untimed)); h.Close(Tag.Span);
            h.Close(Tag.Div);
            h.Open(Tag.P); h.Class("ud-what"u8); h.Text(s.What); h.Close(Tag.P);
            if (s.Meter is { } m)
            {
                h.Open(Tag.Div); h.Class("ud-dl"u8);
                new Meter(PartWords.Percent(m.Done, m.Total), 100) { Bare = true, LabelKey = "steptimeline.progress" }.Write(ref h);
                h.Open(Tag.Span); h.Class("ud-dl-t"u8); h.Class("muted"u8);
                h.T("steptimeline.part", [("done", m.Done.ToString(CultureInfo.InvariantCulture)), ("total", m.Total.ToString(CultureInfo.InvariantCulture)), ("unit", m.Unit)]);
                h.Close(Tag.Span);
                h.Close(Tag.Div);
            }
            h.Open(Tag.Ul); h.Class("ud-lines"u8);
            foreach (var l in s.Lines ?? [])
            {
                h.Open(Tag.Li); h.Class(l.State == "failed" ? "fail" : l.State == "done" ? "ok" : "wait");
                h.Open(Tag.Span); h.Class("ud-lm"u8); h.Set(Attr.AriaHidden, "true"); Icon.WriteSmall(ref h, Ic.Check); Icon.WriteSmall(ref h, Ic.X); h.Close(Tag.Span);
                h.Open(Tag.Span); h.Text(l.Text); h.Close(Tag.Span);
                h.Close(Tag.Li);
            }
            h.Close(Tag.Ul);
            h.Close(Tag.Div);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ol);
        h.Open(Tag.P); h.Class("ud-result"u8); if (view.State == "done") h.Class("ok"u8); else if (view.State == "failed") h.Class("fail"u8);
        h.Set(Attr.Role, view.State == "failed" ? "alert" : "status"); h.Text(view.Result); h.Close(Tag.P);
        if (running) new NoScriptRefresh(3).Write(ref h);
        h.Close(Tag.BStepTimeline);
    }
}
