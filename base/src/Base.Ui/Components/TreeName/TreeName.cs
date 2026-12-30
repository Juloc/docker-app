namespace Base.Ui;

/// <summary>
/// The name of a node of a tree of names in a table cell (hosts under their domain, paths under their host): <see cref="Own"/> is what is new at its level and stays whole, <see cref="Rest"/> gives way first. <see cref="Depth"/> (0 to 2)
/// indents it. With <see cref="Below"/> a small key with the number of what stands under it follows, which folds that away (a plain link).
/// </summary>
public sealed class TreeName(IComponent own, IComponent? rest = null) : IComponent
{
    public IComponent Own => own;
    public IComponent? Rest => rest;
    public int Depth { get; init; }
    public string? Title { get; init; }

    /// <summary>The name leads there, in a new tab; null: no link.</summary>
    public string? Href { get; init; }

    public (string Href, string LabelKey, int Count, bool Closed)? Below { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/TreeName.css");
        h.Open(Tag.Span); h.Class("tree-cell"u8); if (Depth > 0) h.Class(Depth == 1 ? "d1"u8 : "d2"u8); if (Title is not null) h.Set(Attr.Title, Title);
        h.Open(Href is null ? Tag.Span : Tag.A); h.Class("tree-name"u8);
        if (Href is { } to) { h.Set(Attr.Href, to); h.NewTab(); }
        h.Open(Tag.Strong); own.Write(ref h); h.Close(Tag.Strong);
        rest?.Write(ref h);
        h.Close(Href is null ? Tag.Span : Tag.A);
        if (Below is { } below)
        {
            var count = below.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
            h.Open(Tag.Span); h.Class("tree-below"u8);
            // an element of its own and no button of the kit: the links of this cell are blocks, which would stand the sign over the number
            h.Open(Tag.A); h.Class("tree-fold"u8); h.Set(Attr.Href, below.Href); h.AttrT(Attr.AriaLabel, below.LabelKey, ("n", count));
            h.Open(Tag.Span); Icon.WriteSmall(ref h, below.Closed ? Ic.Right : Ic.Down); h.Text(count); h.Close(Tag.Span);
            h.Close(Tag.A);
            h.Close(Tag.Span);
        }
        h.Close(Tag.Span);
    }
}

/// <summary>A tag before a name in a list that keeps its word, all of one width from 600 px, so every name begins at the same place.</summary>
public sealed class TagSlot(IComponent content) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/TreeName.css");
        h.Open(Tag.Span); h.Class("tree-below"u8); h.Class("tag-slot"u8);
        content.Write(ref h);
        h.Close(Tag.Span);
    }
}

/// <summary>A number in front of its curve in a cell, in a fixed room so the curves begin at one place.</summary>
public sealed class NumberCurve(string number, IComponent? curve = null) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/TreeName.css");
        h.Open(Tag.Div); h.Class("line"u8);
        h.Open(Tag.Span); h.Class("curve-number"u8); h.Text(number); h.Close(Tag.Span);
        if (curve is not null) { h.Open(Tag.Span); h.Class("grow"u8); curve.Write(ref h); h.Close(Tag.Span); }
        h.Close(Tag.Div);
    }
}
