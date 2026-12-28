namespace Base.Ui;

/// <summary>
/// A row of a <see cref="CheckList"/>: the value its box posts, its words (a text key, or a text of the data) and whether it starts ticked. <paramref name="Sub"/> (a second line), <paramref name="End"/> (an amount or value at the
/// end, words of the data) and <paramref name="Icon"/> (a lead tile) make it a rich row, the rows of a pick dialog; all three are optional.
/// </summary>
public readonly record struct CheckRow(string Value, string? TextKey, bool On = false, string? Text = null, string? Sub = null, string? End = null, string? Icon = null)
{
    /// <summary>A category colour, 0 to 9 (<c>--cat-N</c>), for the icon tile and the spark of the row; null (the default): the colours as before.</summary>
    public int? Cat { get; init; }

    /// <summary>The values of a small line (a <see cref="Ui.Spark"/>) at the end of the row, before <paramref name="End"/> when there is one; it is decoration, so <paramref name="Sub"/> says what it shows. null or empty: none.</summary>
    public IReadOnlyList<double>? Spark { get; init; }
}

/// <summary>
/// Several rows with a check box each, in a form with other fields (the table's selection, but for a form): the boxes share ONE name, so the post carries every ticked value (<see cref="FormData.GetAll"/>). After a failed post the boxes show what
/// was ticked, and an error of the name stands under the list like every other control's (FORM-02). Real check boxes in a group: it works without script, and with a keyboard and a screen reader.
/// With <see cref="Single"/> the rows are radio buttons of one name: ONE row is chosen (the pick dialog of a booking, a person), <see cref="ReadOne"/> reads it; the same rows, the same look, no second part.
/// </summary>
public sealed class CheckList(string name, string labelKey, FormState state, CheckRow[] rows) : IComponent
{
    /// <summary>
    /// The ticked values of a posted group, each checked against the rows that were offered: the values in the order of the rows, once each. A posted value that no row has is no tick (<see cref="TryRead"/> says so).
    /// </summary>
    public static IReadOnlyList<string> Read(FormData form, string name, IReadOnlyList<CheckRow> allowed)
    {
        var posted = form.GetAll(name);
        var ticked = new List<string>(posted.Count);
        for (var i = 0; i < allowed.Count; i++)
            for (var k = 0; k < posted.Count; k++)
                if (posted[k] == allowed[i].Value) { ticked.Add(allowed[i].Value); break; }
        return ticked;
    }

    /// <summary>The same, and false when a value was posted that no row offers (a forged form): the page answers it as a wrong field.</summary>
    public static bool TryRead(FormData form, string name, IReadOnlyList<CheckRow> allowed, out IReadOnlyList<string> ticked)
    {
        ticked = Read(form, name, allowed);
        return ticked.Count == form.GetAll(name).Distinct().Count();
    }

    /// <summary>The chosen value of a posted single choice (<see cref="Single"/>): the first posted value that a row offers, else null (nothing chosen, or a forged value).</summary>
    public static string? ReadOne(FormData form, string name, IReadOnlyList<CheckRow> allowed)
    {
        foreach (var posted in form.GetAll(name))
            for (var i = 0; i < allowed.Count; i++)
                if (posted == allowed[i].Value) return posted;
        return null;
    }

    /// <summary>ONE row is chosen: the rows are radio buttons that share the name (a list of rows to pick from, as in a pick dialog) instead of check boxes. The post carries the one value; read it with <see cref="ReadOne"/>.</summary>
    public bool Single { get; init; }

    /// <summary>
    /// One press chooses and sends (decision 1031): each row is a key of the form that posts its value under the list's name, the row that is <see cref="CheckRow.On"/> has a check at its end. No box, no save key and no visible label (the title of
    /// the sheet or dialog says what is chosen); works without script. Read it with <see cref="ReadOne"/>. Several rows may be on: the page then turns the pressed one over. Only plain rows (words).
    /// </summary>
    public bool AtOnce { get; init; }

