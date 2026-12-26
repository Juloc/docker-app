using System.Globalization;

namespace Base.Ui;

/// <summary>What a column of a <see cref="LineEditor"/> holds: <c>Text</c>, <c>Number</c> (a decimal keyboard, right aligned) and <c>Money</c> (the same; the foot sums it) are text fields, <c>Choice</c> is a list of <see cref="LineOption"/>s.</summary>
public enum LineKind { Text, Number, Money, Choice }

/// <summary>An option of a choice column: the value it posts and its words (a text key, or a text of the data).</summary>
public readonly record struct LineOption(string Value, string? TextKey, string? Text = null);

/// <summary>
/// A column of a <see cref="LineEditor"/>. <paramref name="Name"/> is the end of the field name (<c>name</c> gives <c>l3_name</c>), <paramref name="LabelKey"/> the text of its head and of its screen reader label,
/// <paramref name="Wide"/> the column that takes the room left (and the whole first line on a phone). <paramref name="Start"/> is what a spare row shows (a quantity of 1, the first choice): a row whose values are all empty or
/// the start is blank. A choice column starts at its first option when <paramref name="Start"/> is empty.
/// </summary>
public sealed record LineColumn(string Name, string LabelKey, LineKind Kind = LineKind.Text, int MaxLength = 0, bool Wide = false, string Start = "", LineOption[]? Options = null)
{
    internal string StartValue => Start.Length > 0 || Kind != LineKind.Choice || Options is not { Length: > 0 } ? Start : Options[0].Value;
}

/// <summary>One row the reader found: <see cref="Index"/> is the number of its fields in the post (<c>l3_name</c>: 3; the field a validator names an error by), <see cref="Values"/> the typed texts in the order of the columns.</summary>
public readonly record struct LineEntry(int Index, IReadOnlyList<string> Values);

/// <summary>
/// The lines of a receipt, an invoice or an order as ONE part inside the page's own form (like <see cref="SortableList"/>): a row of fields per line (a name, a quantity, an amount, a choice), spare rows to type into, a way
/// to take a row out and to move it, and an optional sum under the money column. It works WITHOUT script (PAGE-01): every row posts its fields as <c>prefix + index + "_" + column</c>, its position as <c>..._o</c> and its tick
/// "remove" as <c>..._x</c>; the page reads them with <see cref="Read"/>. One spare row is in view, the others are <c>hidden</c> and only script shows them ("+ line"); without script the next save brings the next spare.
/// With script (<c>LineEditor.js</c>) the tick is an x button, a row moves up and down (its position field is renewed), and the sum follows the amounts (German and English decimal comma or point).
/// A wrong field shows its error at the field (FORM-02): name it by <see cref="FieldName"/> of the entry's index. Phone: the wide column has the first line, the other fields and the remove button the second, no heads.
/// </summary>
public sealed class LineEditor(string prefix, string labelKey, FormState state, LineColumn[] columns, IReadOnlyList<string[]> rows, int max = 300) : IComponent
{
    private static readonly Attr DataAdd = Attr.Data("add"), DataRemove = Attr.Data("remove"), DataSum = Attr.Data("sum"), DataHasSum = Attr.Data("has-sum"), DataMoved = Attr.Data("moved"), DataStart = Attr.Data("start"), DataMove = Attr.Data("move"), DataSuffix = Attr.Data("suffix"), DataOrder = Attr.Data("order");

    /// <summary>How many spare rows follow the last row with content (the first is in view, the rest wait for the script); default 3, never past <c>max</c>.</summary>
    public int Spares { get; init; } = 3;

    /// <summary>The name of the money column the foot sums; null writes no foot.</summary>
    public string? SumColumn { get; init; }

    /// <summary>The text key of the label of the foot (<c>Sum</c>).</summary>
    public string SumLabelKey { get; init; } = "lineeditor.sum";

