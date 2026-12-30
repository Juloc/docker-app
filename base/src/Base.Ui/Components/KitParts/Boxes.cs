namespace Base.Ui;

/// <summary>A line of a box of values: its label at the left, its value at the right (<c>kv</c>).</summary>
public sealed class ValueLine(IComponent key, IComponent value) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("kv"u8);
        h.Open(Tag.Span); h.Class("k"u8); key.Write(ref h); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("v"u8); value.Write(ref h); h.Close(Tag.Span);
        h.Close(Tag.Div);
    }
}

/// <summary>The box of values to check (<c>block vals</c>): lines of a name and a value, with an optional small title.</summary>
public sealed class ValuesBox(params ValueLine[] lines) : IComponent
{
    public IComponent? Title { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("block"u8); h.Class("vals"u8);
        if (Title is not null) { h.Open(Tag.Div); h.Class("bt"u8); Title.Write(ref h); h.Close(Tag.Div); }
        foreach (var line in lines) line.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>
/// A list of facts: the name at the left, the value at the right (<c>dl.facts</c>, the markup the base writes for the facts of a person on <c>/people/&lt;id&gt;</c>). The names are text keys, the values are parts, so a value may be a badge or a date. The arguments are
/// the ones the stopgaps of the apps had (JulOS's <c>Facts</c>), so an app swaps to this part one to one (decision 400, CODE-07).
/// </summary>
public sealed class Facts(params (string KeyText, IComponent Value)[] facts) : IComponent
{
    /// <summary>The facts stand in two columns at every width, read row by row: on a phone the name over its value, on a wide screen beside it. For short values ("2026", "Japan"); the default is one column.</summary>
    public bool TwoColumns { get; init; }

    /// <summary>
    /// The facts of one thing as ONE calm block that fills its width: every fact a cell, its small name over its value, as many beside each other as fit (two on a phone, five or six on a computer), so no name is ever broken and no value stands alone at an edge.
    /// It wins over <see cref="TwoColumns"/>.
    /// </summary>
    public bool Cells { get; init; }

    public void Write(ref Html h)
    {
        if (Cells) h.Use("c/FactCells.css");
        h.Open(Tag.Dl); h.Class("facts"u8); if (Cells) h.Class("cells"u8); else if (TwoColumns) h.Class("pairs"u8);
        foreach (var (k, v) in facts)
        {
            if (TwoColumns || Cells) h.Open(Tag.Div);
            h.Open(Tag.Dt); h.T(k); h.Close(Tag.Dt);
            h.Open(Tag.Dd); v.Write(ref h); h.Close(Tag.Dd);
            if (TwoColumns || Cells) h.Close(Tag.Div);
        }
        h.Close(Tag.Dl);
    }
}

/// <summary>The result box (<c>resbox</c>): a round mark (done, or neutral when it did not work), a heading and a line.</summary>
public sealed class ResultBox(string icon, bool ok, IComponent title, IComponent text) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("resbox"u8);
        h.Open(Tag.Span); h.Class("ring"u8); if (!ok) h.Class("no"u8); Icon.Write(ref h, icon); h.Close(Tag.Span);
        h.Open(Tag.Div);
        h.Open(Tag.Div); h.Class("rn"u8); title.Write(ref h); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("rm"u8); text.Write(ref h); h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }
}

/// <summary>The small title of a block in a card (<c>ct</c>).</summary>
public sealed class BlockTitle(IComponent words) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.H2); h.Class("ct"u8); words.Write(ref h); h.Close(Tag.H2);
    }
}

/// <summary>A quiet line with a small icon (<c>quiet</c>).</summary>
public sealed class QuietLine(string icon, IComponent words) : IComponent
{
    /// <summary>Opt-in: on a plate set into the page, where a card would stand (nothing to show there).</summary>
    public bool Plate { get; init; }

    public void Write(ref Html h)
    {
        if (Plate) { h.Use("c/TabsFit.css"); h.Open(Tag.Div); h.Class("quiet-plate"u8); }
        h.Open(Tag.P); h.Class("quiet"u8); Icon.WriteSmall(ref h, icon); words.Write(ref h); h.Close(Tag.P);
        if (Plate) h.Close(Tag.Div);
    }
}

/// <summary>One number of <see cref="NumberTrio"/> with its label under it; with <paramref name="Href"/> the box is a link.</summary>
public readonly record struct TrioItem(IComponent Number, IComponent Label, string? Href = null)
{
    /// <summary>The colour of the number itself: <c>ok</c>, <c>warn</c>, <c>danger</c>, or empty/null (the default). A tone needs <see cref="ToneWords"/>: the colour is never the only signal.</summary>
    public string? Tone { get; init; }

    /// <summary>What the colour says, in the app's words ("better than before"), read after the number by a screen reader only; written only with a <see cref="Tone"/>.</summary>
    public IComponent? ToneWords { get; init; }
}

/// <summary>The strip of numbers (<c>trio</c>): a number and its label, side by side (one, two, three or four).</summary>
public sealed class NumberTrio(params TrioItem[] items) : IComponent
{
    public void Write(ref Html h)
    {
        if (items.Length is < 1 or > 4) throw new ArgumentException("A number trio holds one to four numbers.", nameof(items));
        h.Open(Tag.Div); h.Class("trio"u8); if (items.Length != 3) h.Class("n" + items.Length);
        foreach (var item in items)
        {
            h.Open(item.Href is null ? Tag.Div : Tag.A); if (item.Href is not null) h.Set(Attr.Href, item.Href);
            h.Open(Tag.B);
            if (!string.IsNullOrEmpty(item.Tone))
            {
                if (item.Tone is not ("ok" or "warn" or "danger")) throw new ArgumentException("A number has no tone '" + item.Tone + "' (empty, ok, warn or danger).", nameof(items));
                if (item.ToneWords is null) throw new ArgumentException("A tone needs words for a screen reader (ToneWords).", nameof(items));
                h.Use("c/TrioTone.css"); h.Class(item.Tone switch { "ok" => "tone-ok"u8, "warn" => "tone-warn"u8, _ => "tone-danger"u8 });
                item.Number.Write(ref h);
                h.Open(Tag.Span); h.Class("sr-only"u8); h.Text(" "); item.ToneWords.Write(ref h); h.Close(Tag.Span);
            }
            else item.Number.Write(ref h);
            h.Close(Tag.B);
            h.Open(Tag.Span); item.Label.Write(ref h); h.Close(Tag.Span);
            h.Close(item.Href is null ? Tag.Div : Tag.A);
        }
        h.Close(Tag.Div);
    }
}

/// <summary>The big card of the numbers (<c>card hero2</c>): a line of words (and a tag) over the strip of numbers, and under it, when there is one, a meter.</summary>
public sealed class HeroCard(IComponent head, IComponent strip) : IComponent
{
    /// <summary>A tag in front of the line of words (a <see cref="Badge"/>).</summary>
    public IComponent? Mark { get; init; }

    /// <summary>The bar under the numbers (a <see cref="Meter"/>).</summary>
    public IComponent? Foot { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.Section); h.Class("card"u8); h.Class("hero2"u8);
        h.Open(Tag.Div); h.Class("hs"u8);
        Mark?.Write(ref h);
        h.Open(Tag.Span); h.Class("rm"u8); head.Write(ref h); h.Close(Tag.Span);
        h.Close(Tag.Div);
        strip.Write(ref h);
        Foot?.Write(ref h);
        h.Close(Tag.Section);
    }
}
