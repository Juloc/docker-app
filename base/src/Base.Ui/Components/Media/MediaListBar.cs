namespace Base.Ui;

/// <summary>One field of the sort menu of a <see cref="MediaListBar"/>: the key of its name, where it leads, and whether it is the one the list is sorted by now (it gets the tick and names the button).</summary>
public readonly record struct MediaSortField(string TextKey, string Href, bool Current = false);

/// <summary>How a media list shows its titles: cards or rows.</summary>
public enum MediaViewMode { Tiles, List }

/// <summary>
/// The "View" panel of a <see cref="MediaListBar"/>: the two large keys "Tiles" and "List" (links, so they work without script) and the size of the cards and rows as ONE slider from 0 to 100 (the kit's slider).
/// The page asks <see cref="SizeOf"/> once for the size and gives the same number here and to every <see cref="MediaRow.Size"/> and <see cref="MediaItemList.Size"/>, so the slider always stands at the size that is used and nothing moves after loading.
/// With script (<c>MediaView.js</c>) the slider acts live on every card and row of the page through one property (<c>--media-size</c>); on release it is kept in a cookie of this device and, with <see cref="SaveTo"/>, posted to the app, which may keep it with the account.
/// Without script the slider is a field of the bar's GET form (<see cref="SizeField"/>) with the small button "Apply"; <see cref="SizeOf"/> then keeps it in the cookie.
/// </summary>
/// <param name="Mode">The view the page shows now.</param>
/// <param name="Size">The size the cards have now, 0 to 100 (<see cref="SizeOf"/>); null is <see cref="Default"/>.</param>
/// <param name="TilesHref">Where the key "Tiles" leads (the page's address with the view and the other query kept).</param>
/// <param name="ListHref">Where the key "List" leads.</param>
public sealed record MediaView(MediaViewMode Mode, int? Size, string TilesHref, string ListHref)
{
    /// <summary>The name of the slider in the address (<c>?zoom=57</c>, only without script) and in the post to <see cref="SaveTo"/>.</summary>
    public const string SizeField = "zoom";

    /// <summary>The name of the address of before, when the size was a step from 1 to 7 (<c>?size=5</c>): still understood.</summary>
    public const string OldSizeField = "size";

    /// <summary>The cookie of this device that keeps the size (a number, nothing of the person).</summary>
    public const string SizeCookie = "media_zoom";

    /// <summary>The size while nobody has chosen one: covers of about 160 px, two in a row on a phone.</summary>
    public const int Default = 40;

    /// <summary>Opt-in: the address of the app (a path of this server) that keeps the size with the account. On release the script posts <see cref="SizeField"/> there with the session's token; the page behind it reads it with <see cref="ReadPost"/>
    /// and gives the kept number to <see cref="SizeOf"/> as <c>saved</c>. Without it the size stays on this device.</summary>
    public string? SaveTo { get; init; }

    // the steps 1 to 7 of before as sizes of today: the same card widths
    private static readonly int[] OldSteps = [0, 13, 26, 40, 53, 73, 100];

    /// <summary>
    /// The size this page shows, 0 to 100: the one in the address (<c>?zoom=57</c>, or <c>?size=5</c> of before), else the one of this device's cookie, else <paramref name="saved"/> (what the app kept with the account), else <see cref="Default"/>.
    /// One in the address is kept in the cookie, so the slider also works without script.
    /// </summary>
    public static int SizeOf(PageContext c, int? saved = null)
    {
        if ((Read(c.Query(SizeField)) ?? ReadSize(c.Query(OldSizeField))) is { } asked) { Keep(c.Request, asked); return asked; }
        return Read(c.Request.Cookies[SizeCookie]) ?? (saved is >= 0 and <= 100 ? saved.Value : Default);
    }

    /// <summary>The size of an address of before: a step from 1 to 7 becomes the size with the same card width, a number from 8 to 100 is a size already; null for none or anything else. New pages use <see cref="SizeOf"/>.</summary>
    public static int? ReadSize(string? raw) => Read(raw) is { } n ? n is >= 1 and <= 7 ? OldSteps[n - 1] : n : null;

