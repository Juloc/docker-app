namespace Base.Ui;

/// <summary>How pressing a <see cref="Need"/> is in the two columns of a <see cref="NeedsList"/>: <see cref="Now"/> and <see cref="Soon"/> are the columns, <see cref="Note"/> and <see cref="None"/> are a quiet line without keys. A list without columns ignores it.</summary>
public enum NeedStep
{
    None,
    Now,
    Soon,
    Note,
}

/// <summary>
/// One thing that needs the person ("Braucht dich"): a sign, a title, a second line and up to two keys. The keys are the app's own parts: a <see cref="Button"/> in a <see cref="Form"/>, a <see cref="LinkButton"/> (also one that opens a dialog) or a
/// <see cref="JobKey"/>, each with an icon; all work without script. Title and line are data and written encoded.
/// </summary>
/// <param name="Id">The same between two loads of the page: 1 to 40 characters of a-z, 0-9, dot, dash, underscore. How an answer finds the row, so the others glide when it is gone.</param>
/// <param name="Icon">The sign (<see cref="Ic"/>).</param>
/// <param name="Title">The thing itself; it may wrap.</param>
/// <param name="Line">The second line (where and why); null: none.</param>
public sealed record Need(string Id, string Icon, string Title, string? Line = null)
{
    public NeedStep Step { get; init; }

    /// <summary>Where the row leads (a page or a dialog of this app): the title is the link, pressed anywhere in the row beside its keys. null: the row leads nowhere.</summary>
    public string? Href { get; init; }

    /// <summary>What stands in place of the sign (the picture of a merchant, the tile of a category); 38 px high. null: the sign (<see cref="Icon"/>). A row that is <see cref="Done"/> shows the sign.</summary>
    public IComponent? Lead { get; init; }

    /// <summary>The key that helps (the left one).</summary>
    public IComponent? First { get; init; }

    /// <summary>The other one ("later").</summary>
    public IComponent? Second { get; init; }

    /// <summary>Answered, but still shown for a moment (its <see cref="JobKey"/> says "done"): the sign turns green and it no longer counts. The next answer of the page leaves it out, and it fades.</summary>
    public bool Done { get; init; }
}

/// <summary>A row of a <see cref="NeedsList"/>: a <see cref="ListRow"/> with the sign as its lead and the two keys at its end.</summary>
internal sealed class NeedRow(string listId, Need need, bool keys) : IComponent
{
    public void Write(ref Html h) =>
        new ListRow(need is { Lead: { } lead, Done: false } ? lead : new Sign(need), need.Href is { } to ? new Link(to, need.Title) : new Text(need.Title), need.Line is null ? null : new Text(need.Line), keys && (need.First ?? need.Second) is not null ? [new Keys(need)] : [])
        {
            Id = listId + "-" + need.Id,
        }.Write(ref h);

    private sealed class Link(string to, string title) : IComponent
    {
        public void Write(ref Html h) { h.Open(Tag.A); h.Class("nl-to"u8); h.Set(Attr.Href, to); h.Text(title); h.Close(Tag.A); }
    }

    private sealed class Sign(Need need) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.Span); h.Class("nl-sign"u8); if (need.Done) h.Class("nl-done"u8); h.Set(Attr.AriaHidden, "true");
            Icon.Write(ref h, need.Icon);
            h.Close(Tag.Span);
        }
    }

    private sealed class Keys(Need need) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.Div); h.Class("nl-keys"u8);
            if (need.First is { } first) first.Write(ref h); else { h.Open(Tag.Span); h.Close(Tag.Span); }      // the second key stays in its own column
            need.Second?.Write(ref h);
            h.Close(Tag.Div);
        }
    }
}
