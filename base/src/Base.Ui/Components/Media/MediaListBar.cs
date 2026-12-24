namespace Base.Ui;

/// <summary>One field of the sort menu of a <see cref="MediaListBar"/>: the key of its name, where it leads, and whether it is the one the list is sorted by now (it gets the tick and names the button).</summary>
public readonly record struct MediaSortField(string TextKey, string Href, bool Current = false);

/// <summary>How a media list shows its titles: cards or rows.</summary>
public enum MediaViewMode { Tiles, List }

/// <summary>
/// The "View" panel of a <see cref="MediaListBar"/>: the two large keys "Tiles" and "List" (links, so they work without script) and the size of the cards as a slider of <see cref="Steps"/> steps (1 small to 7 large).
/// The slider is a field of the bar's GET form (<see cref="SizeField"/>, with a small button "Apply" under it, so it works without script; with script (<c>MediaView.js</c>) the button is hidden and the slider acts at once on every <see cref="MediaRow"/> and <see cref="MediaItemList"/> of the page without loading it again, and on release writes <c>size</c> into the address, the links of the same path and the hidden size fields); the page reads it with <see cref="ReadSize"/> and gives it to <see cref="MediaRow.Size"/> and <see cref="MediaItemList.Size"/>, which set a class per step.
/// </summary>
/// <param name="Mode">The view the page shows now.</param>
/// <param name="Size">The step the cards have now (1 to <see cref="Steps"/>); null for the row's own columns (the slider then stands in the middle, <see cref="Default"/>).</param>
/// <param name="TilesHref">Where the key "Tiles" leads (the page's address with the view and the other query kept).</param>
/// <param name="ListHref">Where the key "List" leads.</param>
public sealed record MediaView(MediaViewMode Mode, int? Size, string TilesHref, string ListHref)
{
    /// <summary>The name of the posted slider (<c>?size=N</c>).</summary>
    public const string SizeField = "size";

    /// <summary>The number of steps, and the step the slider stands on while the page has none.</summary>
    public const int Steps = 7, Default = 4;

    /// <summary>The step of a query value ("5"): a whole number from 1 to <see cref="Steps"/>; null for none or anything else (the page then uses the row's own columns).</summary>
    public static int? ReadSize(string? raw) => int.TryParse(raw, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= Steps ? n : null;
}

/// <summary>
/// The bar of a media list page, ONE row on a wide screen: the search field (a pill), the list tabs as one segmented track (the kit's <see cref="Capsule"/>, the current one the white key), then the filter button (a funnel; its address opens a
/// <see cref="FilterSheet"/>; <see cref="FilterCount"/> is the number of filters on), the sort button (ONE button "icon, current field, chevron" whose menu opens BELOW it: "Sort by" and the fields as a list with a tick at the current one, links), the direction (a quiet arrow key, no plate) and the view button, which opens the <see cref="MediaView"/> panel under it.
/// A list tab may carry a small icon (<see cref="NavLink.IconName"/>, the app's choice).
/// A GET form, so the search works without script and every other control is a link. On a phone (narrow bar) there are two rows at most: the tabs (the track scrolls sideways), then the buttons; the search field hides behind a round search key at the start of the buttons' row (a link to the field, which shows over the full width while it is the target, has focus or holds a query).
/// A control without its property is not written.
/// </summary>
/// <param name="action">Where the search form goes (GET, <c>?q=</c> by <see cref="SearchName"/>).</param>
/// <param name="tabsLabelKey">The text key naming the tabs for a screen reader.</param>
/// <param name="tabs">The list tabs (links; the page marks the current one).</param>
public sealed class MediaListBar(string action, string tabsLabelKey, params NavLink[] tabs) : IComponent, IMarksFrame
{
    PageMarks IMarksFrame.Marks => TopBarSearch ? PageMarks.Search : PageMarks.None;

    public string SearchName { get; init; } = "q";

    /// <summary>What the search field holds; null for the empty field.</summary>
    public string? Query { get; init; }

    /// <summary>Hidden fields the form keeps while searching (the sort, the filters), as in the kit's <see cref="Toolbar"/>.</summary>
    public IReadOnlyList<(string Name, string Value)> Keep { get; init; } = [];

    /// <summary>The address of the filter button (<c>FilterSheet.Opener(id)</c>); null for none. <see cref="FilterCount"/> shows a number on it while more than 0.</summary>
    public string? FilterHref { get; init; }
    public int FilterCount { get; init; }

    /// <summary>The fields of the sort menu, in the order they are listed; the one with <see cref="MediaSortField.Current"/> is the name of the button and has the tick. Empty for no sort button.</summary>
    public MediaSortField[] SortFields { get; init; } = [];

    /// <summary>The address that reverses the sort (the arrow, icon only); <see cref="Descending"/> turns the arrow. Null for none.</summary>
    public string? DirectionHref { get; init; }
    public bool Descending { get; init; } = true;

