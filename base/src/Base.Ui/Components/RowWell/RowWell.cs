namespace Base.Ui;

/// <summary>
/// A short list in the material of the updates page (a set-in well with raised rows; on a phone the rows stand on the page): its title or a head of its own (<see cref="Head"/>: a number tile beside a tag), the rows (<see cref="ListRow"/>: a lead, the name, a second line, a tag at the end)
/// and what stands under them (<see cref="Foot"/>: the button to the whole list). Every name and every second line stay on one line and end in dots. For a few rows on an overview; a list with columns, a search or pages is a <see cref="Table{TRow}"/>.
/// </summary>
/// <param name="titleKey">The title; with a <see cref="Head"/> it is the well's name for a screen reader.</param>
/// <param name="rows">The rows, in the page's order.</param>
public sealed class RowWell(string titleKey, IReadOnlyList<IComponent> rows) : IComponent
{
    /// <summary>What stands at the top instead of the title.</summary>
    public IComponent? Head { get; init; }

    /// <summary>What stands under the rows.</summary>
    public IComponent? Foot { get; init; }

    /// <summary>What stands in place of the rows when there are none.</summary>
    public IComponent? Empty { get; init; }

    /// <summary>How many rows a phone shows (2 to 6); 0 (the default): all. The rest is behind the head or the foot, so the page stays short.</summary>
    public int OnPhone { get; init; }

    /// <summary>In a <see cref="PanelGrid"/>: how many rows show while the grid has two in a row (2 to 6); with four in a row (a big screen) all do. 0 (the default): all.</summary>
    public int InPairs { get; init; }

    public void Write(ref Html h)
    {
        if (OnPhone is not 0 and (< 2 or > 6) || InPairs is not 0 and (< 2 or > 6)) throw new ArgumentException("A well shows 2 to 6 rows (0: all).");
        h.Use("c/UpdateRow.css");           // the well and the raised rows
        h.Use("c/UpdateHistory.css");       // the title in the well, the lines that end in dots
        h.Use("c/RowWell.css");
        h.Open(Tag.Section); h.Class("card"u8); h.Class("pad"u8); h.Class("stack"u8); h.Class("ur-group"u8); h.Class("ur-past"u8); h.Class("row-well"u8);
        if (OnPhone > 0) h.Class("rw-p" + OnPhone); if (InPairs > 0) h.Class("rw-m" + InPairs);
        if (Head is null) { h.Open(Tag.H2); h.Class("ct"u8); h.T(titleKey); h.Close(Tag.H2); }
        else { h.AttrT(Attr.AriaLabel, titleKey); h.Open(Tag.Div); h.Class("rw-head"u8); Head.Write(ref h); h.Close(Tag.Div); }
        if (rows.Count > 0)
        {
            h.Open(Tag.Ul); h.Class("list"u8); h.Class("ur-list"u8);
            foreach (var row in rows) row.Write(ref h);
            h.Close(Tag.Ul);
        }
        else if (Empty is not null) { h.Open(Tag.Div); h.Class("rw-empty"u8); Empty.Write(ref h); h.Close(Tag.Div); }
        if (Foot is not null) { h.Open(Tag.Div); h.Class("rw-foot"u8); Foot.Write(ref h); h.Close(Tag.Div); }
        h.Close(Tag.Section);
    }
}

/// <summary>
/// Two or four equal panels: one under the other on a phone, two in a row from 720 px, all four in a row where the page has 1500 px of its own (a WQHD screen), equal in height. For the cards of an overview. (<see cref="PanelRow"/> has weights and keeps one row at every width.)
/// </summary>
public sealed class PanelGrid(params IComponent[] panels) : IComponent
{
    /// <summary>For two tall columns of a page (a list beside its history): two from 1080 px of width, never four, each as tall as its own content.</summary>
    public bool Two { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/RowWell.css");
        h.Open(Tag.Div); h.Class("panel-grid"u8);
        h.Open(Tag.Div); h.Class("panel-grid-in"u8); if (Two) h.Class("pair"u8);
        foreach (var panel in panels) panel.Write(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }
}
