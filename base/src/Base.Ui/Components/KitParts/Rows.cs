namespace Base.Ui;

/// <summary>The round tile at the start of a row (<c>dot</c>): an icon, in a tone (<c>f</c> folder, <c>c</c> done, <c>d</c> danger, or none) or in the colour of a category (<c>cat-0 cat-soft</c> to <c>cat-9 cat-soft</c>).</summary>
public sealed class Lead(string icon, string? tone = null) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Span); h.Class("dot"u8); if (!string.IsNullOrEmpty(tone)) h.Class(tone); Icon.WriteSmall(ref h, icon); h.Close(Tag.Span);
    }
}

/// <summary>
/// The lead of a row that is an app: the app's themed icon (<see cref="AppIcon"/>, KIT-04: the symbol of the kit's icon set, or the first letter of the name when the symbol is null or unknown) in the size of a <see cref="Lead"/>,
/// in the shape of <c>--ico-r</c>. It is decoration (the name stands next to it) and has its own class <c>app-lead</c>, so the corner rule of <see cref="ListVariant.Tiles"/> leaves it at the start of the tile.
/// </summary>
public sealed class AppLead(string name, string? symbol = null) : IComponent
{
    /// <summary>
    /// A picture of THIS server (KIT-04, decision 824): a local path (one slash, no "//", no scheme, no backslash, no ".."), else an exception when the part is written. It is drawn at the size of the lead (the stylesheet's, 36 px) over the
    /// letter or symbol, which stays as the fallback when the picture does not load. Hosts store such a picture re-encoded (<c>IconImage</c>).
    /// </summary>
    public string? Image { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.Span); h.Class("app-lead"u8); h.Set(Attr.AriaHidden, "true");
        new AppIcon("/", name, symbol, Image).Write(ref h);
        h.Close(Tag.Span);
    }
}

/// <summary>How a <see cref="ListRow"/> stands in time: <c>None</c> (the default), <c>Now</c> (the soft accent ground: the running one), <c>Past</c> (quieter, still readable), <c>Off</c> (cancelled: the title struck through).</summary>
public enum RowState { None, Now, Past, Off }

/// <summary>
/// One row of a list in a card (<c>row</c>): a round lead (a <see cref="Lead"/> or an <see cref="Avatar"/>), the name, a second line, what stands under them in the text column (<see cref="Extra"/>: meters) and the tags at the right. It is a list item;
/// <see cref="Href"/> makes the whole row one link, <see cref="Danger"/> tints it red. The tag stays at the right at every width.
/// </summary>
public sealed class ListRow(IComponent? lead, IComponent title, IComponent? sub, params IComponent[] end) : IComponent
{
    public string? Href { get; init; }
    public bool Danger { get; init; }

    /// <summary>The id of the list item, an anchor a link can lead back to (encoded).</summary>
    public string? Id { get; init; }

    /// <summary>The row that is open beside the list: the link says <c>aria-current</c>.</summary>
    public bool Current { get; init; }

    /// <summary>The row's state (the classes <c>is-now</c>, <c>is-past</c>, <c>is-off</c>); the default <see cref="RowState.None"/> writes the same HTML as before. Give the row its tag or words as well ("Now", "Cancelled"): the look alone says nothing to a screen reader.</summary>
    public RowState State { get; init; }

    /// <summary>
    /// What stands under the second line, inside the text column (a meter, a line of small numbers). This is the place for a <see cref="Meter"/> (progress): the column shrinks with the row, so the bar keeps the width
    /// that is left at 375 px, where a meter at the row's end would squeeze the name. The end (<c>params end</c>) is for small tags.
    /// </summary>
    public IReadOnlyList<IComponent>? Extra { get; init; }

    /// <summary>
    /// Something small between the text column and the end (a <see cref="Spark"/>), shown only where the row is at least 420 px wide (a container query) and left out below that. A row with one is a row of a value: the end stays beside the text at every width.
    /// Say there what it shows in words (the second line) or on the page the row leads to. null (the default): none, the markup is as before.
    /// </summary>
    public IComponent? Mid { get; init; }

    /// <summary>
    /// A small chart or a <see cref="Meter"/> in a place of its own: beside the text where the row is at least 520 px wide, on a line under it on a narrower one; the end (the amount left) stays at the right at every width.
    /// Unlike <see cref="Mid"/> it is shown at every width. null (the default): none, the markup is as before.
    /// </summary>
    public IComponent? Slot { get; init; }

    /// <summary>The row folds open and shows these under it: the browser's own <c>details</c>, so it works without script; a button or a menu at the end of the row does not toggle it. A folding row has no <see cref="Href"/>. null (the default): none.</summary>
    public IReadOnlyList<IComponent>? Fold { get; init; }

    /// <summary>The folding row starts open.</summary>
    public bool Open { get; init; }

