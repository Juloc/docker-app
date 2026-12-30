namespace Base.Ui;

/// <summary>One number at the right of a <see cref="RecordCard"/>: what it says, its word and, when it leads somewhere, where.</summary>
public sealed record CardNumber(IComponent Value, string LabelKey, string? Href = null);

/// <summary>One column of an open <see cref="RecordCard"/>: its heading and what stands under it (<see cref="CardLine"/>s, a button, a quiet sentence).</summary>
public sealed record RecordColumn(string TitleKey, IComponent Body);

/// <summary>
/// The card of one record that folds open (a <see cref="FoldCard"/>, so it works without script) with a head of mark, name, tag, one quiet line, numbers and keys, and up to three columns in the body. On a middle width the tag goes
/// under the name, on a phone the numbers stand in one line under it. Which cards are open is the page's business (<see cref="Open"/>, <see cref="Data"/> for a script that remembers it).
/// </summary>
public sealed class RecordCard(string name) : IComponent
{
    public IComponent? Lead { get; init; }
    public IComponent? Tag { get; init; }
    public IComponent? Sub { get; init; }
    public CardNumber[] Numbers { get; init; } = [];
    public IComponent[] Keys { get; init; } = [];
    public RecordColumn[] Columns { get; init; } = [];

    /// <summary>A line under the columns (the way to the record's own page).</summary>
    public IComponent? Foot { get; init; }

    /// <summary>The record is switched off: its name, numbers and mark are quiet.</summary>
    public bool Off { get; init; }
    public bool Open { get; init; }

    /// <summary>Data attributes of the <c>details</c> element (each name must start with <c>data-</c>).</summary>
    public (string Name, string Value)[]? Data { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/RecordCard.css");
        h.Use("c/SwitchRecord.css");
        new FoldCard("", new Markup(Body))
        {
            TitleText = name,
            Lead = Lead,
            Open = Open,
            Data = Data,
            Look = Off ? "record record-off" : "record",
            Values = new Markup((ref Html w) =>
            {
                if (Tag is not null) { w.Open(Base.Ui.Tag.Span); w.Class("rec-tag"u8); Tag.Write(ref w); w.Close(Base.Ui.Tag.Span); }
                if (Sub is not null) { w.Open(Base.Ui.Tag.Span); w.Class("rec-sub"u8); Sub.Write(ref w); w.Close(Base.Ui.Tag.Span); }
            }),
            Actions = [new Markup(Head)],
        }.Write(ref h);
    }

    private void Head(ref Html h)
    {
        h.Open(Base.Ui.Tag.Span); h.Class("rec-nums"u8);
        foreach (var n in Numbers)
        {
            h.Open(n.Href is null ? Base.Ui.Tag.Span : Base.Ui.Tag.A); h.Class("rec-num"u8); if (n.Href is { } to) h.Set(Attr.Href, to);
            h.Open(Base.Ui.Tag.Span); h.Class("rec-v"u8); n.Value.Write(ref h); h.Close(Base.Ui.Tag.Span);
            h.Open(Base.Ui.Tag.Span); h.Class("rec-l"u8); h.T(n.LabelKey); h.Close(Base.Ui.Tag.Span);
            h.Close(n.Href is null ? Base.Ui.Tag.Span : Base.Ui.Tag.A);
        }
        h.Close(Base.Ui.Tag.Span);
        if (Keys.Length == 0) return;
        h.Open(Base.Ui.Tag.Span); h.Class("rec-keys"u8);
        foreach (var k in Keys) k.Write(ref h);
        h.Close(Base.Ui.Tag.Span);
    }

    private void Body(ref Html h)
    {
        h.Open(Base.Ui.Tag.Div); h.Class("rec-cols"u8);
        foreach (var col in Columns)
        {
            h.Open(Base.Ui.Tag.Div); h.Class("rec-col"u8);
            h.Open(Base.Ui.Tag.H3); h.T(col.TitleKey); h.Close(Base.Ui.Tag.H3);
            col.Body.Write(ref h);
            h.Close(Base.Ui.Tag.Div);
        }
        h.Close(Base.Ui.Tag.Div);
        if (Foot is { } foot) { h.Open(Base.Ui.Tag.Div); h.Class("rec-foot"u8); foot.Write(ref h); h.Close(Base.Ui.Tag.Div); }
    }
}

/// <summary>One line of a column of a <see cref="RecordCard"/>: the name over a quiet second line, a tag or a date at the right; a press leads to <see cref="Href"/> when there is one.</summary>
public sealed class CardLine(IComponent name, IComponent? sub = null, IComponent? trail = null) : IComponent
{
    public string? Href { get; init; }

    public void Write(ref Html h)
    {
        var tag = Href is null ? Tag.Div : Tag.A;
        h.Open(tag); h.Class("rec-row"u8); if (Href is { } to) h.Set(Attr.Href, to);
        h.Open(Tag.Span); h.Class("rec-main"u8);
        h.Open(Tag.Strong); name.Write(ref h); h.Close(Tag.Strong);
        if (sub is not null) { h.Open(Tag.Span); h.Class("muted"u8); sub.Write(ref h); h.Close(Tag.Span); }
        h.Close(Tag.Span);
        if (trail is not null) { h.Open(Tag.Span); h.Class("rec-trail"u8); trail.Write(ref h); h.Close(Tag.Span); }
        h.Close(tag);
    }
}
