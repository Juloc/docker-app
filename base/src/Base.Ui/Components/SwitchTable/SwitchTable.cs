namespace Base.Ui;

/// <summary>What stands in one column of a row of a <see cref="SwitchTable"/>.</summary>
public sealed class SwitchCell
{
    internal enum Kind { None, Switch, Pale, Key, Waiting }

    internal Kind What { get; }
    internal IComponent? Part { get; }

    private SwitchCell(Kind what, IComponent? part = null) => (What, Part) = (what, part);

    /// <summary>No switch here: nothing is written, and in a narrow table the cell takes no line.</summary>
    public static readonly SwitchCell None = new(Kind.None);

    /// <summary>A switch that cannot be pressed (its value is not known): off, disabled, named for a screen reader.</summary>
    public static readonly SwitchCell Pale = new(Kind.Pale);

    /// <summary>The value is being fetched: the line keeps its place. The first such cell of a row says "loading".</summary>
    public static readonly SwitchCell Waiting = new(Kind.Waiting);

    /// <summary>A switch: normally a self-saving form with a <see cref="FormSwitch"/> whose label is the column's word.</summary>
    public static SwitchCell Switch(IComponent part) => new(Kind.Switch, part);

    /// <summary>A key in the place of the switch; in a narrow table the column's word stands at the left and the key at the right edge.</summary>
    public static SwitchCell Key(IComponent part) => new(Kind.Key, part);
}

/// <summary>One thing of a <see cref="SwitchTable"/>: its picture and name, a note under the name, an optional key beside it, and one cell per column.</summary>
public sealed record SwitchRow(string Name, IReadOnlyList<SwitchCell> Cells)
{
    /// <summary>A picture of this server (<see cref="AppLead.Image"/>).</summary>
    public string? Image { get; init; }

    /// <summary>The key of the text under the name.</summary>
    public string? NoteKey { get; init; }

    /// <summary>The note is red.</summary>
    public bool Danger { get; init; }

    /// <summary>A key beside the name.</summary>
    public IComponent? Key { get; init; }
}

/// <summary>
/// A list of things with a few switches each (decision 1070), drawn by <see cref="Table{TRow}"/>. Wide: the columns have heads and the switches stand under them. Narrow (the container <c>t-table</c> of the table): each switch says its own word and stands
/// at the right edge, and a cell without a switch takes no line.
/// </summary>
/// <param name="headKey">The head of the name column.</param>
/// <param name="columnKeys">The heads of the switch columns, each also the word of its switch in a narrow table.</param>
public sealed class SwitchTable(string headKey, IReadOnlyList<string> columnKeys, IReadOnlyList<SwitchRow> rows, string emptyKey) : IComponent
{
    public void Write(ref Html h)
    {
        if (columnKeys.Count < 1) throw new ArgumentException("A switch table has at least one column.", nameof(columnKeys));
        if (rows.Any(r => r.Cells.Count != columnKeys.Count)) throw new ArgumentException("Every row has one cell per column.", nameof(rows));
        h.Use("c/SwitchTable.css");
        var columns = new Column<SwitchRow>[columnKeys.Count + 1];
        columns[0] = new(headKey, static (ref Html h, SwitchRow r) => Name(ref h, r)) { Wrap = true };
        for (var i = 0; i < columnKeys.Count; i++)
        {
            var (at, key) = (i, columnKeys[i]);
            columns[i + 1] = new(key, (ref Html h, SwitchRow r) => Cell(ref h, r, at, key)) { OwnLine = true, Width = ColumnWidth.Medium };
        }
        h.Open(Tag.Div); h.Class("switch-table"u8);
        new Table<SwitchRow>(rows, columns, emptyKey).Write(ref h);
        h.Close(Tag.Div);
    }

    private static void Name(ref Html h, SwitchRow r)
    {
        h.Open(Tag.Div); h.Class("switch-thing"u8);
        new AppLead(r.Name) { Image = r.Image }.Write(ref h);
        h.Open(Tag.Div); h.Class("switch-name"u8);
        h.Open(Tag.Strong); h.Text(r.Name); h.Close(Tag.Strong);
        if (r.NoteKey is { } note) { h.Open(Tag.Small); h.Class(r.Danger ? "switch-red"u8 : "field-hint"u8); h.T(note); h.Close(Tag.Small); }
        h.Close(Tag.Div);
        r.Key?.Write(ref h);
        h.Close(Tag.Div);
    }

    private static void Cell(ref Html h, SwitchRow r, int at, string key)
    {
        var cell = r.Cells[at];
        h.Open(Tag.Div); h.Class("switch-cell"u8);
        switch (cell.What)
        {
            case SwitchCell.Kind.None:
                h.Class("switch-none"u8);
                break;
            case SwitchCell.Kind.Switch:
                cell.Part!.Write(ref h);
                break;
            case SwitchCell.Kind.Key:
                h.Class("switch-key"u8);
                h.Open(Tag.Span); h.Class("switch-word"u8); h.T(key); h.Close(Tag.Span);
                cell.Part!.Write(ref h);
                break;
            case SwitchCell.Kind.Pale:
                h.Open(Tag.Label); h.Class("switch"u8); h.Class("reverse"u8);
                // the words are hidden in a wide table: the control is named by itself
                h.Open(Tag.Input); h.Set(Attr.Type, "checkbox"); h.Set(Attr.Role, "switch"); h.Set(Attr.AriaLabel, System.Net.WebUtility.HtmlDecode(System.Text.Encoding.UTF8.GetString(h.Texts.Get(key))) + ", " + r.Name); h.Flag(Attr.Disabled);
                h.Open(Tag.Span); h.Class("sw"u8); h.Close(Tag.Span);
                h.Open(Tag.Span); h.Class("switch-text"u8); h.Open(Tag.Span); h.T(key); h.Close(Tag.Span); h.Close(Tag.Span);
                h.Close(Tag.Label);
                break;
            case SwitchCell.Kind.Waiting:
                if (r.Cells.Take(at).All(c => c.What != SwitchCell.Kind.Waiting)) { h.Open(Tag.P); h.Class("muted"u8); h.T("switchtable.waiting"); h.Close(Tag.P); }
                break;
        }
        h.Close(Tag.Div);
    }
}