    /// <summary>The same row from the parts the stopgap of docker-app took: an icon name (null for none), the tone of its tile, the address of the whole row, the tint.</summary>
    public static ListRow Of(string? icon, string tone, IComponent title, IComponent? sub, string? href, bool danger, IEnumerable<IComponent>? extra = null, IEnumerable<IComponent>? tags = null) =>
        new(icon is null ? null : new Lead(icon, tone), title, sub, tags is null ? [] : [.. tags]) { Href = href, Danger = danger, Extra = extra is null ? null : [.. extra] };

    private static uint Fnv(string s)
    {
        var x = 2166136261u;
        foreach (var c in s) x = (x ^ c) * 16777619u;
        return x;
    }

    /// <summary>What stands in the item before the row (the check box of <see cref="RowGestures"/>).</summary>
    internal IComponent? Before { get; init; }

    /// <summary>What stands in the item after the row, outside its link (the keys of a <see cref="SplitList"/>'s row).</summary>
    internal IComponent? After { get; init; }

    public void Write(ref Html h)
    {
        if (Fold is not null && Href is not null) throw new InvalidOperationException("A row that folds open is no link (Fold or Href).");
        h.Open(Tag.Li); if (Id is not null) h.Set(Attr.Id, Id); if (Mid is not null) { h.Use("c/RowMid.css"); h.Class("has-mid"u8); }
        if (Slot is not null) { h.Use("c/RowSlot.css"); h.Class("has-slot"u8); }
        Before?.Write(ref h);
        if (Fold is not null) { h.Use("c/RowFold.css"); h.Class("has-fold"u8); h.Open(Tag.Details); if (Open) h.Flag(Attr.Open); h.Open(Tag.Summary); }
        else h.Open(Href is null ? Tag.Div : Tag.A);
        h.Class("row"u8); h.Class("wrap"u8); if (Danger) h.Class("danger"u8); if (State != RowState.None) { h.Use("c/RowState.css"); h.Class(State switch { RowState.Now => "is-now"u8, RowState.Past => "is-past"u8, _ => "is-off"u8 }); } if (Href is not null) h.Set(Attr.Href, Href); if (Current) h.Set(Attr.AriaCurrent, "true");
        // the link is named by the title alone (the same at every width), not by the whole row: the lead, the columns that show on a wide screen, the tags (the id is unique per row and per address, so a part written apart does not clash)
        string? titleId = null;
        if (Href is not null) { var seq = ++h.RowSeq; titleId = "rn" + Fnv(Href).ToString("x") + "-" + seq; h.Set(Attr.AriaLabelledBy, titleId); }
        lead?.Write(ref h);
        h.Open(Tag.Div); h.Class("g"u8);
        h.Open(Tag.Span); h.Class("rn"u8); if (titleId is not null) h.Set(Attr.Id, titleId); title.Write(ref h); h.Close(Tag.Span);
        if (sub is not null) { h.Open(Tag.Span); h.Class("rm"u8); sub.Write(ref h); h.Close(Tag.Span); }
        if (Extra is not null) foreach (var e in Extra) e.Write(ref h);
        h.Close(Tag.Div);
        if (Mid is not null) { h.Open(Tag.Div); h.Class("row-mid"u8); Mid.Write(ref h); h.Close(Tag.Div); }
        if (Slot is not null) { h.Open(Tag.Div); h.Class("row-slot"u8); Slot.Write(ref h); h.Close(Tag.Div); }
        foreach (var e in end) e.Write(ref h);
        if (Fold is not null)
        {
            Icon.Write(ref h, Ic.Down, "row-chev");
            h.Close(Tag.Summary);
            h.Open(Tag.Div); h.Class("row-fold"u8);
            foreach (var e in Fold) e.Write(ref h);
            h.Close(Tag.Div);
            h.Close(Tag.Details);
        }
        else h.Close(Href is null ? Tag.Div : Tag.A);
        After?.Write(ref h);
        h.Close(Tag.Li);
    }
}

/// <summary>The amount at the end of a row, at the right: the value strong, a quiet line under it.</summary>
public sealed class RowAmount(IComponent value, IComponent? sub = null) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/RowSlot.css");
        h.Open(Tag.Span); h.Class("row-amount"u8);
        h.Open(Tag.B); value.Write(ref h); h.Close(Tag.B);
        if (sub is not null) { h.Open(Tag.Span); sub.Write(ref h); h.Close(Tag.Span); }
        h.Close(Tag.Span);
    }
}

/// <summary>
/// The keys at the end of a <see cref="ListRow"/> (two answers of a request): at the right of the row where it has the room, on a line of their own under the text where the text would have less than 10rem (a phone).
/// Give it as the row's one end.
/// </summary>
public sealed class RowEnd(params IComponent[] children) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Span); h.Class("row-end"u8);
        foreach (var c in children) c.Write(ref h);
        h.Close(Tag.Span);
    }
}

