namespace Base.Ui;

/// <summary>
/// The menus of the desktop (decision 389 part 5): what an app, a dock item, a window and the desktop offer. Each is an ordinary <see cref="Menu"/>; a change posts to the desktop page with the fields of
/// <c>DeskChange.FromForm</c> (<c>kind</c>, <c>value</c>, <c>on</c>), which the page hands to <c>ChangeDesk</c>.
/// </summary>
internal static class DeskMenus
{
    private static MenuItem Change(string textKey, string action, string icon, string kind, string value, bool on) =>
        MenuItem.Post(textKey, action, icon, false, ("kind", kind), ("value", value), ("on", on ? "1" : "0"));

    private static string Words(bool taken, string off, string on) { if (taken) return off; return on; }

    /// <summary>An app tile: open, pin to the dock or take away, add to the favourites or take away.</summary>
    public static Menu App(AppEntry app, DeskState state, string action)
    {
        var pinned = state.Pinned.Contains(app.Id);
        var favourite = state.Favourites.Contains(app.Id);
        return new Menu("desk.app_menu",
            MenuItem.Link("desk.open", app.Href, Ic.External),
            MenuItem.Separator(),
            Change(Words(pinned, "desk.unpin", "desk.pin"), action, Ic.Grid, "pin", app.Id, !pinned),
            Change(Words(favourite, "desk.unfavourite", "desk.favourite"), action, favourite ? Ic.Star : Ic.StarLine, "favourite", app.Id, !favourite));
    }

    /// <summary>
    /// An app on the home screen of a phone (decision 469): open, pin to the dock or take away, and take it from the home screen (never uninstalls). The post carries the favourites as shown when there are none stored yet
    /// (<paramref name="shown"/>), so the first arrangement makes the shown apps the favourites, also without script.
    /// </summary>
    public static Menu Home(AppEntry app, DeskState state, string action, IReadOnlyList<string> shown)
    {
        var pinned = state.Pinned.Contains(app.Id);
        var fields = new List<(string, string)> { ("kind", "home"), ("name", "off-home"), ("value", app.Id) };
        if (state.Favourites.Count == 0 && !state.Arranged) foreach (var id in shown) fields.Add(("apps", id));
        return new Menu("desk.app_menu",
            MenuItem.Link("desk.open", app.Href, Ic.External),
            MenuItem.Separator(),
            Change(Words(pinned, "desk.unpin", "desk.pin"), action, Ic.Grid, "pin", app.Id, !pinned),
            MenuItem.Post("desk.home_remove", action, Ic.X, false, [.. fields]));
    }

    /// <summary>
    /// A pinned key of the taskbar, without script: open, take away from the taskbar. With script the key has no "⋯": a right click or a long press opens the menu <c>Desk.js</c> draws over the key (its windows, open or new window, pin or unpin;
    /// the owner's reference of 22 Dec), so this is only the way for a page without script (PAGE-01).
    /// </summary>
    public static Menu DockItem(AppEntry app, string action) =>
        new("desk.app_menu", [MenuItem.Link("desk.open", app.Href, Ic.External), MenuItem.Separator(), Change("desk.unpin", action, Ic.PinOff, "pin", app.Id, false)]);

    /// <summary>The key of an app that is open and not pinned (the script copies it): open, pin to the taskbar (the script puts the app's id into the form).</summary>
    public static Menu DockExtra(string action) =>
        new("desk.app_menu", [MenuItem.Link("desk.open", "#open", Ic.External), MenuItem.Separator(), MenuItem.Post("desk.pin", action, Ic.Pin, false, ("kind", "pin"), ("value", ""), ("on", "1"))]);

    /// <summary>The desktop's own menu (right click on the wall): add a widget (when the host has some) and sort the icons by name (the script answers the <c>#sort</c> line). The picker of the widgets is a page state (?widgets=1), so it opens without script. The taskbar has no side to choose any more (decision 500).</summary>
    public static Menu Desk(string action, bool widgets = true) =>
        widgets ? new("desk.desk_menu", MenuItem.Link("desk.widgets_add", action + "?widgets=1", Ic.Plus), MenuItem.Separator(), MenuItem.Link("desk.sort_icons", "#sort", Ic.List))
                : new("desk.desk_menu", MenuItem.Link("desk.sort_icons", "#sort", Ic.List));

    /// <summary>A window's title bar: open in its own place, the layouts, full screen (the script answers the <c>#</c> lines).</summary>
    public static Menu Window(AppEntry app) => new("desk.window_menu", MenuItem.Link("desk.reload", "#reload", Ic.Refresh), MenuItem.Link("desk.move", "#move", Ic.Sort), MenuItem.Separator(), MenuItem.Link("desk.minimize", "#min", Ic.Minus), MenuItem.Link("desk.maximize", "#max", Ic.Plus), MenuItem.Link("desk.layouts", "#layouts", Ic.Grid), MenuItem.Link("desk.fullscreen", "#full", Ic.Monitor), MenuItem.Separator(), MenuItem.Link("desk.open", app.Href, Ic.External), MenuItem.Link("common.close", "#close", Ic.X));
}

/// <summary>The tile of an app in the grids of the desktop, with or without its context menu.</summary>
internal static class DeskTiles
{
    public static void Write(ref Html h, AppEntry app, DeskState state, string action, bool menus, bool arrange = false, IReadOnlyList<string>? home = null, DeskIcon? cell = null)
    {
        h.Use("c/DeskFrame.css");
        var tile = new AppTile(app) { Arrange = arrange, Cell = cell };
        if (menus) new ContextMenu("app", home is null ? DeskMenus.App(app, state, action) : DeskMenus.Home(app, state, action, home), tile) { Class = "d-tile" }.Write(ref h);
        else tile.Write(ref h);
    }
}
