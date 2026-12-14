using System.Globalization;
using Base.Service;

namespace Base.Ui;

/// <summary>
/// A window of the desktop as the server writes it (decision 389 part 4): the app, its place and state from the person's desk (<see cref="DeskWindow"/>: fractions of the work area, drawn in steps of 5 %, and the state
/// <c>normal</c>, <c>min</c>, <c>max</c>, <c>left</c>, <c>right</c>), a title bar with the app's icon, its name and the "⋯" menu (the context menu of a window), and its <paramref name="body"/>. The windows that move, resize, snap, minimise
/// and close come with the script of the desk (<c>Desk.js</c>, decision 390); what the server writes is the window where this device left it. A page inside a window keeps its own shell: the body is the app's own, never the frame of this one.
/// </summary>
public sealed class DeskWin(AppEntry app, DeskWindow place, IComponent body) : IComponent
{
    /// <summary>The window that has the focus (the highest, with the clear shadow); the menu bar names its app.</summary>
    public bool Focus { get; init; }

    public AppEntry App => app;

    /// <summary>Set by the page host from the services: gives the app of the window the symbol it lacks (decision 468).</summary>
    internal IAppSymbols? Symbols { get; set; }

    /// <summary>Where the window's program opens.</summary>
    public string Href => place.Href;

    /// <summary>The script shows the program itself (its address, <c>DeskWindow.Href</c>) in this window instead of <c>body</c>, when the host lists its origin (<see cref="DeskFrame.Frames"/>); the body is what a window without script and a program that cannot be shown have.</summary>
    public bool Live { get; init; }

    /// <summary>A fraction of the work area as the step of 5 % a stylesheet class names (0 to 100).</summary>
    private static string Step(string prefix, double fraction) => prefix + ((int)Math.Round(Math.Clamp(fraction, 0, 1) * 20, MidpointRounding.AwayFromZero) * 5).ToString(CultureInfo.InvariantCulture);

    private static readonly Attr DataApp = Attr.Data("app"), DataHref = Attr.Data("href"), DataFrame = Attr.Data("frame"), DataDock = Attr.Data("dock"), DataAct = Attr.Data("act");

    public void Write(ref Html h) => Write(ref h, false);

    private static void Control(ref Html h, string act, string labelKey, string? icon)
    {
        h.Open(Tag.Button); h.Class("d-wc"u8); if (icon is null) h.Class("max"u8); h.Set(Attr.Type, "button"); h.Set(DataAct, act); h.AttrT(Attr.AriaLabel, labelKey); h.AttrT(Attr.Title, labelKey);
        if (icon is null) { h.Open(Tag.I); h.Close(Tag.I); } else Icon.Write(ref h, icon);
        h.Close(Tag.Button);
    }

    /// <param name="framed">The host lists the origin of this window's address (SEC-02): the script shows the program in the window; else the window keeps what the page wrote.</param>
    internal void Write(ref Html h, bool framed)
    {
        h.Open(Tag.Section); h.Class("d-win"u8);
        if (Focus) h.Class("focus"u8);
        if (place.State != "normal" && DeskWindow.States.Contains(place.State)) h.Class("st-" + place.State);
        h.Class(Step("wx-", place.X)); h.Class(Step("wy-", place.Y)); h.Class(Step("ww-", place.W)); h.Class(Step("wh-", place.H));
        h.Set(Attr.AriaLabel, app.Name);
        var filled = Symbols?.Fill([app])[0] ?? app;
        h.Set(DataApp, app.Id); h.Set(DataHref, place.Href);
        if (framed && Live) { h.Flag(DataFrame); if (filled.Dock) h.Flag(DataDock); }      // data-dock: only the window of an app whose manifest opted in (decision 475)
        var a = app;
        var title = new Inline((ref Html w) =>
        {
            new AppIcon(filled).Write(ref w);
            w.Open(Tag.B); w.Text(a.Name); w.Close(Tag.B);
            w.Open(Tag.Span); w.Class("d-grow"u8); w.Close(Tag.Span);
            // minimise, maximise and close: buttons that only the script of the desk shows (b-desk:defined), a window without script is where the desk left it
            w.Open(Tag.Span); w.Class("d-wctl"u8);
            Control(ref w, "min", "desk.minimize", Ic.Minus);
            Control(ref w, "max", "desk.maximize", null);
            Control(ref w, "close", "common.close", Ic.X);
            w.Close(Tag.Span);
        });
        new ContextMenu("window", DeskMenus.Window(app), title) { Class = "d-wbar" }.Write(ref h);
        h.Open(Tag.Div); h.Class("d-wbody"u8); body.Write(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Section);
    }
}