    private void WriteAtOnce(ref Html h)
    {
        h.Use("c/CheckAtOnce.css");
        h.Open(Tag.Div); h.Class("once-rows"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, labelKey);
        foreach (var r in rows)
        {
            h.Open(Tag.Button); h.Class("once-row"u8); h.Set(Attr.Type, "submit"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, r.Value); if (r.On) h.Set(Attr.AriaCurrent, "true");
            h.Open(Tag.Span); PartWords.Put(ref h, r.TextKey, r.Text); h.Close(Tag.Span);
            if (r.On) Icon.Write(ref h, Ic.Check);
            h.Close(Tag.Button);
        }
        h.Close(Tag.Div);
    }

    /// <summary>The rows stand beside each other, as many as there is room for, and a long list scrolls in itself: many short rows (the seasons of a series) in a dialog.</summary>
    public bool Beside { get; init; }

    /// <summary>The id of the group, when one page writes two lists of the same name (the same filter in a bar and in a sheet); default <c>f-name</c>.</summary>
    public string? Id { get; init; }

    public void Write(ref Html h)
    {
        if (AtOnce) { WriteAtOnce(ref h); return; }
        var error = state.Error(name);
        var id = Id ?? "f-" + name;
        FieldFrame.Begin(ref h, error);
        h.Open(Tag.Span); h.Class("field-label"u8); h.T(labelKey); h.Close(Tag.Span);
        h.Open(Tag.Div); h.Class("check-rows"u8); if (Beside) h.Class("beside"u8); h.Set(Attr.Id, id); h.Set(Attr.Role, Single ? "radiogroup" : "group"); h.AttrT(Attr.AriaLabel, labelKey);
        FieldFrame.Described(ref h, id, null, error);
        var owns = state.Owns(h.FormId);
        for (var i = 0; i < rows.Length; i++)
        {
            ref readonly var r = ref rows[i];
            var on = r.On;
            if (owns) { on = false; var entered = state.ValuesIn(h.FormId, name, null); for (var k = 0; k < entered.Count; k++) if (entered[k] == r.Value) { on = true; break; } }
            var spark = r.Spark is { Count: > 0 };
            var rich = r.Sub is not null || r.End is not null || r.Icon is not null || spark;
            if (r.Cat is < 0 or > 9) throw new ArgumentOutOfRangeException(nameof(rows), "A category colour is 0 to 9.");
            if (spark || r.Cat is not null) h.Use("c/CheckRowExtra.css");
            h.Open(Tag.Label); h.Class("check"u8); if (Single) h.Class("single"u8); if (rich) h.Class("pick"u8); if (r.Cat is { } cat) h.Class(PartWords.Category(cat));
            h.Open(Tag.Input); h.Set(Attr.Type, Single ? "radio" : "checkbox"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, r.Value); if (on) h.Flag(Attr.Checked);
            if (i == 0 && error is not null && state.ClaimFocus()) h.Flag(Attr.Autofocus);
            if (!rich) { h.Open(Tag.Span); PartWords.Put(ref h, r.TextKey, r.Text); h.Close(Tag.Span); }
            else
            {
                if (r.Icon is not null) { h.Open(Tag.Span); h.Class("dot"u8); Icon.WriteSmall(ref h, r.Icon); h.Close(Tag.Span); }
                h.Open(Tag.Span); h.Class("g"u8);
                h.Open(Tag.Span); h.Class("rn"u8); PartWords.Put(ref h, r.TextKey, r.Text); h.Close(Tag.Span);
                if (r.Sub is not null) { h.Open(Tag.Span); h.Class("rm"u8); h.Text(r.Sub); h.Close(Tag.Span); }
                h.Close(Tag.Span);
                if (spark) { h.Open(Tag.Span); h.Class("pick-spark"u8); new Base.Ui.Spark(r.Spark!) { Cat = r.Cat }.Write(ref h); h.Close(Tag.Span); }
                if (r.End is not null) Money.Write(ref h, r.End);
            }
            h.Close(Tag.Label);
        }
        h.Close(Tag.Div);
        FieldFrame.End(ref h, id, null, error);
    }
}
