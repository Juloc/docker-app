namespace Base.Ui;

/// <summary>A row of a <see cref="CheckList"/>: the value its box posts, its words (a text key, or a text of the data) and whether it starts ticked.</summary>
public readonly record struct CheckRow(string Value, string? TextKey, bool On = false, string? Text = null);

/// <summary>
/// Several rows with a check box each, in a form with other fields (the table's selection, but for a form): the boxes share ONE name, so the post carries every ticked value (<see cref="FormData.GetAll"/>). After a failed post the boxes show what
/// was ticked, and an error of the name stands under the list like every other control's (FORM-02). Real check boxes in a group: it works without script, and with a keyboard and a screen reader.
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

    /// <summary>The id of the group, when one page writes two lists of the same name (the same filter in a bar and in a sheet); default <c>f-name</c>.</summary>
    public string? Id { get; init; }

    public void Write(ref Html h)
    {
        var error = state.Error(name);
        var id = Id ?? "f-" + name;
        FieldFrame.Begin(ref h, error);
        h.Open(Tag.Span); h.Class("field-label"u8); h.T(labelKey); h.Close(Tag.Span);
        h.Open(Tag.Div); h.Set(Attr.Id, id); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, labelKey);
        FieldFrame.Described(ref h, id, null, error);
        var owns = state.Owns(h.FormId);
        for (var i = 0; i < rows.Length; i++)
        {
            ref readonly var r = ref rows[i];
            var on = r.On;
            if (owns) { on = false; var entered = state.ValuesIn(h.FormId, name, null); for (var k = 0; k < entered.Count; k++) if (entered[k] == r.Value) { on = true; break; } }
            h.Open(Tag.Label); h.Class("check"u8);
            h.Open(Tag.Input); h.Set(Attr.Type, "checkbox"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, r.Value); if (on) h.Flag(Attr.Checked);
            if (i == 0 && error is not null && state.ClaimFocus()) h.Flag(Attr.Autofocus);
            h.Open(Tag.Span); PartWords.Put(ref h, r.TextKey, r.Text); h.Close(Tag.Span);
            h.Close(Tag.Label);
        }
        h.Close(Tag.Div);
        FieldFrame.End(ref h, id, null, error);
    }
}
