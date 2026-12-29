using System.Globalization;

namespace Base.Ui;

/// <summary>
/// The field that chooses several of many things (accounts under their banks): closed it shows the signs and names of the chosen rows (three, then "+2") or <see cref="NoneKey"/>, and a press opens the window of the
/// <see cref="PickField"/> with a <see cref="CheckTree"/> in it: the same rows and signs, a check box each, a heading's box for its group, "clear all" and "apply" at the foot; closed any other way, nothing changes.
/// With nothing ticked "apply" says <see cref="NoneKey"/> (where the app gave one) instead of the count 0.
/// Every ticked box posts its id under <c>name</c> (a heading that cannot be chosen posts nothing; one that can is posted while any row under it is ticked). A chosen row that can no longer be chosen
/// (<see cref="PickRow.Choosable"/> false with nothing under it, or an id that is not among the rows) stays ticked and says so. Without script the choices stand open under the label as check boxes.
/// </summary>
/// <param name="name">The field's name; one field of a name on a page.</param>
/// <param name="labelKey">The label and the title of the window (a text key).</param>
/// <param name="state">The form's state: what was sent wins over <see cref="Start"/>, and the field's error shows under it.</param>
/// <param name="rows">The choices, flat, in the order the list shows them.</param>
public sealed class PickManyField(string name, string labelKey, FormState state, IReadOnlyList<PickRow> rows) : IComponent
{
    /// <summary>The chosen ids before anything was sent.</summary>
    public IReadOnlyList<string> Start { get; init; } = [];
    /// <summary>What the closed field says while nothing is chosen (a text key): "All accounts".</summary>
    public string NoneKey { get; init; } = Default;
    public string? HintKey { get; init; }
    /// <summary>Where a new one is made: a key under the list, as in <see cref="PickField.NewHref"/>.</summary>
    public string? NewHref { get; init; }
    public string NewKey { get; init; } = "picklist.new";
    /// <summary>The page of the app that writes these rows anew (a page whose content is a <see cref="CheckTree"/> of them), read after one was made over the window: what was ticked and typed stays and the new one is ticked. The page that saves a new one redirects to an address with <c>?made=&lt;id&gt;</c>. Without it the key is a plain link.</summary>
    public string? Source { get; init; }

    private const int Shown = 3;
    private const string Default = "picklist.choose";

