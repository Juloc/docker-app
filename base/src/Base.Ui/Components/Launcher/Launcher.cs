using System.Globalization;

namespace Base.Ui;

/// <summary>
/// The launcher of a phone (SHELL-03, below 600 px; above it the stylesheet hides it): what is at a glance, the widgets, the favourites, the pinned apps of the dock in a row and the search pill that opens the app drawer.
/// The drawer (the whole grid with its search) and the recent apps (the windows the desk remembers, as cards) are the browser's own popovers, so they open and close without script; the search is a GET form, and a page that
/// comes back with <c>?q=</c> shows the drawer open, filtered on the server (a popover cannot start open). Written next to the desktop on the one address: the stylesheet chooses which shows.
/// </summary>
public sealed class Launcher(DeskState state, IReadOnlyList<AppEntry> apps, string action) : IComponent
{
    public const string DrawerId = "l-drawer", RecentsId = "l-recents";

    /// <summary>Where the script of the drawer's grid posts the folders and the order (<c>POST /api/desk</c>); the desktop passes its own.</summary>
    public string? SaveTo { get; init; }

    /// <summary>The address of the search page (decision 398): the pill opens the search of every source, and a round button beside it the drawer of the apps. None: the pill opens the drawer.</summary>
    public string? SearchAt { get; init; }

    /// <summary>The words of the search the page came back with (<c>?q=</c>): the drawer shows, filtered.</summary>
    public string? Query { get; init; }

    /// <summary>What is at a glance: a line or two of the app (the day, what is next). Optional.</summary>
    public IComponent? Glance { get; init; }

    /// <summary>The widget tiles of the home screen (SHELL-04, decision 402): the person's widgets in a grid of two cells, a 1x1 one cell, a 2x1 and a 2x2 the whole width; the frames of other apps' widgets need <see cref="Origins"/>.</summary>
    internal List<(WidgetEntry Entry, string Size)> WidgetTiles { get; init; } = [];

    /// <summary>The origins the host lists as programs (the frames of the tiles).</summary>
    internal IReadOnlyCollection<string> Origins { get; init; } = [];

    /// <summary>There are widgets to choose from: a link under the tiles opens the picker (<c>?widgets=1</c>).</summary>
    public bool WidgetsAvailable { get; init; }

    /// <summary>The name of the person: their initial opens the person menu (<c>person-menu</c>) from the launcher. None: no button (the catalogue).</summary>
    public string? PersonName { get; init; }

    /// <summary>The number of unread notifications (decision 399): the bell beside the person's initial opens the panel <c>d-notices</c>, which stands outside the desk. Negative: no bell (the catalogue's inline launcher).</summary>
    public int Unread { get; init; } = -1;

    /// <summary>Only for the catalogue: the launcher is a box in the page, not the whole screen.</summary>
    public bool Inline { get; init; }

