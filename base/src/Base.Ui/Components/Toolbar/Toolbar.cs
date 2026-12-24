namespace Base.Ui;

/// <summary>A filter button of a <see cref="Toolbar"/>: a link to the place where the filter is chosen (a page or a dialog page), with its words, an optional icon and the number of values chosen (0: none shown).</summary>
public readonly record struct ToolbarFilter(string Href, string TextKey, string? IconName = null, int Count = 0);

/// <summary>
/// An active filter shown as a chip: its words (data) and the address without it. With <paramref name="TextKey"/> the chip says a text of the page instead (<c>"From {date}"</c>), with <paramref name="Values"/> (each encoded) in its places;
/// <paramref name="Text"/> then stays unused (pass <c>""</c>).
/// </summary>
public readonly record struct ToolbarChip(string Text, string RemoveHref, string? TextKey = null, (string Name, string Value)[]? Values = null)
{
    /// <summary>The whole text behind a shortened <see cref="Text"/>: the tooltip, what a screen reader hears and what the remove key names.</summary>
    public string? Full { get; init; }

    /// <summary>A symbol in front of the words.</summary>
    public string? IconName { get; init; }

    /// <summary>Classes of a box around the chip (it takes no room of its own): a <see cref="FilterBar"/> shows or hides the chip with it, the chip's own look stays its own.</summary>
    internal string? Wrap { get; init; }
}

/// <summary>
/// The bar above a list (<c>toolbar()</c> of 0.x): a search field, filter buttons, an optional menu, and the active filters as chips that can be taken off. It is a form that only asks: method get, so what is typed
/// lands in the address (<see cref="SearchName"/>, <c>q</c>) and a reload shows the same list. <see cref="Keep"/> carries the other parts of the address (a sort, a filter) as hidden fields so a search does
/// not lose them. The filter buttons and the chips are links. On a phone the filter buttons show their symbol and count, the search keeps the room. Pressing Enter in the field searches (the phone's key is marked as a search key).
/// </summary>
public sealed class Toolbar(string labelKey, string action) : IComponent, IFilterHead, IMarksFrame
{
    PageMarks IMarksFrame.Marks => Search ? PageMarks.Search : PageMarks.None;

    public bool Search { get; init; } = true;
    public string SearchName { get; init; } = "q";
    public string SearchValue { get; init; } = "";
    public string? SearchPlaceholderKey { get; init; }
    public string SearchLabelKey { get; init; } = "common.search";
    public IReadOnlyList<(string Name, string Value)> Keep { get; init; } = [];
    public ToolbarFilter[] Filters { get; init; } = [];
    public ToolbarChip[] Chips { get; init; } = [];
    public IComponent? Menu { get; init; }

    /// <summary>True when something is searched or a filter is on (a table whose rows are none then keeps this bar and says "No matches").</summary>
    public bool Filtered => (Search && SearchValue.Length > 0) || Chips.Length > 0;

    /// <summary>The address of the list without the search and the filters; what <see cref="Keep"/> holds stays.</summary>
    public string ResetHref
    {
        get
        {
            if (Keep.Count == 0) return action;
            var parts = new string[Keep.Count];
            for (var i = 0; i < parts.Length; i++) parts[i] = Keep[i].Name + "=" + Uri.EscapeDataString(Keep[i].Value);
            return action + (action.Contains('?') ? "&" : "?") + string.Join('&', parts);
        }
    }