    public void Write(ref Html h)
    {
        PickList.Use(ref h);
        var chosen = state.ValuesIn(h.FormId, name, Start).Where(id => id.Length > 0).ToHashSet(StringComparer.Ordinal);
        var (list, gone) = Offered(ref h, chosen);
        var (top, under) = PickRows.Tree(list);
        var roots = top.ToList();
        var ticked = new List<PickRow>();
        void Take(PickRow r)
        {
            if (r.Choosable && CheckTree.Ticked(r, under, chosen, chosen).On) ticked.Add(r);
            foreach (var k in under[r.Id]) Take(k);
        }
        foreach (var r in roots) Take(r);

        var error = state.Error(name);
        var label = "pf-" + name;
        h.Open(Tag.BChoose); h.Class("pf"u8); h.Class("field"u8); h.Flag(Attr.Data("pf-many"));
        if (Source is not null) { h.Set(Attr.Data("pf-source"), Source); h.Set(Attr.Data("pf-name"), name); }
        h.Open(Tag.Span); h.Class("field-label"u8); h.Set(Attr.Id, label); h.T(labelKey); h.Close(Tag.Span);
        h.Open(Tag.Button); h.Class("pf-key"u8); h.Set(Attr.Type, "button"); h.Flag(Attr.Data("pf-open")); h.Set(Attr.AriaHasPopup, "dialog"); h.Set(Attr.AriaLabelledBy, label + " " + label + "-now"); if (error is not null) h.Set(Attr.AriaInvalid, "true");
        h.Open(Tag.Span); h.Class("pf-now"u8); h.Set(Attr.Id, label + "-now");
        foreach (var r in ticked.Take(Shown))
        {
            h.Open(Tag.Span); h.Class("pf-one"u8);
            if (gone.Contains(r.Id)) Mark(ref h);
            PickRows.Sign(ref h, PickRows.Closed(r, list.FirstOrDefault(p => p.Id == r.ParentId)));
            PickRows.Name(ref h, r.Name, null);
            h.Close(Tag.Span);
        }
        h.Open(Tag.Span); h.Class("pf-more"u8); if (ticked.Count <= Shown) h.Flag(Attr.Hidden); h.Text("+" + Math.Max(0, ticked.Count - Shown).ToString(CultureInfo.InvariantCulture)); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("pf-empty"u8); if (ticked.Count > 0) h.Flag(Attr.Hidden); h.T(NoneKey); h.Close(Tag.Span);
        if (gone.Count > 0) { h.Open(Tag.Span); h.Flag(Attr.Data("pf-gone")); h.Flag(Attr.Hidden); Mark(ref h); h.Close(Tag.Span); }      // the script copies it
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
        h.Open(Tag.Div); h.Class("sheet-body"u8); h.Class("pf-body"u8); if (roots.Count > 11) h.Class("long"u8);
        new CheckTree(name, labelKey, list) { Selected = [.. chosen], Titled = false, Gone = gone, OpenTicked = true }.Write(ref h);
        if (NewHref is not null) PickList.Key(ref h, NewHref, NewKey, Ic.Plus, "neutral", "pf-new", Source is not null);      // not at the foot: beside "clear all" and "apply" a phone has no room for it; quiet: "apply" is the key of this window
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("sheet-foot"u8);
        h.Open(Tag.Div); h.Class("sheet-foot-start"u8);
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("ghost"u8); h.Set(Attr.Type, "button"); h.Flag(Attr.Data("pf-clear")); h.T("picklist.clear"); h.Close(Tag.Button);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("sheet-foot-end"u8);
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("go"u8); h.Set(Attr.Type, "button"); h.Flag(Attr.Data("pf-apply"));
        h.Open(Tag.Span); h.T("picklist.apply"); h.Close(Tag.Span);
        var says = NoneKey != Default;      // words of its own for "none": the key says them in the place of the count 0
        h.Open(Tag.Span); h.Flag(Attr.Data("pf-count")); if (says && ticked.Count == 0) h.Flag(Attr.Hidden); h.Text(ticked.Count.ToString(CultureInfo.InvariantCulture)); h.Close(Tag.Span);
        if (says) { h.Open(Tag.Span); h.Flag(Attr.Data("pf-none")); if (ticked.Count > 0) h.Flag(Attr.Hidden); h.T(NoneKey); h.Close(Tag.Span); }
        h.Close(Tag.Button);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Close(Tag.Dialog);
        h.Close(Tag.BChoose);
    }

    private static void Mark(ref Html h)
    {
        Icon.WriteSmall(ref h, Ic.Alert);
        h.Open(Tag.Span); h.Class("sr-only"u8); h.T("picklist.gone"); h.Close(Tag.Span);
    }

    // the rows the window offers, and the ids among them that are only there because they are chosen
    private (List<PickRow> Rows, HashSet<string> Gone) Offered(ref Html h, HashSet<string> chosen)
    {
        var list = rows.ToList();
        var gone = new HashSet<string>(StringComparer.Ordinal);
        var known = rows.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        // what cannot be chosen and holds nothing is left out, unless it is chosen; a heading that loses all its rows goes the same way
        while (true)
        {
            var heads = list.Select(r => r.ParentId).ToHashSet(StringComparer.Ordinal);
            if (list.RemoveAll(r => !r.Choosable && !heads.Contains(r.Id) && !chosen.Contains(r.Id)) == 0) break;
        }
        var holding = list.Select(r => r.ParentId).ToHashSet(StringComparer.Ordinal);
        for (var i = 0; i < list.Count; i++)
        {
            var r = list[i];
            if (r.Choosable || holding.Contains(r.Id)) continue;
            gone.Add(r.Id);
            list[i] = r with { Choosable = true, Sub = h.Plain("picklist.gone") };
        }
        foreach (var id in chosen.Where(id => !known.Contains(id)).Order(StringComparer.Ordinal))
        {
            gone.Add(id);
            list.Add(new PickRow(id, h.Plain("picklist.gone")) { Icon = Ic.Alert });
        }
        return (list, gone);
    }
}
