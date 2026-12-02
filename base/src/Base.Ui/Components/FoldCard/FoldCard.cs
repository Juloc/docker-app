namespace Base.Ui;

/// <summary>
/// A card whose head opens its body (<c>foldCard()</c> of 0.x), made of the browser's own <c>&lt;details&gt;</c>: it opens and closes without script, by mouse, touch and keyboard (Enter, Space), and a screen reader hears
/// it as expanded or collapsed. The chevron stands before the name: right while closed, down while open. <see cref="Lead"/> is a mark before the text (a ring, an icon); <see cref="Actions"/> stand at the right of the head and work
/// without opening the card (a button or a link inside the head does not toggle it). Whether it starts open is the page's choice (<see cref="Open"/>), so it can keep it in its address.
/// </summary>
public sealed class FoldCard(string titleKey, params IComponent[] body) : IComponent
{
    public string? TitleText { get; init; }
    public string? SubKey { get; init; }
    public string? SubText { get; init; }
    public IComponent? Lead { get; init; }
    public IComponent[] Actions { get; init; } = [];
    public bool Open { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/FoldCard.css");
        h.Open(Tag.Details); h.Class("panel"u8); h.Class("fold-card"u8); if (Open) h.Flag(Attr.Open);
        h.Open(Tag.Summary); h.Class("fold-toggle"u8);
        Icon.Write(ref h, Ic.Down, "fold-chevron");
        Lead?.Write(ref h);
        h.Open(Tag.Span); h.Class("fold-text"u8);
        h.Open(Tag.Strong); if (TitleText is not null) h.Text(TitleText); else h.T(titleKey); h.Close(Tag.Strong);
        if (PartWords.Has(SubKey, SubText)) { h.Open(Tag.Span); PartWords.Put(ref h, SubKey, SubText); h.Close(Tag.Span); }
        h.Close(Tag.Span);
        if (Actions.Length > 0)
        {
            h.Open(Tag.Div); h.Class("fold-extra"u8);
            foreach (var a in Actions) a.Write(ref h);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Summary);
        h.Open(Tag.Div); h.Class("fold-body"u8);
        foreach (var c in body) c.Write(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Details);
    }
}