/// <summary>
/// A list in a card without padding of its own: its rows (<see cref="ListRow"/>, <see cref="AddRow"/>) are lines. <see cref="Variant"/> names this list's own look (<see cref="ListVariant"/>, written as the class <c>v-dense</c> and
/// so on, decision 387): <c>Dense</c> low rows with a status dot and every second row tinted, <c>Group</c> for a list of <see cref="RowGroup"/>, <c>Tiles</c> one tile per row,
/// <c>Tray</c> raised rows in a set-in tray (decision 1126: outside a card; <see cref="Two"/> columns; a link has an arrow, a <see cref="RowEnd"/> with keys stands under the name on a narrow row); null leaves it to the app's default (<c>data-lists</c> on the page).
/// </summary>
public sealed class RowList : IComponent
{
    private readonly IEnumerable<IComponent> _rows;

    public RowList(params IComponent[] rows) => _rows = rows;

    public RowList(IEnumerable<IComponent> rows) => _rows = rows;

    public ListVariant? Variant { get; init; }

    /// <summary>A <see cref="ListVariant.Tray"/> in two columns, filled from the left to the right, where each has room (26rem); one column on a narrower page.</summary>
    public bool Two { get; init; }

    /// <summary>The id an endless pager finds the list by (<see cref="Pager.Endless"/>).</summary>
    internal string? Id { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.Ul); h.Class("list"u8);
        // the class of the plain rows as well: it keeps the default of the app (data-lists) off this list
        if (Variant == ListVariant.Tray) { h.Use("c/RowTray.css"); h.Class("v-rows"u8); }
        if (Variant is { } v) h.Class(Look.ListClasses[(int)v]); if (Two && Variant == ListVariant.Tray) h.Class("two"u8); if (Id is not null) h.Set(Attr.Id, Id);
        foreach (var r in _rows) r.Write(ref h);
        h.Close(Tag.Ul);
    }
}

/// <summary>A group of rows for a <see cref="RowList"/> in the <see cref="ListVariant.Group"/> look: a small title and its rows in one block; the groups are parted by space only (no line).</summary>
public sealed class RowGroup(string titleKey, params IComponent[] rows) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Li); h.Class("grp"u8);
        h.Open(Tag.H3); h.Class("grp-title"u8); h.T(titleKey); h.Close(Tag.H3);
        h.Open(Tag.Ul); h.Class("grp-rows"u8);
        foreach (var r in rows) r.Write(ref h);
        h.Close(Tag.Ul);
        h.Close(Tag.Li);
    }
}

/// <summary>The last row of a list: the entry that makes a new row. A normal row with a round plus and an arrow (<c>addrow</c>).</summary>
public sealed class AddRow(string href, string textKey, string icon = Ic.Plus) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Li);
        h.Open(Tag.A); h.Class("addrow"u8); h.Set(Attr.Href, href);
        h.Open(Tag.Span); h.Class("dot"u8); Icon.WriteSmall(ref h, icon); h.Close(Tag.Span);
        h.T(textKey);
        h.Close(Tag.A);
        h.Close(Tag.Li);
    }
}

/// <summary>The card below a list that leads to the question that deletes the thing (<c>card delrow</c>): a red tile with a bin, a name and a line of what happens, an arrow. A link to the question, never the deletion itself (CONFIRM-01).</summary>
public sealed class DeleteRow(string href, string titleKey, string? subKey = null) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.A); h.Class("card"u8); h.Class("delrow"u8); h.Set(Attr.Href, href);
        h.Open(Tag.Span); h.Class("dot"u8); Icon.WriteSmall(ref h, Ic.Trash); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("g"u8);
        h.Open(Tag.Span); h.Class("rn"u8); h.T(titleKey); h.Close(Tag.Span);
        if (subKey is not null) { h.Open(Tag.Span); h.Class("rm"u8); h.T(subKey); h.Close(Tag.Span); }
        h.Close(Tag.Span);
        Icon.WriteSmall(ref h, Ic.Right, "chev");
        h.Close(Tag.A);
    }
}

/// <summary>One chip of <see cref="FilterChips"/>: where it leads, its words (a text key), how many it counts, and whether it is the one chosen.</summary>
public readonly record struct CountChip(string Href, string TextKey, int Count, bool On);

/// <summary>A row of filter chips that say how many each one holds ("All · 14"): links, so the choice lives in the address and works without script. <see cref="Chips"/> cannot put a number after the words of a chip.</summary>
public sealed class FilterChips(string labelKey, params CountChip[] items) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/Swipe.js"); h.Open(Tag.Div); h.Class("chips"u8); h.Class("swipe"u8); h.Class("cl-1"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, labelKey);
        foreach (var c in items)
        {
            h.Gap(); h.Open(Tag.A); h.Class("chip"u8); if (c.On) h.Class("on"u8);
            h.Set(Attr.Href, c.Href); if (c.On) h.Set(Attr.AriaCurrent, "true");
            h.T(c.TextKey); h.Text(" · "); h.Number(c.Count);
            h.Close(Tag.A);
        }
        h.Open(Tag.BSwipe); h.Close(Tag.BSwipe);
        h.Close(Tag.Div);
    }
}
