namespace Base.Ui;

/// <summary>One part of a <see cref="ShareBar"/>: its name, its number (only draws the bar), the number in words (what the legend says) and its category colour (0 to 9).</summary>
public readonly record struct Share(string Name, double Value, string Words, int Cat = 0);

/// <summary>
/// A total and its parts: the total large, one bar cut into the parts in their category colours, a legend with every part and its value, and optionally up to three figures under it (<see cref="Foot"/>).
/// The bar is decoration (the legend says the same), its widths are whole percent classes (no style, SEC-02); a part of zero or less is listed and not drawn.
/// </summary>
public sealed class ShareBar(string labelKey, params Share[] shares) : IComponent
{
    private static readonly string[] Width = PartWords.Steps("meter-w");

    /// <summary>The total in words, large above the bar; null for none.</summary>
    public string? Total { get; init; }

    /// <summary>What the total is, a text key ("a month"), beside it.</summary>
    public string? TotalKey { get; init; }

    /// <summary>Figures under the legend (the year, what is left), at most three.</summary>
    public IReadOnlyList<ItemFigure> Foot { get; init; } = [];

    public void Write(ref Html h)
    {
        h.Use("c/Meter.css"); h.Use("c/ShareBar.css"); if (Foot.Count > 0) h.Use("c/ItemFigures.css");
        h.Open(Tag.Div); h.Class("share"u8);
        if (Total is not null)
        {
            h.Open(Tag.Div); h.Class("share-total"u8);
            h.Open(Tag.B); h.Text(Total); h.Close(Tag.B);
            if (TotalKey is not null) { h.Open(Tag.Span); h.T(TotalKey); h.Close(Tag.Span); }
            h.Close(Tag.Div);
        }
        var sum = 0.0;
        foreach (var s in shares) sum += Part(s.Value);
        h.Open(Tag.Div); h.Class("share-bar"u8); h.Set(Attr.AriaHidden, "true");
        if (sum > 0)
            foreach (var s in shares)
            {
                if (Part(s.Value) <= 0) continue;
                h.Open(Tag.I); h.Class(Width[Math.Clamp((int)Math.Round(Part(s.Value) * 100 / sum, MidpointRounding.AwayFromZero), 1, 100)]); h.Class(PartWords.Category(s.Cat)); h.Close(Tag.I);
            }
        h.Close(Tag.Div);
        h.Open(Tag.Ul); h.Class("share-legend"u8); h.AttrT(Attr.AriaLabel, labelKey);
        foreach (var s in shares)
        {
            h.Open(Tag.Li); h.Class(PartWords.Category(s.Cat));
            h.Open(Tag.I); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.I);
            h.Open(Tag.Span); h.Text(s.Name); h.Close(Tag.Span);
            h.Open(Tag.B); h.Text(s.Words); h.Close(Tag.B);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ul);
        ItemFigure.Write(ref h, Foot);
        h.Close(Tag.Div);
    }

    private static double Part(double v) => double.IsFinite(v) && v > 0 ? v : 0;
}
