namespace Base.Ui;

/// <summary>One choice of a <see cref="ChartSelect"/>: its words (data of the page, written encoded), where its link leads (the same page with another query) and whether it is the chosen one.</summary>
public readonly record struct ChartChoice(string Label, string Href, bool On)
{
    /// <summary>A text key of the person's language; it wins over <see cref="Label"/>.</summary>
    public string? LabelKey { get; init; }

    /// <summary>The colour 0 to 9 of a series this choice switches: a dot in its colour before the words; -1 for none.</summary>
    public int Colour { get; init; } = -1;
}

/// <summary>
/// The data selector under a chart: a set-in track with a white raised key on the chosen part (the segmented look of the kit), as plain links (decision: works without script, PAGE-01). The page reads its query (<c>?r=30d&amp;s=0111</c>),
/// builds the chart from it and writes the choices with their links; with script (<c>Chart.js</c>) a click fetches the same page and swaps the chart in place (the focus stays on the part). <see cref="Range"/> is one of several
/// periods; <see cref="Series"/> is a link per series that turns it on or off (every link carries the state the click leads to).
/// </summary>
public sealed class ChartSelect(IReadOnlyList<ChartChoice> range, IReadOnlyList<ChartChoice>? series = null) : IComponent
{
    /// <summary>True when this selector has chips that pick series: they are the chart's legend, so the chart writes no key row of its own.</summary>
    internal bool PicksSeries => series is { Count: > 0 };

    /// <summary>The place a swap puts the new chart: the id of the chart this selector belongs to (the selector is inside its figure).</summary>
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("ch-sel"u8);
        Group(ref h, range, "chart.range");
        if (series is { Count: > 0 }) Group(ref h, series, "chart.show");
        h.Close(Tag.Div);
    }

    private static void Group(ref Html h, IReadOnlyList<ChartChoice> choices, string labelKey)
    {
        h.Open(Tag.Nav); h.Class("ch-seg-set"u8); h.AttrT(Attr.AriaLabel, labelKey);
        foreach (var c in choices)
        {
            h.Open(Tag.A); h.Class("ch-opt-k"u8); if (c.On) h.Class("on"u8); h.Set(Attr.Href, c.Href); if (c.On) h.Set(Attr.AriaCurrent, "true");
            if (c.Colour is >= 0 and <= 9) { h.Open(Tag.I); h.Class("ch-swatch"u8); h.Class("ch-s" + c.Colour); h.Close(Tag.I); }
            PartWords.Put(ref h, c.LabelKey, c.Label);
            h.Close(Tag.A);
        }
        h.Close(Tag.Nav);
    }
}