/// <summary>
/// The desktop shell of an app (SHELL-03): what a page with <c>Workspace.Desktop</c> shows instead of the SHELL-01 frame (<see cref="PageBody.Desktop"/>). From 600 px wide: the menu bar (start, the name of the app in front,
/// search, the bell, date and time, the person menu), the wallpaper with its widgets and the windows, and the dock with the pinned apps. On a phone the same page shows the launcher. Every part is a popover or a link: the start
/// (the app grid with its search), the notices and the person menu open without script, and a change of the dock's side or a pin is a small form posted to <paramref name="action"/>, the page itself, which hands the fields to
/// <c>ChangeDesk</c> (<c>DeskChange.FromForm</c>). The page names the workspace in its attribute (PAGE-01).
/// </summary>
public sealed class DeskFrame(DeskState state, IReadOnlyList<AppEntry> apps, string action)
{
    public const string StartId = "d-start", NoticesId = "d-notices", TemplateId = "d-wtpl";

    private static readonly Attr DataSave = Attr.Data("save");

    /// <summary>The words of the app search (<c>?q=</c>) the page came back with: the start popover and the drawer of the launcher show, filtered on the server.</summary>
    public string? Query { get; init; }

    /// <summary>Set by the page host from the services (the base fills the symbols of foreign apps itself, decision 468); none: the entries stay as the page gave them.</summary>
    internal IAppSymbols? Symbols { get; set; }

    /// <summary>
    /// The address of the search page of the desk (decision 398, <c>/desk/search</c> of the base; its live part is <c>&lt;address&gt;/results</c>). Set: the search button of the menu bar, the pill of the phone and Ctrl or Cmd with K open the panel
    /// of the search of every source; none: they open the start panel with its search of the apps, as before.
    /// </summary>
    public string? SearchAt { get; init; }

    /// <summary>The windows the page writes, in the order they are drawn (the last is the highest).</summary>
    public IReadOnlyList<DeskWin> Windows { get; init; } = [];

    /// <summary>
    /// The widgets the host knows (SHELL-04, decision 402): the person's choice (<see cref="DeskState.Widgets"/>) is drawn from them, on the wall and on the phone's home, and the picker lists them. A tile is a frame of its fixed size at the widget's address
    /// (an origin must be on <see cref="Frames"/>, or the own server), never another app's markup in this page.
    /// </summary>
    public IReadOnlyList<WidgetEntry> WidgetCatalog { get; init; } = [];

    /// <summary>The page came back with <c>?widgets=1</c>: the picker shows open (a popover cannot start open), with a link that closes it.</summary>
    public bool WidgetsOpen { get; init; }

    /// <summary>
    /// The origins of the programs a window may show (SEC-02, decision 390): what the host holds of the apps it knows (<see cref="DeskFrames.Origins"/>), NEVER a value of the request. The page host writes exactly these into the
    /// <c>frame-src</c> of this page's content policy; an app whose address is on the list is marked for a window, every other one is a link in a new tab.
    /// </summary>
    public IReadOnlyList<string> Frames { get; init; } = [];

    /// <summary>The address the script posts the layout of the windows to (<c>ChangeDesk</c>, <c>/api/desk</c>); none: the layout is not kept (the catalogue's demo).</summary>
    public string? SaveTo { get; init; }

