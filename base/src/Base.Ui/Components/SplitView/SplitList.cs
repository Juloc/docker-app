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
}

/// <summary>
/// The rows of the left side of a <see cref="SplitView"/> (decision 929): <see cref="ListRow"/>s in a card, each a link that loads a whole page. <paramref name="address"/> is the list's own address (with its filter): under it the script
/// (<c>SplitList.first.js</c>) remembers the scroll place and sets it again before the first paint, and it moves between rows with Up and Down. Without script the anchor in the row's address brings the chosen row into view. The script writes no part.
/// </summary>
public sealed class SplitList(string address, string labelKey, IEnumerable<SplitRow> rows) : IComponent
{
    /// <summary>The page with the next rows of this list (a cursor in its address). Its rows are added by scrolling (<see cref="Pager.Endless"/>); without script it is a link that loads that page.</summary>
    public string? MoreHref { get; init; }

    /// <summary>The anchor of a row, for a page that leads back to it (<c>page.Back($"/mail#{SplitList.Anchor(id)}")</c>, with <c>RowList</c> rows that have this <see cref="ListRow.Id"/>).</summary>
    public static string Anchor(string id) => "row-" + id;

    public void Write(ref Html h)
    {
        h.Use("c/SplitList.first.js");
        h.Open(Tag.Ul); h.Class("list"u8); h.Class("card"u8); h.Class("split-list"u8); h.Set(Attr.Id, RowsId(address)); h.AttrT(Attr.AriaLabel, labelKey);
        foreach (var r in rows) Row(ref h, r);
        h.Close(Tag.Ul);
        new Pager(MoreHref) { Into = RowsId(address), Back = address, LabelKey = "pager.more" }.Write(ref h);
        // after the rows: when the parser makes this element, every row is there and the place can be set before anything is painted
        h.Open(Tag.BSplitList); h.Set(Attr.Data("list"), address); h.Close(Tag.BSplitList);
    }

    // two lists of one page have two addresses, so two ids; the same on every page of one list
    private static string RowsId(string address) => "rows-" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(address)))[..12];

    private static void Row(ref Html h, SplitRow r)
    {
        var anchor = Anchor(r.Id);
        var href = r.Href.Contains('#') ? r.Href : r.Href + "#" + Uri.EscapeDataString(anchor);
        new ListRow(r.Lead, new Head(r), r.Line is null ? null : new Plain(r.Line))
        {
            Href = href, Id = anchor, Current = r.Current, Extra = r.Third is null ? null : [new Third(r.Third)],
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
