using Base.Core;

namespace Base.Ui;

/// <summary>
/// The head of one step of the guided setup (decisions 796 and 802): "Step N of M" on ONE line (it never wraps; what a step is called stands beside it and may wrap under it) and the bar of how far the setup is. The door pages of the first start and the guided frame of the app use this
/// one head, so the numbers run on from step 1 to the last and the person sees one wizard. The bar's width is a class, never a style (SEC-02).
/// </summary>
public sealed class StepHeader(int n, int of, IComponent? label = null) : IComponent
{
    private static readonly string[] Width = PartWords.Steps("meter-w");

    /// <summary>A head whose label is a text key.</summary>
    public StepHeader(int n, int of, string labelKey) : this(n, of, new T(labelKey)) { }

    public void Write(ref Html h)
    {
        h.Use("c/Meter.css");
        var shown = Math.Clamp(n, 0, Math.Max(of, 1));
        h.Open(Tag.Div); h.Class("step-head"u8);
        h.Open(Tag.Div); h.Class("step-line"u8);
        h.Open(Tag.B); h.T("steps.label", ("n", shown), ("of", of)); h.Close(Tag.B);
        if (label is not null) { h.Open(Tag.Span); h.Class("step-name"u8); label.Write(ref h); h.Close(Tag.Span); }
        h.Close(Tag.Div);
        h.Open(Tag.Span); h.Class("meter"u8); h.Set(Attr.Role, "img"); h.AttrT(Attr.AriaLabel, "steps.label", ("n", shown), ("of", of));
        h.Open(Tag.I); h.Class("mfill"u8); h.Class(Width[PartWords.Percent(shown, of)]); h.Close(Tag.I);
        h.Close(Tag.Span);
        h.Close(Tag.Div);
    }
}

/// <summary>
/// The card of a step of the guided setup (decision 802), as the owner's approved wizard draws it: the step's head, the title, a failure that belongs to no field, then the step's own parts. Unlike <see cref="AuthCard"/> it carries no mark of the app (the first page of the start has that);
/// its end row is <see cref="StepEnd"/>.
/// </summary>
public sealed class StepCard(StepHeader head, string titleKey, Error? problem, params IComponent[] body) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("auth-card"u8); h.Class("step-card"u8);
        head.Write(ref h);
        h.Open(Tag.H1); h.Class("auth-title"u8); h.T(titleKey); h.Close(Tag.H1);
        if (problem is not null) Notice.Danger(new ProblemText(problem)).Write(ref h);
        foreach (var part in body) part.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>
/// The end row of a step (decision 802): a quiet button on the left (Back, Later), the primary one on the right, ONE line at every width (the quiet one is compact, the primary one keeps its room). Put the primary button first in the form's order and the
/// quiet one in the row with the <c>form</c> attribute of another form (<see cref="Button.FormId"/>) when Enter in a field must send the primary one.
/// </summary>
public sealed class StepEnd(params IComponent[] buttons) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("step-end"u8);
        foreach (var b in buttons) b.Write(ref h);
        h.Close(Tag.Div);
    }
}
