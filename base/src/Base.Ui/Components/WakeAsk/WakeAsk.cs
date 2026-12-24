using System.Globalization;
using Base.Service;

namespace Base.Ui;

/// <summary>A word a part writes: a text the app already has in the person's language (written as text, encoded, SEC-05) or the key of a text of the page. A plain string is a text.</summary>
public readonly record struct WakeWord(string Value, bool IsKey = false)
{
    public static implicit operator WakeWord(string text) => new(text);
    public static WakeWord Key(string key) => new(key, true);

    internal void Write(ref Html h) { if (IsKey) h.T(Value); else h.Text(Value); }
}

/// <summary>One step of a wake: <paramref name="Id"/> is the word the app's status address answers in <c>step</c>; the state is <see cref="ApplyState.Done"/>, <see cref="ApplyState.Running"/> (now) or <see cref="ApplyState.Waiting"/> (open).</summary>
public readonly record struct WakeStep(string Id, WakeWord Label, ApplyState State = ApplyState.Waiting);

/// <summary>
/// "Wake a sleeping resource?" before a step that needs a machine that is asleep (decision 734): a blocking question as the kit's own dialog (<see cref="DialogCard"/>), then, after the post, the same dialog with live progress, then the way on
/// or the error in words. The app puts it in front of its step and brings its own words (as texts of the person's language, never markup) and its own addresses; the part names no resource.
/// <para>The question: the title, the sentence of what lies there, the facts (label and value), "cancel" (quiet) and the main action at the bottom right; a choice "wait" (<see cref="WaitText"/>, <see cref="WaitAction"/>) is a second button that posts
/// to another address. The main button is a normal form post with the form's token (SEC-04): it works without script.</para>
/// <para>The progress, <see cref="Waking"/>: the steps (done, now, open), a meter of the seconds that went by against the estimate, and "close". With script <c>b-wake</c> asks <c>statusUrl</c> (GET, JSON
/// <c>{state, step, readyInSeconds, error?}</c>, <c>state</c> is <c>waking</c>, <c>ready</c> or <c>error</c>) every 3 seconds while the dialog is open and goes to <c>thenUrl</c> on <c>ready</c>; on <c>error</c> it shows the text
/// <c>err.&lt;code&gt;</c> (the codes the app lists in <see cref="ErrorCodes"/>) or the general one. Without script a link and a refresh of the page lead on.</para>
/// </summary>
public sealed class WakeAsk : IComponent
{
    private static readonly Attr DataStatus = Attr.Data("status"), DataThen = Attr.Data("then"), DataElapsed = Attr.Data("elapsed"), DataEstimate = Attr.Data("estimate"), DataStep = Attr.Data("step"),
        DataErr = Attr.Data("err"), DataTpl = Attr.Data("meter-tpl"), DataRun = Attr.Data("t-run"), DataDone = Attr.Data("t-ok"), DataWait = Attr.Data("t-wait");
    private static readonly string[] Width = PartWords.Steps("meter-w");

    private readonly WakeWord _title;
    private readonly string _closeHref;
    private readonly WakeWord _what;
    private readonly (WakeWord Label, WakeWord Value)[] _facts;
    private readonly WakeWord _main;
    private readonly string? _action;
    private readonly WakeStep[]? _steps;
    private readonly int _elapsed, _estimate;
    private readonly string? _status, _then, _refresh;

    /// <summary>The question. <paramref name="what"/> says what lies there and why it must wake; <paramref name="facts"/> are label and value (how long, how long it stays awake, the next window); <paramref name="action"/> is where the main button posts (a path of this server); <paramref name="cancelHref"/> leads back.</summary>
    public WakeAsk(WakeWord title, WakeWord what, (WakeWord Label, WakeWord Value)[] facts, WakeWord mainAction, string action, string cancelHref)
    {
        _title = title; _what = what; _facts = facts; _main = mainAction;
        _action = Local(action, nameof(action)); _closeHref = Local(cancelHref, nameof(cancelHref));
    }

    private WakeAsk(WakeWord title, WakeStep[] steps, int elapsed, int estimate, string statusUrl, string thenUrl, string closeHref, string refreshHref)
    {
        _title = title; _what = default; _facts = []; _main = default;
        _steps = steps; _elapsed = Math.Clamp(elapsed, 0, 86400); _estimate = Math.Clamp(estimate, 1, 86400);
        _status = Local(statusUrl, nameof(statusUrl)); _then = Local(thenUrl, nameof(thenUrl)); _refresh = Local(refreshHref, nameof(refreshHref)); _closeHref = Local(closeHref, nameof(closeHref));
    }

