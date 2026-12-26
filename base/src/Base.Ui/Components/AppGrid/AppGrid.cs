using System.Globalization;
using System.Text;

namespace Base.Ui;

/// <summary>
/// An app as the desktop knows it (<paramref name="Symbol"/>: the name of a symbol of the kit's icon set that is the app's themed icon, KIT-04; none or an unknown name draws the first letter of the name): its id, name, the address of its icon (a path of THIS server, KIT-04), where it opens (a path of this server or the address of a connected app) and words that find it. <paramref name="Frame"/> is set by the
/// desktop, never by an app (nor <paramref name="Dock"/>: the app's manifest says <c>base_dock</c>, the host reads it, decision 475): the host holds the origin of this address in its list of programs a window may show (<see cref="DeskFrames"/>, SEC-02), so the script may open it in a window of the desk; everything else is a link.
/// </summary>
public sealed record AppEntry(string Id, string Name, string IconHref, string Href, string Keywords = "", bool Frame = false, string? Symbol = null, bool Dock = false, string? ImageHref = null)
{
    /// <summary>The app's manifest was read and does not say <c>base_dock</c> (decision 1069): the desk then hears its window only for going back. False while nothing is known yet; set by the host that reads the manifests.</summary>
    public bool NoDock { get; init; }
}

/// <summary>What the host's web layer gives the desk: the apps of a list with the symbol they lack (decision 468). It never waits for the network.</summary>
public interface IAppSymbols
{
    IReadOnlyList<AppEntry> Fill(IReadOnlyList<AppEntry> apps);
}

/// <summary>
/// The icon of an app (KIT-04, the owner's decisions of 11 and 21 December 2026, "Ja, 3D-Icons überall"): the app's own 3D picture IS the tile, an <c>img</c> of THIS server with no plate or border behind it (an entry's <c>ImageHref</c>, else, with no known symbol, its <c>IconHref</c>);
/// without a picture a themed icon, one symbol of the kit's icon set (or the first letter of the name when the app has none, or the name is not a symbol of the set) in the tint of the theme,
/// in one shape. The shape is the variable <c>--ico-r</c> of the stylesheet (a rounded square on a desktop, a circle on a phone), the tint is <c>--ico-bg</c> and <c>--ico-fg</c> of the tokens, so no markup has two forms. There is no picture of an app
/// in the desk by default: no foreign artwork. An app MAY give <c>ImageHref</c> (decision 824): a picture that THIS server stores and serves, which the host made with <c>IconImage</c> (re-encoded, 128 px square); it is drawn
/// as an <c>img</c> of the icon's fixed size over the symbol or letter, which stays under it (the img has no background): it shows while the picture loads, when there is no picture or when the load fails (an empty alt draws nothing for a failed one; with script the img is also removed), so nothing of another origin can come in (SEC-02). The symbol is the sprite
/// of this server, like every icon. The picture is decoration, the name stands next to it.
/// </summary>
public sealed class AppIcon : IComponent
{
    private readonly string? _symbol;
    private readonly string _name;
    private readonly string? _image;

    /// <summary>The side the host re-encodes a picture to (<c>IconImage.Side</c>); the <c>img</c> carries it as its width and height, the stylesheet draws it at the icon's size.</summary>
    internal const string ImageSide = "128";

    private static readonly Attr Loading = Attr.Of("loading"), Decoding = Attr.Of("decoding");

    /// <param name="href">The app's address of an icon of this server (kept for the desk's lists and the search). A path of this server, else an exception.</param>
    /// <param name="imageHref">A picture of this server (KIT-04, decision 824): a local path without "..", else an exception; null draws the symbol or letter.</param>
    public AppIcon(string href, string name, string? symbol = null, string? imageHref = null)
    {
        _name = name;
        if (imageHref is not null && !Base.Service.RequestChecks.IsOwnImagePath(imageHref)) throw new ArgumentException("An app's picture is a path of this server (KIT-04).", nameof(imageHref));
        _image = imageHref;
        _symbol = symbol is not null && IconSprite.Has(symbol) ? symbol : null;
        if (!Base.Service.RequestChecks.IsLocalPath(href)) throw new ArgumentException("An app's icon is a path of this server (KIT-04).", nameof(href));
    }

    /// <summary>The icon of an entry: an <c>ImageHref</c> that is not a path of this server (decision 824) is dropped and the symbol or letter is drawn, so data from a store never makes the desk fail.</summary>
    public AppIcon(AppEntry app) : this(app.IconHref, app.Name, app.Symbol, Picture(app)) { }

