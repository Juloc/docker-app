namespace Base.Ui;

/// <summary>Where the pane that holds the list stands, and so which way the person drags the line between (<see cref="SplitView.Divider"/>).</summary>
public enum SplitDivider
{
    /// <summary>List at the left, entry at the right: the line is dragged sideways. The list keeps 320 px, the entry 480 px.</summary>
    Side,
    /// <summary>List above, entry below (from 1280 px wide and 700 px high): the line is dragged up and down. Each keeps 200 px.</summary>
    Below,
}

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
    /// <summary>
    /// A line between the two panes that the person drags (a focusable <c>role="separator"</c>: drag, arrow keys 16 px, with Shift 64 px, Home and End to the limits, double click or Enter for the default). The size is remembered in this browser,
    /// one per arrangement, and is there before the first paint; limits hold when the window shrinks and the remembered size stays. Null (the default): the fixed columns as before. Without script the default sizes stand and no line is shown.
    /// </summary>
    public SplitDivider? Divider { get; init; }

    private bool Below => Divider == SplitDivider.Below && list is not null;

    // with the entry below, a low window shows the entry alone while the frame's mark would still hide the head's title: the stylesheet's :has() does it there
    PageMarks IMarksFrame.Marks => list is not null && !Below && (entry.TitleKey is not null || entry.Title is not null) ? PageMarks.SplitTitle : PageMarks.None;

    public void Write(ref Html h)
    {
        h.Use("c/SplitView.css");
        var divider = list is null ? null : Divider;
        if (divider is not null) { h.Use("c/SplitDivider.first.js"); h.Use("c/SplitDivider.js"); }
        h.Open(Tag.Div); h.Class("split-view"u8); if (list is not null) h.Class(Below ? "below"u8 : "two"u8); if (divider is not null) h.Class("resizable"u8);
        if (list is not null)
        {
            h.Open(Tag.Section); h.Class("split-pane"u8); h.Class("split-side"u8);
            if (list.TitleKey is not null) h.AttrT(Attr.AriaLabel, list.TitleKey); else if (list.Title is not null) h.Set(Attr.AriaLabel, list.Title);
            Pane(ref h, list, Tag.H2);
            h.Close(Tag.Section);
        }
        if (divider is { } way)
        {
            h.Open(Tag.BSplitDivider); h.Class("split-divider"u8); h.Set(Attr.Role, "separator"); h.Set(Attr.Tabindex, "0");
            h.Set(Attr.Of("aria-orientation"), way == SplitDivider.Side ? "vertical" : "horizontal");
            h.AttrT(Attr.AriaLabel, way == SplitDivider.Side ? "split.resize_side" : "split.resize_below");
            h.Set(Attr.Data("arrange"), way == SplitDivider.Side ? "side" : "below");
            h.Close(Tag.BSplitDivider);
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