    /// <summary>
    /// The dialog after the post: <paramref name="steps"/> with their states, <paramref name="elapsedSeconds"/> that went by and the <paramref name="estimateSeconds"/> the app expects in all; <paramref name="statusUrl"/> is asked with GET,
    /// <paramref name="thenUrl"/> is where the person goes when it is ready, <paramref name="closeHref"/> is where "close" leads (the wake goes on), <paramref name="refreshHref"/> is the page's own address for the refresh link without script, <paramref name="errorCodes"/> the codes of the errors the status address may answer.
    /// </summary>
    public static WakeAsk Waking(WakeWord title, WakeStep[] steps, int elapsedSeconds, int estimateSeconds, string statusUrl, string thenUrl, string closeHref, string refreshHref, IReadOnlyList<string>? errorCodes = null) =>
        new(title, steps, elapsedSeconds, estimateSeconds, statusUrl, thenUrl, closeHref, refreshHref) { ErrorCodes = errorCodes ?? [] };

    private static string Local(string path, string name) => RequestChecks.LocalOrNull(path) ?? throw new ArgumentException("A wake dialog leads only to a path of this server.", name);

    /// <summary>The "wait" choice (a third button, "Wait until 18:00"): its text and the address it posts to; both must be set, or neither.</summary>
    public WakeWord? WaitText { get; init; }
    public string? WaitAction { get; init; }

    /// <summary>The codes of the errors the status address may answer; each shows <c>err.&lt;code&gt;</c> of the app's texts, any other code the general text.</summary>
    public IReadOnlyList<string> ErrorCodes { get; init; } = [];

    /// <summary>Fields that travel with the post (which place is meant).</summary>
    public IReadOnlyList<(string Name, string Value)> Fields { get; init; } = [];

    /// <summary>The id of the form the buttons name; two questions on one page need two ids.</summary>
    public string Id { get; init; } = "wake-form";

    /// <summary>The dialog stands over the page it was asked from (<see cref="DialogCard.Over"/>).</summary>
    public bool Over { get; init; }

    public void Write(ref Html h)
    {
        if ((WaitText is null) != (WaitAction is null)) throw new ArgumentException("A wait choice has its text and its address, or neither.", nameof(WaitText));
        if (WaitAction is not null) Local(WaitAction, nameof(WaitAction));
        var (titleKey, titleValues) = _title.IsKey ? (_title.Value, null) : ("wakeask.word", new[] { ("text", _title.Value) });
        if (_steps is null) WriteAsk(ref h, titleKey, titleValues); else WriteWaking(ref h, titleKey, titleValues);
    }

    private void WriteAsk(ref Html h, string titleKey, (string, string)[]? titleValues)
    {
        var hidden = new IComponent[Fields.Count];
        for (var i = 0; i < hidden.Length; i++) hidden[i] = new HiddenField(Fields[i].Name, Fields[i].Value);
        var end = new List<IComponent> { new LinkButton(_closeHref, "common.cancel", ButtonKind.Quiet) { IconName = Ic.X } };
        if (WaitText is { } wait) end.Add(Labelled(wait, ButtonKind.Tonal, null, WaitAction));
        end.Add(Labelled(_main, ButtonKind.Primary, Ic.Check, null));
        new DialogCard(titleKey, _closeHref, [new Part((ref Html w) => AskBody(ref w)), new Form(_action!, hidden) { Id = Id, Layout = "" }], [], [.. end], size: 's') { TitleValues = titleValues, Over = Over }.Write(ref h);
    }

    private Button Labelled(WakeWord word, ButtonKind kind, string? icon, string? formAction) =>
        word.IsKey ? new Button(word.Value, kind) { FormId = Id, IconName = icon, FormAction = formAction }
                   : new Button("wakeask.word", kind) { FormId = Id, IconName = icon, FormAction = formAction, Words = [("text", word.Value)] };

