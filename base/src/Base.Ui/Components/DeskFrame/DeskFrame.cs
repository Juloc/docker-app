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

    /// <summary>The title of the window when it is not the name of the app (the page that is shown knows it): the bar and the taskbar's list write it; none: the name of the app.</summary>
    public string? Title { get; init; }

    /// <summary>Set by the desk for a phone that comes back to the program it left in front (decision 1132): this window has the focus (true) or not (false); null: as <see cref="Focus"/> says.</summary>
    internal bool? Front { get; set; }

    /// <summary>The page the program showed then; the script opens the window's program there.</summary>
    internal string? Page { get; set; }

    /// <summary>The script shows the program itself (its address, <c>DeskWindow.Href</c>) in this window instead of <c>body</c>, when the host lists its origin (<see cref="DeskFrame.Frames"/>); the body is what a window without script and a program that cannot be shown have.</summary>
    public bool Live { get; init; }

    /// <summary>The window is made of <c>body</c> and stays so (the demo desk's Files and To-Do windows, decision 851): on a phone it counts as a program (a card in the open apps, an app that fills the screen) though the script never puts a frame in it.</summary>
    public bool Own { get; init; }

    /// <summary>What a program puts into its title bar instead of the title (a remote session's bar: the session, its windows, the keys and the view, decision 850, the owner's reference): one bar, not a second one in the window. The title stays for the screen reader.</summary>
    public IComponent? Bar { get; init; }

    /// <summary>The id of the window's app.</summary>
    public string AppId => app.Id;

    /// <summary>A fraction of the work area as the step of 5 % a stylesheet class names (0 to 100).</summary>
    private static string Step(string prefix, double fraction) => prefix + ((int)Math.Round(Math.Clamp(fraction, 0, 1) * 20, MidpointRounding.AwayFromZero) * 5).ToString(CultureInfo.InvariantCulture);

    private static readonly Attr DataApp = Attr.Data("app"), DataHref = Attr.Data("href"), DataFrame = Attr.Data("frame"), DataOwn = Attr.Data("own"), DataAct = Attr.Data("act");

    public void Write(ref Html h) => Write(ref h, false);

    private static void Control(ref Html h, string act, string labelKey, string? icon)
    {
        h.Open(Tag.Button); h.Class("d-wc"u8); if (icon is null) h.Class("max"u8); h.Set(Attr.Type, "button"); h.Set(DataAct, act); h.AttrT(Attr.AriaLabel, labelKey); h.AttrT(Attr.Title, labelKey);
        if (icon is null) { h.Open(Tag.I); h.Close(Tag.I); } else Icon.WriteSmall(ref h, icon);
        h.Close(Tag.Button);
    }

    // back means back (decision 1065): the arrow at the start of the title bar. Hidden: every page has its own before its heading (decision 1074); Desk.js shows this one only in a tab that a desk of before has told its apps to hide theirs
    private static void Back(ref Html h)
    {
        h.Open(Tag.Button); h.Class("d-wc"u8); h.Class("d-wback"u8); h.Set(Attr.Type, "button"); h.Set(DataAct, "back"); h.AttrT(Attr.AriaLabel, "desk.back"); h.AttrT(Attr.Title, "desk.back");
        h.Flag(Attr.Hidden);
        Icon.WriteSmall(ref h, Ic.ArrowLeft);
        h.Close(Tag.Button);
    }

    // the sign for a tab of its own (decision 1051): a real link to the same address as the window menu's line; the script keeps both current (Desk.js #apartAt)
    private static void Apart(ref Html h, string href)
    {
        h.Open(Tag.A); h.Class("d-wc"u8); h.Class("d-wopen"u8); h.Set(Attr.Href, href); h.Set(Attr.Target, "_blank"); h.Set(Attr.Rel, "noopener noreferrer"); h.AttrT(Attr.AriaLabel, "desk.open_tab"); h.AttrT(Attr.Title, "desk.open_tab");
        Icon.WriteSmall(ref h, Ic.External);
        h.Close(Tag.A);
    }

    internal bool Minimised => place.State == "min";

    private static readonly Attr DataEdge = Attr.Data("edge");
    private static readonly string[] Edges = ["n", "s", "e", "w", "ne", "nw", "se", "sw"];

    /// <param name="framed">The host lists the origin of this window's address (SEC-02): the script shows the program in the window; else the window keeps what the page wrote.</param>
    internal void Write(ref Html h, bool framed)
    {
        h.Use("c/DeskFrame.css");
        h.Open(Tag.Section); h.Class("d-win"u8);
        if (Front ?? Focus) h.Class("focus"u8);
        if (place.State != "normal" && DeskWindow.States.Contains(place.State)) h.Class("st-" + place.State);
        h.Class(Step("wx-", place.X)); h.Class(Step("wy-", place.Y)); h.Class(Step("ww-", place.W)); h.Class(Step("wh-", place.H));
        h.Set(Attr.AriaLabel, app.Name);
        var filled = Symbols?.Fill([app])[0] ?? app;
        h.Set(DataApp, app.Id); h.Set(DataHref, place.Href); if (place is { State: "min", Was: { } was } && DeskWindow.States.Contains(was)) h.Set(Attr.Data("was"), was); if (Title is { Length: > 0 } own) h.Set(Attr.Data("title"), own);
        if (Own) { h.Flag(DataFrame); h.Flag(DataOwn); }
        else if (framed && Live) { h.Flag(DataFrame); DeskDock.MarkDock(ref h, filled); }      // data-dock: what the app's manifest says, when it is known
        if (Page is { } page) h.Set(Attr.Data("at"), page);
        var a = app;
        var title = new Inline((ref Html w) =>
        {
            Back(ref w);
            new AppIcon(filled).Write(ref w);
            w.Open(Tag.B); if (Bar is not null) w.Class("sr-only"u8); w.Text(Title is { Length: > 0 } ? Title : a.Name); w.Close(Tag.B);
            if (Bar is { } bar) { w.Open(Tag.Span); w.Class("d-wtools"u8); bar.Write(ref w); w.Close(Tag.Span); }
            else { w.Open(Tag.Span); w.Class("d-grow"u8); w.Close(Tag.Span); }
            // minimise, maximise and close: buttons that only the script of the desk shows (scripting: enabled), a window without script is where the desk left it
            w.Open(Tag.Span); w.Class("d-wctl"u8);
            Control(ref w, "reload", "desk.reload", Ic.Refresh);      // reload the program in this window (the owner, 21 Dec: the layouts stay on the maximise button and in the menu)
            if (a.Href is { Length: > 0 } href && href[0] != '#') Apart(ref w, href);
            Control(ref w, "min", "desk.minimize", Ic.Minus);
            Control(ref w, "max", "desk.maximize", null);
            Control(ref w, "close", "common.close", Ic.X);
            w.Close(Tag.Span);
        });
        new ContextMenu("window", DeskMenus.Window(app), title) { Class = "d-wbar" }.Write(ref h);
        h.Open(Tag.Div); h.Class("d-wbody"u8); body.Write(ref h);
        h.Close(Tag.Div);
        // the handles that resize the window stand from the start (decision 878); Desk.js drags them
        foreach (var edge in Edges) { h.Open(Tag.Span); h.Class("d-rs"u8); h.Set(DataEdge, edge); h.Close(Tag.Span); }
        h.Close(Tag.Section);
    }
}

