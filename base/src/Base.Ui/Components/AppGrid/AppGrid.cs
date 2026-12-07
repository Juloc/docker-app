using System.Globalization;
using System.Text;

namespace Base.Ui;

/// <summary>
/// An app as the desktop knows it: its id, name, the address of its icon (a path of THIS server, KIT-04), where it opens (a path of this server or the address of a connected app) and words that find it.
/// </summary>
public sealed record AppEntry(string Id, string Name, string IconHref, string Href, string Keywords = "");

/// <summary>
/// The icon of an app (KIT-04): an <c>img</c> of this server in one shape. The shape is the variable <c>--ico-r</c> of the stylesheet (a rounded square on a desktop, a circle on a phone), so no markup has two forms.
/// The address is a path of this server: a hub shows another app's icon through its own address, never from the other origin (the policy allows images of this server only, SEC-02). The picture is decoration, the name stands next to it.
/// </summary>
public sealed class AppIcon : IComponent
{
    private readonly string _href;

    public AppIcon(string href, string name)
    {
        _ = name;
        _href = Base.Service.RequestChecks.IsLocalPath(href) ? href : throw new ArgumentException("An app's icon is a path of this server (KIT-04).", nameof(href));
    }

    public void Write(ref Html h)
    {
        h.Open(Tag.Img); h.Class("ico"u8); h.Set(Attr.Src, _href); h.Set(Attr.Alt, ""); h.Set(Attr.Width, "52"); h.Set(Attr.Height, "52");
        h.Close(Tag.Img);
    }
}

/// <summary>An app in the grid: its icon and its name in one link. An app of another address opens in its own tab.</summary>
public sealed class AppTile(AppEntry app) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.A); h.Class("tl"u8); h.Set(Attr.Href, app.Href);
        if (!Base.Service.RequestChecks.IsLocalPath(app.Href)) h.NewTab();
        new AppIcon(app.IconHref, app.Name).Write(ref h);
        h.Open(Tag.Span); h.Text(app.Name); h.Close(Tag.Span);
        h.Close(Tag.A);
    }
}

/// <summary>
/// A folder of the grid: a tile whose face is the first four icons and whose button opens a panel with the apps. The panel is the browser's own popover (<c>popover</c> and <c>popovertarget</c>): it opens, closes and takes Escape
/// without script (PAGE-01).
/// </summary>
public sealed class AppFolder(string id, string name, IReadOnlyList<AppEntry> apps) : IComponent
{
    public void Write(ref Html h)
    {
        WriteButton(ref h);
        WritePanel(ref h);
    }

    private string Panel => "fo-" + id;

    /// <summary>The tile that opens the folder.</summary>
    internal void WriteButton(ref Html h)
    {
        var panel = Panel;
        h.Open(Tag.Button); h.Class("tl"u8); h.Class("folder"u8); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, panel);
        h.Open(Tag.Span); h.Class("ico"u8); h.Class("fold"u8);
        for (var i = 0; i < apps.Count && i < 4; i++) new AppIcon(apps[i].IconHref, apps[i].Name).Write(ref h);
        h.Close(Tag.Span);
        h.Open(Tag.Span); h.Text(name); h.Close(Tag.Span);
        h.Close(Tag.Button);
    }

    /// <summary>The panel: a popover, written after the grid it belongs to (it is drawn in the top layer, not in the grid).</summary>
    internal void WritePanel(ref Html h)
    {
        h.Open(Tag.Div); h.Class("fo"u8); h.Set(Attr.Id, Panel); h.Flag(Attr.Popover);
        h.Open(Tag.Div); h.Class("ft"u8); h.Text(name); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("tiles"u8);
        foreach (var app in apps) new AppTile(app).Write(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }
}

