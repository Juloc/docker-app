namespace Base.Ui;

/// <summary>
/// One card of a <see cref="RuleCards"/>: a symbol or letter, a name and a line, a small chart of the week, the choice and keys under them, and a note that wants an answer (new names met).
/// </summary>
public sealed record RuleCard(IComponent Lead, string Title, string Sub)
{
    public IComponent? Chart { get; init; }
    public IReadOnlyList<IComponent> Controls { get; init; } = [];
    public IReadOnlyList<IComponent> Note { get; init; } = [];
}

/// <summary>Cards of rules (decision 990), two and more columns wide, one on a phone.</summary>
public sealed class RuleCards(IReadOnlyList<RuleCard> cards) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/RuleCards.css");
        h.Open(Tag.Div); h.Class("rule-cards"u8);
        foreach (var c in cards)
        {
            h.Open(Tag.Div); h.Class("rule-card"u8);
            c.Lead.Write(ref h);
            h.Open(Tag.Div); h.Class("rule-name"u8); h.Open(Tag.B); h.Text(c.Title); h.Close(Tag.B); h.Open(Tag.Span); h.Text(c.Sub); h.Close(Tag.Span); h.Close(Tag.Div);
            h.Open(Tag.Div); h.Class("rule-week"u8); c.Chart?.Write(ref h); h.Close(Tag.Div);
            h.Open(Tag.Div); h.Class("rule-keys"u8); foreach (var x in c.Controls) x.Write(ref h); h.Close(Tag.Div);
            if (c.Note.Count > 0) { h.Open(Tag.Div); h.Class("rule-note"u8); foreach (var x in c.Note) x.Write(ref h); h.Close(Tag.Div); }
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }
}
