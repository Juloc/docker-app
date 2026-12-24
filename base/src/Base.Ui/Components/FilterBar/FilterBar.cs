namespace Base.Ui;

/// <summary>The kinds of filter a <see cref="FilterBar"/> holds: a choice from a list (a dropdown), a range of two dates, a yes or no, and several choices from a list of check boxes.</summary>
public enum FilterKind { Select, Range, Toggle, Multi }

/// <summary>
/// One filter of a <see cref="FilterBar"/>: its kind, its name(s) in the address, its words (a text key) and what is chosen now (the page reads that from its own address). Made with the four factories; a filter
/// is <see cref="Active"/> when something is chosen that changes the list.
/// </summary>
public sealed class FilterItem
{
    public FilterKind Kind { get; private init; }
    public string Name { get; private init; } = "";
    public string Name2 { get; private init; } = "";
    public string LabelKey { get; private init; } = "";
    public Choice[] Choices { get; private init; } = [];
    public CheckRow[] Rows { get; private init; } = [];
    public string Value { get; private init; } = "";
    public string Value2 { get; private init; } = "";
    public bool On { get; private init; }

    /// <summary>For a <see cref="FilterKind.Select"/>: the value that means "no filter" ("all"); the value of the address once the filter is taken off. Empty: the filter is dropped from the address.</summary>
    public string Neutral { get; private init; } = "";

    /// <summary>A choice from a list. <paramref name="value"/> is the chosen value (empty: none); <paramref name="neutral"/> is the one that filters nothing.</summary>
    public static FilterItem Select(string name, string labelKey, Choice[] choices, string value, string neutral = "") =>
        new() { Kind = FilterKind.Select, Name = name, LabelKey = labelKey, Choices = choices, Value = value, Neutral = neutral };

    /// <summary>A range of two days, each an ISO date (<c>2026-12-31</c>) or empty.</summary>
    public static FilterItem Range(string fromName, string toName, string labelKey, string from, string to) =>
        new() { Kind = FilterKind.Range, Name = fromName, Name2 = toName, LabelKey = labelKey, Value = from, Value2 = to };

    /// <summary>A yes or no: the box posts <c>1</c> when ticked.</summary>
    public static FilterItem Toggle(string name, string labelKey, bool on) => new() { Kind = FilterKind.Toggle, Name = name, LabelKey = labelKey, On = on };

    /// <summary>Several choices (check boxes that share the name); <see cref="CheckRow.On"/> says which are chosen.</summary>
    public static FilterItem Multi(string name, string labelKey, CheckRow[] rows) => new() { Kind = FilterKind.Multi, Name = name, LabelKey = labelKey, Rows = rows };

    /// <summary>Several choices from a list of <see cref="Choice"/>s (the same as the check-box rows): <paramref name="chosen"/> holds the values that are on; the address repeats the name once per value.</summary>
    public static FilterItem Multi(string name, string labelKey, Choice[] choices, IReadOnlyCollection<string> chosen)
    {
        var rows = new CheckRow[choices.Length];
        for (var i = 0; i < rows.Length; i++) rows[i] = new CheckRow(choices[i].Value, choices[i].Text is null ? choices[i].TextKey : null, chosen.Contains(choices[i].Value), choices[i].Text);
        return Multi(name, labelKey, rows);
    }

    public bool Active => Kind switch
    {
        FilterKind.Select => Value.Length > 0 && Value != Neutral,
        FilterKind.Range => Value.Length > 0 || Value2.Length > 0,
        FilterKind.Toggle => On,
        _ => Rows.Any(r => r.On),
    };

    /// <summary>The name and value pairs this filter puts into the address (what is chosen, also a choice that filters nothing, so a link keeps it).</summary>
    internal IEnumerable<(string Name, string Value)> Pairs()
    {
        switch (Kind)
        {
            case FilterKind.Select: if (Value.Length > 0) yield return (Name, Value); break;
            case FilterKind.Range:
                if (Value.Length > 0) yield return (Name, Value);
                if (Value2.Length > 0) yield return (Name2, Value2);
                break;
            case FilterKind.Toggle: if (On) yield return (Name, "1"); break;
            default: foreach (var r in Rows) if (r.On) yield return (Name, r.Value); break;
        }
    }
}