    private void AskBody(ref Html h)
    {
        h.Open(Tag.Div); h.Class("stack"u8);
        h.Open(Tag.P); h.Class("muted"u8); _what.Write(ref h); h.Close(Tag.P);
        if (_facts.Length > 0)
        {
            h.Open(Tag.Dl); h.Class("facts"u8);
            foreach (var (label, value) in _facts)
            {
                h.Open(Tag.Dt); label.Write(ref h); h.Close(Tag.Dt);
                h.Open(Tag.Dd); value.Write(ref h); h.Close(Tag.Dd);
            }
            h.Close(Tag.Dl);
        }
        h.Close(Tag.Div);
    }

    private void WriteWaking(ref Html h, string titleKey, (string, string)[]? titleValues)
    {
        h.Use("c/WakeAsk.js");
        new DialogCard(titleKey, _closeHref, [new Part((ref Html w) => WakingBody(ref w))], [],
            [new LinkButton(_closeHref, "wakeask.close", ButtonKind.Quiet) { IconName = Ic.X }], size: 's') { TitleValues = titleValues, Over = Over }.Write(ref h);
    }

    private void WakingBody(ref Html h)
    {
        h.Open(Tag.BWake); h.Set(DataStatus, _status!); h.Set(DataThen, _then!); h.Set(DataElapsed, _elapsed.ToString(CultureInfo.InvariantCulture)); h.Set(DataEstimate, _estimate.ToString(CultureInfo.InvariantCulture));
        h.AttrT(DataRun, "apply.running"); h.AttrT(DataDone, "apply.done"); h.AttrT(DataWait, "apply.waiting");
        h.AttrT(DataTpl, "wakeask.meter", ("value", "{value}"), ("max", "{max}"));
        h.Open(Tag.Div); h.Class("stack"u8);
        WriteSteps(ref h);
        var shown = Math.Min(_elapsed, _estimate);
        new Meter(shown, _estimate) { LabelKey = "wakeask.progress", TextKey = "wakeask.meter" }.Write(ref h);
        // the errors, written by the server and shown by the script by their code (the script never writes markup); the general one answers a code the app did not list
        foreach (var code in ErrorCodes.Append("")) 
        {
            h.Open(Tag.Div); h.Set(DataErr, code); h.Flag(Attr.Hidden);
            Notice.Danger(new ErrorText(code)).Write(ref h);
            h.Close(Tag.Div);
        }
        new NoScriptRefresh(5).Write(ref h);        // without script: the page asks again by itself, and the link does it now
        h.Open(Tag.Noscript); new LinkButton(_refresh!, "wakeask.refresh", ButtonKind.Tonal) { IconName = Ic.Refresh }.Write(ref h); h.Close(Tag.Noscript);
        h.Open(Tag.Template); h.Flag(Attr.Data("check")); Icon.WriteSmall(ref h, Ic.Check); h.Close(Tag.Template);
        h.Close(Tag.Div);
        h.Close(Tag.BWake);
    }

    private void WriteSteps(ref Html h)
    {
        h.Open(Tag.Ol); h.Class("apply"u8); h.AttrT(Attr.AriaLabel, "wakeask.steps");
        foreach (var step in _steps!)
        {
            var (cls, key) = step.State switch { ApplyState.Done => ("ok", "apply.done"), ApplyState.Running => ("run", "apply.running"), _ => ("wait", "apply.waiting") };
            h.Open(Tag.Li); h.Class("ap-step"u8); h.Class(cls); h.Set(DataStep, step.Id); if (step.State == ApplyState.Running) h.Set(Attr.AriaCurrent, "step");
            h.Open(Tag.Span); h.Class("ap-mark"u8); h.Set(Attr.AriaHidden, "true");
            if (step.State == ApplyState.Running) { h.Open(Tag.I); h.Close(Tag.I); } else if (step.State == ApplyState.Done) Icon.WriteSmall(ref h, Ic.Check);
            h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("ap-body"u8); h.Open(Tag.Span); h.Class("ap-name"u8); step.Label.Write(ref h); h.Close(Tag.Span); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("ap-state"u8); h.T(key); h.Close(Tag.Span);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ol);
    }

    private sealed class ErrorText(string code) : IComponent
    {
        public void Write(ref Html h) { if (code.Length == 0 || !h.TryT("err." + code)) h.T("wakeask.error"); }
    }

    private sealed class Part(WriteBody write) : IComponent
    {
        public void Write(ref Html h) => write(ref h);
    }

    private delegate void WriteBody(ref Html h);
}