/// <summary>
/// One quick button of the phone's notices panel (decision 851), a plain link the host points at what it does (the theme, do not disturb, the AI): <see cref="Sub"/> is the small line under the name ("Off"), <see cref="On"/> tints the button.
/// The panel offers only what the host gives here, and the search when the desk has one.
/// </summary>
public sealed record QuickTile(string Label, string Icon, string Href, string? Sub = null, bool On = false);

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

    /// <summary>The battery this browser said on an earlier page (<see cref="Tray.BatteryCookie"/>), set by the page host.</summary>
    internal (int Percent, bool Charging)? SeenBattery { get; set; }

    /// <summary>What this phone kept of the program in front (<see cref="DeskFront.Cookie"/>, decision 1132), set by the page host.</summary>
    internal string? SeenFront { get; set; }

    /// <summary>This browser offered an installation earlier (<see cref="InstallAsk.Cookie"/>), set by the page host.</summary>
    internal bool SeenInstallOffer { get; set; }

    /// <summary>The words of the app search (<c>?q=</c>) the page came back with: the start popover and the drawer of the launcher show, filtered on the server.</summary>
    public string? Query { get; init; }

    /// <summary>
    /// The person the desk opens the apps for, as they know them (the hub: the <c>sub</c>), set only while this browser holds more than one account (decision 1156): every app window, widget and tile of another origin is opened with <c>desk_as</c>, and the app ends a session of anybody else. Null: nothing is added.
    /// </summary>
    public string? As { get; init; }

    /// <summary>What the person must know before going on, as words over the desk that stay until closed (the hub: an app it keeps closed, decision 1156).</summary>
    public IReadOnlyList<IComponent> Alerts { get; init; } = [];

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
    /// Windows of the host's own programs that are not open yet (<see cref="DeskWin.Own"/>, written from <c>body</c>): each stands in the page as a template the script copies when the app's link is used (its icon, its key, the start menu),
    /// so a program the host draws itself opens like any other. Without script the link works as it is.
    /// </summary>
    public IReadOnlyList<DeskWin> OwnApps { get; init; } = [];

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

    /// <summary>The panel over the clock has three keys under its list (decision 1048): "Mark all read", "Clear all" and "All notifications", in place of the list's head and the link under the panel. For the base's own panel
    /// (<see cref="Notices"/> null); a host that writes its own list sets <see cref="NoticeList.Keys"/> on it. Default false.</summary>
    public bool NoticeKeys { get; init; }

    /// <summary>The panel of the notices offers push on this device while it has none (decision 1079); set it only where push can work (<c>PasskeySite.Available</c>).</summary>
    public bool OfferPush { get; init; }

    public int NoticeCount { get; init; }

    /// <summary>The unread notices per app (<see cref="TrayText.PerApp"/>): the phone's status bar shows each as a small icon; none: only the total.</summary>
    public IReadOnlyList<TrayApp> NoticeApps { get; init; } = [];

    /// <summary>The name of an open remote session: a chip in the phone's status bar.</summary>
    public string? Remote { get; init; }

    /// <summary>Only for a fixed demo (the catalogue): the charge the phone's status bar shows. A real host gives none: the device's own battery is shown, where the browser has one (decision 852).</summary>
    public int? Battery { get; init; }

    /// <summary>Only for a fixed demo: the connection the status bar shows (true on, false off). None: the device's own (<c>navigator.onLine</c>).</summary>
    public bool? Online { get; init; }

    /// <summary>The quick buttons of the phone's notices panel (the theme, do not disturb, the AI: only what the host offers); the search of the desk is added when there is one.</summary>
    public IReadOnlyList<QuickTile> Quick { get; init; } = [];

    /// <summary>A small status at the right of the taskbar, before the clock (decision 817): a connection, a battery, a session; none by default.</summary>
    public IComponent? Status { get; init; }

    /// <summary>The updates (decision 903): the key left of the clock with the number of waiting ones, and the sheet over the screen while the desk's own server is updated; none: the host has none.</summary>
    public DeskUpdates? Updates { get; init; }

    /// <summary>The 3D picture of the start button (a path of this server, e.g. the family's <c>julos</c> picture); none, or a picture that is not a path of this server: the kit's grid symbol (decision 850).</summary>
    public string? StartImage { get; init; }

    /// <summary>The picture of a program of a remote group that carries none and is not an app of this desk (a path of this server, e.g. the family's <c>remote</c> picture); none, or a path that is not one of this server: the kit's monitor symbol.</summary>
    public string? RemoteImage { get; init; }

    /// <summary>
    /// What the program of an app may ask the browser for in its window, beside its own full screen and writing the clipboard (decision 966): by the app's id, words of <see cref="DeskAsks"/>. Written by the host from what the owner connected,
    /// never from a request. The browser still asks the person before the microphone. Every other window gets nothing of it.
    /// </summary>
    public IReadOnlyDictionary<string, string> Asks { get; init; } = new Dictionary<string, string>();

    /// <summary>The origins whose window names the microphone: the page's <c>Permissions-Policy</c> has to name them too, or the browser refuses it silently.</summary>
    internal IReadOnlyList<string> MicrophoneOrigins => [.. apps.Where(a => Asks.TryGetValue(a.Id, out var words) && DeskAsks.Clean(words).Contains(DeskAsks.Microphone))
        .Select(a => DeskFrames.OriginOf(a.Href)).OfType<string>().Where(Origins.Contains).Distinct(StringComparer.Ordinal)];

    /// <summary>The id of the app that shows the remote sessions (the Remote app, decision 969): its key stands by itself and opens it (a window without a session, else a new one); a window with sessions belongs to their groups.</summary>
    public string? RemoteApp { get; init; }

    /// <summary>The name of the desk when it may ask once to be installed as an app (<see cref="InstallAsk"/>, decision 970); null: it never asks.</summary>
    public string? AskInstall { get; init; }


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
        h.Use("c/DeskFrame.css"); h.Use("c/DeskFlush.css"); h.Use("c/DeskGroups.css"); h.Use("c/ProgramBar.css"); h.Use("c/Tabs.css"); h.Use("c/Meter.css"); h.Use("c/Meter.js"); h.Use("c/Swipe.js"); h.Use("c/TaskParts.css");       // the desk's own look, first: a later part file refines it
        var origins = Origins;
        var listed = Symbols?.Fill(apps) ?? apps;
        foreach (var window in Windows) window.Symbols = Symbols;
        var shown = new List<AppEntry>(listed.Count);
        foreach (var app in listed) shown.Add(DeskFrames.Framable(app.Href, origins) ? app with { Frame = true } : app);
        var byId = new Dictionary<string, AppEntry>(StringComparer.Ordinal);
        foreach (var app in shown) byId.TryAdd(app.Id, app);
        // the taskbar: the pinned apps, every pinned app (the phone's row keeps four); on a new desk the first four (Launcher.DockIds)
        var pinned = new List<AppEntry>();
        foreach (var id in Launcher.DockIds(state, shown, byId, allPinned: true)) pinned.Add(byId[id]);

        // without script (PAGE-01, decision 505) the page names itself, and the apps are a plain list of links: the heading is the page's title (written by the page host), this is the list
        h.Open(Tag.Nav); h.Class("sr-only"u8); h.AttrT(Attr.AriaLabel, "grid.apps");
        h.Open(Tag.Ul);
        foreach (var app in shown) { h.Open(Tag.Li); h.Open(Tag.A); h.Set(Attr.Href, app.Href); h.Text(app.Name); h.Close(Tag.A); h.Close(Tag.Li); }
        h.Close(Tag.Ul);
        h.Close(Tag.Nav);
        var places = OwnPlaces && Places is not null;
        // a phone that left a program in front gets it back with the first paint (decision 1132), unless the address asks for something else
        bool Framed(DeskWin window) => DeskFrames.Framable(window.Href, origins) || (places && window.App.Id == Places!.Id && RequestChecks.IsLocalPath(window.Href));
        var front = Open is null && !Searching(Query) && !WidgetsOpen ? DeskFront.Read(SeenFront) : null;
        var at = front?.Find(Windows, w => w.Own || (w.Live && Framed(w))) ?? -1;
        for (var i = 0; i < Windows.Count; i++) { Windows[i].Front = at < 0 ? null : i == at; Windows[i].Page = i == at && !Windows[i].Own ? front!.PageFor(Windows[i].Href, action) : null; }
        h.Open(Tag.BDesk); h.Class("d-desk"u8); if (at >= 0) h.Class("sw-app"u8);
        if (SaveTo is { } save) h.Set(DataSave, save);
        if (As is not null) { h.Set(Attr.Data("desk-as"), As); h.Set(Attr.Data("desk-apps"), string.Join(' ', AsOrigins(shown))); }       // DeskAs.js adds the word to what these origins are asked for
        h.Set(Attr.Data("icons"), h.Icons.File); if (h.Icons.Filled) h.Set(Attr.Data("pack"), "filled");       // the marks of the machines are drawn by the script (ServerMark.js)
        if (state.Machines is { Count: > 0 } machines) h.Set(Attr.Data("machines"), System.Text.Json.JsonSerializer.Serialize(machines, System.Text.Json.JsonSerializerOptions.Web));
        if (Base.Service.RequestChecks.IsOwnImagePath(RemoteImage)) h.Set(Attr.Data("remote-icon"), RemoteImage!);
        if (RemoteApp is { } ra && ra.Length > 0) h.Set(Attr.Data("remote-app"), ra);
        if (Asks.Count > 0) h.Set(Attr.Data("asks"), System.Text.Json.JsonSerializer.Serialize(Asks.ToDictionary(x => x.Key, x => string.Join(' ', DeskAsks.Clean(x.Value)))));
        // the places of this app open as windows (decision 502): the script reads the id of the app and the path of this desk (it never opens that one); a deep link names the place to open
        if (places) { h.Set(Attr.Data("places"), Places!.Id); h.Set(Attr.Data("places-name"), Places.Name); h.Set(Attr.Data("desk-path"), action); if (DeskPlaces.OpenPath(Open, action) is { } open) h.Set(Attr.Data("open"), open); }
        h.Use("c/Desk.js");
        h.Use("c/Switch.js");
        h.AttrT(Attr.Data("window-list"), "desk.window_list"); h.AttrT(Attr.Data("folder-name"), "grid.folder_new"); h.AttrT(Attr.Data("wall-pick"), "desk.wall_pick", ("name", "{name}"));      // the words the wall's icons say (DeskIcons.js, decision 554)
        WriteSwitch(ref h);
        WriteSnaps(ref h);
        h.Open(Tag.A); h.Class("skip"u8); h.Set(Attr.Href, "#main"); h.T("shell.skip"); h.Close(Tag.A);
        if (WidgetCatalog.Count > 0 || shown.Count > 0) new ContextMenu("desk", DeskMenus.Desk(action, WidgetCatalog.Count > 0), new Inline(static (ref Html _) => { })) { Class = "d-wall" }.Write(ref h);
        else { h.Open(Tag.Div); h.Class("d-wall"u8); h.Close(Tag.Div); }
        var tiles = WidgetTiles.Resolve(state, WidgetCatalog);
        if (As is { } asked)
        {
            var apart = AsOrigins(shown);
            tiles = [.. tiles.Select(t => DeskFrames.OriginOf(t.Entry.Src) is { } o && apart.Contains(o) ? (t.Entry with { Also = "&desk_as=" + Uri.EscapeDataString(asked) }, t.Size) : t)];
        }
        h.Open(Tag.Main); h.Class("d-work"u8); h.Set(Attr.Id, "main"); h.Set(Attr.Tabindex, "-1");
        WriteIcons(ref h, shown, byId, tiles, origins);
        foreach (var window in Windows) window.Write(ref h, Framed(window));
        h.Close(Tag.Main);
        new DeskDock(pinned, action) { Windows = Windows, Machines = state.Machines ?? [], Remote = RemoteApp is { Length: > 0 } remote ? byId.GetValueOrDefault(remote) : null, StartImage = StartImage, Tray = new Inline((ref Html t) => WriteTray(ref t, caller, NoticeCount > 0 ? NoticeCount : caller.Unread)) }.Write(ref h);
        WriteStart(ref h, shown, caller, ShellFrame.PersonHref(info, scope), ShellFrame.SettingsHref(info, scope));
        if (origins.Count > 0 || places) WriteTemplate(ref h);
        foreach (var own in OwnApps) { h.Open(Tag.Template); h.Class("d-owntpl"u8); h.Set(Attr.Data("app"), own.AppId); own.Write(ref h, false); h.Close(Tag.Template); }
        if (places) WritePlacesIcon(ref h, Symbols?.Fill([Places!])[0] ?? Places!);
        h.Close(Tag.BDesk);
        if (AskInstall is { Length: > 0 } own_) new InstallAsk(own_) { Image = StartImage, Offered = SeenInstallOffer }.Write(ref h);

        var unread = NoticeCount > 0 ? NoticeCount : caller.Unread;
        new Launcher(state, shown, action) { SaveTo = SaveTo, Query = Query, Glance = Glance, WidgetTiles = tiles, Origins = origins, WidgetsAvailable = WidgetCatalog.Count > 0 }.Write(ref h);
        WritePhoneBars(ref h, caller, unread);
        // outside the desk element: the desk is not displayed on a phone, and the quick button of the notices panel opens this panel there
        if (SearchAt is { } searchAt) SearchPanel.Write(ref h, searchAt);
        // the centre of the notifications (SHELL-05): the popover of the taskbar's clock and of the phone's status bar, so also outside the desk element
        WriteNotices(ref h, unread, caller, ShellFrame.SettingsHref(info, scope));
        if (Updates is { } updates) new DeskUpdatesSheet(updates).Write(ref h);
        if (WidgetCatalog.Count > 0) WidgetTiles.WritePicker(ref h, state, WidgetCatalog, action, WidgetsOpen);
        NotifyHost.Write(ref h);
        ZoneReporter.Write(ref h, caller);
        WriteAlerts(ref h);
    }

    // the origins of the apps the desk opens: what a window may frame, what a tile leads to and where a widget comes from
    private List<string> AsOrigins(IReadOnlyList<AppEntry> shown) =>
        [.. Origins.Concat(shown.Select(a => DeskFrames.OriginOf(a.Href))).Concat(WidgetCatalog.Select(w => DeskFrames.OriginOf(w.Src))).OfType<string>().Distinct(StringComparer.Ordinal)];

    // the toasts that stay until the person closes them, over the desk
    private void WriteAlerts(ref Html h)
    {
        if (Alerts.Count == 0) return;
        h.Use("c/Toast.css");
        h.Open(Tag.Div); h.Class("toasts"u8); h.Set(Attr.Role, "region"); h.AttrT(Attr.AriaLabel, "toast.region");
        foreach (var alert in Alerts)
        {
            h.Open(Tag.Div); h.Class("toast"u8); h.Class("danger"u8); h.Set(Attr.Role, "alert");
            Toast.Sign(ref h, Ic.Alert, false);
            h.Open(Tag.Span); h.Class("toast-text"u8); alert.Write(ref h); h.Close(Tag.Span);
            Toast.CloseKey(ref h);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }

    /// <summary>
    /// The icons on the wall (decision 506, pattern D1): the person's grid, the same tiles and folders as the phone's home screen, as a column from the top left that flows into the next one. They stand under the windows and beside the widgets (<c>.d-icons</c>);
    /// the work area ends above the taskbar. Plain links and popovers: without script a click opens (a folder opens its panel); the script adds select and double-click.
    /// </summary>
    private void WriteIcons(ref Html h, List<AppEntry> shown, Dictionary<string, AppEntry> byId, List<(WidgetEntry Entry, string Size)> tiles, IReadOnlyCollection<string> origins)
    {
        var (ids, folders) = Launcher.HomeSet(state, shown, byId, action, "dw-");
        if (ids.Count == 0 && folders.Count == 0 && tiles.Count == 0) return;
        h.Open(Tag.Nav); h.Class("d-icons"u8); h.AttrT(Attr.AriaLabel, "grid.apps");
        h.Use("c/DeskIcons.js");
        var cells = (state.Icons ?? []).Where(i => i.Widget is null).GroupBy(i => i.App).ToDictionary(g => g.Key, g => g.First());
        // ONE free grid of cells of 96 px (decision 900): icons, folders and widgets, each where the person put it; what has no cell yet is placed by the script (DeskGrid.js settle), without script the grid flows
        foreach (var id in ids) DeskTiles.Write(ref h, byId[id], state, action, false, arrange: true, cell: cells.GetValueOrDefault(id));
        foreach (var folder in folders) folder.WriteButton(ref h);
        if (tiles.Count > 0)
        {
            // the widgets are children of the one grid (display: contents); Widgets.js edits them, DeskIcons.js places them
            h.Open(Tag.BWidgets); h.Class("d-widgets"u8); h.Use("c/Widgets.js"); if (SaveTo is { } to) h.Set(DataSave, to); h.AttrT(Attr.Data("done"), "desk.edit_done");
            WidgetTiles.WriteAll(ref h, tiles, origins, action, state.Icons);
            h.Close(Tag.BWidgets);
        }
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
    /// The picker of snap layouts (like Windows 11, and the six of the old JulOS): halves, thirds, quarters, two thirds and a third (both ways) and the whole area as small diagrams whose zones are buttons. Hidden; <c>Desk.js</c> shows it under the maximise button of a window when the pointer rests there, on a right click, a long press or the arrow down there, with the keys (Alt+Shift+L), in the window's menu and in the menu of its key, and snaps the window into the zone
    /// that is clicked. Every word is written here (an accessible name for each zone); without script it stays hidden and nothing refers to it.
    /// </summary>
    private static void WriteSnaps(ref Html h)
    {
        h.Open(Tag.Div); h.Class("d-snaps"u8); h.Flag(Attr.Hidden); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, "desk.snap_layouts");
        foreach (var (kind, zones) in new (string, string[])[] { ("halves", ["left", "right"]), ("thirds", ["third1", "third2", "third3"]), ("quarters", ["tl", "tr", "bl", "br"]), ("twoone", ["l23", "third3"]), ("onetwo", ["third1", "r23"]), ("full", ["max"]) })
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
    /// The app switcher (decision 395, <c>Switch.js</c>): the strip of Alt+Tab (filled by the script from the windows), the line of an overview without a window and "close all" (the phone's three navigation buttons are <see cref="WritePhoneBars"/>). It stands BEFORE the menu bar, so that
    /// <c>@media (scripting: enabled)</c> shows the overview button only where the script runs (PAGE-01); every word is written here, the script makes no text. Every part is hidden until the script gives the desk a mode.
    /// </summary>
    private static void WriteSwitch(ref Html h)
    {
        h.Open(Tag.BSwitch); h.Class("d-switch"u8);
        h.Open(Tag.Div); h.Class("d-altab"u8); h.Set(Attr.Role, "listbox"); h.AttrT(Attr.AriaLabel, "desk.switcher"); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("d-over-empty"u8); h.Open(Tag.Span); h.T("desk.overview_empty"); h.Close(Tag.Span); h.Close(Tag.Div);
        h.Open(Tag.Button); ButtonLook.Classes(ref h, ButtonKind.Tonal, false, false); h.Class("d-clear"u8); h.Set(Attr.Type, "button"); h.Set(DataSwitch, "clear"); h.T("desk.recents_clear"); h.Close(Tag.Button);
        // the round close of the card in the middle (the mock-up of decision 851; a swipe up closes it as well); shown on a phone's cards only
        h.Open(Tag.Button); h.Class("d-card-x"u8); h.Set(Attr.Type, "button"); h.Set(DataSwitch, "close"); h.AttrT(Attr.AriaLabel, "common.close"); h.AttrT(Attr.Title, "common.close"); Icon.WriteSmall(ref h, Ic.X); h.Close(Tag.Button);
        h.Close(Tag.BSwitch);
    }

    /// <summary>
    /// The right end of the taskbar (decisions 500, 817 and 850): the <see cref="Tray"/> part (the overview of all windows is a line of the start menu, decision 850): the status the page gives (<see cref="Status"/>), the number of notices and the time over the
    /// date, which opens the notices above a calendar. There is no search field and no loose person button here: the search and the person menu are in the start menu.
    /// </summary>
    private void WriteTray(ref Html h, Caller caller, int unread)
    {
        h.Open(Tag.Span); h.Class("d-tray"u8);
        // the overview of all windows (Alt+O), left of the clock (the owner, 21 Dec); only the script of the switcher shows it
        h.Open(Tag.Button); h.Class("d-sw-btn"u8); h.Class("d-tray-btn"u8); h.Set(Attr.Type, "button"); h.Set(DataSwitch, "overview"); h.AttrT(Attr.AriaLabel, "desk.overview"); h.AttrT(Attr.Title, "desk.overview");
        Icon.WriteSmall(ref h, Ic.Monitor);
        h.Close(Tag.Button);
        if (Updates is { } updates) new DeskUpdatesKey(updates).Write(ref h);
        new Tray(new TrayData { Notices = unread, Status = Status, Zone = caller.Zone, DeviceZone = caller.DeviceZone }, NoticesId).Write(ref h);
        h.Close(Tag.Span);
    }

    private static readonly string[] ToolIcons = [Ic.Grid, Ic.Keyboard, Ic.Monitor, Ic.Clipboard, Ic.Folder, Ic.Key, Ic.Volume, Ic.VolumeOff, Ic.More, Ic.Wifi, Ic.Terminal, Ic.Plus, Ic.Mic, Ic.MicOff, Ic.Cpu, Ic.Memory, Ic.Disk, Ic.Plug, Ic.Down];

    /// <summary>The window the script copies for a program that opens in one: the same markup as a window of the page, empty (nothing of a program is written from text by the script, SEC-05).</summary>
    private void WriteTemplate(ref Html h)
    {
        h.Open(Tag.Template); h.Set(Attr.Id, TemplateId);
        new DeskWin(new AppEntry("", "", "/icon.svg", "/"), new DeskWindow("", "/", 0.1, 0.1, 0.5, 0.5, "normal"), new Inline(static (ref Html _) => { })) { Live = true }.Write(ref h, true);
        h.Close(Tag.Template);
        // the row of the window list and the key of an app that is open and not pinned: the script copies them and sets text and addresses by property (SEC-05, decision 819)
        h.Open(Tag.Template); h.Set(Attr.Id, "d-rowtpl");
        new WindowRow("{name}").Write(ref h);
        h.Close(Tag.Template);
        h.Open(Tag.Template); h.Set(Attr.Id, "d-choicetpl");
        new WindowChoice().Write(ref h);
        h.Close(Tag.Template);
        h.Open(Tag.Template); h.Set(Attr.Id, "d-linetpl");
        new TaskMenuLine().Write(ref h);
        h.Close(Tag.Template);
        WriteTaskWords(ref h);
        // the icons a program's bar in its title bar may name (Desk.js #programBar, DeskOpenFilter.js TOOL_ICONS): the script copies them, it never makes one
        h.Open(Tag.Template); h.Set(Attr.Id, "d-tooltpl");
        foreach (var ic in ToolIcons) { h.Open(Tag.Span); h.Set(Attr.Data("ic"), ic); Icon.WriteSmall(ref h, ic); h.Close(Tag.Span); }
        h.Close(Tag.Template);
        h.Open(Tag.Template); h.Set(Attr.Id, "d-keytpl");
        new ContextMenu("dock", DeskMenus.DockExtra(action), new TaskKey(new AppEntry("", "", "/icon.svg", "/")) { Dock = true }) { Class = "d-item" }.Write(ref h);
        h.Close(Tag.Template);
    }

    /// <summary>
    /// The words and the small pictures the taskbar's lists and menus say (the owner's reference of 22 Dec). The script makes no text and no picture of its own: it reads these once (<c>template#d-words</c>, the words with <c>{name}</c> and <c>{n}</c>
    /// filled in by it; <c>template#d-icons</c>, the sprite's pictures by name) and puts them into the rows it draws.
    /// </summary>
    private static void WriteTaskWords(ref Html h)
    {
        h.Open(Tag.Template); h.Set(Attr.Id, "d-words");
        foreach (var (word, key) in new[] { ("active", "desk.tb_active"), ("open", "desk.tb_open"), ("min", "desk.minimised"), ("minimise", "desk.minimize"), ("restore", "desk.tb_restore"),
            ("front", "desk.tb_front"), ("closeWin", "desk.tb_close_window"), ("openApp", "desk.open"), ("pin", "desk.pin"), ("unpin", "desk.unpin"), ("start", "desk.tb_start"), ("pinned", "desk.tb_pinned"), ("again", "desk.tb_again"), ("cad", "desk.tb_cad"), ("disconnect", "desk.tb_disconnect") })
        { h.Open(Tag.I); h.Set(Attr.Data("w"), word); h.T(key); h.Close(Tag.I); }
        foreach (var (word, key, arg) in new[] { ("programs", "desk.tb_programs", "name"), ("closeNamed", "desk.close_named", "name"), ("many", "desk.tb_many", "n") })
        { h.Open(Tag.I); h.Set(Attr.Data("w"), word); h.T(key, arg, "{" + arg + "}"); h.Close(Tag.I); }
        h.Close(Tag.Template);
        h.Open(Tag.Template); h.Set(Attr.Id, "d-icons");
        foreach (var name in new[] { Ic.Check, Ic.Copy, Ic.Keyboard, Ic.Minus, Ic.Plus, Ic.Monitor, Ic.Pin, Ic.PinOff, Ic.Restore, Ic.Square, Ic.Terminal, Ic.X })
        { h.Open(Tag.I); h.Set(Attr.Data("i"), name); Icon.WriteSmall(ref h, name); h.Close(Tag.I); }
        h.Close(Tag.Template);
    }

    /// <summary>The themed icon of the app whose places open as windows (decision 468), the script copies it into such a window; nothing of it is made from text.</summary>
    private static void WritePlacesIcon(ref Html h, AppEntry app)
    {
        h.Open(Tag.Template); h.Set(Attr.Id, "d-ptpl");
        new AppIcon(app).Write(ref h);
        h.Close(Tag.Template);
    }

    private void WriteStart(ref Html h, IReadOnlyList<AppEntry> shown, Caller caller, string profile, string settings)
    {
        var personName = caller.Name;
        var open = Searching(Query);
        OpenPanel(ref h, StartId, "d-start", "d-shown", open);
        if (open) new LinkButton(action, "common.close", ButtonKind.Quiet) { IconName = Ic.X, IconOnly = true }.Write(ref h);
        new AppGrid(shown, state, Query, action) { IdPrefix = "s-", ContextMenus = true, Manage = true, NewFolder = false, SaveTo = SaveTo }.Write(ref h);
        // the apps this device opened last (the owner, 21 Dec): Desk.js keeps them in this browser and fills the row with copies of the grid's tiles; hidden until it has one
        h.Open(Tag.Section); h.Class("d-recent"u8); h.Flag(Attr.Hidden);
        h.Open(Tag.H2); h.Class("grid-title"u8); h.T("desk.recents"); h.Close(Tag.H2);
        h.Open(Tag.Div); h.Class("tiles"u8); h.Class("d-recent-tiles"u8); h.Close(Tag.Div);
        h.Close(Tag.Section);
        // the foot of the start menu (the owner, 21 Dec): the person on the left opens the profile in the settings (no menu of its own); on the right the search, the settings and sign out. The overview of all windows is in the taskbar.
        h.Open(Tag.Div); h.Class("d-start-foot"u8);
        if (personName is { Length: > 0 } person)
        {
            h.Open(Tag.A); h.Class("d-sf"u8); h.Class("d-sf-person"u8); h.Set(Attr.Href, profile); h.AttrT(Attr.Title, "shell.person_menu");
            Initial(ref h, person); h.Open(Tag.Span); h.Text(person); h.Close(Tag.Span);
            h.Close(Tag.A);
        }
        h.Open(Tag.Span); h.Class("d-sf-end"u8);
        if (SearchAt is not null)
        {
            h.Open(Tag.Button); h.Class("d-sf"u8); h.Class("d-sf-icon"u8); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, SearchPanel.Id); h.AttrT(Attr.AriaLabel, "search.title"); h.AttrT(Attr.Title, "desk.search_key");
            Icon.WriteSmall(ref h, Ic.Search);
            h.Close(Tag.Button);
        }
        h.Open(Tag.A); h.Class("d-sf"u8); h.Class("d-sf-icon"u8); h.Set(Attr.Href, settings); h.AttrT(Attr.AriaLabel, "desk.settings"); h.AttrT(Attr.Title, "desk.settings");
        Icon.WriteSmall(ref h, Ic.Sliders);
        h.Close(Tag.A);
        if (personName is { Length: > 0 })
        {
            AccountKey.Write(ref h, "d-sf"u8);
            Form.Begin(ref h, "/sign-out", "");
            h.Open(Tag.Button); h.Class("d-sf"u8); h.Class("d-sf-icon"u8); h.Set(Attr.Type, "submit"); h.AttrT(Attr.AriaLabel, "shell.sign_out"); h.AttrT(Attr.Title, "shell.sign_out");
            Icon.WriteSmall(ref h, Ic.Logout);
            h.Close(Tag.Button);
            h.Close(Tag.Form);
        }
        h.Close(Tag.Span);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    /// <summary>
    /// The phone's two bars (decision 851, below 600 px; the stylesheet hides them above): the status bar at the top, a slim Tray of the compact kind (time and date, the apps with notices as small icons, the remote chip) that opens the notices panel by a tap
    /// (a pull down opens it too, <c>Phone.js</c>), and the navigation at the bottom, three slim buttons: Back, Home and Open apps. Home is a link to the desk page and Open apps the popover of the recent apps, so both work without script; Back only shows with the script (it asks the history).
    /// </summary>
    private void WritePhoneBars(ref Html h, Caller caller, int unread)
    {
        h.Open(Tag.BPhone); h.Class("p-bars"u8); h.Use("c/Phone.js");
        h.Open(Tag.Button); h.Class("p-status"u8); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, NoticesId); h.AttrT(Attr.AriaLabel, "desk.notices"); h.AttrT(Attr.Title, "desk.notices");
        new Tray(new TrayData { Notices = unread, Apps = NoticeApps, Remote = Remote, Battery = Battery, Online = Online, SeenBattery = SeenBattery, Zone = caller.Zone, DeviceZone = caller.DeviceZone }) { Compact = true }.Write(ref h);
        h.Close(Tag.Button);
        h.Open(Tag.Nav); h.Class("p-nav"u8); h.AttrT(Attr.AriaLabel, "desk.nav");
        h.Open(Tag.Button); h.Class("p-back"u8); h.Set(Attr.Type, "button"); h.Set(DataSwitch, "back"); h.AttrT(Attr.AriaLabel, "desk.back"); h.AttrT(Attr.Title, "desk.back"); Icon.Write(ref h, Ic.Left); h.Close(Tag.Button);
        h.Open(Tag.A); h.Class("p-home"u8); h.Set(Attr.Href, action); h.Set(DataSwitch, "home"); h.AttrT(Attr.AriaLabel, "desk.home"); h.AttrT(Attr.Title, "desk.home"); h.Open(Tag.I); h.Close(Tag.I); h.Close(Tag.A);
        h.Open(Tag.Button); h.Class("p-recents"u8); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, Launcher.RecentsId); h.AttrT(Attr.AriaLabel, "desk.recents"); h.AttrT(Attr.Title, "desk.recents"); h.Open(Tag.I); h.Close(Tag.I); h.Close(Tag.Button);
        h.Close(Tag.Nav);
        h.Close(Tag.BPhone);
    }

    private void WriteNotices(ref Html h, int unread, Caller caller, string settings)
    {
        // the single notices above a calendar, at the clock of the taskbar (decision 817); the phone's status bar opens the same panel from the top (decision 851): the clock and the person menu, the quick buttons, then the notices
        var panel = new AnchoredPopover(NoticesId, new Inline((ref Html p) =>
        {
            WritePhoneHead(ref p, caller, settings);
            if (OfferPush) new PushSwitch { Offer = true }.Write(ref p);
            if (Notices is { } n) n.Write(ref p);
            else DeskPanel.Write(ref p, unread, NoticeKeys);
            DeskCalendar.Write(ref p, new TrayData { Zone = caller.Zone, DeviceZone = caller.DeviceZone });
            // a phone: the grip at the foot closes the panel by a tap, or pushed up (Phone.js); the approved mock-up of 20 Dec
            p.Open(Tag.Button); p.Class("p-grip"u8); p.Set(Attr.Type, "button"); p.Set(Attr.PopoverTarget, NoticesId); p.Set(Attr.Of("popovertargetaction"), "hide"); p.AttrT(Attr.AriaLabel, "notif.close"); p.Close(Tag.Button);
        })) { Class = "d-notices", Align = PopoverAlign.End };
        panel.Write(ref h);
    }

    /// <summary>The top of the phone's panel (hidden from 600 px): the time over the date, the way into the settings, and the quick buttons the host offers with the search.</summary>
    private void WritePhoneHead(ref Html h, Caller caller, string settings)
    {
        h.Open(Tag.Div); h.Class("p-head"u8);
        Tray.WriteClock(ref h, new TrayData { Zone = caller.Zone, DeviceZone = caller.DeviceZone });
        h.Open(Tag.A); h.Class("d-mb"u8); h.Class("p-gear"u8); h.Set(Attr.Href, settings); h.AttrT(Attr.AriaLabel, "desk.settings"); h.AttrT(Attr.Title, "desk.settings"); Icon.WriteSmall(ref h, Ic.Sliders); h.Close(Tag.A);
        h.Close(Tag.Div);
        var tiles = new List<QuickTile>(Quick);
        if (tiles.Count == 0 && SearchAt is null) return;
        h.Open(Tag.Div); h.Class("p-quick"u8);
        var at = Math.Min(2, tiles.Count);
        for (var i = 0; i <= tiles.Count; i++)
        {
            if (i == at && SearchAt is not null)
            {
                h.Open(Tag.Button); h.Class("p-q"u8); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, SearchPanel.Id);
                Icon.Write(ref h, Ic.Search); h.Open(Tag.B); h.T("search.title"); h.Close(Tag.B);
                h.Open(Tag.Span); h.T("search.quick_sub"); h.Close(Tag.Span);
                h.Close(Tag.Button);
            }
            if (i == tiles.Count) break;
            var q = tiles[i];
            h.Open(Tag.A); h.Class("p-q"u8); if (q.On) h.Class("on"u8); h.Set(Attr.Href, q.Href);
            Icon.Write(ref h, q.Icon); h.Open(Tag.B); h.Text(q.Label); h.Close(Tag.B);
            if (q.Sub is { Length: > 0 } sub) { h.Open(Tag.Span); h.Text(sub); h.Close(Tag.Span); }
            h.Close(Tag.A);
        }
        h.Close(Tag.Div);
    }
}