    /// <summary>The size a post to <see cref="SaveTo"/> asks to keep, 0 to 100; null when it holds none.</summary>
    public static int? ReadPost(FormData form) => Read(form.Get(SizeField));

    private static int? Read(string? raw) => raw is { Length: > 0 and <= 3 } && int.TryParse(raw, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && n is >= 0 and <= 100 ? n : null;

    // read by the script too, so not HttpOnly: it is a number of the look, not a secret
    private static void Keep(Microsoft.AspNetCore.Http.HttpRequest request, int size) => request.HttpContext.Response.Cookies.Append(SizeCookie, size.ToString(System.Globalization.CultureInfo.InvariantCulture),
        new Microsoft.AspNetCore.Http.CookieOptions { Path = "/", MaxAge = TimeSpan.FromDays(365), SameSite = Microsoft.AspNetCore.Http.SameSiteMode.Lax, Secure = request.IsHttps, IsEssential = true });

    internal static void CheckSize(int? size, string name)
    {
        if (size is < 0 or > 100) throw new ArgumentOutOfRangeException(name, "A size is a whole number from 0 to 100.");
    }
}

/// <summary>
/// The bar of a media list page, ONE row on a wide screen: the search field (a pill), the list tabs as one segmented track (the kit's <see cref="Capsule"/>, the current one the white key), then the filter button (a funnel; its address opens a
/// <see cref="FilterSheet"/>; <see cref="FilterCount"/> is the number of filters on), the sort button (ONE button "icon, current field, chevron" whose menu opens BELOW it: "Sort by" and the fields as a list with a tick at the current one, links), the direction (a quiet arrow key, no plate) and the view button, which opens the <see cref="MediaView"/> panel under it.
/// A list tab may carry a small icon (<see cref="NavLink.IconName"/>, the app's choice).
/// A GET form, so the search works without script and every other control is a link. On a phone (a narrow bar) it is ONE line, as the kit's <see cref="FilterBar"/> (the owner, 22 Dec): the search takes the room, the filter and the view are round keys with an icon (the filter with its number);
/// the sort and its direction are then lines of the view panel. The list tabs, where there are some, stand in a row of their own under it and swipe.
/// A control without its property is not written.
/// </summary>
/// <param name="action">Where the search form goes (GET, <c>?q=</c> by <see cref="SearchName"/>).</param>
/// <param name="tabsLabelKey">The text key naming the tabs for a screen reader.</param>
/// <param name="tabs">The list tabs (links; the page marks the current one).</param>
public sealed class MediaListBar(string action, string tabsLabelKey, params NavLink[] tabs) : IComponent, IMarksFrame
{
    private static readonly Attr DataCookie = Attr.Data("cookie"), DataOld = Attr.Data("old"), DataAction = Attr.Data("action"), DataTokenName = Attr.Data("token-name"), DataToken = Attr.Data("token");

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

    /// <summary>No effect since 23 Dec 2026: on a phone the search stands in the bar's one line on every page, so no page needs the shell's search icon for it.</summary>
    public bool TopBarSearch { get; init; }