    /// <summary>
    /// Opt-in for a phone whose top bar holds the search: the search field gets the id <c>list-bar-search</c> and the class of the page's search, so the shell's search icon in the top bar (drawn below 900 px where the page has a search) opens it; the key in the buttons' row is not
    /// written, and the row, which then has room, shows the words "Filter" and "View" next to their icons (down to a bar of 340 px). False: the search key stands at the start of the buttons' row as before.
    /// </summary>
    public bool TopBarSearch { get; init; }

    /// <summary>The view button with its panel (tiles or list, the size of the cards); null for none.</summary>
    public MediaView? View { get; init; }

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h); h.Use("c/MediaSearch.css");
        h.Use("c/MediaBack.js");        // the page notes where the person is, so a details page can go back to it
        Form.Begin(ref h, action, TopBarSearch ? "media-bar media-bar-roomy" : "media-bar", get: true);
        h.Set(Attr.Role, "search"); h.AttrT(Attr.AriaLabel, "media.bar.label");
        foreach (var (name, value) in Keep) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value); }
        h.Open(Tag.Div); h.Class("media-bar-row"u8);
        h.Open(Tag.Div); h.Class("search"u8); h.Class("media-bar-search"u8); if (TopBarSearch) h.Class("list-bar-search"u8); h.Set(Attr.Id, TopBarSearch ? "list-bar-search" : "media-bar-search"); Icon.Write(ref h, Ic.Search);
        h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Type, "search"); h.Set(Attr.NameOf, SearchName); h.Set(Attr.Value, Query ?? "");
        h.AttrT(Attr.Placeholder, "media.bar.search"); h.AttrT(Attr.AriaLabel, "media.bar.search"); h.Set(PartWords.EnterKeyHint, "search"); h.Set(Attr.Autocomplete, "off");
        h.Close(Tag.Input);
        h.Close(Tag.Div);
        if (tabs.Length > 0) new Capsule(tabsLabelKey, tabs).Write(ref h);
        h.Open(Tag.Div); h.Class("media-bar-tools"u8);
        if (!TopBarSearch)
        {
            h.Open(Tag.Span); h.Class("media-bar-find"u8);     // a narrow bar: the key that shows the search field (the field is the :target)
            new LinkButton("#media-bar-search", "media.bar.search", ButtonKind.Neutral) { IconName = Ic.Search, IconOnly = true }.Write(ref h);
            h.Close(Tag.Span);
        }
        if (FilterHref is not null)
        {
            h.Open(Tag.A); ButtonLook.Classes(ref h, ButtonKind.Neutral, iconOnly: false, wide: false); h.Class("media-bar-filter"u8); h.Set(Attr.Href, FilterHref);
            Icon.WriteSmall(ref h, Ic.Filter);
            h.Open(Tag.Span); h.T("media.bar.filter"); h.Close(Tag.Span);
            if (FilterCount > 0) { h.Open(Tag.Span); h.Class("list-bar-count"u8); h.Number(FilterCount); h.Close(Tag.Span); }
            h.Close(Tag.A);
        }
        if (SortFields.Length > 0) WriteSort(ref h);
        if (DirectionHref is not null)
        {
            h.Open(Tag.Span); h.Class("media-bar-dir"u8); if (!Descending) h.Class("asc"u8);
            new LinkButton(DirectionHref, "media.bar.direction", ButtonKind.Quiet) { IconName = Descending ? Ic.ArrowDown : Ic.ArrowUp, IconOnly = true }.Write(ref h);
            h.Close(Tag.Span);
        }
        if (View is { } view) WriteView(ref h, view);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Close(Tag.Form);
    }

    /// <summary>ONE button (sort icon, the current field, a chevron) of the browser's own details; its menu opens under it: the heading "Sort by", then the fields, the current one with a tick.</summary>
    private void WriteSort(ref Html h)
    {
        var items = new MenuItem[SortFields.Length + 1];
        items[0] = MenuItem.Heading("media.bar.sort_by");
        var label = "media.bar.sort";
        for (var i = 0; i < SortFields.Length; i++)
        {
            var f = SortFields[i];
            items[i + 1] = MenuItem.Link(f.TextKey, f.Href, current: f.Current);
            if (f.Current) label = f.TextKey;
        }
        h.Use("c/Menu.js");
        h.Open(Tag.BMenu);
        Menu.Begin(ref h, alignStart: false); h.Class("media-bar-sort"u8);
        h.Open(Tag.Summary); ButtonLook.Classes(ref h, ButtonKind.Neutral, iconOnly: false, wide: false);
        Icon.WriteSmall(ref h, Ic.Sort);
        h.Open(Tag.Span); h.T(label); h.Close(Tag.Span);
        Icon.WriteSmall(ref h, Ic.Down);
        h.Close(Tag.Summary);
        Menu.Items(ref h, items);
        h.Close(Tag.Details);
        h.Close(Tag.BMenu);
    }

    /// <summary>The "View" button and its small panel under it: two large keys (links) and the size slider of the bar's own form with a small "Apply" button (without script the slider is sent by it or by the search's Enter).</summary>
    private static void WriteView(ref Html h, MediaView view)
    {
        h.Use("c/Menu.js");
        h.Open(Tag.BMenu);
        Menu.Begin(ref h, alignStart: false); h.Class("media-bar-view"u8);
        h.Open(Tag.Summary); ButtonLook.Classes(ref h, ButtonKind.Neutral, iconOnly: false, wide: false);
        Icon.WriteSmall(ref h, view.Mode == MediaViewMode.List ? Ic.List : Ic.Grid);
        h.Open(Tag.Span); h.T("media.bar.view"); h.Close(Tag.Span);
        h.Close(Tag.Summary);
        h.Open(Tag.Div); h.Class("menu"u8); h.Class("media-view-panel"u8);
        h.Open(Tag.Div); h.Class("media-view-keys"u8);
        WriteKey(ref h, view.TilesHref, "media.view.tiles", Ic.Grid, view.Mode == MediaViewMode.Tiles);
        WriteKey(ref h, view.ListHref, "media.view.list", Ic.List, view.Mode == MediaViewMode.List);
        h.Close(Tag.Div);
        h.Open(Tag.Label); h.Class("media-view-head"u8); h.Set(Attr.For, "media-view-size"); h.T("media.view.size"); h.Close(Tag.Label);
        h.Use("c/MediaView.js");
        h.Open(Tag.BViewSize);
        h.Open(Tag.Div); h.Class("media-view-size"u8);
        Icon.WriteSmall(ref h, Ic.Grid, "media-view-small");
        h.Open(Tag.Input); h.Set(Attr.Id, "media-view-size"); h.Set(Attr.Type, "range"); h.Set(Attr.NameOf, MediaView.SizeField);
        h.Set(Attr.Min, "1"); h.Set(Attr.Max, MediaView.Steps.ToString(System.Globalization.CultureInfo.InvariantCulture)); h.Set(Attr.Step, "1");
        h.Set(Attr.Value, (view.Size ?? MediaView.Default).ToString(System.Globalization.CultureInfo.InvariantCulture));
        h.Close(Tag.Input);
        Icon.WriteSmall(ref h, Ic.Grid, "media-view-large");
        h.Close(Tag.Div);
        h.Open(Tag.Button); ButtonLook.Classes(ref h, ButtonKind.Neutral, iconOnly: false, wide: true); h.Set(Attr.Type, "submit"); h.T("media.view.apply"); h.Close(Tag.Button);
        h.Close(Tag.BViewSize);
        h.Close(Tag.Div);
        h.Close(Tag.Details);
        h.Close(Tag.BMenu);
    }

    private static void WriteKey(ref Html h, string href, string key, string icon, bool current)
    {
        h.Open(Tag.A); h.Class("media-view-key"u8); h.Set(Attr.Href, href); if (current) h.Set(Attr.AriaCurrent, "true");
        Icon.WriteSmall(ref h, icon);
        h.Open(Tag.Span); h.T(key); h.Close(Tag.Span);
        h.Close(Tag.A);
    }
}

