namespace Base.Ui;

/// <summary>Which way a change went (the arrow of a <see cref="NumberChange"/>).</summary>
public enum ChangeDirection { Up, Down, Flat }

/// <summary>
/// The change of a number against before, under it: "+12 %" with an arrow and a tone. The text is the app's (it formats numbers in the person's language); the direction is drawn as an arrow AND said to a screen reader in words, so the tone
/// (<c>ok</c>, <c>warn</c>, <c>danger</c> or empty: more errors are bad, more visitors are good, the app knows) is never the only signal.
/// </summary>
public readonly record struct NumberChange(string Text, ChangeDirection Direction, string Tone = "");

/// <summary>
/// A number box (<c>numberBox()</c> of 0.x), one third of the number trio (<c>.trio</c>): a big number and a small label under it (the icon is not drawn); with <paramref name="href"/> the box is a link (the list that the number counts). The value is a whole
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

    /// <summary>A label that is a text of the app's own ("Jularr Usenet"), written encoded under the number instead of the text key; it wins over the key. null (the default): the key is written, as before. See also <see cref="OfText(string, int, string, string?)"/>.</summary>
    public string? LabelText { get; init; }

    /// <summary>A box with a whole number and a label of ready text (a name from data) instead of a text key; the text is encoded when written.</summary>
    public static NumberBox OfText(string icon, int value, string labelText, string? href = null) => new(icon, value, "", href) { LabelText = labelText ?? throw new ArgumentNullException(nameof(labelText)) };

    /// <summary>A box with a value text of the app's own and a label of ready text.</summary>
    public static NumberBox OfText(string icon, string text, string labelText, string? href = null) => new(icon, text, "", href) { LabelText = labelText ?? throw new ArgumentNullException(nameof(labelText)) };

    /// <summary>The change against before ("+12 %", an arrow, a tone), written beside the value.</summary>
    public NumberChange? Change { get; init; }

    /// <summary>A tag above the number (a <see cref="Badge"/> or <see cref="StateTag"/>, any small component), written in a <c>number-tag</c> line; null: none, the markup is as before.</summary>
    public IComponent? Badge { get; init; }

    /// <summary>A second line under the label (a text of the app's own, written encoded: "3 of 12 running"); null: none.</summary>
    public string? Sub { get; init; }

    /// <summary>The box is the chosen one of a set (a filter by state): a <c>selected</c> class, and <c>aria-current="true"</c> when the box is a link, so it is not the colour alone.</summary>
    public bool Selected { get; init; }

    /// <summary>Draws the constructor's icon as the icon tile (<see cref="Lead"/>, 44 px) at the left over two rows, with the number and the name right of it, the second line under them and the <see cref="Badge"/> at the end of that line: one flat block. Default false: the icon is not drawn, as before.</summary>
    public bool ShowIcon { get; init; }

    /// <summary>A category colour, 0 to 9 (<c>--cat-N</c>, as <see cref="Avatar"/> takes it), for the icon tile of <see cref="ShowIcon"/> and the <see cref="Spark"/>; null (the default): the colours as before.</summary>
    public int? Cat { get; init; }

    /// <summary>The values of a mini graph under the second line, the full width of the box (the <see cref="Ui.Spark"/> part); null or empty: none is written.</summary>
    public IReadOnlyList<double>? Spark { get; init; }

    /// <summary>What the graph shows, for a screen reader ("Speed of the last hour: 1 to 9 MB/s"); null: the graph is decoration.</summary>
    public string? SparkLabel { get; init; }

    /// <summary>The form of the graph (decision 953): <c>App</c> (default) reads <see cref="Look.Forms"/>.</summary>
    public PartForm SparkForm { get; init; } = PartForm.App;

    /// <summary>The top of the graph's scale (<see cref="Ui.Spark.Max"/>): 100 for a share, so 67 % is two thirds high. null (the default): the highest value.</summary>
    public double? SparkMax { get; init; }

    /// <summary>The times and worded values of the graph (<see cref="Ui.Spark.Moments"/>, decision 973), one per value of <see cref="Spark"/>; null: none.</summary>
    public IReadOnlyList<SparkMoment>? SparkMoments { get; init; }

    public void Write(ref Html h)
    {
        var tag = _href is null ? Tag.Div : Tag.A;
        h.Open(tag);
        if (ShowIcon) h.Class("has-icon"u8);
        if (Selected) h.Class("selected"u8);
        if (Cat is { } kind)
        {
            if (kind is < 0 or > 9) throw new ArgumentOutOfRangeException(nameof(Cat), "A category colour is 0 to 9.");
            h.Use("c/NumberCat.css"); h.Class(PartWords.Category(kind));
        }
        if (_href is not null) { h.Set(Attr.Href, _href); if (Selected) h.Set(Attr.AriaCurrent, "true"); }
        if (ShowIcon)
        {
            h.Open(Tag.Div); h.Class("number-top"u8);
            new Lead(_icon).Write(ref h);
            if (Badge is { } top) { h.Open(Tag.Span); h.Class("number-tag"u8); top.Write(ref h); h.Close(Tag.Span); }
            h.Close(Tag.Div);
        }
        else if (Badge is { } badge) { h.Open(Tag.Span); h.Class("number-tag"u8); badge.Write(ref h); h.Close(Tag.Span); }
        h.Open(Tag.B);
        if (_text is not null) h.Text(_text); else h.Number(_value);
        if (Change is { } c)
        {
            if (c.Tone is not ("" or "ok" or "warn" or "danger")) throw new ArgumentException("A change has no tone '" + c.Tone + "' (empty, ok, warn or danger).", nameof(Change));
            h.Open(Tag.Span); h.Class("number-change"u8); h.Class(c.Direction switch { ChangeDirection.Up => "up"u8, ChangeDirection.Down => "down"u8, _ => "flat"u8 }); if (c.Tone.Length > 0) h.Class(c.Tone);
            Icon.WriteSmall(ref h, c.Direction switch { ChangeDirection.Up => "up", ChangeDirection.Down => "down", _ => "minus" });
            h.Open(Tag.Span); h.Class("sr-only"u8); h.T(c.Direction switch { ChangeDirection.Up => "number.up", ChangeDirection.Down => "number.down", _ => "number.flat" }); h.Close(Tag.Span);
            h.Text(c.Text);
            h.Close(Tag.Span);
        }
        h.Close(Tag.B);
        h.Open(Tag.Span); if (ShowIcon) h.Class("number-name"u8); if (LabelText is not null) h.Text(LabelText); else h.T(_labelKey); h.Close(Tag.Span);
        if (Sub is not null) { h.Open(Tag.Span); h.Class("number-sub"u8); h.Text(Sub); h.Close(Tag.Span); }
        if (Spark is { Count: > 0 } values) { h.Open(Tag.Div); h.Class("number-spark"u8); new Base.Ui.Spark(values) { Label = SparkLabel, Form = SparkForm, Max = SparkMax, Cat = Cat, Moments = SparkMoments, Hushed = _href is not null }.Write(ref h); h.Close(Tag.Div); }
        h.Close(tag);
    }
}