    public void Write(ref Html h)
    {
        var byId = new Dictionary<string, AppEntry>(StringComparer.Ordinal);
        foreach (var app in apps) byId.TryAdd(app.Id, app);
        h.Use("c/Home.js");
        h.Open(Tag.BHome); h.Class("launcher"u8); h.Class("ico-round"u8); if (Inline) h.Class("inline"u8);
        WriteScript(ref h);

        // glance, widgets and the home grid are ONE scroll area (the Pixel's home screen); the dock and the search bar stay where they are
        h.Open(Tag.Div); h.Class("l-scroll"u8);
        h.Open(Tag.Div); h.Class("l-top"u8);
        h.Open(Tag.Div); h.Class("l-glance"u8); Glance?.Write(ref h); h.Close(Tag.Div);
        if (Unread >= 0)
        {
            h.Open(Tag.Button); h.Class("d-mb"u8); h.Class("l-bell"u8); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, DeskFrame.NoticesId); h.AttrT(Attr.AriaLabel, "notif.bell"); h.AttrT(Attr.Title, "notif.bell");
            h.Open(Tag.Span); h.Class("d-rel"u8); Icon.Write(ref h, Ic.Bell); Bell.Count(ref h, Unread, "d-cnt"u8); h.Close(Tag.Span);
            h.Close(Tag.Button);
        }
        if (PersonName is { } name)
        {
            h.Open(Tag.Button); h.Class("d-mb"u8); h.Class("d-person"u8); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, "person-menu"); h.Set(Attr.AriaHasPopup, "menu"); h.AttrT(Attr.AriaLabel, "shell.person_menu");
            DeskFrame.Initial(ref h, name);
            h.Close(Tag.Button);
        }
        h.Close(Tag.Div);

        if (WidgetTiles.Count > 0 || WidgetsAvailable)
        {
            h.Open(Tag.Div); h.Class("l-widgets"u8);
            global::Base.Ui.WidgetTiles.WriteAll(ref h, WidgetTiles, Origins, action);
            h.Close(Tag.Div);
            if (WidgetsAvailable) { h.Open(Tag.Div); h.Class("l-wmore"u8); new LinkButton(action + "?widgets=1", "desk.widgets_add", ButtonKind.Quiet) { IconName = Ic.Plus }.Write(ref h); h.Close(Tag.Div); }
        }

        // the home screen (decision 467, 469): the favourites that are in no folder, else every app that is in none, and the person's folders after them; a person who has chosen nothing yet does not find an empty screen.
        // The pinned apps stand in the dock, else the first four. What is shown is what a first arrangement makes the favourites (HomeArrange).
        var (shown, made) = HomeSet(state, apps, byId, action);
        h.Open(Tag.Div); h.Class("tiles"u8); h.Class("l-fav"u8);
        if (Math.Min(5, (shown.Count + made.Count + 3) / 4) is var rows and > 0) h.Class("r" + rows.ToString(CultureInfo.InvariantCulture));       // the rows are held before the tiles are read (decision 721)
        foreach (var id in shown) DeskTiles.Write(ref h, byId[id], state, action, true, true, shown);
        foreach (var folder in made) folder.WriteButton(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        foreach (var folder in made) folder.WritePanel(ref h);

        // what a person drags to, while dragging: the remove target at the top (the script shows it)
        h.Open(Tag.Div); h.Class("l-remove"u8); h.Set(Attr.AriaHidden, "true");
        Icon.Write(ref h, Ic.X);
        h.Open(Tag.Span); h.T("home.remove"); h.Close(Tag.Span);
        h.Close(Tag.Div);

        h.Open(Tag.Div); h.Class("l-dock"u8);
        foreach (var id in DockIds(state, apps, byId)) DeskTiles.Write(ref h, byId[id], state, action, true, true);
        h.Close(Tag.Div);

        // the strip at the bottom edge: a swipe up from it opens the open apps (Switch.js); the button of the recents does the same for a person who does not swipe
        if (!Inline) { h.Open(Tag.Div); h.Class("l-edge"u8); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Div); }

        h.Open(Tag.Div); h.Class("l-bar"u8);
        h.Open(Tag.Button); h.Class("l-pill"u8); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, SearchAt is null ? DrawerId : SearchPanel.Id);
        Icon.Write(ref h, Ic.Search);
        h.Open(Tag.Span); h.T(SearchAt is null ? "desk.launcher_search" : "search.pill"); h.Close(Tag.Span);
        h.Close(Tag.Button);
        if (SearchAt is not null)
        {
            // the apps, all of them: the drawer that the pill opened before
            h.Open(Tag.Button); h.Class("l-round"u8); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, DrawerId); h.AttrT(Attr.AriaLabel, "desk.start"); h.AttrT(Attr.Title, "desk.start");
            Icon.Write(ref h, Ic.Grid);
            h.Close(Tag.Button);
        }
        h.Open(Tag.Button); h.Class("l-round"u8); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, RecentsId); h.AttrT(Attr.AriaLabel, "desk.recents"); h.AttrT(Attr.Title, "desk.recents");
        Icon.Write(ref h, Ic.Clock);
        h.Close(Tag.Button);
        h.Close(Tag.Div);

        WriteDrawer(ref h);
        WriteRecents(ref h, byId);
        h.Close(Tag.BHome);
    }

    private const int HomeDock = 4;

    /// <summary>The apps of the dock (the phone's row, the PC's taskbar), the one rule: the pinned apps, else, for a person who has not arranged anything, the first four. Shared, so the two never differ.</summary>
    internal static List<string> DockIds(DeskState state, IReadOnlyList<AppEntry> apps, IReadOnlyDictionary<string, AppEntry> byId)
    {
        var dock = state.Pinned.Where(byId.ContainsKey).Take(HomeDock).ToList();
        if (dock.Count == 0 && !state.Arranged) dock = apps.Select(a => a.Id).Distinct(StringComparer.Ordinal).Take(HomeDock).ToList();
        return dock;
    }

    /// <summary>
    /// The person's grid (decisions 467, 469): the favourites that are in no folder, else every app that is in none, and the person's folders after them. The phone's home screen and the PC's desktop icons (decision 506) show this one set.
    /// </summary>
    internal static (List<string> Shown, List<AppFolder> Folders) HomeSet(DeskState state, IReadOnlyList<AppEntry> apps, IReadOnlyDictionary<string, AppEntry> byId, string action, string prefix = "h-")
    {
        var inFolder = new HashSet<string>(StringComparer.Ordinal);
        var folders = new List<(int N, string Name, List<AppEntry> Apps)>();
        for (var i = 0; i < state.Folders.Count; i++)
        {
            var list = state.Folders[i].Apps.Where(byId.ContainsKey).Select(id => byId[id]).DistinctBy(a => a.Id).ToList();
            if (list.Count >= 2) { folders.Add((i, state.Folders[i].Name, list)); foreach (var a in list) inFolder.Add(a.Id); }
        }
        var favourites = state.Favourites.Where(id => byId.ContainsKey(id) && !inFolder.Contains(id)).Distinct(StringComparer.Ordinal).ToList();
        var arranged = state.Favourites.Count > 0 || state.Arranged;
        // an app new to the person (not in Known, in no folder) is put at the end of an arranged grid, like a phone puts a new app on its home screen;
        // a desk stored without Known counts the favourites, the apps of folders and the pinned ones as known, every other app is new once
        if (arranged)
        {
            var seen = state.Known is { } known ? new HashSet<string>(known, StringComparer.Ordinal) : new HashSet<string>(state.Favourites.Concat(state.Pinned).Concat(state.Folders.SelectMany(f => f.Apps)), StringComparer.Ordinal);
            var have = new HashSet<string>(favourites, StringComparer.Ordinal);
            foreach (var a in apps) if (!seen.Contains(a.Id) && !inFolder.Contains(a.Id) && have.Add(a.Id)) favourites.Add(a.Id);
        }
        var shown = arranged ? favourites : [.. apps.Select(a => a.Id).Distinct(StringComparer.Ordinal).Where(id => !inFolder.Contains(id))];
        var made = folders.Select(f => new AppFolder(prefix + f.N.ToString(CultureInfo.InvariantCulture), f.Name, f.Apps) { AllApps = apps, Action = action }).ToList();
        return (shown, made);
    }
    private static readonly Attr DataSave = Attr.Data("save"), DataFolderName = Attr.Data("folder-name"), DataPicked = Attr.Data("picked"), DataMoved = Attr.Data("moved");

    /// <summary>What the script needs of the page: where to save (<c>POST /api/desk</c>; none in the catalogue's demo) and the words it says, in the language of the page (I18N-01).</summary>
    private void WriteScript(ref Html h)
    {
        if (SaveTo is { } save) h.Set(DataSave, save);
        h.AttrT(DataFolderName, "grid.folder_new");
        h.AttrT(DataPicked, "grid.picked", ("name", "{name}"));
        h.AttrT(DataMoved, "grid.moved", ("name", "{name}"));
    }

    private void WriteDrawer(ref Html h)
    {
        var open = DeskFrame.Searching(Query);
        DeskFrame.OpenPanel(ref h, DrawerId, "l-drawer", "l-shown", open);
        h.Open(Tag.Div); h.Class("l-handle"u8); h.Close(Tag.Div);
        if (open) new LinkButton(action, "common.close", ButtonKind.Quiet) { IconName = Ic.X, IconOnly = true }.Write(ref h);
        new AppGrid(apps, state, Query, action) { IdPrefix = "l-", ContextMenus = true, Flat = true }.Write(ref h);
        h.Close(Tag.Div);
    }

    private void WriteRecents(ref Html h, Dictionary<string, AppEntry> byId)
    {
        DeskFrame.OpenPanel(ref h, RecentsId, "l-recents", "l-shown", false);
        h.Open(Tag.H2); h.Class("grid-title"u8); h.T("desk.recents"); h.Close(Tag.H2);
        var any = false;
        foreach (var window in state.Windows)
        {
            if (!byId.TryGetValue(window.App, out var app)) continue;
            any = true;
            h.Open(Tag.A); h.Class("l-card"u8); h.Set(Attr.Href, window.Href); if (!Base.Service.RequestChecks.IsLocalPath(window.Href)) h.NewTab();
            new AppIcon(app).Write(ref h);
            h.Open(Tag.Span); h.Text(app.Name); h.Close(Tag.Span);
            h.Close(Tag.A);
        }
        if (!any) new EmptyState(Ic.Clock, "desk.recents_none", "desk.recents_none_text").Write(ref h);
        h.Close(Tag.Div);
    }
}
