namespace Base.Ui;

/// <summary>One category of a <see cref="CategoryPicker"/>: the id the form posts, the name, the id of the parent (a root has none, or one that is not in the list), the colour 0 to 9 (<c>--cat-n</c>) and the symbol of the mark (an icon name of the sprite).</summary>
public readonly record struct PickerItem(string Id, string Name, string? ParentId = null, int Colour = -1, string? Icon = null);

/// <summary>
/// Choose a category from a tree as a page: a plain form that posts to <c>action</c>. Since decision 1102 it is a thin wrapper with no look of its own: a single choice is a <see cref="PickList"/> (a press on a row sends
/// the form), a choice of several a <see cref="CheckTree"/>. New code takes <see cref="PickField"/>, <see cref="PickList"/> or <see cref="CheckTree"/>; this stays for the pages that have it.
/// With <see cref="SearchAction"/> the search is also a plain GET form (<c>?q=</c>): the page answers with the matches as a flat list, each with its parent's name in grey.
/// </summary>
/// <param name="action">Where the choice posts to (a page of the app); it holds the form token.</param>
/// <param name="name">The name of the field: the radio buttons or check boxes post their ids under it (a single choice: one; several: one per ticked row).</param>
/// <param name="items">The categories, flat, in the order the tree shows them (the app leaves out the archived ones).</param>
public sealed class CategoryPicker(string action, string name, IReadOnlyList<PickerItem> items) : IComponent
{
    public const int MaxHits = 60;

    /// <summary>The page's own address for the search (a GET form with the field <c>q</c>): the server finds. Null: from 8 items on the field narrows the items on the page (with script only), see <see cref="Search"/>.</summary>
    public string? SearchAction { get; init; }

    /// <summary>False: no field that narrows the items (a deliberate opt-out; without <see cref="SearchAction"/> only).</summary>
    public bool Search { get; init; } = true;

    /// <summary>What was searched: the tree gives way to the flat list of matches.</summary>
    public string? Query { get; init; }

    /// <summary>The chosen id of a single choice; null for none yet ("No category" is then the chosen row).</summary>
    public string? Value { get; init; }

    /// <summary>The chosen ids of a choice of several.</summary>
    public IReadOnlyList<string> Selected { get; init; } = [];

    public bool Multiple { get; init; }

    /// <summary>A single choice starts with "No category" (the value is empty).</summary>
    public bool AllowNone { get; init; } = true;

    /// <summary>The ids used lately, newest first, shown as chips above the tree of a single choice (at most six); the app keeps them.</summary>
    public IReadOnlyList<string> Recent { get; init; } = [];

    /// <summary>Where "New category" leads (a page of the app); null for no such key.</summary>
    public string? NewHref { get; init; }

    /// <summary>Where "Cancel" leads; null for no such link.</summary>
    public string? CancelHref { get; init; }

    /// <summary>A text key of a check box above the tree ("Always like this"); it posts as <c>always</c>.</summary>
    public string? AlwaysKey { get; init; }
    public bool AlwaysChecked { get; init; }

    /// <summary>Hidden fields that travel with the form (which transaction, where to go back to), as <see cref="TickButton.Fields"/> and <see cref="PostButton.Fields"/>. The search form carries them too, so a search keeps the page's context. A name the picker uses itself (<c>q</c>, <c>always</c>, the field's own name) is not for this.</summary>
    public (string Name, string Value)[] Fields { get; init; } = [];

    /// <summary>The name of the group for a screen reader (a text key).</summary>
    public string TitleKey { get; init; } = "picker.title";

    // the rows of the two lists; after a search the matches stand flat, a child with its parent's name
    private List<PickRow> Rows(string query)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var i in items) names[i.Id] = i.Name;
        var rows = new List<PickRow>(items.Count);
        foreach (var i in items)
        {
            var parent = i.ParentId is { Length: > 0 } p && names.TryGetValue(p, out var n) ? n : null;
            if (query.Length > 0 && !(i.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || (parent?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))) continue;
            rows.Add(new PickRow(i.Id, i.Name, query.Length > 0 ? null : i.ParentId) { Colour = i.Colour, Icon = i.Icon, Sub = query.Length > 0 ? parent : null });
            if (query.Length > 0 && rows.Count == MaxHits) break;
        }
        return rows;
    }

    public void Write(ref Html h)
    {
        var query = Query?.Trim() ?? "";
        var rows = Rows(query);
        h.Use("c/CategoryPicker.css"); PickList.Use(ref h);
        h.Open(Tag.BChoose); h.Class("cp"u8); h.Class("pf-form"u8); if (!Multiple) h.Flag(Attr.Data("pf-submits"));
        if (SearchAction is not null)
        {
            // a form of its own that asks: a GET, what is typed lands in the address
            h.Open(Tag.Form); h.Set(Attr.Method, "get"); h.Set(Attr.Action, SearchAction); h.Set(Attr.Role, "search");
            foreach (var f in Fields) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, f.Name); h.Set(Attr.Value, f.Value); }
            PickRows.Search(ref h, "picker.search", "q", query);
            h.Open(Tag.Button); h.Class("btn"u8); h.Class("ghost"u8); h.Class("cp-find"u8); h.Set(Attr.Type, "submit"); h.T("common.search"); h.Close(Tag.Button);
            h.Close(Tag.Form);
        }

        Form.Begin(ref h, action, "stack");
        foreach (var f in Fields) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, f.Name); h.Set(Attr.Value, f.Value); }
        if (AlwaysKey is not null)
        {
            h.Open(Tag.Label); h.Class("check"u8);
            h.Open(Tag.Input); h.Set(Attr.Type, "checkbox"); h.Set(Attr.NameOf, "always"); if (AlwaysChecked) h.Flag(Attr.Checked);
            h.Open(Tag.Span); h.T(AlwaysKey); h.Close(Tag.Span);
            h.Close(Tag.Label);
        }
        var search = SearchAction is null && Search;
        if (Multiple)
            new CheckTree(name, TitleKey, rows) { Selected = Selected, Titled = false, Search = search, SearchKey = "picker.search", NothingKey = "picker.nothing", Searched = query.Length > 0 }.Write(ref h);
        else
            new PickList(name, rows)
            {
                Value = Value, NoneKey = AllowNone && query.Length == 0 ? "picker.none" : null, Recent = query.Length == 0 ? Recent : [], TitleKey = TitleKey, Search = search, SearchKey = "picker.search",
                NothingKey = "picker.nothing", Searched = query.Length > 0,
            }.Inner(ref h, null);

        h.Open(Tag.Div); h.Class("cp-foot"u8);
        if (NewHref is not null) PickList.Key(ref h, NewHref, "picker.new", Ic.Plus, "ghost", "cp-new", laid: false);
        if (CancelHref is not null) { h.Open(Tag.A); h.Class("btn"u8); h.Class("ghost"u8); h.Set(Attr.Href, CancelHref); h.T("common.cancel"); h.Close(Tag.A); }
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("go"u8); if (!Multiple) h.Class("cp-submit"u8); h.Set(Attr.Type, "submit"); h.T("picker.choose"); h.Close(Tag.Button);
        h.Close(Tag.Div);
        h.Close(Tag.Form);
        h.Close(Tag.BChoose);
    }
}