/// <summary>
/// A small dropdown for the phone's top bar (<see cref="PageBody.TopBarSlot"/>): a pill with the current name and a chevron ("All" with a chevron) whose menu opens below it, the others as links (the media: All, Films, Series ...). It is drawn on a phone only (class
/// <c>slot-phone</c>): a wide screen has the side list, and a page whose slot holds only this keeps no empty first row there. The app's name beside the icon is not drawn while it is in the bar, so it reads "icon, All v".
/// </summary>
/// <param name="text">The current name (words of the data).</param>
/// <param name="items">The choices, links; the current one with <c>current: true</c>.</param>
public sealed class MediaSwitch(string text, params MenuItem[] items) : IComponent
{
    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h);
        h.Open(Tag.Div); h.Class("slot-phone"u8); h.Class("media-switch"u8);
        h.Use("c/Menu.js");
        h.Open(Tag.BMenu);
        Menu.Begin(ref h, alignStart: true);
        h.Open(Tag.Summary); ButtonLook.Classes(ref h, ButtonKind.Neutral, iconOnly: false, wide: false);
        h.Open(Tag.Span); h.Text(text); h.Close(Tag.Span);
        Icon.WriteSmall(ref h, Ic.Down);
        h.Close(Tag.Summary);
        Menu.Items(ref h, items);
        h.Close(Tag.Details);
        h.Close(Tag.BMenu);
        h.Close(Tag.Div);
    }
}
