namespace Base.Ui;

/// <summary>A small mark of a row (attachment, star): an icon with its word for a screen reader and as a tooltip.</summary>
public readonly record struct SplitMark(string Icon, string LabelKey);

/// <summary>
/// One row of a <see cref="SplitList"/>. <paramref name="Id"/> names the row in this list (the anchor is <c>row-&lt;Id&gt;</c>), <paramref name="Href"/> is the page of the entry (without an anchor: the list adds it), <paramref name="When"/> the time as the app writes it.
/// </summary>
public sealed record SplitRow(string Id, string Href, string Title, string When)
{
    public IComponent? Lead { get; init; }
    public string? Line { get; init; }

    /// <summary>A third, quiet line, cut with dots.</summary>
    public string? Third { get; init; }

    public IReadOnlyList<SplitMark>? Marks { get; init; }
    public bool Unread { get; init; }

    /// <summary>The row whose entry is shown beside the list.</summary>
    public bool Current { get; init; }

    /// <summary>
    /// The group the row belongs to (a day: <c>Words.Key("mail.today")</c>). Its name is written as a heading in an item of its own before the first row of the group; give every row of the group the same. It is not drawn while the list stands
    /// beside or above an entry. Further rows of a <see cref="Pager"/>, below or above, do not begin a heading a second time.
    /// </summary>
    public Words? Group { get; init; }

    /// <summary>Whether the row can be chosen and swiped (<see cref="SplitList.Gestures"/>); false: it has no check box and only opens.</summary>
    public bool Choosable { get; init; } = true;
}

/// <summary>
/// The rows of the left side of a <see cref="SplitView"/> (decision 929): <see cref="ListRow"/>s in a card, each a link that loads a whole page. <paramref name="address"/> is the list's own address (with its filter): under it the script
/// (<c>SplitList.first.js</c>) remembers the scroll place and sets it again before the first paint, and it moves between rows with Up and Down. Without script the anchor in the row's address brings the chosen row into view. The script writes no part.
/// </summary>
public sealed class SplitList(string address, string labelKey, IEnumerable<SplitRow> rows) : IComponent
{
    /// <summary>The page with the next rows of this list (a cursor in its address). Its rows are added by scrolling (<see cref="Pager.Endless"/>); without script it is a link that loads that page.</summary>
    public string? MoreHref { get; init; }

    /// <summary>Swipe, long press and Ctrl/Shift click on the rows; every row then holds a check box of the gestures' form (<see cref="RowGestures"/>). Null (the default): none, the markup is as before.</summary>
    public RowGestures? Gestures { get; init; }

    /// <summary>The anchor of a row, for a page that leads back to it (<c>page.Back($"/mail#{SplitList.Anchor(id)}")</c>, with <c>RowList</c> rows that have this <see cref="ListRow.Id"/>).</summary>
    public static string Anchor(string id) => "row-" + id;

    public void Write(ref Html h)
    {
        h.Use("c/SplitView.css");      // its rows' look, also where no SplitView stands around the list
        h.Use("c/SplitList.first.js");
        h.Open(Tag.Ul); h.Class("list"u8); h.Class("card"u8); h.Class("split-list"u8); h.Set(Attr.Id, RowsId(address)); h.AttrT(Attr.AriaLabel, labelKey);
        if (Gestures is not null) { h.Flag(Attr.Data("gestures")); h.Flag(Attr.Data("swipes")); }     // data-swipes: the page's own swipe (SwipeNav) leaves these rows alone
        Words? group = null;
        foreach (var r in rows)
        {
            if (r.Group is { } next && !(group is { } last && last.Same(next))) Heading(ref h, next);
            group = r.Group;
            Row(ref h, r, Gestures);
        }
        h.Close(Tag.Ul);
        Gestures?.Write(ref h, RowsId(address));
        new Pager(MoreHref) { Into = RowsId(address), Back = address, LabelKey = "pager.more" }.Write(ref h);
        // after the rows: when the parser makes this element, every row is there and the place can be set before anything is painted
        h.Open(Tag.BSplitList); h.Set(Attr.Data("list"), address); h.Close(Tag.BSplitList);
    }

    /// <summary>The id of the rows of the list at <paramref name="address"/>, for a pager of its own beside it (<see cref="Pager.Numbered"/>): two lists of one page have two addresses, so two ids; the same on every page of one list.</summary>
    public static string RowsId(string address) => "rows-" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(address)))[..12];

    private static void Heading(ref Html h, Words words)
    {
        h.Open(Tag.Li); h.Class("split-group"u8);
        h.Open(Tag.H3); words.Write(ref h); h.Close(Tag.H3);
        h.Close(Tag.Li);
    }

    private sealed class Tick(SplitRow r, RowGestures gestures) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.Input); h.Set(Attr.Type, "checkbox"); h.Class("rg-tick"u8); h.Set(Attr.NameOf, gestures.TickName); h.Set(Attr.Value, r.Id); h.Set(Attr.FormId, gestures.FormId); h.Set(Attr.AriaLabel, r.Title);
        }
    }

    private static void Row(ref Html h, SplitRow r, RowGestures? gestures)
    {
        var anchor = Anchor(r.Id);
        var href = r.Href.Contains('#') ? r.Href : r.Href + "#" + Uri.EscapeDataString(anchor);
        new ListRow(r.Lead, new Head(r), r.Line is null ? null : new Plain(r.Line))
        {
            Href = href, Id = anchor, Before = gestures is null || !r.Choosable ? null : new Tick(r, gestures), Current = r.Current, Extra = r.Third is null ? null : [new Third(r.Third)],
        }.Write(ref h);
    }

    private sealed class Head(SplitRow r) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.Span); h.Class("split-who"u8); if (r.Unread) h.Class("unread"u8); h.Text(r.Title); h.Close(Tag.Span);
            if (r.Unread) { h.Open(Tag.Span); h.Class("sr-only"u8); h.T("split.unread"); h.Close(Tag.Span); }
            foreach (var m in r.Marks ?? [])
            {
                h.Open(Tag.Span); h.Class("split-mark"u8); h.AttrT(Attr.Title, m.LabelKey);
                Icon.WriteSmall(ref h, m.Icon);
                h.Open(Tag.Span); h.Class("sr-only"u8); h.T(m.LabelKey); h.Close(Tag.Span);
                h.Close(Tag.Span);
            }
            h.Open(Tag.Span); h.Class("split-when"u8); if (r.Unread) h.Class("unread"u8); h.Text(r.When); h.Close(Tag.Span);
        }
    }

    private sealed class Plain(string text) : IComponent
    {
        public void Write(ref Html h) => h.Text(text);
    }

    private sealed class Third(string text) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.Span); h.Class("rm"u8); h.Class("split-third"u8); h.Text(text); h.Close(Tag.Span);
        }
    }
}
