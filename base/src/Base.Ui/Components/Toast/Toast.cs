namespace Base.Ui;

/// <summary>
/// A toast (<c>toast</c>): a short line on a dark card, with, perhaps, one action at its end. The action is a link (<see cref="HintAction"/> without <c>Post</c>) or, with <c>Post</c>, a button in a small form with the session's token, so
/// "Undo" is one tap and needs no page that asks; the page that takes the post checks it like any post. A <see cref="Hint"/> is this toast, placed by the page pipeline after a redirect; this component writes the toast alone, in
/// place (it does not float, it does not fade away), for a part of a page that shows a result next to what it is about, and for the catalogue. Works without script.
/// </summary>
public sealed class Toast(IComponent text, HintAction? action = null) : IComponent
{
    /// <summary>The tone: <c>ok</c> (a check before the text), <c>danger</c> or none.</summary>
    public string Tone { get; init; } = "ok";

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("toast"u8); h.Class("still"u8); if (Tone.Length > 0) h.Class(Tone); if (action is not null) h.Class("has-action"u8); h.Set(Attr.Role, "status");
        h.Open(Tag.Span); h.Class("toast-text"u8); text.Write(ref h); h.Close(Tag.Span);
        if (action is { } a) WriteAction(ref h, a);
        h.Close(Tag.Div);
    }

    /// <summary>The action of a toast: a link, or a small form with one button when the action is a post.</summary>
    internal static void WriteAction(ref Html h, HintAction action)
    {
        if (!action.Post) { h.Open(Tag.A); h.Class("btn"u8); h.Class("link"u8); h.Class("toast-action"u8); h.Set(Attr.Href, action.Href); h.T(action.LabelKey); h.Close(Tag.A); return; }
        Form.Begin(ref h, action.Href, "toast-form");
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("link"u8); h.Class("toast-action"u8); h.Set(Attr.Type, "submit"); h.T(action.LabelKey); h.Close(Tag.Button);
        h.Close(Tag.Form);
    }
}