    /// <summary>The view button with its panel (tiles or list, the size of the cards); null for none.</summary>
    public MediaView? View { get; init; }

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h); h.Use("c/MediaSearch.css");
        h.Use("c/MediaBack.js");        // the page notes where the person is, so a details page can go back to it
        Form.Begin(ref h, action, "media-bar", get: true);
        h.Set(Attr.Role, "search"); h.AttrT(Attr.AriaLabel, "media.bar.label");
        foreach (var (name, value) in Keep) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value); }
        h.Open(Tag.Div); h.Class("media-bar-row"u8);
        h.Open(Tag.Div); h.Class("search"u8); h.Class("media-bar-search"u8); h.Set(Attr.Id, "media-bar-search"); Icon.Write(ref h, Ic.Search);
        h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Type, "search"); h.Set(Attr.NameOf, SearchName); h.Set(Attr.Value, Query ?? "");
        h.AttrT(Attr.Placeholder, "media.bar.search"); h.AttrT(Attr.AriaLabel, "media.bar.search"); h.Set(PartWords.EnterKeyHint, "search"); h.Set(Attr.Autocomplete, "off");
        h.Close(Tag.Input);
        h.Close(Tag.Div);
        if (tabs.Length > 0) new Capsule(tabsLabelKey, tabs).Write(ref h);
        h.Open(Tag.Div); h.Class("media-bar-tools"u8);
        if (FilterHref is not null)
        {
            h.Open(Tag.A); ButtonLook.Classes(ref h, ButtonKind.Neutral, iconOnly: false, wide: false); h.Class("media-bar-filter"u8); h.Set(Attr.Href, FilterHref); h.AttrT(Attr.Title, "media.bar.filter");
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
        if (View is { } view) WriteView(ref h, view, SortFields, DirectionHref, Descending);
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
    private static void WriteView(ref Html h, MediaView view, MediaSortField[] sorts, string? direction, bool descending)
    {
        h.Use("c/Menu.js");
        h.Open(Tag.BMenu);
        Menu.Begin(ref h, alignStart: false); h.Class("media-bar-view"u8);
        h.Open(Tag.Summary); ButtonLook.Classes(ref h, ButtonKind.Neutral, iconOnly: false, wide: false); h.AttrT(Attr.Title, "media.bar.view");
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
        h.Use("kit.js");
        var size = view.Size ?? MediaView.Default;
        MediaView.CheckSize(size, nameof(View));
        h.Open(Tag.BViewSize); h.Set(DataCookie, MediaView.SizeCookie); h.Set(DataOld, MediaView.OldSizeField);
        if (view.SaveTo is { } to && !Base.Service.RequestChecks.IsLocalPath(to)) throw new ArgumentException("SaveTo is a path of this server.", nameof(View));
        if (view.SaveTo is { } save && h.FormToken is { } token) { h.Set(DataAction, save); h.Set(DataTokenName, Base.Service.RequestChecks.TokenField); h.Set(DataToken, token); }
        h.Open(Tag.Div); h.Class("media-view-size"u8);
        Icon.WriteSmall(ref h, Ic.Grid, "media-view-small");
        h.Open(Tag.Input); h.Class("rng"u8); PercentClass.Write(ref h, size); h.Set(Attr.Id, "media-view-size"); h.Set(Attr.Type, "range"); h.Set(Attr.NameOf, MediaView.SizeField);
        h.Set(Attr.Min, "0"); h.Set(Attr.Max, "100"); h.Set(Attr.Step, "1"); h.Set(Attr.Value, size.ToString(System.Globalization.CultureInfo.InvariantCulture)); h.Set(Attr.Autocomplete, "off");
        h.Close(Tag.Input);
        Icon.WriteSmall(ref h, Ic.Image, "media-view-large");
        h.Close(Tag.Div);
        h.Open(Tag.Button); ButtonLook.Classes(ref h, ButtonKind.Neutral, iconOnly: false, wide: true); h.Set(Attr.Type, "submit"); h.T("media.view.apply"); h.Close(Tag.Button);
        h.Close(Tag.BViewSize);
        if (sorts.Length > 0)
        {
            // a narrow bar has no sort key: the fields and the direction are lines here (a wide bar hides them, Media.css)
            var lines = new List<MenuItem>(sorts.Length + 3) { MenuItem.Heading("media.bar.sort_by") };
            foreach (var f in sorts) lines.Add(MenuItem.Link(f.TextKey, f.Href, current: f.Current));
            if (direction is not null) { lines.Add(MenuItem.Separator()); lines.Add(MenuItem.Link("media.bar.direction", direction, descending ? Ic.ArrowDown : Ic.ArrowUp)); }
            h.Open(Tag.Div); h.Class("media-view-sort"u8);
            Menu.Lines(ref h, [.. lines]);
            h.Close(Tag.Div);
        }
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
    /// <summary>At every width, not on a phone only: the media as a menu in a page's own bar.</summary>
    public bool Everywhere { get; init; }

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h);
        h.Open(Tag.Div); if (!Everywhere) h.Class("slot-phone"u8); h.Class("media-switch"u8);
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
