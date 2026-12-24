namespace Base.Ui;

/// <summary>
/// A share of a total as a bar with a label (<c>meter()</c> of 0.x): "Storage 3 of 10 GB". The numbers may be fractions (<c>new Meter(3.2, 10)</c>: the bar only draws them, in words they are written with at most two decimals, the same in every language); the width stays a whole class
/// (<c>meter-w-30</c>, whole percent, never less than <see cref="MinPercent"/> for a value above zero, so a tiny share is still seen), because a page may not write a style (SEC-02).
/// <see cref="Cat"/> (0 to 9) or <see cref="Tone"/> (<c>ok</c>, <c>warn</c>, <c>danger</c>) colours the fill; <see cref="Bare"/> is the bar alone (a cell of a table), the label is then its name for a screen reader.
/// <see cref="Text"/> is the value as words at the right (default: the percent). <c>role="meter"</c> with its numbers.
/// </summary>
public sealed class Meter : IComponent
{
    private static readonly string[] Width = PartWords.Steps("meter-w"), MarkAt = PartWords.Steps("meter-m");
    private readonly double _value, _max;
    private readonly bool _whole;

    public Meter(int value, int max) { _value = value; _max = max; _whole = true; }

    /// <summary>A meter over numbers that are not whole (a share of 3.2 in 10): the bar draws them, the words say them.</summary>
    public Meter(double value, double max)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || double.IsNaN(max) || double.IsInfinity(max)) throw new ArgumentOutOfRangeException(nameof(value), "A meter takes numbers.");
        _value = value; _max = max;
        _whole = value == Math.Floor(value) && max == Math.Floor(max) && Math.Abs(value) < int.MaxValue && Math.Abs(max) < int.MaxValue;
    }

    private static string Say(double n) => n.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    public string? LabelKey { get; init; }
    public string? LabelText { get; init; }
    public string? Text { get; init; }

    /// <summary>The value as words, as a text key (<c>{value}</c> and <c>{max}</c> are filled in); wins over <see cref="Text"/>.</summary>
    public string? TextKey { get; init; }
    public int? Cat { get; init; }
    public string Tone { get; init; } = "";
    public bool Bare { get; init; }
    public int MinPercent { get; init; } = 2;

    /// <summary>A thin mark on the bar at this value, in the units of the meter's total (a limit, a threshold: "warn from 80"); a class like the width, so no style (SEC-02). Null for none.</summary>
    public double? Mark { get; init; }

    /// <summary>The form (decision 953): <c>App</c> (default) reads <see cref="Look.Forms"/>. A one raised fill in a set-in track, B twenty segments.</summary>
    public PartForm Form { get; init; } = PartForm.App;

    private const int Segments = 20;

    /// <summary>How many of the twenty segments are filled for a fill of <paramref name="percent"/> (the nearest; a share above zero is never none, one below all is never full).</summary>
    internal static int Filled(int percent) => percent <= 0 ? 0 : percent >= 100 ? Segments : Math.Clamp((int)Math.Round(percent / 5.0, MidpointRounding.AwayFromZero), 1, Segments - 1);

    /// <summary>The bar itself (the <c>span.meter</c>, opened by the caller) of a fill of <paramref name="percent"/>: form A one fill, form B the segments. Used by every bar the base draws (decision 868).</summary>
    internal static void Fill(ref Html h, int percent, bool formB)
    {
        if (!formB) { h.Open(Tag.I); h.Class("mfill"u8); h.Class(Width[percent]); h.Close(Tag.I); return; }
        var filled = Filled(percent);
        for (var i = 0; i < Segments; i++) { h.Open(Tag.I); h.Class("mseg"u8); if (i < filled) h.Class("f"u8); h.Close(Tag.I); }
    }

    /// <summary>Where a mark at <paramref name="mark"/> stands on a bar of <paramref name="max"/>: the whole percent, clamped 0 to 100 (a total of zero or less, or a number that is no number, is 0).</summary>
    public static int MarkPercent(double mark, double max) => double.IsNaN(mark) || double.IsNaN(max) || max <= 0 || mark <= 0 ? 0 : mark >= max ? 100 : (int)Math.Round(mark * 100.0 / max, MidpointRounding.AwayFromZero);

    private void WriteMark(ref Html h, double total)
    {
        if (Mark is not { } at) return;
        h.Open(Tag.I); h.Class("mark"u8); h.Class(MarkAt[MarkPercent(at, total)]); h.Close(Tag.I);
    }

    public void Write(ref Html h)
    {
        h.Use("c/Meter.css");
        if (Tone is not ("" or "ok" or "warn" or "danger")) throw new ArgumentException("A meter has no tone '" + Tone + "' (empty, ok, warn or danger).", nameof(Tone));
        if (_whole) { WriteWhole(ref h, (int)_value, (int)_max); return; }
        var total = _max > 0 ? _max : 1;
        var shown = Math.Clamp(_value, 0, total);
        var share = shown <= 0 ? 0 : shown >= total ? 100 : (int)Math.Round(shown * 100.0 / total, MidpointRounding.AwayFromZero);
        var fill = shown > 0 ? Math.Clamp(Math.Max(MinPercent, share), 0, 100) : 0;
        var now = Say(shown); var top = Say(total);
        Open(ref h);
        h.Set(PartWords.AriaValueMin, "0"); h.Set(PartWords.AriaValueMax, top); h.Set(PartWords.AriaValueNow, now);
        if (TextKey is not null) h.AttrT(PartWords.AriaValueText, TextKey, ("value", now), ("max", top)); else h.Set(PartWords.AriaValueText, Text ?? PartWords.PercentText[share]);
        if (!Bare)
        {
            h.Open(Tag.Div); h.Class("meter-head"u8);
            if (PartWords.Has(LabelKey, LabelText)) { h.Open(Tag.Span); h.Class("meter-label"u8); PartWords.Put(ref h, LabelKey, LabelText); h.Close(Tag.Span); }
            h.Open(Tag.Span); h.Class("meter-text"u8); if (TextKey is not null) h.T(TextKey, ("value", now), ("max", top)); else if (Text is not null) h.Text(Text); else h.Text(PartWords.PercentText[share]); h.Close(Tag.Span);
            h.Close(Tag.Div);
        }
        var formB = PartForms.Of(Form, h.Forms.Meter) == PartForm.B;
        h.Open(Tag.Span); h.Class("meter"u8); if (formB) h.Class("f-b"u8);
        Fill(ref h, fill, formB);
        WriteMark(ref h, total);
        h.Close(Tag.Span);
        h.Close(Tag.Div);
    }

    private void Open(ref Html h)
    {
        if (Tone is not ("" or "ok" or "warn" or "danger")) throw new ArgumentException("A meter has no tone '" + Tone + "' (empty, ok, warn or danger).", nameof(Tone));
        
        h.Open(Tag.Div); h.Class("meter-row"u8); if (Bare) h.Class("bare"u8); if (Tone.Length > 0) h.Class(Tone); if (Cat is { } cat) h.Class(PartWords.Category(cat)); if (PartForms.Of(Form, h.Forms.Meter) == PartForm.B) h.Class("f-b"u8);
        h.Set(Attr.Role, "meter"); PartWords.Attribute(ref h, Attr.AriaLabel, LabelKey, LabelText);
    }

    private void WriteWhole(ref Html h, int value, int max)
    {
        var total = max > 0 ? max : 1;
        var shown = Math.Clamp(value, 0, total);
        var share = PartWords.Percent(shown, total);
        var fill = shown > 0 ? Math.Clamp(Math.Max(MinPercent, share), 0, 100) : 0;
        Open(ref h);
        h.Set(PartWords.AriaValueMin, "0"); h.Set(PartWords.AriaValueMax, PartWords.Number(total));
        h.Set(PartWords.AriaValueNow, PartWords.Number(shown));
        if (TextKey is not null) h.AttrT(PartWords.AriaValueText, TextKey, ("value", shown), ("max", total)); else h.Set(PartWords.AriaValueText, Text ?? PartWords.PercentText[share]);
        if (!Bare)
        {
            h.Open(Tag.Div); h.Class("meter-head"u8);
            if (PartWords.Has(LabelKey, LabelText)) { h.Open(Tag.Span); h.Class("meter-label"u8); PartWords.Put(ref h, LabelKey, LabelText); h.Close(Tag.Span); }
            h.Open(Tag.Span); h.Class("meter-text"u8); if (TextKey is not null) h.T(TextKey, ("value", shown), ("max", total)); else if (Text is not null) h.Text(Text); else h.Text(PartWords.PercentText[share]); h.Close(Tag.Span);
            h.Close(Tag.Div);
        }
        var formB = PartForms.Of(Form, h.Forms.Meter) == PartForm.B;
        h.Open(Tag.Span); h.Class("meter"u8); if (formB) h.Class("f-b"u8);
        Fill(ref h, fill, formB);
        WriteMark(ref h, total);
        h.Close(Tag.Span);
        h.Close(Tag.Div);
    }
}
