namespace Base.Ui;

/// <summary>One month of <see cref="MonthSquares"/>: the month (its first day), how often it was done, and who did it most (null: nobody, or unknown).</summary>
public readonly record struct MonthSquare(DateOnly Month, int Times, string? Who);

/// <summary>
/// Twelve months as squares (decision 439, taken over from the To-Do app's stopgap; the owner's mockup of 9 Dec): one square per month, the oldest first. A month that was done is filled with the accent
/// and holds the first letter of who did it most; a month that was not is a light square. No colour for a person (UI-RULES A1): the letter says who. The months' first letters stand under the squares;
/// a screen reader gets one sentence.
/// </summary>
public sealed class MonthSquares(params MonthSquare[] months) : IComponent
{
    private static readonly string[] Letters = ["months.m1", "months.m2", "months.m3", "months.m4", "months.m5", "months.m6", "months.m7", "months.m8", "months.m9", "months.m10", "months.m11", "months.m12"];

    public void Write(ref Html h)
    {
        var done = 0;
        foreach (var m in months) if (m.Times > 0) done++;
        h.Open(Tag.Div); h.Class("month-squares"u8); h.Set(Attr.Role, "img"); h.AttrT(Attr.AriaLabel, "months.label", ("n", done));
        foreach (var m in months)
        {
            h.Open(Tag.Span); h.Class("ms"u8); if (m.Times > 0) h.Class("on"u8);
            if (m.Who is { Length: > 0 } who) h.Text(char.ToUpperInvariant(who[0]).ToString());
            h.Close(Tag.Span);
        }
        foreach (var m in months) { h.Open(Tag.Span); h.Class("mn"u8); h.Set(Attr.AriaHidden, "true"); h.T(Letters[m.Month.Month - 1]); h.Close(Tag.Span); }
        h.Close(Tag.Div);
    }
}
