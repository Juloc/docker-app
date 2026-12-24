namespace Base.Ui;

/// <summary>
/// A toast (<c>toast</c>, decision 985): a card with a round sign, a line (and, with <see cref="Detail"/>, a second quiet one) and, perhaps, one action at its end. The action is a link (<see cref="HintAction"/> without <c>Post</c>) or, with <c>Post</c>, a button in a small form with the session's token, so
/// "Undo" is one tap and needs no page that asks; the page that takes the post checks it like any post. A <see cref="Hint"/> is this toast, placed by the page pipeline after a redirect; this component writes the toast alone, in
/// place (it does not float, it does not fade away), for a part of a page that shows a result next to what it is about, and for the catalogue. An error (<c>danger</c>) has a key to close it. Works without script.
/// </summary>
public sealed class Toast(IComponent text, HintAction? action = null) : IComponent
{
    /// <summary>The tone: <c>ok</c> (a check as the sign), <c>danger</c> (a warning sign and a key to close) or none.</summary>
    public string Tone { get; init; } = "ok";

    /// <summary>The symbol of the sign; null: the one of the tone.</summary>
    public string? Icon { get; init; }

    /// <summary>A second, quiet line (the name of the entry it is about). A word of the data, written escaped.</summary>
    public string? Detail { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/Toast.css");
        h.Open(Tag.Div); h.Class("toast"u8); h.Class("still"u8); if (Tone.Length > 0) h.Class(Tone); if (action is not null) h.Class("has-action"u8); h.Set(Attr.Role, "status");
        Sign(ref h, Icon ?? IconOf(Tone), false);
        h.Open(Tag.Span); h.Class("toast-text"u8);
        if (Detail is null) text.Write(ref h);
        else
        {
            h.Open(Tag.B); text.Write(ref h); h.Close(Tag.B);
            h.Open(Tag.Span); h.Class("toast-sub"u8); h.Text(Detail); h.Close(Tag.Span);
        }
        h.Close(Tag.Span);
        if (action is { } a) WriteAction(ref h, a);
        if (Tone == "danger") CloseKey(ref h);
        h.Close(Tag.Div);
    }

    internal static string IconOf(string tone) => tone switch { "ok" => Ic.Check, "danger" => Ic.Alert, _ => Ic.Info };

    private static readonly Attr PathLength = Attr.Of("pathlength"), CenterX = Attr.Of("cx"), CenterY = Attr.Of("cy"), Radius = Attr.Of("r");

    /// <summary>The round sign before the words; with <paramref name="ring"/> the time left runs round it (the stylesheet moves it).</summary>
    internal static void Sign(ref Html h, string icon, bool ring)
    {
        h.Open(Tag.Span); h.Class("toast-sign"u8); if (ring) h.Class("ringed"u8); h.Set(Attr.AriaHidden, "true");
        h.Open(Tag.Span); h.Class("toast-st"u8); Base.Ui.Icon.Write(ref h, icon); h.Close(Tag.Span);
        if (ring)
        {
            h.Open(Tag.Svg); h.Class("toast-ring"u8); h.Set(Attr.Viewbox, "0 0 50 50");
            Circle(ref h, "back"); Circle(ref h, "rest");
            h.Close(Tag.Svg);
        }
        h.Close(Tag.Span);
    }

    private static void Circle(ref Html h, string cls)
    {
        h.Open(Tag.Circle); h.Class(cls); h.Set(CenterX, "25"); h.Set(CenterY, "25"); h.Set(Radius, "22"); h.Set(PathLength, "100"); h.Close(Tag.Circle);
    }

    /// <summary>The key that closes a toast that stays: a box that is ticked, so it works without script (the stylesheet then hides the toast).</summary>
    internal static void CloseKey(ref Html h)
    {
        h.Open(Tag.Label); h.Class("toast-close"u8); h.Class("btn"u8); h.Class("ghost"u8); h.Class("icon-only"u8);
        h.Open(Tag.Input); h.Class("sr-only"u8); h.Set(Attr.Type, "checkbox"); h.AttrT(Attr.AriaLabel, "common.close");
        Base.Ui.Icon.Write(ref h, Ic.X);
        h.Close(Tag.Label);
    }

    /// <summary>The action of a toast: a link, or a small form with one button when the action is a post (an "Undo").</summary>
    internal static void WriteAction(ref Html h, HintAction action)
    {
        if (!action.Post) { h.Open(Tag.A); h.Class("btn"u8); h.Class("toast-action"u8); h.Set(Attr.Href, action.Href); h.T(action.LabelKey); h.Close(Tag.A); return; }
        Form.Begin(ref h, action.Href, "toast-form");
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("toast-action"u8); h.Set(Attr.Type, "submit"); Base.Ui.Icon.Write(ref h, "refresh"); h.Open(Tag.Span); h.T(action.LabelKey); h.Close(Tag.Span); h.Close(Tag.Button);
        h.Close(Tag.Form);
    }
}
