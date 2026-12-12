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
            Change(Words(favourite, "desk.unfavourite", "desk.favourite"), action, Ic.Star, "favourite", app.Id, !favourite));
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

    /// <summary>A dock item: open, take away from the dock.</summary>
    public static Menu DockItem(AppEntry app, string action) =>
        new("desk.app_menu", MenuItem.Link("desk.open", app.Href, Ic.External), MenuItem.Separator(), Change("desk.unpin", action, Ic.Grid, "pin", app.Id, false));

    /// <summary>The dock and the desktop: the side of the dock, one post each (the person's choice, which the desk keeps).</summary>
    public static Menu Sides(string labelKey, string side, string action, bool widgets = false)
    {
        MenuItem[] sides = [MenuItem.Heading("desk.dock_side"), Side("desk.dock_left", action, "left", side), Side("desk.dock_bottom", action, "bottom", side), Side("desk.dock_right", action, "right", side)];
        // the picker of the widgets is a page state (?widgets=1), so it opens without script
        return new Menu(labelKey, widgets ? [.. sides, MenuItem.Separator(), MenuItem.Link("desk.widgets_add", action + "?widgets=1", Ic.Plus)] : sides);
    }

    private static MenuItem Side(string textKey, string action, string value, string current) =>
        MenuItem.Post(textKey, action, Ic.Monitor, false, ("kind", "dock"), ("value", value)) with { Current = value == current };

    /// <summary>A window's title bar: open in its own place.</summary>
    public static Menu Window(AppEntry app) => new("desk.window_menu", MenuItem.Link("desk.open", app.Href, Ic.External));
}

/// <summary>The tile of an app in the grids of the desktop, with or without its context menu.</summary>
internal static class DeskTiles
{
    public static void Write(ref Html h, AppEntry app, DeskState state, string action, bool menus, bool arrange = false, IReadOnlyList<string>? home = null)
    {
        var tile = new AppTile(app) { Arrange = arrange };
        if (menus) new ContextMenu("app", home is null ? DeskMenus.App(app, state, action) : DeskMenus.Home(app, state, action, home), tile) { Class = "d-tile" }.Write(ref h);
        else tile.Write(ref h);
    }
}