    /// <summary>The picture an entry is drawn with (the owner, 21 December 2026, "3D-Icons überall"): its own <c>ImageHref</c> when that is a path of this server; else, for an entry WITHOUT a known <c>Symbol</c>, its <c>IconHref</c> when that is a path of this server (an app's own 3D icon). An entry with a known symbol and no <c>ImageHref</c> keeps its symbol (the places of a host share one <c>IconHref</c>). Never an address of another origin (SEC-02).</summary>
    private static string? Picture(AppEntry app)
        => Base.Service.RequestChecks.IsOwnImagePath(app.ImageHref) ? app.ImageHref
         : app.Symbol is not null && IconSprite.Has(app.Symbol) ? null
         : Base.Service.RequestChecks.IsOwnImagePath(app.IconHref) ? app.IconHref : null;

    public void Write(ref Html h)
    {
        h.Open(Tag.Span); h.Class("ico"u8); h.Class("themed"u8); if (_image is not null) h.Class("has-img"u8); h.Set(Attr.AriaHidden, "true");
        if (_symbol is not null) Icon.Write(ref h, _symbol);
        else h.Text(Letter(_name));
        if (_image is not null)
        {
            // over the symbol or letter, which stay under it as the fallback (an empty alt draws nothing when the load fails; kit.js also takes a failed one away)
            h.Open(Tag.Img); h.Class("ico-img"u8); h.Set(Attr.Src, _image); h.Set(Attr.Alt, ""); h.Set(Attr.Width, ImageSide); h.Set(Attr.Height, ImageSide); h.Set(Loading, "lazy"); h.Set(Decoding, "async");
            h.Close(Tag.Img);
        }
        h.Close(Tag.Span);
    }

    /// <summary>The first letter of the name, upper case (the first character that is a letter or digit); a name without one gives a dot.</summary>
    internal static string Letter(string name)
    {
        foreach (var rune in name.EnumerateRunes())
            if (Rune.IsLetterOrDigit(rune)) return Rune.ToUpperInvariant(rune).ToString();
        return "\u00b7";
    }
}

/// <summary>An app in the grid: its icon and its name in one link. An app of another address opens in its own tab.</summary>
public sealed class AppTile(AppEntry app) : IComponent
{
    private static readonly Attr DataApp = Attr.Data("app");

    /// <summary>The tile names its app (<c>data-app</c>) for the script of a grid that is arranged (<see cref="AppGrid.Manage"/>); written after the link's own attributes.</summary>
    public bool Arrange { get; init; }

    /// <summary>The cell of the desktop wall this icon was given (<c>ic-c</c> and <c>ic-r</c> classes of the stylesheet, so it works without script); none: it flows.</summary>
    public DeskIcon? Cell { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.A); h.Class("tl"u8);
        Cell?.Write(ref h);
        h.Set(Attr.Href, app.Href);
        if (!Base.Service.RequestChecks.IsLocalPath(app.Href)) h.NewTab();
        if (Arrange) h.Set(DataApp, app.Id);
        DeskDock.MarkFrame(ref h, app);
        new AppIcon(app).Write(ref h);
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
    /// <summary>Set by an arranged grid: the apps the form of the folder offers (every app of the grid) and the page it posts to. Then the panel holds the form without script (decision 392) and its tiles name their apps.</summary>
    internal IReadOnlyList<AppEntry>? AllApps { get; init; }

    internal string Action { get; init; } = "";

    /// <summary>The cells the person gave this folder in the free grid (decision 900); none: the script places it.</summary>
    internal DeskIcon? Cell { get; init; }

