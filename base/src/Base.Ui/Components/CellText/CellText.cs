namespace Base.Ui;

/// <summary>A text on one line that ends in an ellipsis where the room ends (in a table cell, a row): an address in it does not break (<c>wbr</c> is left out). The whole of it belongs in <see cref="Title"/>.</summary>
public sealed class CutText(IComponent content) : IComponent
{
    public string? Title { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/CellText.css");
        h.Open(Tag.Span); h.Class("cut-text"u8); if (Title is not null) h.Set(Attr.Title, Title);
        content.Write(ref h);
        h.Close(Tag.Span);
    }
}

/// <summary>The fixed room of a small mark (a flag of 20 px), so what stands behind it lines up from row to row, also where there is none.</summary>
public sealed class MarkSlot(IComponent? mark = null) : IComponent
{
    public string? TitleKey { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/CellText.css");
        h.Open(Tag.Span); h.Class("mark-slot"u8); if (TitleKey is { } key) h.AttrT(Attr.Title, key);
        mark?.Write(ref h);
        h.Close(Tag.Span);
    }
}

/// <summary>A line of a cell that begins with a mark (a <see cref="MarkSlot"/>, a quiet <see cref="Icon"/>) and goes on with a text, usually a <see cref="CutText"/>. In the second line of a narrow one-line table the icon is left out.</summary>
public sealed class MarkedText(IComponent content) : IComponent
{
    public string? Title { get; init; }

    /// <summary>Extra data attributes for an app's script (each name must start with <c>data-</c>).</summary>
    public (string Name, string Value)[]? Data { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/CellText.css");
        h.Open(Tag.Span); h.Class("marked-text"u8); PartWords.Data(ref h, Data); if (Title is not null) h.Set(Attr.Title, Title);
        content.Write(ref h);
        h.Close(Tag.Span);
    }
}

/// <summary>Two short facts of a cell under one another (the figures in even widths); in the second line of a narrow table they stand on one line.</summary>
public sealed class TwoLines(IComponent content) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/CellText.css");
        h.Open(Tag.Span); h.Class("two-lines"u8);
        content.Write(ref h);
        h.Close(Tag.Span);
    }
}

/// <summary>A value of a setting's row in the text colour (a long one breaks) with the quiet words that say what it means on a line of their own.</summary>
public sealed class ValueNote(IComponent value, string noteKey) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/CellText.css");
        h.Open(Tag.Span); h.Class("value-own"u8); value.Write(ref h); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("muted"u8); h.Class("value-note"u8); h.T(noteKey); h.Close(Tag.Span);
    }
}

/// <summary>A part that is a link or has a tooltip as one inline box, so a tag inside it keeps its own height.</summary>
public sealed class InlineBox(IComponent content) : IComponent
{
    public string? Href { get; init; }
    public string? TitleKey { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/CellText.css");
        var tag = Href is null ? Tag.Span : Tag.A;
        h.Open(tag); h.Class("inline-box"u8); if (Href is { } to) h.Set(Attr.Href, to); if (TitleKey is { } key) h.AttrT(Attr.Title, key);
        content.Write(ref h);
        h.Close(tag);
    }
}