/// <summary>
/// The bar above a list with real filters (decision of 19 Dec, from the owner: "a filter can be a combobox, a check box, a date and so on"): ONE row that holds the search field first, then the controls (a choice, a range of
/// two dates, a yes or no, several choices in a dropdown with check boxes) and "Apply". It is a form with method get, so every filter lives in the address, a reload shows the same list and it works without
/// script (PAGE-01); each link (the x of an active filter) is the address without it and keeps <see cref="Keep"/> (a sort and so on). The controls are the kit's own (<see cref="FormSelect"/>, <see cref="FormControl"/>
/// with a date, <see cref="FormCheck"/>), white and raised on the page (no row behind them); every control says what it is inside itself ("State: All", "Due: any", the search by its placeholder; a screen reader keeps a real, visually hidden label; the phone's sheet keeps the labels above). The controls shrink to a smallest width each; when even those do not fit the width
/// of the bar itself (a container query on the bar, so a side panel counts too) the row becomes the phone mode: the search stays, the controls hide behind one "Filter (n)" button that opens a bottom sheet with the same
/// controls, and the active filters show as chips under the bar. With script every change applies at once (<c>FilterBar.js</c>: a choice, a date, the box, a list of choices when it closes, the search after a pause
/// of 400 ms or Enter); "Apply" exists only without script (the stylesheet draws it there, the form is the same GET form). With at most two filters they stand in the line from 640 px on (else from 900). Under 640 px of its own width the bar is one line:
/// the search takes all the room and "Filter" is a round symbol key with the count of the chosen filters as a badge. The controls are written finished by the server: nothing changes after the page has loaded (decision 878).
/// </summary>
/// <param name="labelKey">The name of the bar for a screen reader (a text key).</param>
/// <param name="path">Where the form asks: the path of the list page.</param>
/// <param name="filters">The filters, in the order they stand.</param>
public sealed class FilterBar(string labelKey, string path, FilterItem[] filters) : IComponent, IFilterHead, IMarksFrame
{
    PageMarks IMarksFrame.Marks => PageMarks.Search;

    private const string SheetId = "filter-sheet";

    /// <summary>From this many options a list of several choices has a search field on top.</summary>
    internal const int SearchFrom = 8;

    internal string Path => path;
    internal FilterItem[] Filters => filters;

    public string SearchName { get; init; } = "q";
    public string SearchValue { get; init; } = "";
    public string? SearchPlaceholderKey { get; init; }
    public string SearchLabelKey { get; init; } = "common.search";

    /// <summary>False for a bar of filters alone, without a search field.</summary>
    public bool HasSearch { get; init; } = true;

    /// <summary>From this many filters on a bar that is narrower than 900 px folds them behind "Filter"; with fewer they stand in the line while it is at least 640 px wide.</summary>
    private const int Few = 2;

    /// <summary>The other parts of the address (a sort, the look) that every link and the form keep.</summary>
    public IReadOnlyList<(string Name, string Value)> Keep { get; init; } = [];

    /// <summary>True when the search or a filter is on (a table whose rows are none then keeps this bar and says "No matches").</summary>
    public bool Filtered => SearchValue.Length > 0 || ActiveCount() > 0;

    /// <summary>The address of the list without the search and the filters; what <see cref="Keep"/> holds stays.</summary>
    public string ResetHref => Address(noSearch: true, noFilters: true);

    /// <summary>The switch between forms of this list, at the end of the row (opt-in). The bar keeps its value in every link and in the form, so it is not in <see cref="Keep"/>.</summary>
    public ViewSwitch? Views { get; init; }

    /// <summary>
    /// The bar as the strip of a list that is no table (opt-in): on a computer a set-in tray with white raised controls, as the strip of an explorer table. Below 900 px the row is not in the page: the search and the filters are two keys of the
    /// phone's top bar (the page's own child, so the frame finds it), the search opens under the bar and the filters open their sheet, with the number of the active ones at the key.
    /// </summary>
    public bool Strip { get; init; }

    /// <summary>What the phone's bar shows of a strip: the key that opens the sheet of the filters, with the number of the active ones (the search key is the frame's own).</summary>
    internal Toolbar PhoneKeys() => new(labelKey, path) { Filters = filters.Length == 0 ? [] : [new ToolbarFilter("#" + SheetId, "filterbar.title", Ic.Sliders, ActiveCount())] };

    private int ActiveCount() { var n = 0; foreach (var f in filters) if (f.Active) n++; return n; }

    /// <summary>The address of this list: the kept parts, the search and the filters; with <paramref name="without"/> left out (a filter taken off), or without the search (<paramref name="noSearch"/>).</summary>
    private string Address(FilterItem? without = null, bool noSearch = false, string? more = null, bool noFilters = false, string? view = null)
    {
        var parts = new List<string>(8);
        foreach (var (n, v) in Keep) parts.Add(Esc(n, v));
        if (Views is not null) parts.Add(Esc(Uri.EscapeDataString(Views.Name), view ?? Views.Current));
        if (!noSearch && SearchValue.Length > 0) parts.Add(Esc(SearchName, SearchValue));
        foreach (var f in noFilters ? [] : filters)
        {
            if (f == without) { if (f.Kind == FilterKind.Select && f.Neutral.Length > 0) parts.Add(Esc(f.Name, f.Neutral)); continue; }
            foreach (var (n, v) in f.Pairs()) parts.Add(Esc(n, v));
        }
        if (more is not null) parts.Add(more);
        return parts.Count == 0 ? path : path + "?" + string.Join('&', parts);
    }