    /// <summary>The sum as the app formats it (its number format), shown until the script takes over; with the script the figure follows the amounts in the page language with two decimals.</summary>
    public string SumText { get; init; } = "";

    /// <summary>What stands after the figure (a currency sign), kept by the script.</summary>
    public string SumSuffix { get; init; } = "";

    /// <summary>The name of the field of a row and a column (<c>l3_name</c>): what an error of the page is named by.</summary>
    public static string FieldName(string prefix, int index, string column) => prefix + index.ToString(CultureInfo.InvariantCulture) + "_" + column;

    /// <summary>
    /// The rows of a posted form in the order the person left them: sorted by the position field, a row without a valid one keeps its place by its number. Rows that are blank (every value empty or the column's start, so a
    /// spare nobody filled) and rows ticked as removed are skipped; at most <paramref name="max"/> rows are given. Every value is the typed text, trimmed; the page checks them with its validator. Only the names
    /// <c>prefix + n + "_" + column</c> are read, so another field of the form, or a name the columns do not have, changes nothing. The rows are counted from 0 without a gap, the first missing one ends the read.
    /// </summary>
    public static IReadOnlyList<LineEntry> Read(FormData form, string prefix, IReadOnlyList<LineColumn> columns, int max)
    {
        var found = new List<(int Order, int Index, string[] Values)>();
        for (var i = 0; i < max + 50; i++)
        {
            var any = false;
            var values = new string[columns.Count];
            var blank = true;
            for (var c = 0; c < columns.Count; c++)
            {
                var name = FieldName(prefix, i, columns[c].Name);
                if (form.GetAll(name).Count > 0) any = true;
                values[c] = form.Get(name).Trim();
                if (values[c].Length > 0 && values[c] != columns[c].StartValue) blank = false;
            }
            if (!any) break;
            if (form.Get(FieldName(prefix, i, "x")) == "1") continue;         // the person took this line out
            if (blank) continue;                                              // a spare line nobody filled
            var order = int.TryParse(form.Get(FieldName(prefix, i, "o")), NumberStyles.None, CultureInfo.InvariantCulture, out var o) ? o : i + 1;
            found.Add((order, i, values));
        }
        // stable: a tie keeps the order of the numbers
        found.Sort(static (a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order) : a.Index.CompareTo(b.Index));
        var result = new List<LineEntry>(Math.Min(found.Count, max));
        foreach (var f in found)
        {
            if (result.Count >= max) break;
            result.Add(new LineEntry(f.Index, f.Values));
        }
        return result;
    }

    public void Write(ref Html h)
    {
        h.Use("c/LineEditor.js");
        // the rows: the saved ones (or what a failed post kept), then spares; one spare in view, the others wait for the script
        var owns = state.Owns(h.FormId);
        var filled = rows.Count;
        if (owns)
            for (var i = Math.Min(max, filled + 60) - 1; i >= filled; i--)
                if (!BlankAt(i)) { filled = i + 1; break; }
        var total = Math.Min(max, filled + Math.Max(Spares, 1));
        if (total < filled) total = filled;

        h.Open(Tag.BLines); h.AttrT(DataMoved, "lineeditor.moved");
        if (SumColumn is not null) h.Flag(DataHasSum);
        h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, labelKey);
        h.Open(Tag.Div); h.Class("lines-head"u8); h.Set(Attr.AriaHidden, "true");
        foreach (var col in columns) { h.Open(Tag.Span); WriteKindClass(ref h, col); h.T(col.LabelKey); h.Close(Tag.Span); }
        h.Open(Tag.Span); h.Class("line-ctl"u8); h.Close(Tag.Span);
        h.Close(Tag.Div);

        // what script uses stands there from the server on and the stylesheet hides it without script, so nothing changes once the page is there
        var lastInView = Math.Min(Math.Max(filled, rows.Count - 1), total - 1);
        h.Open(Tag.Div); h.Class("lines-list"u8);
        for (var i = 0; i < total; i++)
        {
            var hidden = i > filled && i >= rows.Count;
            WriteRow(ref h, i, i < rows.Count ? rows[i] : null, hidden, i == lastInView, owns);
        }
        h.Close(Tag.Div);