/// <summary>The one comparison of the app search: case and accents are folded, and a match has a rank (the name starts with it, a word of it starts with it, it is in it somewhere).</summary>
public static class AppSearch
{
    // The apps run with invariant globalization (no ICU), where string.Normalize does nothing for letters beyond ASCII: the accents of the Latin alphabets are folded by this table (the lower-case letters of each plain letter).
    private static readonly Dictionary<char, char> Folds = Table(("a", "àáâãäåāăą"), ("c", "çćĉċč"), ("d", "ďđ"), ("e", "èéêëēĕėęě"), ("g", "ĝğġģ"), ("h", "ĥħ"), ("i", "ìíîïĩīĭįı"), ("j", "ĵ"), ("k", "ķ"), ("l", "ĺļľŀł"),
        ("n", "ñńņň"), ("o", "òóôõöøōŏő"), ("r", "ŕŗř"), ("s", "śŝşš"), ("t", "ţťŧ"), ("u", "ùúûüũūŭůűų"), ("w", "ŵ"), ("y", "ýÿŷ"), ("z", "źżž"));

    private static Dictionary<char, char> Table(params (string Plain, string Accented)[] groups)
    {
        var map = new Dictionary<char, char>();
        foreach (var (plain, accented) in groups) foreach (var c in accented) map[c] = plain[0];
        return map;
    }

    /// <summary>Lower case, accents taken off (<c>é</c> is <c>e</c>, <c>ä ö ü</c> lose their dots), <c>ß</c> is <c>ss</c>, the ends trimmed.</summary>
    public static string Fold(string text)
    {
        var b = new StringBuilder(text.Length);
        foreach (var c in text.Trim())
        {
            var l = char.ToLowerInvariant(c);
            if (l == 'ß') b.Append("ss");
            else b.Append(Folds.TryGetValue(l, out var plain) ? plain : l);
        }
        return b.ToString();
    }

    /// <summary>0 when <paramref name="text"/> starts with <paramref name="query"/>, 1 when a word of it does, 2 when it is in it somewhere, -1 when not. Both are folded already.</summary>
    public static int Rank(string text, string query)
    {
        if (text.StartsWith(query, StringComparison.Ordinal)) return 0;
        if (text.Contains(' ' + query, StringComparison.Ordinal)) return 1;
        return text.Contains(query, StringComparison.Ordinal) ? 2 : -1;
    }

    /// <summary>The apps that match, best first and by name inside a rank; a match of the name comes before one of the keywords.</summary>
    public static IReadOnlyList<AppEntry> Filter(IEnumerable<AppEntry> apps, string query)
    {
        var q = Fold(query);
        var found = new List<(AppEntry App, int Rank, string Name)>();
        foreach (var app in apps)
        {
            var name = Fold(app.Name);
            var rank = Rank(name, q);
            if (rank < 0 && app.Keywords.Length > 0 && Rank(Fold(app.Keywords), q) >= 0) rank = 3;
            if (rank >= 0) found.Add((app, rank, name));
        }
        return [.. found.OrderBy(f => f.Rank).ThenBy(f => f.Name, StringComparer.Ordinal).Select(f => f.App)];
    }
}

/// <summary>
/// The grid of apps (decision 389): a search field (a GET form, <c>?q=</c>), then the favourites, the person's folders and the other apps by name. A search shows the matches as tiles, flat, from every app (also those in a folder).
/// Ids the person's desk names that no app has are dropped. Works without script; <paramref name="action"/> is the path of the page the form returns to.
/// </summary>
public sealed class AppGrid(IReadOnlyList<AppEntry> apps, DeskState state, string? query, string action) : IComponent
{
    /// <summary>A start of the ids of the folders' panels, for a page that has the grid twice (the start popover and the launcher's drawer): an id is on a page once.</summary>
    public string IdPrefix { get; init; } = "";

    /// <summary>Every tile of the grid carries the context menu of an app (pin to the dock, to the favourites; decision 389 part 5), posted to <c>action</c>: the page of the desktop. Off for a grid that is only a list.</summary>
    public bool ContextMenus { get; init; }