    /// <summary>
    /// The app this desk belongs to (decision 502, the owner's pattern D2): its own places (a path of this server: the settings, the store, the people) open as windows of this app, grouped under its icon in the taskbar. Set, and the host's
    /// <c>DeskOptions.OwnPlaces</c> on: a link to a place of this server that is clicked in the desk, its start panel, its search or its menus opens in a window instead of leaving the desk (never the desk page itself), the page's content policy
    /// frames <c>'self'</c>, and <see cref="Open"/> is honoured. None: the desk is as it was.
    /// </summary>
    public AppEntry? Places { get; init; }

    /// <summary>The place the page came back with in <c>?open=</c> (a deep link, decision 503): opened as a window when the desk is shown. Only a path of this server that is not the desk itself is taken (<see cref="DeskPlaces.OpenPath"/>).</summary>
    public string? Open { get; init; }

    /// <summary>Set by the page host: the host's option <c>OwnPlaces</c> is on and <see cref="Places"/> is set.</summary>
    internal bool OwnPlaces { get; set; }

    internal IReadOnlyList<string> Origins => DeskFrames.Clean(Frames);

    /// <summary>A widget of this server is on the wall: the policy names <c>'self'</c> as a frame source (decision 402).</summary>
    internal bool NeedsSelfFrame => WidgetTiles.NeedsSelf(state, WidgetCatalog);

    /// <summary>What is at a glance on the launcher of a phone.</summary>
    public IComponent? Glance { get; init; }

    /// <summary>The notices the bell opens; none: the list of the base's notifications (decision 399, filled by the script from <c>/notifications/panel</c>). <see cref="NoticeCount"/> is the number on the bell; 0: the person's unread notifications.</summary>
    public IComponent? Notices { get; init; }

    public int NoticeCount { get; init; }

    internal static bool Searching(string? query) => query is { } q && AppSearch.Fold(q).Length > 0;

    /// <summary>The first letter of a name in the round mark of the person (as the person button of SHELL-01).</summary>
    internal static void Initial(ref Html h, string name)
    {
        h.Open(Tag.Span); h.Class("avatar"u8);
        var len = name.Length == 0 ? 0 : StringInfo.GetNextTextElementLength(name);
        h.Text(name.AsSpan(0, len));
        h.Close(Tag.Span);
    }

    /// <summary>
    /// The element of a panel that opens by a button: the browser's popover, or, when the page came back with a search (a popover cannot start open), a plain box of the same look that the person closes by a link.
    /// </summary>
    internal static void OpenPanel(ref Html h, string id, string cls, string shown, bool open)
    {
        h.Open(Tag.Div); h.Class(cls); if (open) h.Class(shown);
        h.Set(Attr.Id, id);
        if (!open) h.Flag(Attr.Popover);
    }