        h.Open(Tag.Button); h.Class("btn"u8); h.Class("ghost"u8); h.Class("sm"u8); h.Class("lines-add"u8); h.Set(Attr.Type, "button"); h.Flag(DataAdd); if (lastInView == total - 1) h.Flag(Attr.Hidden);     // no spare row left to show
        Icon.WriteSmall(ref h, Ic.Plus); h.T("lineeditor.add");
        h.Close(Tag.Button);

        if (SumColumn is not null)
        {
            h.Open(Tag.Div); h.Class("lines-foot"u8);
            h.Open(Tag.Span); h.Class("lines-foot-label"u8); h.T(SumLabelKey); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("lines-foot-sum"u8); h.Set(DataSuffix, SumSuffix); h.Set(Attr.Role, "status"); h.Text(SumText); if (SumSuffix.Length > 0) { h.Text(" "); h.Text(SumSuffix); } h.Close(Tag.Span);
            h.Close(Tag.Div);
        }
        h.Open(Tag.Span); h.Class("sr-only"u8); h.Set(Attr.Role, "status"); h.Set(Attr.AriaLive, "polite"); h.Close(Tag.Span);
        h.Close(Tag.BLines);
    }

    // a row of the post, blank (what the reader skips): used to find the last row that has content when a failed post is shown again
    private bool BlankAt(int i)
    {
        for (var c = 0; c < columns.Length; c++)
        {
            var v = state.Value(FieldName(prefix, i, columns[c].Name), "").Trim();
            if (v.Length > 0 && v != columns[c].StartValue) return false;
        }
        return true;
    }

    private void WriteKindClass(ref Html h, LineColumn col)
    {
        h.Class("line-f"u8);
        h.Class(col.Wide ? "n-wide" : col.Kind switch { LineKind.Number => "n-num", LineKind.Money => "n-money", LineKind.Choice => "n-choice", _ => "n-text" });
    }

    private void WriteRow(ref Html h, int i, string[]? saved, bool hidden, bool last, bool owns)
    {
        h.Open(Tag.Div); h.Class("ln-row"u8);
        var removedName = FieldName(prefix, i, "x");
        var removed = owns && state.Value(removedName, "") == "1";
        if (removed) h.Class("removed"u8);
        if (hidden) { h.Class("spare"u8); h.Flag(Attr.Hidden); }
        var orderName = FieldName(prefix, i, "o");
        h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, orderName); h.Flag(DataOrder);
        h.Set(Attr.Value, state.ValueIn(h.FormId, orderName, (i + 1).ToString(CultureInfo.InvariantCulture)));
        h.Close(Tag.Input);
        string? firstError = null;
        for (var c = 0; c < columns.Length; c++)
        {
            var col = columns[c];
            var name = FieldName(prefix, i, col.Name);
            var error = state.Error(name);
            firstError ??= error;
            var start = saved is not null && c < saved.Length ? saved[c] : col.StartValue;
            var value = state.ValueIn(h.FormId, name, start);
            h.Open(Tag.Div); WriteKindClass(ref h, col); if (error is not null) h.Class("invalid"u8);
            if (col.Kind == LineKind.Choice)
            {
                h.Open(Tag.Select); h.Class("select"u8); h.Set(Attr.NameOf, name); h.AttrT(Attr.AriaLabel, col.LabelKey);
                if (error is not null) { h.Set(Attr.AriaInvalid, "true"); h.Set(Attr.AriaDescribedBy, name + "-error"); if (state.ClaimFocus()) h.Flag(Attr.Autofocus); }
                foreach (var o in col.Options ?? [])
                {
                    h.Open(Tag.Option); h.Set(Attr.Value, o.Value); if (o.Value == value) h.Flag(Attr.Selected);
                    PartWords.Put(ref h, o.TextKey, o.Text);
                    h.Close(Tag.Option);
                }
                h.Close(Tag.Select);
            }
            else
            {
                h.Open(Tag.Input); h.Class("input"u8); if (col.Kind is LineKind.Number or LineKind.Money) h.Class("num"u8);
                h.Set(Attr.Type, "text"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value); h.AttrT(Attr.AriaLabel, col.LabelKey);
                if (col.Kind is LineKind.Number or LineKind.Money) h.Set(Attr.Inputmode, "decimal");
                if (col.Name == SumColumn) h.Flag(DataSum);
                if (col.MaxLength > 0) h.Set(Attr.Maxlength, col.MaxLength.ToString(CultureInfo.InvariantCulture));
                if (!string.IsNullOrEmpty(col.StartValue)) h.Set(DataStart, col.StartValue);
                if (error is not null) { h.Set(Attr.AriaInvalid, "true"); h.Set(Attr.AriaDescribedBy, name + "-error"); if (state.ClaimFocus()) h.Flag(Attr.Autofocus); }
                h.Close(Tag.Input);
            }
            h.Close(Tag.Div);
        }
        // the controls: without script the tick "remove"; with script the x and the two moves (the stylesheet shows the one or the other)
        h.Open(Tag.Div); h.Class("line-ctl"u8);
        h.Open(Tag.Span); h.Class("line-move"u8);
        WriteSmall(ref h, "lineeditor.up", "up", Ic.Down, off: i == 0);
        WriteSmall(ref h, "lineeditor.down", "down", Ic.Down, off: last);
        h.Close(Tag.Span);
        WriteSmall(ref h, "lineeditor.remove", "x", Ic.X, remove: true);
        h.Open(Tag.Label); h.Class("check"u8); h.Class("line-tick"u8);
        h.Open(Tag.Input); h.Set(Attr.Type, "checkbox"); h.Set(Attr.NameOf, removedName); h.Set(Attr.Value, "1"); if (removed) h.Flag(Attr.Checked); h.Close(Tag.Input);
        h.Open(Tag.Span); h.T("lineeditor.remove_tick"); h.Close(Tag.Span);
        h.Close(Tag.Label);
        h.Close(Tag.Div);
        if (firstError is not null)
        {
            // the first wrong field of the row says what is wrong, in words and with its mark (FORM-02)
            for (var c = 0; c < columns.Length; c++)
            {
                var name = FieldName(prefix, i, columns[c].Name);
                if (state.Error(name) is not { } code) continue;
                var key = "form.error." + code;
                if (!h.Texts.Has(key)) key = "form.error.invalid";
                h.Open(Tag.P); h.Class("field-error"u8); h.Class("ln-error"u8); h.Set(Attr.Id, name + "-error"); Icon.WriteSmall(ref h, Ic.Alert);
                h.Open(Tag.Span); h.T(columns[c].LabelKey); h.Text(": "); h.T(key); h.Close(Tag.Span);
                h.Close(Tag.P);
            }
        }
        h.Close(Tag.Div);
    }

    // a small icon button of a row: type button (it never sends the form); the stylesheet shows it only where script runs
    private static void WriteSmall(ref Html h, string labelKey, string what, string icon, bool remove = false, bool off = false)
    {
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("ghost"u8); h.Class("sm"u8); h.Class("icon-only"u8); h.Class(remove ? "line-x" : what == "up" ? "line-up" : "line-down");
        h.Set(Attr.Type, "button"); h.Set(remove ? DataRemove : DataMove, what); h.AttrT(Attr.AriaLabel, labelKey); h.AttrT(Attr.Title, labelKey);
        if (off) h.Flag(Attr.Disabled);
        Icon.WriteSmall(ref h, icon);
        h.Close(Tag.Button);
    }
}
