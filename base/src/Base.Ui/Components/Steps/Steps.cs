namespace Base.Ui;

/// <summary>
/// Numbered steps for a text in a dialog or a card (<c>textSteps()</c> of 0.x): "1 Open your bank's site, 2 ..." A list whose numbers stand in small round marks, each step a sentence or any component.
/// Not <see cref="FlowSteps"/>, which is where a flow stands. The name for a screen reader is optional.
/// </summary>
public sealed class TextSteps(params IComponent[] items) : IComponent
{
    public string? LabelKey { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.Ol); h.Class("text-steps"u8); if (LabelKey is not null) h.AttrT(Attr.AriaLabel, LabelKey);
        for (var i = 0; i < items.Length; i++)
        {
            h.Open(Tag.Li); h.Class("text-step"u8);
            h.Open(Tag.Span); h.Class("text-step-n"u8); h.Set(Attr.AriaHidden, "true"); h.Number(i + 1); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("text-step-body"u8); items[i].Write(ref h); h.Close(Tag.Span);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ol);
    }
}

/// <summary>One step of a flow: its key, its words and, for a step that is done, where a press leads back to (null: not a link).</summary>
public readonly record struct FlowStep(string Key, string TextKey, string? Href = null);

/// <summary>
/// Named steps of a flow such as an import (<c>flowSteps()</c> of 0.x): the done steps carry a check, the current one is marked (<c>aria-current="step"</c>), the rest wait. A done step with an address is a link
/// back to it (the state of the flow lives in the page's address). The current step is given by its key; an unknown key is the first step, as in 0.x. On a phone only the current step shows its name, the others show their mark (one line, no scrolling).
/// </summary>
public sealed class FlowSteps(string labelKey, string current, params FlowStep[] items) : IComponent
{
    public void Write(ref Html h)
    {
        var at = 0;
        for (var i = 0; i < items.Length; i++) if (items[i].Key == current) { at = i; break; }
        
        h.Open(Tag.Ol); h.Class("flow-steps"u8); h.AttrT(Attr.AriaLabel, labelKey);
        for (var i = 0; i < items.Length; i++)
        {
            ref readonly var step = ref items[i];
            var done = i < at;
            h.Open(Tag.Li); h.Class("flow-step"u8); h.Class(done ? "done"u8 : i == at ? "now"u8 : "next"u8);
            if (i == at) h.Set(Attr.AriaCurrent, "step");
            var link = done && step.Href is not null;
            var inner = link ? Tag.A : Tag.Span;
            h.Open(inner); h.Class("step-in"u8); if (link) h.Set(Attr.Href, step.Href!);
            h.Open(Tag.Span); h.Class("step-mark"u8); h.Set(Attr.AriaHidden, "true"); if (done) Icon.WriteSmall(ref h, Ic.Check); else h.Number(i + 1); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("step-label"u8); h.T(step.TextKey); h.Close(Tag.Span);
            if (done) { h.Open(Tag.Span); h.Class("sr-only"u8); h.T("steps.done"); h.Close(Tag.Span); }
            h.Close(inner);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ol);
    }
}