    /// <summary>Everything the page is: the desktop, the launcher and the person menu. Written by the page host in place of the SHELL-01 frame.</summary>
    internal void Write(ref Html h, ShellInfo info, RequestScope scope, Caller caller, string next)
    {
        h.UseWorkspace(Workspace.Desktop);
        var origins = Origins;
        var listed = Symbols?.Fill(apps) ?? apps;
        foreach (var window in Windows) window.Symbols = Symbols;
        var shown = new List<AppEntry>(listed.Count);
        foreach (var app in listed) shown.Add(DeskFrames.Framable(app.Href, origins) ? app with { Frame = true } : app);
        var byId = new Dictionary<string, AppEntry>(StringComparer.Ordinal);
        foreach (var app in shown) byId.TryAdd(app.Id, app);
        // the taskbar: the pinned apps, on a new desk the first four, the same rule as the phone's row (Launcher.DockIds)
        var pinned = new List<AppEntry>();
        foreach (var id in Launcher.DockIds(state, shown, byId)) pinned.Add(byId[id]);

        // without script (PAGE-01, decision 505) the page names itself, and the apps are a plain list of links: the heading is the page's title (written by the page host), this is the list
        h.Open(Tag.Nav); h.Class("sr-only"u8); h.AttrT(Attr.AriaLabel, "grid.apps");
        h.Open(Tag.Ul);
        foreach (var app in shown) { h.Open(Tag.Li); h.Open(Tag.A); h.Set(Attr.Href, app.Href); h.Text(app.Name); h.Close(Tag.A); h.Close(Tag.Li); }
        h.Close(Tag.Ul);
        h.Close(Tag.Nav);
        h.Open(Tag.BDesk); h.Class("d-desk"u8);
        if (SaveTo is { } save) h.Set(DataSave, save);
        // the places of this app open as windows (decision 502): the script reads the id of the app and the path of this desk (it never opens that one); a deep link names the place to open
        var places = OwnPlaces && Places is not null;
        if (places) { h.Set(Attr.Data("places"), Places!.Id); h.Set(Attr.Data("places-name"), Places.Name); h.Set(Attr.Data("desk-path"), action); if (DeskPlaces.OpenPath(Open, action) is { } open) h.Set(Attr.Data("open"), open); }
        h.Use("c/Desk.js");
        h.Use("c/Switch.js");
        h.AttrT(Attr.Data("folder-name"), "grid.folder_new"); h.AttrT(Attr.Data("wall-pick"), "desk.wall_pick", ("name", "{name}"));      // the words the wall's icons say (DeskIcons.js, decision 554)
        WriteSwitch(ref h);
        WriteSnaps(ref h);
        h.Open(Tag.A); h.Class("skip"u8); h.Set(Attr.Href, "#main"); h.T("shell.skip"); h.Close(Tag.A);
        if (WidgetCatalog.Count > 0) new ContextMenu("desk", DeskMenus.Desk(action), new Inline(static (ref Html _) => { })) { Class = "d-wall" }.Write(ref h);
        else { h.Open(Tag.Div); h.Class("d-wall"u8); h.Close(Tag.Div); }
        var tiles = WidgetTiles.Resolve(state, WidgetCatalog);
        h.Open(Tag.Main); h.Class("d-work"u8); h.Set(Attr.Id, "main"); h.Set(Attr.Tabindex, "-1");
        if (tiles.Count > 0)
        {
            h.Open(Tag.BWidgets); h.Class("d-widgets"u8); h.Use("c/Widgets.js"); if (SaveTo is { } to) h.Set(DataSave, to);
            WidgetTiles.WriteAll(ref h, tiles, origins, action);
            h.Close(Tag.BWidgets);
        }
        WriteIcons(ref h, shown, byId);
        foreach (var window in Windows) window.Write(ref h, DeskFrames.Framable(window.Href, origins) || (places && window.App.Id == Places!.Id && RequestChecks.IsLocalPath(window.Href)));
        h.Close(Tag.Main);
        new DeskDock(pinned, action) { Tray = new Inline((ref Html t) => WriteTray(ref t, caller, NoticeCount > 0 ? NoticeCount : caller.Unread)) }.Write(ref h);
        WriteStart(ref h, shown);
        if (origins.Count > 0 || places) WriteTemplate(ref h);
        if (places) WritePlacesIcon(ref h, Symbols?.Fill([Places!])[0] ?? Places!);
        h.Close(Tag.BDesk);

        var unread = NoticeCount > 0 ? NoticeCount : caller.Unread;
        new Launcher(state, shown, action) { Unread = unread, SearchAt = SearchAt, SaveTo = SaveTo, Query = Query, Glance = Glance, WidgetTiles = tiles, Origins = origins, WidgetsAvailable = WidgetCatalog.Count > 0, PersonName = caller.Name }.Write(ref h);
        // outside the desk element: the desk is not displayed on a phone, and the pill of the launcher opens this panel there
        if (SearchAt is { } searchAt) SearchPanel.Write(ref h, searchAt);
        // the centre of the notifications (SHELL-05): the popover of the bell of the menu bar and of the phone's launcher, so also outside the desk element
        WriteNotices(ref h, unread);
        if (WidgetCatalog.Count > 0) WidgetTiles.WritePicker(ref h, state, WidgetCatalog, action, WidgetsOpen);
        NotifyHost.Write(ref h);
        ShellFrame.PersonMenu(ref h, info, scope, caller, next, "d-menu");
        ZoneReporter.Write(ref h, caller);
    }

