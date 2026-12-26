using System.Globalization;

namespace Base.Ui;

/// <summary>One category of a <see cref="CategoryPicker"/>: the id the form posts, the name, the id of the parent (a root has none, or one that is not in the list), the colour 0 to 9 (<c>--cat-n</c>) and the symbol of the mark (an icon name of the sprite).</summary>
public readonly record struct PickerItem(string Id, string Name, string? ParentId = null, int Colour = -1, string? Icon = null);

/// <summary>
/// Choose a category from a tree (<c>pickCategory()</c> of 0.x) as a page: a search field first, the latest used as chips, then the tree (a root and its children, each row with a round mark: the symbol on its category
/// colour), "No category" at the top of a single choice, "New category" last as a link. Every row is a real radio button (one choice) or check box (several) in a plain form that posts to <c>action</c>, so it works without
/// script. With <see cref="SearchAction"/> the search is a plain GET form (<c>?q=</c>): the page answers with the matches as a flat list, each with its parent's name in grey; without it, from 8 items on, the same field narrows the tree with script. Script (<c>CategoryPicker.js</c>) narrows the tree as you type, finishes a
/// single choice at once, ticks a whole subtree when a root is ticked and offers to fold a root; the plain page is the fallback and the same data.
/// <b>Recents</b> were kept in the browser's storage in 0.x; here the app passes them (<see cref="Recent"/>, it knows what was used), so they are the same on every device and there is nothing in the browser.
/// The tree has two levels (a root and its children), as in 0.x.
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

    /// <summary>Where "New category" leads (a page of the app); null for no such row.</summary>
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

    private static readonly Attr DataId = Attr.Data("id"), DataParent = Attr.Data("parent"), DataFold = Attr.Data("fold"), DataUnfold = Attr.Data("unfold"), DataDoneCount = Attr.Data("done-count"),
        DataIcons = Attr.Data("icons"), DataPack = Attr.Data("pack"), DataMultiple = Attr.Data("multiple"), EnterKeyHint = Attr.Of("enterkeyhint");

    private int IndexOf(string? id)
    {
        if (string.IsNullOrEmpty(id)) return -1;
        for (var i = 0; i < items.Count; i++) if (string.Equals(items[i].Id, id, StringComparison.Ordinal)) return i;
        return -1;
    }

    private bool IsRoot(in PickerItem item) => string.IsNullOrEmpty(item.ParentId) || IndexOf(item.ParentId) < 0;

    private bool IsChosen(string id)
    {
        if (!Multiple) return string.Equals(Value, id, StringComparison.Ordinal);
        for (var i = 0; i < Selected.Count; i++) if (string.Equals(Selected[i], id, StringComparison.Ordinal)) return true;
        return false;
    }

    public void Write(ref Html h)
    {
        var query = Query?.Trim() ?? "";
        h.Use("c/CategoryPicker.js");
        h.Open(Tag.BPicker); h.Class("cp"u8); if (Multiple) h.Flag(DataMultiple);
        h.AttrT(DataFold, "picker.fold"); h.AttrT(DataUnfold, "picker.unfold"); h.AttrT(DataDoneCount, "picker.done_count"); h.Set(DataIcons, h.Icons.File); if (h.Icons.Filled) h.Set(DataPack, "filled");

        if (SearchAction is not null)
        {
            // the search is a form of its own that asks: a GET, what is typed lands in the address (the tree cannot be inside it, the choice is a POST)
            h.Open(Tag.Form); h.Class("cp-search"u8); h.Set(Attr.Method, "get"); h.Set(Attr.Action, SearchAction); h.Set(Attr.Role, "search");
            foreach (var f in Fields) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, f.Name); h.Set(Attr.Value, f.Value); }
            WriteField(ref h, "q", query);
            h.Open(Tag.Button); h.Class("btn"u8); h.Class("ghost"u8); h.Class("cp-find"u8); h.Set(Attr.Type, "submit"); h.T("common.search"); h.Close(Tag.Button);
            h.Close(Tag.Form);
        }
        else if (Search && items.Count >= FilterBar.SearchFrom)
        {
            // no address to ask: the field narrows what is here, so it stands in no form (nothing is sent) and only with script
            h.Open(Tag.Div); h.Class("cp-search"u8); h.Class("cp-local"u8);
            WriteField(ref h, null, "");
            h.Close(Tag.Div);
        }

        Form.Begin(ref h, action, "stack");
        foreach (var f in Fields) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, f.Name); h.Set(Attr.Value, f.Value); }
        if (AlwaysKey is not null)
        {
            h.Open(Tag.Label); h.Class("check"u8); h.Class("cp-always"u8);
            h.Open(Tag.Input); h.Set(Attr.Type, "checkbox"); h.Set(Attr.NameOf, "always"); if (AlwaysChecked) h.Flag(Attr.Checked);
            h.Open(Tag.Span); h.T(AlwaysKey); h.Close(Tag.Span);
            h.Close(Tag.Label);
        }

        if (!Multiple && query.Length == 0) WriteRecent(ref h);

        h.Open(Tag.Div); h.Class("cp-list"u8); h.Set(Attr.Role, Multiple ? "group" : "radiogroup"); h.AttrT(Attr.AriaLabel, TitleKey);
        if (!Multiple && AllowNone && query.Length == 0)
        {
            h.Open(Tag.Label); h.Class("cp-row"u8); h.Class("cp-plain"u8); h.Class("cp-none-row"u8);
            h.Open(Tag.Input); h.Class("sr-only"u8); h.Set(Attr.Type, "radio"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, ""); if (string.IsNullOrEmpty(Value)) h.Flag(Attr.Checked);
            h.Open(Tag.Span); h.Class("cp-none"u8); Icon.Write(ref h, Ic.X); h.Close(Tag.Span);
            h.Open(Tag.Span); h.T("picker.none"); h.Close(Tag.Span);
            h.Close(Tag.Label);
        }
        var shown = 0;
        if (query.Length == 0)
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (!IsRoot(items[i])) continue;
                var folds = false;
                foreach (var other in items) if (string.Equals(other.ParentId, items[i].Id, StringComparison.Ordinal)) { folds = true; break; }
                WriteRow(ref h, items[i], child: false, note: null, folds);
                shown++;
                for (var k = 0; k < items.Count; k++)
                    if (string.Equals(items[k].ParentId, items[i].Id, StringComparison.Ordinal)) { WriteRow(ref h, items[k], child: true, note: null); shown++; }
            }
        }
        else
        {
            for (var i = 0; i < items.Count && shown < MaxHits; i++)
            {
                var parent = IndexOf(items[i].ParentId);
                var matches = items[i].Name.Contains(query, StringComparison.OrdinalIgnoreCase) || (parent >= 0 && items[parent].Name.Contains(query, StringComparison.OrdinalIgnoreCase));
                if (!matches) continue;
                WriteRow(ref h, items[i], child: parent >= 0, note: parent >= 0 ? items[parent].Name : null);
                shown++;
            }
        }
        h.Open(Tag.P); h.Class("cp-nothing"u8); if (shown > 0) h.Flag(Attr.Hidden); h.T("picker.nothing"); h.Close(Tag.P);
        if (NewHref is not null)
        {
            h.Open(Tag.A); h.Class("cp-row"u8); h.Class("cp-plain"u8); h.Class("cp-new"u8); h.Set(Attr.Href, NewHref);
            h.Open(Tag.Span); h.Class("cp-none"u8); Icon.Write(ref h, Ic.Plus); h.Close(Tag.Span);
            h.Open(Tag.Span); h.T("picker.new"); h.Close(Tag.Span);
            h.Close(Tag.A);
        }
        h.Close(Tag.Div);

        h.Open(Tag.Div); h.Class("cp-foot"u8);
        if (CancelHref is not null) { h.Open(Tag.A); h.Class("btn"u8); h.Class("ghost"u8); h.Set(Attr.Href, CancelHref); h.T("common.cancel"); h.Close(Tag.A); }
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("go"u8); h.Class("cp-submit"u8); h.Set(Attr.Type, "submit");
        if (Multiple) h.T("picker.done_count", ("n", Selected.Count)); else h.T("picker.choose");
        h.Close(Tag.Button);
        h.Close(Tag.Div);
        h.Close(Tag.Form);
        h.Close(Tag.BPicker);
    }

    private static void WriteField(ref Html h, string? field, string value)
    {
        h.Open(Tag.Div); h.Class("search"u8);
        Icon.Write(ref h, Ic.Search);
        h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Type, "search"); if (field is not null) { h.Set(Attr.NameOf, field); h.Set(Attr.Value, value); }
        h.AttrT(Attr.Placeholder, "picker.search"); h.AttrT(Attr.AriaLabel, "picker.search");
        h.Set(Attr.Autocomplete, "off"); h.Set(EnterKeyHint, "search");
        h.Close(Tag.Div);
    }

    // the six latest, as chips that are radio buttons of the same group (choosing one chooses it in the tree too: they share the name and the value)
    private bool WriteRecent(ref Html h)
    {
        var count = 0;
        for (var r = 0; r < Recent.Count && count < 6; r++) if (IndexOf(Recent[r]) >= 0) count++;
        if (count == 0) return false;
        h.Open(Tag.Div); h.Class("cp-recent"u8);
        h.Open(Tag.Span); h.Class("cp-head"u8); h.T("picker.recent"); h.Close(Tag.Span);
        h.Open(Tag.Div); h.Class("chips"u8);
        var written = 0;
        for (var r = 0; r < Recent.Count && written < 6; r++)
        {
            var i = IndexOf(Recent[r]);
            if (i < 0) continue;
            written++;
            h.Gap(); h.Open(Tag.Label); h.Class("chip"u8);
            h.Open(Tag.Input); h.Class("sr-only"u8); h.Set(Attr.Type, "radio"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, items[i].Id); if (IsChosen(items[i].Id)) h.Flag(Attr.Checked);
            WriteMark(ref h, items[i]);
            h.Open(Tag.Span); h.Text(items[i].Name); h.Close(Tag.Span);
            h.Close(Tag.Label);
        }
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        return true;
    }

    private void WriteRow(ref Html h, in PickerItem item, bool child, string? note, bool folds = false)
    {
        h.Open(Tag.Div); h.Class("cp-row"u8); h.Class(child ? "child"u8 : "root"u8); h.Set(DataId, item.Id); if (child && !string.IsNullOrEmpty(item.ParentId)) h.Set(DataParent, item.ParentId);
        h.Open(Tag.Label); h.Class("cp-choose"u8);
        h.Open(Tag.Input); h.Class("sr-only"u8); h.Set(Attr.Type, Multiple ? "checkbox" : "radio"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, item.Id); if (IsChosen(item.Id)) h.Flag(Attr.Checked);
        if (Multiple) { h.Open(Tag.Span); h.Class("cp-tick"u8); h.Set(Attr.AriaHidden, "true"); Icon.WriteSmall(ref h, Ic.Check); h.Close(Tag.Span); }
        WriteMark(ref h, item);
        h.Open(Tag.Span); h.Class("cp-name"u8);
        h.Open(Tag.Span); h.Text(item.Name); h.Close(Tag.Span);
        if (note is not null) { h.Open(Tag.Span); h.Class("cp-path"u8); h.Text(note); h.Close(Tag.Span); }
        h.Close(Tag.Span);
        h.Close(Tag.Label);
        if (folds)
        {
            // the fold of a root with children, written finished (decision 878): drawn with script only; CategoryPicker.js wires it
            var label = h.Plain("picker.fold").Replace("{name}", item.Name.ToLowerInvariant(), StringComparison.Ordinal);
            h.Open(Tag.Button); h.Class("btn"u8); h.Class("ghost"u8); h.Class("icon-only"u8); h.Class("cp-fold"u8); h.Set(Attr.Type, "button"); h.Set(Attr.AriaLabel, label);
            Icon.WriteSmall(ref h, Ic.Down);
            h.Close(Tag.Button);
        }
        h.Close(Tag.Div);
    }

    // the round mark (an avatar of 0.x): the symbol on the category's colour, else the first letter of the name
    private static void WriteMark(ref Html h, in PickerItem item)
    {
        h.Open(Tag.Span); h.Class("avatar"u8);
        if (item.Colour is >= 0 and <= 9) { h.Class("cat-" + item.Colour.ToString(CultureInfo.InvariantCulture)); h.Class("cat-soft"u8); }
        h.Set(Attr.AriaHidden, "true");
        if (item.Icon is not null) Icon.WriteSmall(ref h, item.Icon);
        else if (item.Name.Length > 0) h.Text(item.Name.AsSpan(0, StringInfo.GetNextTextElementLength(item.Name)));
        h.Close(Tag.Span);
    }
}
