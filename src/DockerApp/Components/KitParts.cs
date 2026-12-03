using Base.Ui;

namespace DockerApp;

// Parts of the Kit that the base has no public component for yet (docs/MISSING-PARTS.md). Each writes the markup of the catalogue (demo.html), with kit classes only; when the base
// publishes its own, the app switches to it and these go (CODE-07).

/// <summary>The round mark at the start of a row (<c>dot</c>), with an icon and an optional variant (<c>f</c>, <c>c</c>).</summary>
public sealed class RowLead(string icon, string? variant = null) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Span); h.Class("dot"u8); if (variant is not null) h.Class(variant); Icon.Write(ref h, icon); h.Close(Tag.Span);
    }
}

/// <summary>One row of a list in a card: a lead, a title, a second line and what stands at the right (a tag). With an <paramref name="href"/> the row is a link.</summary>
public sealed class AppRow(IComponent lead, IComponent title, IComponent? sub, string? href, params IComponent[] end) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Li);
        var tag = href is null ? Tag.Div : Tag.A;
        h.Open(tag); h.Class("row"u8); h.Class("wrap"u8); if (href is not null) h.Set(Attr.Href, href);
        lead.Write(ref h);
        h.Open(Tag.Div); h.Class("g"u8);
        h.Open(Tag.Span); h.Class("rn"u8); title.Write(ref h); h.Close(Tag.Span);
        if (sub is not null) { h.Open(Tag.Span); h.Class("rm"u8); sub.Write(ref h); h.Close(Tag.Span); }
        h.Close(Tag.Div);
        foreach (var e in end) e.Write(ref h);
        h.Close(tag);
        h.Close(Tag.Li);
    }
}

/// <summary>The "make a new one" row at the end of a list (<c>addrow</c>), a link with a plus.</summary>
public sealed class AddRow(string href, string textKey) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Li);
        h.Open(Tag.A); h.Class("addrow"u8); h.Set(Attr.Href, href);
        h.Open(Tag.Span); h.Class("dot"u8); Icon.Write(ref h, Ic.Plus); h.Close(Tag.Span);
        h.T(textKey);
        h.Close(Tag.A);
        h.Close(Tag.Li);
    }
}

/// <summary>A list (<c>ul.list</c>) of rows, for inside a flush card.</summary>
public sealed class RowList(IReadOnlyList<IComponent> rows) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Ul); h.Class("list"u8);
        foreach (var r in rows) r.Write(ref h);
        h.Close(Tag.Ul);
    }
}

/// <summary>The card with the number trio at the top of a page (<c>card hero2</c>): a line, then the numbers.</summary>
public sealed class HeroCard(string lineKey, IComponent numbers) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("card"u8); h.Class("hero2"u8);
        h.Open(Tag.Div); h.Class("hs"u8); h.T(lineKey); h.Close(Tag.Div);
        numbers.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>The box of values (<c>block vals</c>): a name at the left of each line and its value at the right. A value may hold components (a tag, a copy button).</summary>
public sealed class ValuesBox(params (string KeyKey, IComponent Value)[] lines) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("block"u8); h.Class("vals"u8);
        foreach (var (key, value) in lines)
        {
            h.Open(Tag.Div); h.Class("kv"u8);
            h.Open(Tag.Span); h.Class("k"u8); h.T(key); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("v"u8); value.Write(ref h); h.Close(Tag.Span);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }
}

/// <summary>The quiet line with a small icon (<c>p.quiet</c>), under a box or a card.</summary>
public sealed class QuietLine(string icon, params IComponent[] content) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.P); h.Class("quiet"u8); Icon.Write(ref h, icon);
        foreach (var c in content) c.Write(ref h);
        h.Close(Tag.P);
    }
}

/// <summary>The calm result at the top of a sheet (<c>resbox</c>): a round tick, a line and a second line.</summary>
public sealed class ResultBox(string icon, IComponent title, IComponent? text) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("resbox"u8);
        h.Open(Tag.Span); h.Class("ring"u8); Icon.Write(ref h, icon); h.Close(Tag.Span);
        h.Open(Tag.Div);
        h.Open(Tag.Div); h.Class("rn"u8); title.Write(ref h); h.Close(Tag.Div);
        if (text is not null) { h.Open(Tag.Div); h.Class("rm"u8); text.Write(ref h); h.Close(Tag.Div); }
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }
}