    private static string Esc(string name, string value) => name + "=" + Uri.EscapeDataString(value);

    private static void Hidden(ref Html h, string name, string value) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value); }

    /// <summary>The words of an active filter ("State: Open", "Due: From 2026-12-01", "Created: This week, Older"), plain; the writer encodes them.</summary>
    private static string Words(ref Html h, FilterItem f)
    {
        var label = h.Plain(f.LabelKey);
        switch (f.Kind)
        {
            case FilterKind.Select:
                foreach (var c in f.Choices) if (c.Value == f.Value) return label + ": " + (c.Text ?? h.Plain(c.TextKey));
                return label + ": " + f.Value;
            case FilterKind.Range:
                var range = f.Value.Length > 0 && f.Value2.Length > 0 ? f.Value + " – " + f.Value2
                    : f.Value.Length > 0 ? h.Plain("filterbar.from").Replace("{v}", f.Value, StringComparison.Ordinal) : h.Plain("filterbar.until").Replace("{v}", f.Value2, StringComparison.Ordinal);
                return label + ": " + range;
            case FilterKind.Toggle: return label;
            default:
                var words = new List<string>(f.Rows.Length);
                foreach (var r in f.Rows) if (r.On) words.Add(r.Text ?? h.Plain(r.TextKey!));
                return label + ": " + string.Join(", ", words);
        }
    }

    private ToolbarChip[] ActiveChips(ref Html h)
    {
        var chips = new List<ToolbarChip>(filters.Length);
        foreach (var f in filters) if (f.Active) chips.Add(new ToolbarChip(Words(ref h, f), Address(f)));
        return [.. chips];
    }

    /// <summary>What both forms carry along unseen: the kept parts and the chosen view.</summary>
    private void Carried(ref Html h)
    {
        foreach (var (n, v) in Keep) Hidden(ref h, n, v);
        if (Views is not null) Hidden(ref h, Views.Name, Views.Current);
    }

    public void Write(ref Html h)
    {
        if (Views is not null) foreach (var (n, _) in Keep) if (n == Views.Name) throw new InvalidOperationException($"'{n}' is the name of the view switch: the bar keeps it itself, leave it out of Keep.");
        h.Use("c/FilterBar.js");
        if (Strip) h.Use("c/FilterStrip.css");
        h.Open(Tag.Div); h.Class("fbar"u8); if (Strip) h.Class("strip"u8);
        Form.Begin(ref h, path, filters.Length <= Few ? "fb-form few" : "fb-form", get: true);
        h.Set(Attr.Role, "search"); h.AttrT(Attr.AriaLabel, labelKey);
        Carried(ref h);
        OpenRow(ref h);
        h.Open(Tag.Div); h.Class("fb-chips"u8); Toolbar.WriteChips(ref h, ActiveChips(ref h)); h.Close(Tag.Div);
        h.Close(Tag.Form);
        if (filters.Length > 0) new BottomSheet(SheetId, "filterbar.title", new Controls(this, "fbs-")).Write(ref h);
        h.Close(Tag.Div);
    }

    // the phone mode's button: "Filter (n)" opens the sheet; while the controls fit the bar's width it is hidden
    private void OpenButton(ref Html h, string href)
    {
        var n = ActiveCount();
        h.Open(Tag.A); h.Class("btn"u8); h.Class("field-h"u8); h.Class("fb-open"u8); h.Set(Attr.Href, href);
        Icon.WriteSmall(ref h, Ic.Sliders);
        h.Open(Tag.Span); h.T("filterbar.title"); h.Close(Tag.Span);
        if (n > 0) { h.Open(Tag.Span); h.Class("list-bar-count"u8); h.Number(n); h.Close(Tag.Span); }
        h.Close(Tag.A);
    }

    // the one row: the search first (its placeholder says what it is), the phone mode's button, then the controls and the actions; in the phone mode the controls and actions hide and the same controls are in the sheet
    private void OpenRow(ref Html h)
    {
        h.Open(Tag.Div); h.Class("fb-row"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, "filterbar.title");
        if (HasSearch)
        {
            h.Open(Tag.Div); h.Class("fb-search"u8);
            Toolbar.WriteSearch(ref h, SearchName, SearchValue, SearchPlaceholderKey, SearchLabelKey);
            if (SearchValue.Length > 0) Clear(ref h, Address(noSearch: true), SearchLabelKey);
            h.Close(Tag.Div);
        }
        // a bar with only a search has no "Filter" key and no "Apply": Enter sends the search (without script too)
        if (filters.Length > 0)
        {
            OpenButton(ref h, "#" + SheetId);
            h.Open(Tag.Div); h.Class("fb-filters"u8);
            foreach (var f in filters) Control(ref h, f, "fb-", inside: true);
            h.Open(Tag.Div); h.Class("fb-actions"u8);
            new Button("filterbar.apply", ButtonKind.Primary) { Size = ButtonSize.FieldHigh }.Write(ref h);
            h.Close(Tag.Div);
            h.Close(Tag.Div);
        }
        Views?.Write(ref h, value => Address(view: value));
        h.Close(Tag.Div);
    }

    /// <summary>The small round cross inside an active control (not the tick box): a link to the list without this one filter (so it works without script and with script the page loads at once); the label for a screen reader is "Clear" and the filter's name.</summary>
    private static void Clear(ref Html h, string href, string labelKey)
    {
        h.Open(Tag.A); h.Class("fb-x"u8); h.Set(Attr.Href, href);
        h.Set(Attr.AriaLabel, h.Plain("filterbar.clear").Replace("{name}", h.Plain(labelKey), StringComparison.Ordinal));
        Icon.WriteSmall(ref h, Ic.X);
        h.Close(Tag.A);
    }

    /// <summary>The control of one filter, in the kit's own parts; <paramref name="prefix"/> keeps the ids apart when the bar, the sheet and the panel hold the same filter.</summary>
    private void Control(ref Html h, FilterItem f, string prefix, bool inside = false)
    {
        var wrap = f.Kind != FilterKind.Toggle;
        if (wrap) { h.Open(Tag.Div); h.Class("fb-f"u8); }
        switch (f.Kind)
        {
            case FilterKind.Select:
                new FormSelect(f.Name, f.LabelKey, FormState.Empty, f.Choices, f.Value.Length > 0 ? f.Value : f.Neutral) { Dropdown = true, Id = prefix + f.Name, LabelInside = inside }.Write(ref h);
                break;
            case FilterKind.Range:
                // ONE field with ONE calendar (DateRange): "Due" above "[any]"; it writes the two names of the address (due_from, due_to) as ISO days; without script two date fields
                new DateRange(f.Name, f.Name2, f.LabelKey, f.Value, f.Value2) { Id = prefix + f.Name, LabelInside = inside }.Write(ref h);
                break;
            case FilterKind.Toggle:
                new FormCheck(f.Name, f.LabelKey, FormState.Empty, f.On).Write(ref h);
                break;
            default:
                // several choices: ONE field that opens a list of check boxes (the base's dropdown with Multiple); the same name once per tick, so the address is as it was with the check boxes
                var choices = new Choice[f.Rows.Length];
                var chosen = new List<string>(f.Rows.Length);
                for (var i = 0; i < f.Rows.Length; i++) { choices[i] = new Choice(f.Rows[i].Value, f.Rows[i].TextKey ?? "", Text: f.Rows[i].Text); if (f.Rows[i].On) chosen.Add(f.Rows[i].Value); }
                new FormSelect(f.Name, f.LabelKey, FormState.Empty, choices) { Dropdown = true, Search = choices.Length >= SearchFrom, Multiple = true, Chosen = chosen, Id = prefix + f.Name, LabelInside = inside }.Write(ref h);
                break;
        }
        if (wrap) { if (f.Active) Clear(ref h, Address(f), f.LabelKey); h.Close(Tag.Div); }
    }

    // the controls stacked as a form in the phone's sheet (own form: the bar's form holds the search, which is kept as a hidden field)
    private sealed class Controls(FilterBar bar, string prefix) : IComponent
    {
        public void Write(ref Html h)
        {
            Form.Begin(ref h, bar.Path, "fb-stack", get: true);
            bar.Carried(ref h);
            if (bar.SearchValue.Length > 0) Hidden(ref h, bar.SearchName, bar.SearchValue);
            foreach (var f in bar.Filters) bar.Control(ref h, f, prefix);
            h.Open(Tag.Div); h.Class("fb-actions"u8);
            new Button("filterbar.apply", ButtonKind.Primary) { Size = ButtonSize.FieldHigh }.Write(ref h);
            h.Close(Tag.Div);
            h.Close(Tag.Form);
        }
    }
}
