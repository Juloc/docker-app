namespace Base.Ui;

/// <summary>Where the pane that holds the list stands, and so which way the person drags the line between (<see cref="SplitView.Divider"/>).</summary>
public enum SplitDivider
{
    /// <summary>List at the left, entry at the right: the line is dragged sideways. The list keeps 320 px, the entry 480 px.</summary>
    Side,
    /// <summary>List above, entry below (from 1280 px wide and 700 px high): the line is dragged up and down. Each keeps 200 px.</summary>
    Below,
}

/// <summary>The look of a <see cref="SplitView"/>.</summary>
public enum SplitLook
{
    /// <summary>The list's rows stand in a card, the list starts at 34 % of the width.</summary>
    Card,
    /// <summary>
    /// The list without a card from 1280 px of window: the list's name, its bar and the ground of the rows begin at the same x and nothing reaches past the column. The list starts at 40 % (its limits stay), the entry's title is 22 px
    /// (26 from 900 px of window, 30 from 1900), the rows are dense (larger from 1900 px) and the entry's text has no measure of its own. Where the list stands alone and has <see cref="SplitRow.Group"/>s,
    /// each group is a card of its own under its name from 900 px; below that one card and no names.
    /// </summary>
    Open,
}

/// <summary>Which pane a window shows that has room for only one of them (<see cref="SplitView.Alone"/>).</summary>
public enum SplitAlone
{
    /// <summary>The opened entry.</summary>
    Entry,
    /// <summary>The list: for the list's own page, which has no opened entry.</summary>
    List,
}

/// <summary>One side of a <see cref="SplitView"/>: its heading (a text key, or a text of the data such as the title of an entry), a bar that stays above and the body that scrolls.</summary>
public sealed class SplitPane(IComponent body)
{
    public string? TitleKey { get; init; }
    public string? Title { get; init; }
    public IComponent? Bar { get; init; }

    /// <summary>
    /// The entry's pane only: one quiet line right under its title ("4 mails · Private"). The title and this line then stand on every width, so where the entry stands alone the frame's bar and head do not say the title a second time.
    /// </summary>
    public IComponent? Line { get; init; }

    /// <summary>The entry's pane only: one part at the right end of the title's line (a <see cref="ViewSwitch.At"/>). The title then stands on every width, as with <see cref="Line"/>.</summary>
    public IComponent? TitleEnd { get; init; }

    /// <summary>The name of the heading as a swapped part (<see cref="SwapPart"/>), when a form on the page changes what is chosen without a load. Null: the heading stays until the next load.</summary>
    public string? TitlePart { get; init; }

    internal IComponent Body => body;
}

/// <summary>
/// A list at the left and the opened entry at the right (<c>new SplitView(new SplitPane(new SplitList(...)) { TitleKey = "mail.inbox" }, new SplitPane(mail) { Title = subject })</c>, decision 929). On a wide screen (1280 px of window) both fill
/// the window's height and scroll by themselves; below that only the entry is shown and the page is an ordinary page, and the list is not displayed (no keyboard, no screen reader reaches it); <see cref="Alone"/> turns this round. <paramref name="list"/> null writes the entry alone.
/// The page keeps <see cref="PageBody.Title"/> (the entry's title, for the tab, the phone's bar and the screen reader's <c>h1</c>) and <see cref="PageBody.Back"/>; the entry's visible heading here is a copy of it and is <c>aria-hidden</c>. Where the list stands beside, the way back (which leads to it) is not drawn.
/// </summary>
public sealed class SplitView(SplitPane? list, SplitPane entry) : IComponent, IMarksFrame
{
    /// <summary>What stands instead of both panes below 1280 px, for a page whose small form is neither the list nor the entry alone (the calendar's overview). Null (the default): the entry alone, as before.</summary>
    public IComponent? Narrow { get; init; }

    /// <summary>
    /// A line between the two panes that the person drags (a focusable <c>role="separator"</c>: drag, arrow keys 16 px, with Shift 64 px, Home and End to the limits, double click or Enter for the default). The size is remembered in this browser,
    /// one per arrangement, and is there before the first paint; limits hold when the window shrinks and the remembered size stays. Null (the default): the fixed columns as before. Without script the default sizes stand and no line is shown.
    /// </summary>
    public SplitDivider? Divider { get; init; }