    public void Write(ref Html h)
    {
        Form.Begin(ref h, action, "list-bar", get: true);
        h.Set(Attr.Role, "search"); h.AttrT(Attr.AriaLabel, labelKey);
        for (var i = 0; i < Keep.Count; i++) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, Keep[i].Name); h.Set(Attr.Value, Keep[i].Value); }
        h.Open(Tag.Div); h.Class("list-bar-row"u8);
        if (Search) WriteSearch(ref h, SearchName, SearchValue, SearchPlaceholderKey, SearchLabelKey);
        else { h.Open(Tag.Span); h.Class("grow"u8); h.Close(Tag.Span); }
        for (var i = 0; i < Filters.Length; i++)
        {
            ref readonly var f = ref Filters[i];
            h.Open(Tag.A); h.Class("btn"u8); h.Set(Attr.Href, f.Href);
            if (f.IconName is not null) Icon.WriteSmall(ref h, f.IconName);
            h.Open(Tag.Span); h.T(f.TextKey); h.Close(Tag.Span);
            if (f.Count > 0) { h.Open(Tag.Span); h.Class("list-bar-count"u8); h.Number(f.Count); h.Close(Tag.Span); }
            h.Close(Tag.A);
        }
        Menu?.Write(ref h);
        h.Close(Tag.Div);
        WriteChips(ref h, Chips);
        h.Close(Tag.Form);
    }

    /// <summary>The search field of a bar (the same in the <see cref="Toolbar"/> and the <see cref="FilterBar"/>): the magnifier and a search input; the top bar's search icon on a phone links to its id.</summary>
    internal static void WriteSearch(ref Html h, string name, string value, string? placeholderKey, string labelKey)
    {
        h.Open(Tag.Div); h.Class("search"u8); h.Class("list-bar-search"u8); h.Set(Attr.Id, "list-bar-search");     // the top bar's search icon on a phone links here (:target opens the field, no script)
        Icon.Write(ref h, Ic.Search);
        h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Type, "search"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value);
        if (placeholderKey is not null) h.AttrT(Attr.Placeholder, placeholderKey);
        h.AttrT(Attr.AriaLabel, placeholderKey ?? labelKey); h.Set(PartWords.EnterKeyHint, "search"); h.Set(Attr.Autocomplete, "off");
        h.Close(Tag.Div);
    }

    /// <summary>The active filters as chips that can be taken off (the same in the <see cref="Toolbar"/> and the <see cref="FilterBar"/>).</summary>
    internal static void WriteChips(ref Html h, ToolbarChip[] chips)
    {
        if (chips.Length > 0)
        {
            h.Open(Tag.Div); h.Class("list-bar-chips"u8); h.Set(Attr.Role, "list"); h.AttrT(Attr.AriaLabel, "toolbar.active");
            for (var i = 0; i < chips.Length; i++)
            {
                ref readonly var c = ref chips[i];
                h.Gap(); if (c.Wrap is { } wrap) { h.Open(Tag.Span); h.Class(wrap); }
                h.Open(Tag.Span); h.Class("chip"u8); h.Class("on"u8); h.Class("list-bar-chip"u8); h.Set(Attr.Role, "listitem");
                var words = c.Full ?? c.Text;
                var shortened = c.Full is not null && c.Full != c.Text;
                if (shortened) h.Set(Attr.Title, c.Full!);
                if (c.IconName is { } icon) Icon.WriteSmall(ref h, icon);
                if (shortened) { h.Open(Tag.Span); h.Class("sr-only"u8); h.Text(c.Full!); h.Close(Tag.Span); }
                h.Open(Tag.Span);
                if (shortened) h.Set(Attr.AriaHidden, "true");
                if (c.TextKey is null) h.Text(c.Text);
                else if (c.Values is { Length: > 0 } values)
                {
                    h.T(c.TextKey, values);
                    words = h.Plain(c.TextKey);
                    foreach (var (n, v) in values) words = words.Replace("{" + n + "}", v, StringComparison.Ordinal);
                }
                else { h.T(c.TextKey); words = h.Plain(c.TextKey); }
                h.Close(Tag.Span);
                h.Open(Tag.A); h.Class("chip-x"u8); h.Set(Attr.Href, c.RemoveHref);
                Icon.WriteSmall(ref h, Ic.X);
                h.Open(Tag.Span); h.Class("sr-only"u8); h.T("toolbar.remove", "name", words); h.Close(Tag.Span);
                h.Close(Tag.A);
                h.Close(Tag.Span);
                if (c.Wrap is not null) h.Close(Tag.Span);
            }
            h.Close(Tag.Div);
        }
    }
}