    /// <summary>The id of the folder in the free grid (<c>folder-N</c>), told to the script as <c>data-key</c>.</summary>
    internal string? Key { get; init; }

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
        h.Open(Tag.Button); h.Class("tl"u8); h.Class("folder"u8); Cell?.Write(ref h); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, panel); if (Key is not null) h.Set(Attr.Data("key"), Key);
        h.Open(Tag.Span); h.Class("ico"u8); h.Class("fold"u8);
        for (var i = 0; i < apps.Count && i < 4; i++) new AppIcon(apps[i]).Write(ref h);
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
        foreach (var app in apps) new AppTile(app) { Arrange = AllApps is not null }.Write(ref h);
        h.Close(Tag.Div);
        if (AllApps is { } all) FolderForms.Write(ref h, Action, name, all, apps);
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

    /// <summary>
    /// The grid of a desktop whose desk is kept (decision 392): the person arranges it. Without script by two small forms posted to <c>action</c> (the folder's own, and one for a new folder; the page hands them to <c>ChangeDesk</c>,
    /// kind <c>folder</c>), with script (<c>b-grid</c>, <c>Grid.js</c>) by dragging a tile onto a tile (a new folder), onto a folder (it joins), out of an open folder (it leaves) and within a row (the order). A search shows no arrangement.
    /// </summary>
    public bool Manage { get; init; }

    /// <summary>With <see cref="Manage"/>: the small form for a new folder under the grid. The start menu of the desk leaves it out (the owner, 21 Dec: a folder is made by dragging an icon onto another).</summary>
    public bool NewFolder { get; init; } = true;

    /// <summary>
    /// The drawer of a phone (decision 469): the search, then every app by name in one flat grid, no favourites, no folders, no forms (the folders live on the home screen). The tiles name their apps, for the launcher's script
    /// that carries a held app onto the home screen. Not arranged by itself (no <c>b-grid</c>).
    /// </summary>
    public bool Flat { get; init; }

    /// <summary>Where the script of an arranged grid posts the folders and the order (<c>POST /api/desk</c>); none: it only changes the page in front of the person (the catalogue's demo keeps no desk).</summary>
    public string? SaveTo { get; init; }

    public void Write(ref Html h)
    {
        var byId = new Dictionary<string, AppEntry>(StringComparer.Ordinal);
        foreach (var app in apps) byId.TryAdd(app.Id, app);
        var searching = query is { } q && AppSearch.Fold(q).Length > 0;
        var arrange = Manage && !searching;
        h.Open(arrange ? Tag.BGrid : Tag.Div); h.Class("grid"u8);
        if (arrange) WriteScript(ref h);
        WriteSearch(ref h);
        if (searching) WriteFound(ref h, query!);
        else if (Flat) WriteFlat(ref h);
        else WriteAll(ref h, byId);
        h.Close(arrange ? Tag.BGrid : Tag.Div);
    }

    private static readonly Attr DataSave = Attr.Data("save"), DataFolderName = Attr.Data("folder-name"), DataPicked = Attr.Data("picked"), DataMoved = Attr.Data("moved");

    /// <summary>What the script needs of the page: where to save, and the three texts it says (a name for a new folder, a tile picked up, a tile moved), in the language of the page (I18N-01).</summary>
    private void WriteScript(ref Html h)
    {
        h.Use("c/Grid.js");
        if (SaveTo is { } save) h.Set(DataSave, save);
        h.AttrT(DataFolderName, "grid.folder_new");
        h.AttrT(DataPicked, "grid.picked", ("name", "{name}"));
        h.AttrT(DataMoved, "grid.moved", ("name", "{name}"));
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

    private void WriteFlat(ref Html h)
    {
        h.Open(Tag.Div); h.Class("tiles"u8); h.Class("grid-apps"u8);
        foreach (var app in apps.DistinctBy(a => a.Id).OrderBy(a => AppSearch.Fold(a.Name), StringComparer.Ordinal)) DeskTiles.Write(ref h, app, state, action, ContextMenus, true);
        h.Close(Tag.Div);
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
        // a folder that holds one app (an app of it is gone) is no folder: the app stands among the others
        for (var i = folders.Count - 1; i >= 0; i--)
            if (folders[i].Apps.Count < 2) { foreach (var a in folders[i].Apps) inFolder.Remove(a.Id); folders.RemoveAt(i); }
        var rest = apps.Where(a => !shown.Contains(a.Id) && !inFolder.Contains(a.Id)).DistinctBy(a => a.Id).OrderBy(a => AppSearch.Fold(a.Name), StringComparer.Ordinal).ToList();
        if (favourites.Count > 0 && (folders.Count > 0 || rest.Count > 0)) { h.Open(Tag.H2); h.Class("grid-title"u8); h.T("grid.apps"); h.Close(Tag.H2); }
        h.Open(Tag.Div); h.Class("tiles"u8); h.Class("grid-apps"u8);
        var made = folders.Select(f => new AppFolder(IdPrefix + f.N.ToString(CultureInfo.InvariantCulture), f.Name, f.Apps) { AllApps = Manage ? apps : null, Action = action }).ToList();
        foreach (var folder in made) folder.WriteButton(ref h);
        foreach (var app in rest) DeskTiles.Write(ref h, app, state, action, ContextMenus, Manage);
        h.Close(Tag.Div);
        foreach (var folder in made) folder.WritePanel(ref h);
        if (Manage)
        {
            if (NewFolder) FolderForms.Write(ref h, action, null, apps, []);
            // what the script copies for a folder it makes: the panel's form, empty
            h.Open(Tag.Template); h.Class("fo-tpl"u8); FolderForms.Write(ref h, action, "", apps, []); h.Close(Tag.Template);
        }
    }

    private void Tiles(ref Html h, string cls, IReadOnlyList<AppEntry> list)
    {
        h.Open(Tag.Div); h.Class("tiles"u8); h.Class(cls);
        foreach (var app in list) DeskTiles.Write(ref h, app, state, action, ContextMenus, Flat || (Manage && cls == "grid-fav"));
        h.Close(Tag.Div);
    }
}