    /// <summary>The look; the default draws what it always drew.</summary>
    public SplitLook Look { get; init; }

    /// <summary>
    /// What a window with room for one pane shows: below 1280 px of window, and below 700 px of height with <see cref="SplitDivider.Below"/>. <see cref="SplitAlone.List"/> is for the list's own page (no opened entry): there the list is
    /// shown and the page's own title names it.
    /// </summary>
    public SplitAlone Alone { get; init; }

    private bool Below => Divider == SplitDivider.Below && list is not null;

    private bool ListNarrow => list is not null && Alone == SplitAlone.List;

    private static bool Titled(SplitPane pane) => pane.TitleKey is not null || pane.Title is not null;

    // with the entry below, a low window shows the entry alone while the frame's mark would still hide the head's title: the stylesheet's :has() does it there
    PageMarks IMarksFrame.Marks
    {
        get
        {
            var marks = PageMarks.None;
            // a list page has no entry title: with the open look or the list alone on a narrow screen the list's name is the column's heading all the same
            if (list is not null && !Below && (Titled(entry) || (Titled(list) && (Look == SplitLook.Open || Alone == SplitAlone.List)))) marks |= PageMarks.SplitTitle;
            if ((entry.Line is not null || entry.TitleEnd is not null) && Titled(entry) && !ListNarrow) marks |= PageMarks.SplitLine;
            return marks;
        }
    }

    public void Write(ref Html h)
    {
        h.Use("c/SplitView.css");
        if (Look == SplitLook.Open) h.Use("c/SplitDays.css");
        if (entry.TitleEnd is not null) h.Use("c/SplitEnd.css");
        var narrow = list is null ? null : Narrow;
        var divider = list is null ? null : Divider;
        if (divider is not null) { h.Use("c/SplitDivider.first.js"); h.Use("c/SplitDivider.js"); }
        h.Open(Tag.Div); h.Class("split-view"u8); if (list is not null) h.Class(Below ? "below"u8 : "two"u8); if (divider is not null) h.Class("resizable"u8); if (narrow is not null) h.Class("has-narrow"u8);
        if (Look == SplitLook.Open) h.Class("split-open"u8);
        if (ListNarrow) h.Class("narrow-list"u8);
        if (narrow is not null) { h.Open(Tag.Div); h.Class("split-narrow"u8); narrow.Write(ref h); h.Close(Tag.Div); }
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
        h.Open(Tag.Div); h.Class("split-pane"u8); h.Class("split-entry"u8); if (entry.Line is not null) h.Class("split-lined"u8); if (entry.TitleEnd is not null) h.Class("split-ended"u8);
        Pane(ref h, entry, Tag.Div, entry.Line, entry.TitleEnd);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    private static void Pane(ref Html h, SplitPane pane, Tag heading, IComponent? line = null, IComponent? end = null)
    {
        if (pane.TitleKey is not null || pane.Title is not null)
        {
            h.Open(heading); h.Class("split-title"u8); if (heading == Tag.Div) h.Set(Attr.AriaHidden, "true"); if (pane.TitlePart is not null) h.Set(Swap.PartAttr, pane.TitlePart);
            if (pane.TitleKey is { } key) h.T(key); else h.Text(pane.Title!);
            h.Close(heading);
        }
        if (end is not null) { h.Open(Tag.Div); h.Class("split-end"u8); end.Write(ref h); h.Close(Tag.Div); }
        if (pane.Bar is not null) { h.Open(Tag.Div); h.Class("split-bar"u8); pane.Bar.Write(ref h); h.Close(Tag.Div); }
        h.Open(Tag.Div); h.Class("split-scroll"u8);
        if (line is not null) { h.Open(Tag.Div); h.Class("split-line"u8); line.Write(ref h); h.Close(Tag.Div); }
        pane.Body.Write(ref h);
        h.Close(Tag.Div);
    }
}
