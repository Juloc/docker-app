namespace Base.Ui;

/// <summary>
/// A choice of three: "any", "yes" and "no" (<c>mini</c> segmented, three radio buttons that a form posts without script). The value posted is <c>""</c> (not set, inherit), <c>1</c> or <c>0</c>; read it with <see cref="Parse"/>.
/// For a filter or a setting that may also be left to the default ("show late items": any, only, none).
/// </summary>
public sealed class TriState(string name, string labelKey, FormState state, bool? start = null) : IComponent
{
    private static readonly Choice[] Choices = [new("", "form.tri.any"), new("1", "form.tri.yes"), new("0", "form.tri.no")];

    /// <summary>The value a state is posted as: <c>""</c> for none, <c>1</c> for yes and <c>0</c> for no.</summary>
    public static string ValueOf(bool? value) => value is null ? "" : value.Value ? "1" : "0";

    /// <summary>What was posted: <c>1</c> is yes, <c>0</c> is no, anything else (also nothing) is none.</summary>
    public static bool? Parse(string? posted) => posted switch { "1" => true, "0" => false, _ => null };

    public void Write(ref Html h) => new FormSegmented(name, labelKey, state, Choices, ValueOf(start)).Write(ref h);
}

/// <summary>The state of a step of an <see cref="ApplySteps"/> list.</summary>
public enum ApplyState { Waiting, Running, Done, Failed }

/// <summary>
/// One step of an apply list: its words (a text key), its state, perhaps a short line under it (a text key; the reason of a failure in a few words) and perhaps
/// the longer explanation (a text key), which stays folded under "Mehr" so the row stays one line high.
/// </summary>
public readonly record struct ApplyStep(string TextKey, ApplyState State, string? NoteKey = null, string? DetailKey = null);

/// <summary>
/// A list of the steps of a change that is applied to something live (check the config, apply it, verify it, roll back if it failed), each with its state (<c>apply</c>): waiting (an empty dot), running (a ring that turns), done (a check),
/// failed (a cross). The state is in words for a screen reader too (colour is never the only signal). <see cref="Progress"/> makes the states from where the run stands.
/// </summary>
public sealed class ApplySteps(string labelKey, IReadOnlyList<ApplyStep> steps) : IComponent
{
    private static readonly string[] StateKeys = ["apply.waiting", "apply.running", "apply.done", "apply.failed"];
    private static readonly string[] StateClasses = ["wait", "run", "ok", "fail"];

    /// <summary>
    /// The steps for a run that stands at step <paramref name="current"/> (0-based; a number past the last step means all are done): the earlier ones are done, the current one runs, or has failed when <paramref name="failed"/>, the later ones wait. When
    /// it failed and a <paramref name="rollbackKey"/> is given, a last step "roll back" is added and it runs.
    /// </summary>
    public static ApplyStep[] Progress(IReadOnlyList<string> keys, int current, bool failed = false, string? rollbackKey = null)
    {
        var rollback = failed && rollbackKey is not null && current < keys.Count;
        var all = new ApplyStep[keys.Count + (rollback ? 1 : 0)];
        for (var i = 0; i < keys.Count; i++)
            all[i] = new ApplyStep(keys[i], i < current ? ApplyState.Done : i == current ? (failed ? ApplyState.Failed : ApplyState.Running) : ApplyState.Waiting);
        if (rollback) all[keys.Count] = new ApplyStep(rollbackKey!, ApplyState.Running);
        return all;
    }

    public void Write(ref Html h)
    {
        h.Open(Tag.Ol); h.Class("apply"u8); h.AttrT(Attr.AriaLabel, labelKey);
        foreach (var step in steps)
        {
            var s = (int)step.State;
            h.Open(Tag.Li); h.Class("ap-step"u8); h.Class(StateClasses[s]); if (step.State == ApplyState.Running) h.Set(Attr.AriaCurrent, "step");
            h.Open(Tag.Span); h.Class("ap-mark"u8); h.Set(Attr.AriaHidden, "true");
            if (step.State == ApplyState.Running) { h.Open(Tag.I); h.Close(Tag.I); }
            else if (step.State == ApplyState.Done) Icon.WriteSmall(ref h, Ic.Check);
            else if (step.State == ApplyState.Failed) Icon.WriteSmall(ref h, Ic.X);
            h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("ap-body"u8);
            h.Open(Tag.Span); h.Class("ap-name"u8); h.T(step.TextKey); h.Close(Tag.Span);
            if (step.NoteKey is not null) { h.Open(Tag.Span); h.Class("ap-note"u8); h.T(step.NoteKey); h.Close(Tag.Span); }
            if (step.DetailKey is not null)
            {
                h.Open(Tag.Details); h.Class("ap-more"u8);
                h.Open(Tag.Summary); Icon.WriteSmall(ref h, Ic.Down, "fold-chevron"); h.Open(Tag.Span); h.T("apply.more"); h.Close(Tag.Span); h.Close(Tag.Summary);
                h.Open(Tag.P); h.T(step.DetailKey); h.Close(Tag.P);
                h.Close(Tag.Details);
            }
            h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("ap-state"u8); h.T(StateKeys[s]); h.Close(Tag.Span);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ol);
    }
}
