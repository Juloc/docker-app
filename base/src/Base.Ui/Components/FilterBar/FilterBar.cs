namespace Base.Ui;

/// <summary>The kinds of filter a <see cref="FilterBar"/> holds: a choice from a list (a dropdown), a range of two dates, a yes or no, and several choices from a list of check boxes.</summary>
public enum FilterKind { Select, Range, Toggle, Multi }

/// <summary>What a field of a filter bar needs to say its words: how many characters the chosen names get, the value of a single choice that filters nothing, and the symbol in front.</summary>
internal sealed record FieldWords(int Fit, string Neutral, string IconName);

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

    private string? _sign;

    /// <summary>The symbol of the filter (an <see cref="Ic"/> name): the field and the chip say the filter with it. Set with <see cref="Sign"/>, else <see cref="DefaultSign"/>.</summary>
    public string IconName => _sign ?? DefaultSign(Kind, Name);

    /// <summary>The same filter with another symbol.</summary>
    public FilterItem Sign(string iconName) { _sign = iconName; return this; }

    // the names in the address that say what a choice is about
    private static readonly HashSet<string> Persons = new(["person", "persons", "people", "user", "users", "member", "members", "assignee", "owner", "who"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Periods = new(["period", "date", "day", "month", "year", "due", "created"], StringComparer.OrdinalIgnoreCase);

    /// <summary>The symbol the base chooses: a range of days has the calendar, a yes or no the check, a choice the person or the calendar when its name in the address says so (<c>person</c>, <c>month</c>), else the list.</summary>
    internal static string DefaultSign(FilterKind kind, string name) => kind switch
    {
        FilterKind.Range => Ic.Calendar,
        FilterKind.Toggle => Ic.Check,
        _ => Persons.Contains(name) ? Ic.User : Periods.Contains(name) ? Ic.Calendar : Ic.List,
    };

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
/// with a date, <see cref="FormCheck"/>), white and raised on the page (no row behind them); every control says what it is inside itself (its symbol, then the chosen names "Mia, Ben, +3", while nothing is chosen its own name; a screen reader keeps a real, visually hidden label and gets the name with the value, a mouse gets it as the tooltip; the phone's sheet says the same). The controls have one fixed width, so nothing moves when something is chosen; the row never wraps. The filters that do not fit the width
/// of the bar itself (a container query on the bar, so a side panel counts too) stand behind one "Filter (n)" button that opens a bottom sheet with all controls, and the active ones among them show as chips under the bar. With script every change applies at once (<c>FilterBar.js</c>: a choice, a date, the box, a list of choices when it closes, the search after a pause
/// of 400 ms or Enter); "Apply" exists only without script (the stylesheet draws it there, the form is the same GET form). Under 640 px of its own width the bar is one line:
/// the search takes all the room and "Filter" is a round symbol key with the count of the chosen filters as a badge. The controls are written finished by the server: nothing changes after the page has loaded (decision 878).
/// </summary>
/// <param name="labelKey">The name of the bar for a screen reader (a text key).</param>
/// <param name="path">Where the form asks: the path of the list page.</param>
/// <param name="filters">The filters, in the order they stand.</param>
public sealed class FilterBar(string labelKey, string path, FilterItem[] filters) : IComponent, IFilterHead, IMarksFrame
{
    PageMarks IMarksFrame.Marks => PageMarks.Search;

    private const string SheetId = "filter-sheet";

    /// <summary>From this many real choices a list has a search field on top (<see cref="FormSelect.Search"/>, <see cref="CategoryPicker"/>; decision 1062).</summary>
    internal const int SearchFrom = 8;

    internal string Path => path;
    internal FilterItem[] Filters => filters;

    /// <summary>The characters of the chosen names that fit a field of the bar beside its symbol (the width of a field in Field.css); the server and the script count with it.</summary>
    internal const int WordsFit = 16;

    private static FieldWords WordsOf(FilterItem f, string neutral = "") => new(WordsFit, neutral, f.IconName);

    // a single choice without a neutral value: while the address says nothing, the first choice is what the browser shows, and it is not "chosen"
    private static string NeutralOf(FilterItem f) => f.Neutral.Length > 0 || f.Value.Length > 0 || f.Choices.Length == 0 ? f.Neutral : f.Choices[0].Value;

    public string SearchName { get; init; } = "q";
    public string SearchValue { get; init; } = "";
    public string? SearchPlaceholderKey { get; init; }
    public string SearchLabelKey { get; init; } = "common.search";

    /// <summary>
    /// The address of a <see cref="Part"/> that answers what was typed into the search (<c>?q=</c>) with <see cref="SearchResults"/> in <see cref="SearchResults.Suggest"/> mode: groups of links, shown under the field after a short pause
    /// (decision 1181). Arrow keys walk them, Escape closes, Enter without a chosen line searches as ever. The empty, focused field shows the person's last searches of this list (kept in this browser). Null (the default): none;
    /// without script the field is the plain one.
    /// </summary>
    public string? SuggestAt { get; init; }

    private void Suggestions(ref Html h)
    {
        if (SuggestAt is null) return;
        h.Use("c/SearchResults.css"); h.Use("c/FilterSuggest.css"); h.Use("c/Search.js");
        h.Open(Tag.BSearch); h.Class("fb-suggest"u8); h.Set(Attr.Data("src"), SuggestAt); h.Flag(Attr.Data("field"));
        h.Open(Tag.Div); h.Class("search-results"u8); h.Set(Attr.AriaLive, "polite"); h.Flag(Attr.Hidden); h.Close(Tag.Div);
        // the group of the last searches, filled by the script: one line, cloned for each
        h.Open(Tag.Template);
        h.Open(Tag.Section); h.Class("search-group"u8);
        h.Open(Tag.H3); h.Class("search-group-name"u8); h.T("search.last"); h.Close(Tag.H3);
        h.Open(Tag.Ul); h.Class("list"u8); h.Class("v-dense"u8);
        h.Open(Tag.Li);
        h.Open(Tag.A); h.Class("row"u8);
        h.Open(Tag.Span); h.Class("dot"u8); Icon.WriteSmall(ref h, Ic.Clock); h.Close(Tag.Span);
        h.Open(Tag.Div); h.Class("g"u8); h.Open(Tag.Span); h.Class("rn"u8); h.Close(Tag.Span); h.Close(Tag.Div);
        h.Close(Tag.A);
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("ghost"u8); h.Class("icon-only"u8); h.Class("fb-forget"u8); h.Set(Attr.Type, "button"); h.AttrT(Attr.AriaLabel, "search.forget"); h.AttrT(Attr.Title, "search.forget");
        Icon.WriteSmall(ref h, Ic.X); h.Close(Tag.Button);
        h.Close(Tag.Li);
        h.Close(Tag.Ul);
        h.Close(Tag.Section);
        h.Close(Tag.Template);
        h.Close(Tag.BSearch);
    }

    /// <summary>False for a bar of filters alone, without a search field.</summary>
    public bool HasSearch { get; init; } = true;

    /// <summary>The other parts of the address (a sort, the look) that every link and the form keep.</summary>
    public IReadOnlyList<(string Name, string Value)> Keep { get; init; } = [];

    /// <summary>True when the search or a filter is on (a table whose rows are none then keeps this bar and says "No matches").</summary>
    public bool Filtered => SearchValue.Length > 0 || ActiveCount() > 0;

    /// <summary>The address of the list without the search and the filters; what <see cref="Keep"/> holds stays.</summary>
    public string ResetHref => Address(noSearch: true, noFilters: true);

    /// <summary>The switch between forms of this list, at the end of the row (opt-in). The bar keeps its value in every link and in the form, so it is not in <see cref="Keep"/>.</summary>
    public ViewSwitch? Views { get; init; }

    /// <summary>The address the links of <see cref="Views"/> lead to, when it is not the list's own (a page that shows an entry beside the list asks for the arrangement under the entry). Null (the default): the list's address.</summary>
    public string? ViewsAddress { get; init; }

    /// <summary>
    /// The bar as the strip of a list that is no table (opt-in): on a computer a set-in tray with white raised controls, as the strip of an explorer table. Below 900 px the row is not in the page: the search and the filters are two keys of the
    /// phone's top bar (the page's own child, so the frame finds it), the search opens under the bar and the filters open their sheet, with the number of the active ones at the key.
    /// </summary>
    public bool Strip { get; init; }

    /// <summary>
    /// Where the bar is folded to its one key (narrower than 640 px of its own) and the window has 900 px or more, the key says "Filter" beside its sign (from 280 px of bar on). A phone keeps the round sign. Off (the default): the round sign everywhere.
    /// </summary>
    public bool KeyWord { get; init; }

    /// <summary>
    /// Below 900 px of window the bar is not seen until the search key of the top bar (or its "Search" line behind the three dots) opens it: the address takes <c>#list-bar-search</c>, so the way back closes it again. It opens over the list, no row
    /// moves. While a search or a filter is on it stands in its place as ever, and the top bar has no search key while the bar is seen. The form asks at <c>path#list-bar-search</c>, so it is still open after a search. Without script the same.
    /// Not for a bar without a search field, a <see cref="Strip"/> (which does this itself) or a page with <see cref="PageBody.SearchInPage"/>, which has no key that opens it.
    /// </summary>
    public bool PhoneOnAsk { get; init; }

    private bool Asks => PhoneOnAsk && HasSearch && !Strip;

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

    /// <summary>The chip of an active filter: the words of its field ("Mia, Ben, +3"), the whole text for hover and screen reader, plain; the writer encodes them.</summary>
    private ToolbarChip Chip(ref Html h, FilterItem f, int need)
    {
        var label = h.Plain(f.LabelKey);
        string shown, full;
        switch (f.Kind)
        {
            case FilterKind.Range:
                shown = DateRange.Say(h.Texts, f.Value, f.Value2, true, "").Text; full = label + ": " + shown;
                break;
            case FilterKind.Toggle: shown = full = label; break;
            default:
                var names = new List<string>(f.Rows.Length);
                if (f.Kind == FilterKind.Multi) { foreach (var r in f.Rows) if (r.On) names.Add(r.Text ?? h.Plain(r.TextKey!)); }
                else
                {
                    var one = f.Value;
                    foreach (var c in f.Choices) if (c.Value == f.Value) one = c.Text ?? h.Plain(c.TextKey);
                    names.Add(one);
                }
                var (head, tail) = FitNames.Fit(names, WordsFit);
                shown = head + tail; full = label + ": " + string.Join(", ", names);
                break;
        }
        return new ToolbarChip(shown, Address(f)) { Full = full, IconName = f.IconName, Wrap = Room.Hidden(need) is { } step ? "fb-at " + step : "fb-at" };
    }

    private ToolbarChip[] ActiveChips(ref Html h, int[] needs)
    {
        var chips = new List<ToolbarChip>(filters.Length);
        for (var i = 0; i < filters.Length; i++) if (filters[i].Active) chips.Add(Chip(ref h, filters[i], needs[i]));
        return [.. chips];
    }

    /// <summary>
    /// How wide the bar must be (rem) for each filter to stand in the line: the search, the filters up to it, the view switch and, while another filter is left over, the "Filter" key. The widths are those of Field.css and FilterBar.css,
    /// so the server says it and no script measures: nothing moves after load (decision 878). Each filter only ever needs more than the one before it, so they leave the line from the end.
    /// </summary>
    private int[] Needs(ref Html h)
    {
        var needs = new int[filters.Length];
        var taken = (HasSearch ? Room.Search : 0) + (Strip ? Room.Tray : 0) + (Views is { } v ? (v.AsMenu ? Room.MenuKey : v.Choices.Count * Room.View + 1) + Room.Gap : 0);
        for (var i = 0; i < filters.Length; i++)
        {
            var f = filters[i];
            taken += Room.Gap + (f.Kind switch { FilterKind.Range => Room.Range, FilterKind.Toggle => Room.Box + h.Plain(f.LabelKey).Length * Room.Letter, _ => Room.Field });
            var need = Room.Step(taken + (i < filters.Length - 1 ? Room.Key + Room.Gap : 0));
            needs[i] = i > 0 ? Math.Max(needs[i - 1], need) : need;
        }
        return needs;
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
        if (KeyWord) h.Use("c/FilterKeyWord.css");
        if (Asks) h.Use("c/FilterAsk.css");
        var needs = Needs(ref h);
        h.Open(Tag.Div); h.Class("fbar"u8); if (Strip) h.Class("strip"u8); if (KeyWord) h.Class("key-word"u8); if (Asks) h.Class("on-ask"u8); if (Asks && Filtered) h.Class("kept"u8);
        Form.Begin(ref h, Asks ? path + "#list-bar-search" : path, "fb-form", get: true);
        h.Set(Attr.Role, "search"); h.AttrT(Attr.AriaLabel, labelKey); h.Set(Attr.Autocomplete, "off");      // the fields say what the address says, never what the browser remembers (FilterBar.js)
        Carried(ref h);
        OpenRow(ref h, needs);
        h.Open(Tag.Div); h.Class("fb-chips"u8); Toolbar.WriteChips(ref h, ActiveChips(ref h, needs)); h.Close(Tag.Div);
        h.Close(Tag.Form);
        if (filters.Length > 0) new BottomSheet(SheetId, "filterbar.title", new Controls(this, "fbs-")).Write(ref h);
        h.Close(Tag.Div);
    }

    // "Filter (n)" opens the sheet; while every filter fits the bar's width it is hidden
    private void OpenButton(ref Html h, string href, int need)
    {
        var n = ActiveCount();
        h.Open(Tag.A); h.Class("btn"u8); h.Class("field-h"u8); h.Class("fb-open"u8); if (Room.KeyShown(need) is { } key) h.Class(key); h.Set(Attr.Href, href);
        Icon.WriteSmall(ref h, Ic.Sliders);
        h.Open(Tag.Span); h.T("filterbar.title"); h.Close(Tag.Span);
        if (n > 0) { h.Open(Tag.Span); h.Class("list-bar-count"u8); h.Number(n); h.Close(Tag.Span); }
        h.Close(Tag.A);
    }

    // the one row: the search first (its placeholder says what it is), then the controls and the actions, then "Filter"; a control that does not fit hides there (the same controls are in the sheet)
    private void OpenRow(ref Html h, int[] needs)
    {
        h.Open(Tag.Div); h.Class("fb-row"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, "filterbar.title");
        if (HasSearch)
        {
            h.Open(Tag.Div); h.Class("fb-search"u8);
            Toolbar.WriteSearch(ref h, SearchName, SearchValue, SearchPlaceholderKey, SearchLabelKey);
            if (SearchValue.Length > 0) Clear(ref h, Address(noSearch: true), SearchLabelKey);
            else if (Asks || Strip) Shut(ref h);
            Suggestions(ref h);
            h.Close(Tag.Div);
        }
        // a bar with only a search has no "Filter" key and no "Apply": Enter sends the search (without script too)
        if (filters.Length > 0)
        {
            h.Open(Tag.Div); h.Class("fb-filters"u8);
            for (var i = 0; i < filters.Length; i++) Control(ref h, filters[i], "fb-", needs[i]);
            h.Open(Tag.Div); h.Class("fb-actions"u8);
            new Button("filterbar.apply", ButtonKind.Primary) { Size = ButtonSize.FieldHigh }.Write(ref h);
            h.Close(Tag.Div);
            h.Close(Tag.Div);
            OpenButton(ref h, "#" + SheetId, needs[^1]);
        }
        Views?.Write(ref h, value => ViewsAddress is { } own ? Views.With(own, value) : Address(view: value));
        h.Close(Tag.Div);
    }

    /// <summary>The cross of the phone's big search field: closes it (<c>FilterBar.js</c>; without script the link leads to no fragment, which closes it too).</summary>
    private static void Shut(ref Html h)
    {
        h.Open(Tag.A); h.Class("btn"u8); h.Class("ghost"u8); h.Class("icon-only"u8); h.Class("fb-shut"u8); h.Set(Attr.Href, "#"); h.AttrT(Attr.AriaLabel, "common.close");
        Icon.Write(ref h, Ic.X);
        h.Close(Tag.A);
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
    private void Control(ref Html h, FilterItem f, string prefix, int need = 0)
    {
        var box = f.Kind == FilterKind.Toggle;
        var hidden = Room.Hidden(need);
        var wrap = !box || hidden is not null;
        if (wrap) { h.Open(Tag.Div); h.Class(box ? "fb-c" : "fb-f"); if (hidden is not null) h.Class(hidden); }
        switch (f.Kind)
        {
            case FilterKind.Select:
                new FormSelect(f.Name, f.LabelKey, FormState.Empty, f.Choices, f.Value.Length > 0 ? f.Value : f.Neutral) { Dropdown = true, Id = prefix + f.Name, LabelInside = true, Words = WordsOf(f, NeutralOf(f)) }.Write(ref h);
                break;
            case FilterKind.Range:
                // ONE field with ONE calendar (DateRange): "Due" above "[any]"; it writes the two names of the address (due_from, due_to) as ISO days; without script two date fields
                new DateRange(f.Name, f.Name2, f.LabelKey, f.Value, f.Value2) { Id = prefix + f.Name, LabelInside = true, Words = WordsOf(f) }.Write(ref h);
                break;
            case FilterKind.Toggle:
                new FormCheck(f.Name, f.LabelKey, FormState.Empty, f.On).Write(ref h);
                break;
            default:
                // several choices: ONE field that opens a list of check boxes (the base's dropdown with Multiple); the same name once per tick, so the address is as it was with the check boxes
                var choices = new Choice[f.Rows.Length];
                var chosen = new List<string>(f.Rows.Length);
                for (var i = 0; i < f.Rows.Length; i++) { choices[i] = new Choice(f.Rows[i].Value, f.Rows[i].TextKey ?? "", Text: f.Rows[i].Text); if (f.Rows[i].On) chosen.Add(f.Rows[i].Value); }
                new FormSelect(f.Name, f.LabelKey, FormState.Empty, choices) { Dropdown = true, Multiple = true, Chosen = chosen, Id = prefix + f.Name, LabelInside = true, Words = WordsOf(f) }.Write(ref h);
                break;
        }
        if (wrap) { if (f.Active && !box) Clear(ref h, Address(f), f.LabelKey); h.Close(Tag.Div); }
    }

    // the controls stacked as a form in the phone's sheet (own form: the bar's form holds the search, which is kept as a hidden field)
    private sealed class Controls(FilterBar bar, string prefix) : IComponent
    {
        public void Write(ref Html h)
        {
            Form.Begin(ref h, bar.Path, "fb-stack", get: true);
            h.Set(Attr.Autocomplete, "off");
            bar.Carried(ref h);
            if (bar.SearchValue.Length > 0) Hidden(ref h, bar.SearchName, bar.SearchValue);
            foreach (var f in bar.Filters) bar.Control(ref h, f, prefix);
            h.Open(Tag.Div); h.Class("fb-actions"u8);
            new Button("filterbar.apply", ButtonKind.Primary) { Size = ButtonSize.FieldHigh }.Write(ref h);
            h.Close(Tag.Div);
            h.Close(Tag.Form);
        }
    }

    // the widths of the line in rem (Field.css, FilterBar.css) and the classes that hide what does not fit: FilterBar.css has one rule per step
    private static class Room
    {
        public const double Search = 16, Field = 11, Range = 16.5, Box = 2, Letter = 0.42, Key = 7.5, View = 2.4, MenuKey = 3, Tray = 1, Gap = 0.5;

        /// <summary>Up to this width nothing hides (narrower is the phone's line, where all hide); above the last step a filter is never in the line.</summary>
        internal const int First = 40, Last = 128, Size = 4, Never = Last + Size;

        private static readonly string[] HiddenNames = [.. Enumerable.Range(0, Never / Size + 1).Select(i => "fbn-" + i * Size)];
        private static readonly string[] KeyNames = [.. Enumerable.Range(0, Never / Size + 1).Select(i => "fbk-" + i * Size)];

        public static int Step(double rem) => Math.Min(Never, (int)Math.Ceiling(rem / Size) * Size);

        public static string? Hidden(int need) => need > First ? HiddenNames[need / Size] : null;

        public static string? KeyShown(int need) => need > First ? KeyNames[need / Size] : null;
    }
}
