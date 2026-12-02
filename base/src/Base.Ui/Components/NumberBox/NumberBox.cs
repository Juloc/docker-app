namespace Base.Ui;

/// <summary>Which way a change went (the arrow of a <see cref="NumberChange"/>).</summary>
public enum ChangeDirection { Up, Down, Flat }

/// <summary>
/// The change of a number against before, under it: "+12 %" with an arrow and a tone. The text is the app's (it formats numbers in the person's language); the direction is drawn as an arrow AND said to a screen reader in words, so the tone
/// (<c>ok</c>, <c>warn</c>, <c>danger</c> or empty: more errors are bad, more visitors are good, the app knows) is never the only signal.
/// </summary>
public readonly record struct NumberChange(string Text, ChangeDirection Direction, string Tone = "");

/// <summary>
/// A number box (<c>numberBox()</c> of 0.x): a tonal icon square, a big number and a small label; with <paramref name="href"/> the box is a link (the list that the number counts). The value is a whole
/// number the page has already, or a text of the app's own (<c>new NumberBox(icon, "1.3 GB", label)</c>: bytes, a per cent); <see cref="Change"/> adds the change against before. A count a list must not make itself comes in a <see cref="Part"/> (see <see cref="Deferred"/>).
/// </summary>
public sealed class NumberBox : IComponent
{
    private readonly string _icon, _labelKey;
    private readonly int _value;
    private readonly string? _text, _href;

    public NumberBox(string icon, int value, string labelKey, string? href = null) { _icon = icon; _value = value; _labelKey = labelKey; _href = href; }

    /// <summary>A box whose value is a text of the app's own ("1.3 GB", "9.5 %"), formatted in the person's language by the app.</summary>
    public NumberBox(string icon, string text, string labelKey, string? href = null) { _icon = icon; _text = text; _labelKey = labelKey; _href = href; }

    /// <summary>The change against before ("+12 %", an arrow, a tone), written beside the value.</summary>
    public NumberChange? Change { get; init; }

    public void Write(ref Html h)
    {
        var tag = _href is null ? Tag.Div : Tag.A;
        h.Open(tag); h.Class("number-box"u8);
        if (_href is not null) h.Set(Attr.Href, _href);
        h.Open(Tag.Span); h.Class("number-icon"u8); Icon.Write(ref h, _icon); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("number-text"u8);
        h.Open(Tag.Strong); h.Class("number-value"u8);
        if (_text is not null) h.Text(_text); else h.Number(_value);
        if (Change is { } c)
        {
            if (c.Tone is not ("" or "ok" or "warn" or "danger")) throw new ArgumentException("A change has no tone '" + c.Tone + "' (empty, ok, warn or danger).", nameof(Change));
            h.Open(Tag.Span); h.Class("number-change"u8); h.Class(c.Direction switch { ChangeDirection.Up => "up"u8, ChangeDirection.Down => "down"u8, _ => "flat"u8 }); if (c.Tone.Length > 0) h.Class(c.Tone);
            Icon.Write(ref h, c.Direction switch { ChangeDirection.Up => "up", ChangeDirection.Down => "down", _ => "minus" });
            h.Open(Tag.Span); h.Class("sr-only"u8); h.T(c.Direction switch { ChangeDirection.Up => "number.up", ChangeDirection.Down => "number.down", _ => "number.flat" }); h.Close(Tag.Span);
            h.Text(c.Text);
            h.Close(Tag.Span);
        }
        h.Close(Tag.Strong);
        h.Open(Tag.Span); h.Class("number-label"u8); h.T(_labelKey); h.Close(Tag.Span);
        h.Close(Tag.Span);
        h.Close(tag);
    }
}

/// <summary>
/// Up to four number boxes in a row (<c>numberStrip()</c> of 0.x): a row on a wide screen, a grid of two columns on a phone, so none is hidden. The row has a name for a screen reader.
/// </summary>
public sealed class NumberStrip(string labelKey, params NumberBox[] boxes) : IComponent
{
    public void Write(ref Html h)
    {
        if (boxes.Length is 0 or > 4) throw new ArgumentException("A strip holds one to four boxes.", nameof(boxes));
        h.Open(Tag.Div); h.Class("number-strip"u8); h.Class("grid"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, labelKey);
        foreach (var box in boxes) box.Write(ref h);
        h.Close(Tag.Div);
    }
}