    /// <summary>
    /// The icons on the wall (decision 506, pattern D1): the person's grid, the same tiles and folders as the phone's home screen, as a column from the top left that flows into the next one. They stand under the windows and beside the widgets (<c>.d-icons</c>);
    /// the work area ends above the taskbar. Plain links and popovers: without script a click opens (a folder opens its panel); the script adds select and double-click.
    /// </summary>
    private void WriteIcons(ref Html h, List<AppEntry> shown, Dictionary<string, AppEntry> byId)
    {
        var (ids, folders) = Launcher.HomeSet(state, shown, byId, action, "dw-");
        if (ids.Count == 0 && folders.Count == 0) return;
        h.Open(Tag.Nav); h.Class("d-icons"u8); h.AttrT(Attr.AriaLabel, "grid.apps");
        h.Use("c/DeskIcons.js");
        var cells = (state.Icons ?? []).GroupBy(i => i.App).ToDictionary(g => g.Key, g => g.First());
        foreach (var id in ids) DeskTiles.Write(ref h, byId[id], state, action, false, arrange: true, cell: cells.GetValueOrDefault(id));
        foreach (var folder in folders) folder.WriteButton(ref h);
        h.Close(Tag.Nav);
        foreach (var folder in folders) folder.WritePanel(ref h);
        WriteIconMenu(ref h, ids, byId);
        h.Open(Tag.BIcons); h.Close(Tag.BIcons);      // the script of the icons (DeskIcons.js)
    }

    /// <summary>
    /// The ONE menu of all icons on the wall (decision 554): the page carries it once, not once for every icon (PERF-01). <c>DeskIcons.js</c> opens it at the pointer (right click, Shift+F10, long press) and puts the id of the icon into its forms first;
    /// every line is an ordinary post to the desk page (<c>ChangeDesk</c>), so it needs no script of its own. Without script nothing opens it and it stays hidden.
    /// </summary>
    private void WriteIconMenu(ref Html h, List<string> ids, Dictionary<string, AppEntry> byId)
    {
        const int MaxFolders = 12;
        var items = new List<MenuItem>
        {
            MenuItem.Link("desk.open", "#open", Ic.External), MenuItem.Separator(),
            MenuItem.Post("desk.pin", action, Ic.Grid, false, ("kind", "pin"), ("value", ""), ("on", "1")),
            MenuItem.Post("desk.unpin", action, Ic.Grid, false, ("kind", "pin"), ("value", ""), ("on", "0")),
            MenuItem.Separator(),
        };
        var into = new List<MenuItem>();
        var count = 0;
        foreach (var folder in state.Folders)
        {
            var members = folder.Apps.Where(byId.ContainsKey).Distinct(StringComparer.Ordinal).ToList();
            if (members.Count < 2 || count++ >= MaxFolders) continue;
            var fields = new List<(string, string)> { ("kind", "folder"), ("was", folder.Name), ("name", folder.Name) };
            foreach (var id in members) fields.Add(("apps", id));
            fields.Add(("apps", ""));       // the icon that goes in: the script fills the last one
            into.Add(new MenuItem(MenuKind.Post, null, action, Ic.Folder, false, false, folder.Name, [.. fields]));
        }
        if (into.Count > 0) { items.Add(MenuItem.Heading("desk.wall_into")); items.AddRange(into); }
        items.Add(MenuItem.Link("desk.wall_new_folder", "#folder", Ic.Plus));
        items.Add(MenuItem.Separator());
        var gone = new List<(string, string)> { ("kind", "home"), ("name", "off-home"), ("value", "") };
        if (state.Favourites.Count == 0 && !state.Arranged) foreach (var id in ids) gone.Add(("apps", id));
        items.Add(MenuItem.Post("desk.wall_remove", action, Ic.X, false, [.. gone]));
        new ContextMenu("app", new Menu("desk.icon_menu", [.. items]), new Inline(static (ref Html _) => { })) { Class = "d-icon-menu" }.Write(ref h);
    }

