namespace Base.Ui;

/// <summary>
/// The field that chooses one of many things, the same for a category, an account and a contract: it shows the chosen row with its sign, and a press opens a window with the <see cref="PickList"/>. The window stands in the
/// form, so what is chosen is sent like any other field, under <c>name</c>. Without script the choices stand open under the label as radio buttons.
/// </summary>
/// <param name="name">The field's name; one field of a name on a page.</param>
/// <param name="labelKey">The label and the title of the window (a text key).</param>
/// <param name="state">The form's state: what was typed wins over <see cref="Start"/>, and the field's error shows under it.</param>
/// <param name="rows">The choices, flat, in the order the list shows them.</param>
public sealed class PickField(string name, string labelKey, FormState state, IReadOnlyList<PickRow> rows) : IComponent
{
    /// <summary>The chosen id before anything was typed.</summary>
    public string Start { get; init; } = "";
    /// <inheritdoc cref="PickList.NoneKey"/>
    public string? NoneKey { get; init; }
    public string NoneIcon { get; init; } = Ic.X;
    /// <inheritdoc cref="PickList.Recent"/>
    public IReadOnlyList<string> Recent { get; init; } = [];
    /// <summary>Where a new one is made: a key at the foot of the window.</summary>
    public string? NewHref { get; init; }
    public string NewKey { get; init; } = "picklist.new";
    /// <inheritdoc cref="PickList.Source"/>
    public string? Source { get; init; }
    public string? HintKey { get; init; }

    public void Write(ref Html h)
    {
        PickList.Use(ref h);
        var chosen = state.Value(name, Start);
        var now = rows.FirstOrDefault(r => r.Id == chosen && r.Choosable);
        if (now is null) chosen = "";
        var error = state.Error(name);
        var label = "pf-" + name;
        h.Open(Tag.BChoose); h.Class("pf"u8); h.Class("field"u8);
        h.Open(Tag.Span); h.Class("field-label"u8); h.Set(Attr.Id, label); h.T(labelKey); h.Close(Tag.Span);
        h.Open(Tag.Button); h.Class("pf-key"u8); h.Set(Attr.Type, "button"); h.Flag(Attr.Data("pf-open")); h.Set(Attr.AriaHasPopup, "dialog"); h.Set(Attr.AriaLabelledBy, label + " " + label + "-now"); if (error is not null) h.Set(Attr.AriaInvalid, "true");
        h.Open(Tag.Span); h.Class("pf-now"u8); h.Set(Attr.Id, label + "-now");
        if (now is not null)
        {
            // a row under one that can be chosen says which: "Bakery, Food"
            var parent = rows.FirstOrDefault(r => r.Id == now.ParentId && r.Choosable);
            PickRows.Sign(ref h, PickRows.Closed(now, rows.FirstOrDefault(r => r.Id == now.ParentId)));
            PickRows.Name(ref h, now.Name, parent?.Name ?? now.Sub);
        }
        else if (NoneKey is not null) PickList.None(ref h, NoneKey, NoneIcon);
        else { h.Open(Tag.Span); h.Class("pf-name"u8); h.Class("pf-empty"u8); h.T("picklist.choose"); h.Close(Tag.Span); }
        h.Close(Tag.Span);
        Icon.WriteSmall(ref h, Ic.Down);
        h.Close(Tag.Button);
        if (error is not null) { h.Open(Tag.P); h.Class("field-error"u8); Icon.WriteSmall(ref h, Ic.Alert); h.Open(Tag.Span); h.T(FieldFrame.ErrorKey(in h, error)); h.Close(Tag.Span); h.Close(Tag.P); }
        else if (HintKey is not null) { h.Open(Tag.P); h.Class("field-hint"u8); h.T(HintKey); h.Close(Tag.P); }

        h.Open(Tag.Dialog); h.Class("sheet"u8); h.Class("blocking"u8); h.Class("size-l"u8); h.Class("pf-win"u8); h.Set(Attr.AriaLabelledBy, label + "-title");
        h.Open(Tag.Div); h.Class("sheet-head"u8);
        h.Open(Tag.H2); h.Class("sheet-title"u8); h.Set(Attr.Id, label + "-title"); h.T(labelKey); h.Close(Tag.H2);
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("ghost"u8); h.Class("icon-only"u8); h.Set(Attr.Type, "button"); h.Flag(Attr.Data("pf-close")); h.AttrT(Attr.AriaLabel, "common.close"); Icon.WriteSmall(ref h, Ic.X); h.Close(Tag.Button);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("sheet-body"u8); h.Class("pf-body"u8);
        new PickList(name, rows) { Value = chosen, NoneKey = NoneKey, NoneIcon = NoneIcon, Recent = Recent, Source = Source }.Inner(ref h, label + "-title");
        h.Close(Tag.Div);
        if (NewHref is not null)
        {
            h.Open(Tag.Div); h.Class("sheet-foot"u8);
            h.Open(Tag.Div); h.Class("sheet-foot-end"u8); PickList.Key(ref h, NewHref, NewKey, Ic.Plus, "go", "pf-new", Source is not null); h.Close(Tag.Div);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Dialog);
        h.Close(Tag.BChoose);
    }
}
