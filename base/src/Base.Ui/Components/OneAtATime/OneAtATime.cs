namespace Base.Ui;

/// <summary>
/// One thing of many, large, with the few things one can do with it (decision 1044): its title, its facts, its note, how far one is, big keys in two columns and quiet ones under them. The room of the words has a fixed height, so the next one
/// moves nothing: the keys stay under the finger. It writes no form: put it into the page's own, whose keys post what was pressed. Works without script.
/// </summary>
/// <param name="title">The title (data, written escaped); at most two lines are shown.</param>
/// <param name="facts">One quiet line of facts.</param>
/// <param name="keys">The keys, two in a line; an odd last one has the whole line.</param>
public sealed class OneAtATime(string title, IComponent facts, IReadOnlyList<IComponent> keys) : IComponent
{
    /// <summary>A note under the facts, at most two lines; null: its place stays free.</summary>
    public string? Note { get; init; }

    /// <summary>How far one is, in words ("12 of 85"), over the meter.</summary>
    public IComponent? At { get; init; }

    /// <summary>The same as a <see cref="Meter"/> (<c>Bare</c>).</summary>
    public Meter? Meter { get; init; }

    /// <summary>Quiet keys under the big ones, the first at the left, the last at the right (skip, back).</summary>
    public IReadOnlyList<IComponent> Under { get; init; } = [];

    public void Write(ref Html h)
    {
        h.Use("c/OneAtATime.css"); h.Use("c/BigKeys.css");
        h.Open(Tag.Div); h.Class("one-at"u8);
        h.Open(Tag.Div); h.Class("oa-what"u8);
        h.Open(Tag.H2); h.Class("oa-title"u8); h.Text(title); h.Close(Tag.H2);
        h.Open(Tag.P); h.Class("oa-facts"u8); facts.Write(ref h); h.Close(Tag.P);
        if (!string.IsNullOrEmpty(Note)) { h.Open(Tag.P); h.Class("oa-note"u8); h.Text(Note); h.Close(Tag.P); }
        h.Close(Tag.Div);
        if (At is not null || Meter is not null)
        {
            h.Open(Tag.Div); h.Class("oa-at"u8);
            if (At is not null) { h.Open(Tag.Span); At.Write(ref h); h.Close(Tag.Span); }
            Meter?.Write(ref h);
            h.Close(Tag.Div);
        }
        h.Open(Tag.Div); h.Class("big-keys"u8);
        foreach (var k in keys) k.Write(ref h);
        h.Close(Tag.Div);
        if (Under.Count > 0)
        {
            h.Open(Tag.Div); h.Class("oa-under"u8);
            foreach (var u in Under) u.Write(ref h);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }
}