/// <summary>
/// Up to four number boxes in a row (<c>numberStrip()</c> of 0.x): a row on a wide screen, a grid of two columns on a phone, so none is hidden. The row has a name for a screen reader.
/// With <see cref="Many"/> it holds five or more: tiles of equal height in an auto-fit grid (one row on a wide screen when they fit, two columns on a phone).
/// </summary>
public sealed class NumberStrip(string labelKey, params NumberBox[] boxes) : IComponent
{
    /// <summary>Tiles in an auto-fit grid of equal height, for any number of boxes from one (a state overview); false (the default): one to four boxes in the old layouts.</summary>
    public bool Many { get; init; }

    /// <summary>With <see cref="Many"/>: each box is the white raised card material, at least 14 rem wide (one column below 560 px); a chosen box takes the look of the active tab key. Default false: the tiles are as before; without Many it is ignored.</summary>
    public bool Raised { get; init; }

    public void Write(ref Html h)
    {
        if (boxes.Length == 0 || (boxes.Length > 4 && !Many)) throw new ArgumentException("A strip holds one to four boxes (more with Many).", nameof(boxes));
        h.Open(Tag.Div); h.Class("trio"u8); if (Many) { h.Class("many"u8); if (Raised) h.Class("raised"u8); } else if (boxes.Length != 3) h.Class(boxes.Length switch { 1 => "n1"u8, 2 => "n2"u8, _ => "n4"u8 }); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, labelKey);
        foreach (var box in boxes) box.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>
/// An inline row of panels with weights: <c>new PanelRow((2, wide), (1, narrow))</c> puts a 2fr panel beside a 1fr one on a wide screen, equal in height, and stacks them on a phone. A weight is 1 to 6. A panel is any component, usually a <see cref="Card"/>;
/// it is stretched to the height of the row. Works without script. (The page layout <c>columns</c> is a grid of equal columns for a whole page and has no weights, so it is not reused.)
/// </summary>
public sealed class PanelRow(params (int Weight, IComponent Panel)[] panels) : IComponent
{
    public void Write(ref Html h)
    {
        if (panels.Length == 0) throw new ArgumentException("A row holds at least one panel.", nameof(panels));
        h.Open(Tag.Div); h.Class("panel-row"u8);
        foreach (var (weight, panel) in panels)
        {
            if (weight is < 1 or > 6) throw new ArgumentOutOfRangeException(nameof(panels), "A weight is 1 to 6.");
            h.Open(Tag.Div); h.Class("panel-row-item"u8); h.Class(weight switch { 1 => "w1"u8, 2 => "w2"u8, 3 => "w3"u8, 4 => "w4"u8, 5 => "w5"u8, _ => "w6"u8 });
            panel.Write(ref h);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }
}