    public void Write(ref Html h)
    {
        var byId = new Dictionary<string, AppEntry>(StringComparer.Ordinal);
        foreach (var app in apps) byId.TryAdd(app.Id, app);
        h.Open(Tag.Div); h.Class("grid"u8);
        WriteSearch(ref h);
        if (query is { } q && AppSearch.Fold(q).Length > 0) WriteFound(ref h, q);
        else WriteAll(ref h, byId);
        h.Close(Tag.Div);
    }

    private void WriteSearch(ref Html h)
    {
        h.Open(Tag.Form); h.Class("grid-search"u8); h.Set(Attr.Method, "get"); h.Set(Attr.Action, action); h.Set(Attr.Role, "search");
        h.Open(Tag.Div); h.Class("search"u8); Icon.Write(ref h, Ic.Search);
        h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Type, "search"); h.Set(Attr.NameOf, "q"); h.Set(Attr.Value, query ?? ""); h.AttrT(Attr.Placeholder, "grid.search"); h.AttrT(Attr.AriaLabel, "grid.search"); h.Set(Attr.Autocomplete, "off");
        h.Close(Tag.Input);
        h.Close(Tag.Div);
        h.Open(Tag.Button); h.Class("btn"u8); h.Set(Attr.Type, "submit"); h.T("grid.search_go"); h.Close(Tag.Button);
        h.Close(Tag.Form);
    }

    private void WriteFound(ref Html h, string q)
    {
        var found = AppSearch.Filter(apps, q);
        if (found.Count == 0) { new EmptyState(Ic.Search, "grid.none", "grid.none_text").Write(ref h); return; }
        Tiles(ref h, "grid-apps", found);
    }

    private void WriteAll(ref Html h, Dictionary<string, AppEntry> byId)
    {
        var shown = new HashSet<string>(StringComparer.Ordinal);
        var favourites = new List<AppEntry>();
        foreach (var id in state.Favourites) if (byId.TryGetValue(id, out var app) && shown.Add(id)) favourites.Add(app);
        if (favourites.Count > 0)
        {
            h.Open(Tag.H2); h.Class("grid-title"u8); h.T("grid.favourites"); h.Close(Tag.H2);
            Tiles(ref h, "grid-fav", favourites);
        }

        // the apps of a folder are in the folder only; a favourite stays in the favourites row (it was shown there first), and in its folder too
        var inFolder = new HashSet<string>(StringComparer.Ordinal);
        var folders = new List<(int N, string Name, List<AppEntry> Apps)>();
        for (var i = 0; i < state.Folders.Count; i++)
        {
            var list = new List<AppEntry>();
            foreach (var id in state.Folders[i].Apps) if (byId.TryGetValue(id, out var app)) { list.Add(app); inFolder.Add(id); }
            if (list.Count > 0) folders.Add((i, state.Folders[i].Name, list));
        }
        var rest = apps.Where(a => !shown.Contains(a.Id) && !inFolder.Contains(a.Id)).DistinctBy(a => a.Id).OrderBy(a => AppSearch.Fold(a.Name), StringComparer.Ordinal).ToList();
        if (favourites.Count > 0 && (folders.Count > 0 || rest.Count > 0)) { h.Open(Tag.H2); h.Class("grid-title"u8); h.T("grid.apps"); h.Close(Tag.H2); }
        h.Open(Tag.Div); h.Class("tiles"u8); h.Class("grid-apps"u8);
        var made = folders.Select(f => new AppFolder(IdPrefix + f.N.ToString(CultureInfo.InvariantCulture), f.Name, f.Apps)).ToList();
        foreach (var folder in made) folder.WriteButton(ref h);
        foreach (var app in rest) DeskTiles.Write(ref h, app, state, action, ContextMenus);
        h.Close(Tag.Div);
        foreach (var folder in made) folder.WritePanel(ref h);
    }

    private void Tiles(ref Html h, string cls, IReadOnlyList<AppEntry> list)
    {
        h.Open(Tag.Div); h.Class("tiles"u8); h.Class(cls);
        foreach (var app in list) DeskTiles.Write(ref h, app, state, action, ContextMenus);
        h.Close(Tag.Div);
    }
}
