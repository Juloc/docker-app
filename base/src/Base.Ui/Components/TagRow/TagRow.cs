namespace Base.Ui;

/// <summary>
/// The figures of a card as small tags in a row that wraps (the actions of a <see cref="Chart"/>, or alone). A tag is icon, number in <c>strong</c>, word; a <c>notice</c> among them takes a whole line. On a phone the tags stand in two
/// columns without their icons; with <see cref="Wraps"/> they keep wrapping. <see cref="Extra"/> marks a tag a phone does without.
/// </summary>
public sealed class TagRow(params IComponent[] tags) : IComponent
{
    public bool Wraps { get; init; }

    public static IComponent Extra(IComponent tag) => new ExtraTag(tag);

    public void Write(ref Html h)
    {
        h.Use("c/TagRow.css");
        h.Use("c/TagRowBadge.css");
        h.Open(Tag.Div); h.Class("tag-row"u8); if (Wraps) h.Class("keeps-wrap"u8);
        foreach (var t in tags) t.Write(ref h);
        h.Close(Tag.Div);
    }

    private sealed class ExtraTag(IComponent tag) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.Span); h.Class("tag-extra"u8);
            tag.Write(ref h);
            h.Close(Tag.Span);
        }
    }
}
