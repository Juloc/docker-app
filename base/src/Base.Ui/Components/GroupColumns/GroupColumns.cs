namespace Base.Ui;

/// <summary>One group of <see cref="GroupColumns"/>: its head (a title, quiet words, an avatar, a count, a key to add) and its rows.</summary>
/// <param name="key">The group's name in the page (the choice "folded" is remembered under it); it stays the same from one visit to the next.</param>
/// <param name="title">The title (a <see cref="Text"/> or a <see cref="T"/>).</param>
/// <param name="rows">The rows, each writing its own <c>li</c> (<see cref="TaskRow"/>, <see cref="ListRow"/>).</param>
public sealed class ColumnGroup(string key, IComponent title, IReadOnlyList<IComponent> rows)
{
    private readonly bool? _open;

    public string Key => key;
    public IComponent Title => title;
    public IReadOnlyList<IComponent> Rows => rows;

    /// <summary>Quiet words after the title (a day's date).</summary>
    public IComponent? Sub { get; init; }

    /// <summary>What stands before the title (an <see cref="Avatar"/>).</summary>
    public IComponent? Lead { get; init; }

    /// <summary>The number at the end of the head; null: none.</summary>
    public int? Count { get; init; }

    /// <summary>The title is in the danger ink (what is late).</summary>
    public bool Danger { get; init; }

    /// <summary>The key at the end of the head (the "+", an icon-only button or link); it never folds the group.</summary>
    public IComponent? Add { get; init; }

    /// <summary>A quiet line in place of the rows when there are none (a text key); null: the head alone.</summary>
    public string? EmptyKey { get; init; }

    /// <summary>The group starts open. Default true; as <see cref="GroupColumns.Foot"/> the group starts folded unless this is set.</summary>
    public bool Open { get => _open ?? true; init => _open = value; }

    internal bool StartsOpen(bool foot) => _open ?? !foot;
}

/// <summary>
/// Groups of rows side by side: from 900 px each group is a set-in well of 270 to 560 px with raised rows, and more groups than fit scroll sideways inside the part; the page scrolls as a whole (or each group for itself, <see cref="Fill"/>). On a phone the groups stand one under
/// another and only the rows are raised. <see cref="Foot"/> is one quiet full-width well under the columns, folded at first (on a phone the last group). A group folds by the browser's own <c>details</c>, so it works without script;
/// with script the choice is remembered in the browser per page, part and group, also after a swap of the part (<c>b-swap</c>).
/// </summary>
/// <param name="labelKey">The part's name for a screen reader; with the page's address it also names what the browser remembers.</param>
/// <param name="groups">The groups, in the page's order.</param>
public sealed class GroupColumns(string labelKey, IReadOnlyList<ColumnGroup> groups) : IComponent
{
    /// <summary>One more group under the columns (what is done), full width and folded at first.</summary>
    public ColumnGroup? Foot { get; init; }

    /// <summary>
    /// From 900 px the page is as high as the window and each group scrolls its own rows, the <see cref="Foot"/> stays in sight and the groups run to the window's edge (decision 1031). For the one part a page is about, standing directly in the
    /// page or in a <see cref="SwapPart"/>. On a phone nothing changes: only the page scrolls. Default false: the page scrolls as a whole.
    /// </summary>
    public bool Fill { get; init; }

    public void Write(ref Html h)
    {
        if (Fill) h.Use("c/GroupFill.css");
        h.Use("c/UpdateRow.css");           // the well and the raised rows
        h.Use("c/GroupColumns.css");
        h.Use("c/GroupColumns.first.js");   // folds as remembered before the first paint
        h.Use("c/GroupColumns.js");         // the same, for a page that arrives by a soft change
        h.Open(Tag.Div); h.Class("gcols-box"u8); if (Fill) h.Class("fill"u8);
        h.Open(Tag.Div); h.Class("gcols"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, labelKey);
        foreach (var group in groups) Group(ref h, group, false);
        h.Close(Tag.Div);
        if (Foot is not null) Group(ref h, Foot, true);
        h.Open(Tag.BGroupCols); h.Set(Attr.Data("key"), labelKey); h.Close(Tag.BGroupCols);      // last: the groups are there when it starts
        h.Close(Tag.Div);
    }

    private static void Group(ref Html h, ColumnGroup g, bool foot)
    {
        h.Open(Tag.Section); h.Class("card"u8); h.Class("pad"u8); h.Class("stack"u8); h.Class("ur-group"u8); h.Class("gc-group"u8);
        if (foot) h.Class("gc-foot"u8); if (g.Danger) h.Class("gc-danger"u8); if (g.Add is not null) h.Class("has-add"u8);
        h.Set(Attr.Data("gc"), g.Key);
        h.Open(Tag.Details); h.Class("gc-fold"u8); if (g.StartsOpen(foot)) h.Flag(Attr.Open);
        h.Open(Tag.Summary); h.Class("gc-head"u8);
        g.Lead?.Write(ref h);
        h.Open(Tag.H2); h.Class("gc-title"u8); g.Title.Write(ref h); h.Close(Tag.H2);
        if (g.Sub is not null) { h.Open(Tag.Span); h.Class("gc-sub"u8); g.Sub.Write(ref h); h.Close(Tag.Span); }
        if (g.Count is { } n) { h.Gap(); h.Open(Tag.Span); h.Class("gc-count"u8); h.Number(n); h.Close(Tag.Span); }
        Icon.Write(ref h, Ic.Down, "gc-chev");
        h.Close(Tag.Summary);
        if (g.Rows.Count > 0 || g.EmptyKey is not null)
        {
            h.Open(Tag.Ul); h.Class("list"u8); h.Class("ur-list"u8); h.Class("gc-list"u8);
            foreach (var row in g.Rows) row.Write(ref h);
            if (g.Rows.Count == 0) { h.Open(Tag.Li); h.Class("gc-none"u8); h.T(g.EmptyKey!); h.Close(Tag.Li); }
            h.Close(Tag.Ul);
        }
        h.Close(Tag.Details);
        if (g.Add is not null) { h.Open(Tag.Span); h.Class("gc-add"u8); g.Add.Write(ref h); h.Close(Tag.Span); }     // beside the details, not in its summary: it never folds
        h.Close(Tag.Section);
    }
}
