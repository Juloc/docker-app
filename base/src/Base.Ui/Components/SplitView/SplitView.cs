namespace Base.Ui;

/// <summary>One side of a <see cref="SplitView"/>: its heading (a text key, or a text of the data such as the title of an entry), a bar that stays above and the body that scrolls.</summary>
public sealed class SplitPane(IComponent body)
{
    public string? TitleKey { get; init; }
    public string? Title { get; init; }
    public IComponent? Bar { get; init; }

    internal IComponent Body => body;
}

/// <summary>
/// A list at the left and the opened entry at the right (<c>new SplitView(new SplitPane(new SplitList(...)) { TitleKey = "mail.inbox" }, new SplitPane(mail) { Title = subject })</c>, decision 929). On a wide screen (1280 px of window) both fill
/// the window's height and scroll by themselves; below that only the entry is shown and the page is an ordinary page, and the list is not displayed (no keyboard, no screen reader reaches it). <paramref name="list"/> null writes the entry alone.
/// The page keeps <see cref="PageBody.Title"/> (the entry's title, for the tab, the phone's bar and the screen reader's <c>h1</c>) and <see cref="PageBody.Back"/>; the entry's visible heading here is a copy of it and is <c>aria-hidden</c>. Where the list stands beside, the way back (which leads to it) is not drawn.
/// </summary>
public sealed class SplitView(SplitPane? list, SplitPane entry) : IComponent, IMarksFrame
{
    PageMarks IMarksFrame.Marks => list is not null && (entry.TitleKey is not null || entry.Title is not null) ? PageMarks.SplitTitle : PageMarks.None;

    public void Write(ref Html h)
    {
        h.Use("c/SplitView.css");
        h.Open(Tag.Div); h.Class("split-view"u8); if (list is not null) h.Class("two"u8);
        if (list is not null)
        {
            h.Open(Tag.Section); h.Class("split-pane"u8); h.Class("split-side"u8);
            if (list.TitleKey is not null) h.AttrT(Attr.AriaLabel, list.TitleKey); else if (list.Title is not null) h.Set(Attr.AriaLabel, list.Title);
            Pane(ref h, list, Tag.H2);
            h.Close(Tag.Section);
        }
        h.Open(Tag.Div); h.Class("split-pane"u8); h.Class("split-entry"u8);
        Pane(ref h, entry, Tag.Div);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    private static void Pane(ref Html h, SplitPane pane, Tag heading)
    {
        if (pane.TitleKey is not null || pane.Title is not null)
        {
            h.Open(heading); h.Class("split-title"u8); if (heading == Tag.Div) h.Set(Attr.AriaHidden, "true");
            if (pane.TitleKey is { } key) h.T(key); else h.Text(pane.Title!);
            h.Close(heading);
        }
        if (pane.Bar is not null) { h.Open(Tag.Div); h.Class("split-bar"u8); pane.Bar.Write(ref h); h.Close(Tag.Div); }
        h.Open(Tag.Div); h.Class("split-scroll"u8);
        pane.Body.Write(ref h);
        h.Close(Tag.Div);
    }
}
