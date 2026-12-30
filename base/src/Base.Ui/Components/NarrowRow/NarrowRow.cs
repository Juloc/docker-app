namespace Base.Ui;

/// <summary>
/// The fields above a table that narrow its rows on the page itself by an app's script (a search, a select, a switch, a line that says nothing was found): one row that wraps. Written hidden, the script shows it
/// (without script every row is there). <see cref="Data"/> marks it for the script.
/// </summary>
public sealed class NarrowRow(params IComponent[] fields) : IComponent
{
    public (string Name, string Value)[]? Data { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/NarrowRow.css");
        h.Open(Tag.Div); h.Class("narrow-row"u8); h.Flag(Attr.Hidden); PartWords.Data(ref h, Data);
        foreach (var f in fields) f.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>The foot of a card of choices: the facts that come of the choice at the left, its button at the right. A small link button among the facts stands flush with them.</summary>
public sealed class FootFacts(IComponent facts, IComponent? action = null) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/NarrowRow.css");
        h.Use("c/FactsKey.css");
        h.Open(Tag.Div); h.Class("foot-facts"u8);
        h.Open(Tag.Div); h.Class("facts-side"u8); facts.Write(ref h); h.Close(Tag.Div);
        action?.Write(ref h);
        h.Close(Tag.Div);
    }
}
