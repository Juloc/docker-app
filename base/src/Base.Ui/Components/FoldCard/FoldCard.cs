namespace Base.Ui;

/// <summary>
/// A card whose head opens its body (<c>foldCard()</c> of 0.x), made of the browser's own <c>&lt;details&gt;</c>: it opens and closes without script, by mouse, touch and keyboard (Enter, Space), and a screen reader hears
/// it as expanded or collapsed. The chevron stands before the name: right while closed, down while open. <see cref="Lead"/> is a mark before the text (a ring, an icon); <see cref="Actions"/> stand at the right of the head and work
/// without opening the card (a button or a link inside the head does not toggle it). <see cref="Values"/> are figures of the whole card that stay in the head when it is folded. Whether it starts open is the page's choice (<see cref="Open"/>), so it can keep it in its address.
/// </summary>
public sealed class FoldCard(string titleKey, params IComponent[] body) : IComponent
{
    public string? TitleText { get; init; }
    public string? SubKey { get; init; }
    public string? SubText { get; init; }
    public IComponent? Lead { get; init; }
    public IComponent[] Actions { get; init; } = [];

    /// <summary>What the card holds as a whole, at the right of the head (a sum per currency, a count): written inside the head, so it shows folded and open, in quiet figures that wrap on a narrow screen instead of pushing the name out.</summary>
    public IComponent? Values { get; init; }
    public bool Open { get; init; }

    /// <summary>A part over the full width under the name, in the head (decision 1044): a choice for everything the card holds (<see cref="FormSegmented"/>), seen folded and open. A press on its controls never folds the card.</summary>
    public IComponent? Under { get; init; }

    /// <summary>A few fields folded away quietly: no card, one small accent line with a chevron (the look of "more", <c>more-toggle</c>). The title is its words; lead, actions, values and the sub line are a card's and are left out. Open it when a field in it has a value or an error.</summary>
    public bool Quiet { get; init; }

    /// <summary>The id of the card (<c>details</c>), written escaped.</summary>
    public string? Id { get; init; }

    /// <summary>Extra data attributes on the <c>details</c> element for an app's script (<c>("data-x", "v")</c>; each name must start with <c>data-</c>); values are escaped. Null writes nothing.</summary>
    public (string Name, string Value)[]? Data { get; init; }

    /// <summary>The sub line from a plural text: the key (<c>key.one</c> / <c>key.other</c>) and the number. Used when no <see cref="SubKey"/> or <see cref="SubText"/> is set.</summary>
    public (string Key, int N)? SubPlural { get; init; }

    public void Write(ref Html h)
    {
        if (Quiet)
        {
            h.Use("c/FoldQuiet.css");
            h.Open(Tag.Details); if (Id is { } quiet) h.Set(Attr.Id, quiet); h.Class("more-toggle"u8); h.Class("fold-quiet"u8); if (Open) h.Flag(Attr.Open); PartWords.Data(ref h, Data);
            h.Open(Tag.Summary);
            Icon.WriteSmall(ref h, Ic.Down, "fold-chevron");
            if (TitleText is not null) h.Text(TitleText); else h.T(titleKey);
            h.Close(Tag.Summary);
            h.Open(Tag.Div); h.Class("fold-quiet-body"u8);
            foreach (var c in body) c.Write(ref h);
            h.Close(Tag.Div);
            h.Close(Tag.Details);
            return;
        }
        h.Open(Tag.Details); if (Id is { } id) h.Set(Attr.Id, id); h.Class("panel"u8); h.Class("fold-card"u8); if (Open) h.Flag(Attr.Open); PartWords.Data(ref h, Data);
        if (Under is not null) h.Use("c/FoldUnder.css");
        h.Open(Tag.Summary); h.Class("fold-toggle"u8); if (Under is not null) h.Class("has-under"u8); if (Values is not null) h.Class("has-values"u8);
        Icon.WriteSmall(ref h, Ic.Down, "fold-chevron");
        Lead?.Write(ref h);
        h.Open(Tag.Span); h.Class("fold-text"u8);
        h.Open(Tag.Strong); if (TitleText is not null) h.Text(TitleText); else h.T(titleKey); h.Close(Tag.Strong);
        if (PartWords.Has(SubKey, SubText)) { h.Open(Tag.Span); PartWords.Put(ref h, SubKey, SubText); h.Close(Tag.Span); }
        else if (SubPlural is { } sp) { h.Open(Tag.Span); h.Plural(sp.Key, sp.N); h.Close(Tag.Span); }
        h.Close(Tag.Span);
        if (Values is { } values) { h.Open(Tag.Span); h.Class("fold-values"u8); values.Write(ref h); h.Close(Tag.Span); }
        if (Actions.Length > 0)
        {
            h.Open(Tag.Div); h.Class("fold-extra"u8);
            foreach (var a in Actions) a.Write(ref h);
            h.Close(Tag.Div);
        }
        if (Under is { } under) { h.Open(Tag.Div); h.Class("fold-under"u8); under.Write(ref h); h.Close(Tag.Div); }
        h.Close(Tag.Summary);
        h.Open(Tag.Div); h.Class("fold-body"u8);
        foreach (var c in body) c.Write(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Details);
    }
}