    private static readonly Attr DataSwitch = Attr.Data("switch"), DataZone = Attr.Data("zone");

    /// <summary>
    /// The picker of snap layouts (like Windows 11): halves, thirds and quarters as small diagrams whose zones are buttons. Hidden; <c>Desk.js</c> shows it under the maximise button of a window when the pointer rests there and snaps the window into the zone
    /// that is clicked. Every word is written here (an accessible name for each zone); without script it stays hidden and nothing refers to it.
    /// </summary>
    private static void WriteSnaps(ref Html h)
    {
        h.Open(Tag.Div); h.Class("d-snaps"u8); h.Flag(Attr.Hidden); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, "desk.snap_layouts");
        foreach (var (kind, zones) in new (string, string[])[] { ("halves", ["left", "right"]), ("thirds", ["third1", "third2", "third3"]), ("quarters", ["tl", "tr", "bl", "br"]) })
        {
            h.Open(Tag.Div); h.Class("d-sl"u8); h.Class(kind);
            foreach (var zone in zones)
            {
                h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Set(DataZone, zone); h.AttrT(Attr.AriaLabel, "desk.zone_" + zone);
                h.Close(Tag.Button);
            }
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }

    /// <summary>
    /// The app switcher (decision 395, <c>Switch.js</c>): the strip of Alt+Tab (filled by the script from the windows), the line of an overview without a window, "close all" and the home bar of a phone. It stands BEFORE the menu bar, so that
    /// <c>b-switch:defined ~</c> shows the overview button only where the script runs (PAGE-01); every word is written here, the script makes no text. Every part is hidden until the script gives the desk a mode.
    /// </summary>
    private static void WriteSwitch(ref Html h)
    {
        h.Open(Tag.BSwitch); h.Class("d-switch"u8);
        h.Open(Tag.Div); h.Class("d-altab"u8); h.Set(Attr.Role, "listbox"); h.AttrT(Attr.AriaLabel, "desk.switcher"); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("d-over-empty"u8); h.Open(Tag.Span); h.T("desk.overview_empty"); h.Close(Tag.Span); h.Close(Tag.Div);
        h.Open(Tag.Button); ButtonLook.Classes(ref h, ButtonKind.Tonal, false, false); h.Class("d-clear"u8); h.Set(Attr.Type, "button"); h.Set(DataSwitch, "clear"); h.T("desk.recents_clear"); h.Close(Tag.Button);
        h.Open(Tag.Div); h.Class("d-homebar"u8);
        h.Open(Tag.Button); h.Set(Attr.Type, "button"); h.Set(DataSwitch, "home"); h.AttrT(Attr.AriaLabel, "desk.home"); h.AttrT(Attr.Title, "desk.home"); h.Open(Tag.I); h.Close(Tag.I); h.Close(Tag.Button);
        h.Close(Tag.Div);
        h.Close(Tag.BSwitch);
    }

    /// <summary>
    /// The right end of the taskbar (decision 500): the overview of all windows (only script shows it), the search, the bell with its count, the clock with the date and the person. The clock is a <c>b-clock</c>: the server writes the time in the person's
    /// zone as it knows it; the script sets it again in the zone of the person's choice, or of this device when the person has none yet, and keeps it running, so a first visit does not show the installation's zone (UTC).
    /// </summary>
    private void WriteTray(ref Html h, Caller caller, int unread)
    {
        h.Open(Tag.Span); h.Class("d-tray"u8);
        // the overview of all windows: a button that only the script of the switcher shows (Alt+O is its key)
        h.Open(Tag.Button); h.Class("d-mb"u8); h.Class("d-sw-btn"u8); h.Set(Attr.Type, "button"); h.Set(DataSwitch, "overview"); h.AttrT(Attr.AriaLabel, "desk.overview"); h.AttrT(Attr.Title, "desk.overview");
        Icon.Write(ref h, Ic.Monitor);
        h.Close(Tag.Button);
        // the search opens the panel of the search when the page has one (decision 398), else the start popover, whose first line is the search field
        h.Open(Tag.Button); h.Class("d-mb"u8); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, SearchAt is null ? StartId : SearchPanel.Id); h.AttrT(Attr.AriaLabel, SearchAt is null ? "desk.search" : "search.title");
        if (SearchAt is not null) h.AttrT(Attr.Title, "desk.search_key");
        Icon.Write(ref h, Ic.Search);
        h.Close(Tag.Button);
        h.Open(Tag.Button); h.Class("d-mb"u8); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, NoticesId); h.AttrT(Attr.AriaLabel, "desk.notices");
        h.Open(Tag.Span); h.Class("d-rel"u8);
        Icon.Write(ref h, Ic.Bell);
        Bell.Count(ref h, unread, "d-cnt"u8);
        h.Close(Tag.Span);
        h.Close(Tag.Button);
        h.Use("c/Clock.js");
        h.Open(Tag.BClock); h.Class("d-mb"u8); h.Class("d-clock"u8);
        // the zone the person chose, else the one their device told: a name of the IANA database as the server knows it; none: the script takes the zone of this device
        if (caller.Zone is { Length: > 0 } chosen && chosen != Base.Service.Zones.Device) h.Set(Attr.Data("zone"), chosen);
        else if (caller.DeviceZone is { Length: > 0 } device) h.Set(Attr.Data("zone"), device);
        h.ShortDate(h.Context.Now); h.Text(" "); h.Clock(h.Context.Now);
        h.Close(Tag.BClock);
        h.Open(Tag.Button); h.Class("d-mb"u8); h.Class("d-person"u8); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, "person-menu"); h.Set(Attr.AriaHasPopup, "menu"); h.AttrT(Attr.AriaLabel, "shell.person_menu");
        Initial(ref h, caller.Name);
        h.Close(Tag.Button);
        h.Close(Tag.Span);
    }

    /// <summary>The window the script copies for a program that opens in one: the same markup as a window of the page, empty (nothing of a program is written from text by the script, SEC-05).</summary>
    private static void WriteTemplate(ref Html h)
    {
        h.Open(Tag.Template); h.Set(Attr.Id, TemplateId);
        new DeskWin(new AppEntry("", "", "/icon.svg", "/"), new DeskWindow("", "/", 0.1, 0.1, 0.5, 0.5, "normal"), new Inline(static (ref Html _) => { })) { Live = true }.Write(ref h, true);
        h.Close(Tag.Template);
    }

    /// <summary>The themed icon of the app whose places open as windows (decision 468), the script copies it into such a window; nothing of it is made from text.</summary>
    private static void WritePlacesIcon(ref Html h, AppEntry app)
    {
        h.Open(Tag.Template); h.Set(Attr.Id, "d-ptpl");
        new AppIcon(app).Write(ref h);
        h.Close(Tag.Template);
    }

    private void WriteStart(ref Html h, IReadOnlyList<AppEntry> shown)
    {
        var open = Searching(Query);
        OpenPanel(ref h, StartId, "d-start", "d-shown", open);
        if (open) new LinkButton(action, "common.close", ButtonKind.Quiet) { IconName = Ic.X, IconOnly = true }.Write(ref h);
        new AppGrid(shown, state, Query, action) { IdPrefix = "s-", ContextMenus = true, Manage = true, SaveTo = SaveTo }.Write(ref h);
        h.Close(Tag.Div);
    }

    private void WriteNotices(ref Html h, int unread)
    {
        OpenPanel(ref h, NoticesId, "d-notices", "d-shown", false);
        h.Open(Tag.H2); h.Class("grid-title"u8); h.T("notif.title"); h.Close(Tag.H2);
        if (Notices is { } n) n.Write(ref h);
        else DeskPanel.Write(ref h, unread);
        h.Close(Tag.Div);
    }
}
