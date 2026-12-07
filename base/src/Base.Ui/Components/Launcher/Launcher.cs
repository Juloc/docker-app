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

    /// <summary>The widgets of the home screen (a phone shows two); each is a part of the app that gives it.</summary>
    public IReadOnlyList<IComponent> Widgets { get; init; } = [];

    /// <summary>The name of the person: their initial opens the person menu (<c>person-menu</c>) from the launcher. None: no button (the catalogue).</summary>
    public string? PersonName { get; init; }

    /// <summary>Only for the catalogue: the launcher is a box in the page, not the whole screen.</summary>
    public bool Inline { get; init; }

    public void Write(ref Html h)
    {
        var byId = new Dictionary<string, AppEntry>(StringComparer.Ordinal);
        foreach (var app in apps) byId.TryAdd(app.Id, app);
        h.Open(Tag.Div); h.Class("launcher"u8); h.Class("ico-round"u8); if (Inline) h.Class("inline"u8);

        h.Open(Tag.Div); h.Class("l-top"u8);
        h.Open(Tag.Div); h.Class("l-glance"u8); Glance?.Write(ref h); h.Close(Tag.Div);
        if (PersonName is { } name)
        {
            h.Open(Tag.Button); h.Class("d-mb"u8); h.Class("d-person"u8); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, "person-menu"); h.Set(Attr.AriaHasPopup, "menu"); h.AttrT(Attr.AriaLabel, "shell.person_menu");
            DeskFrame.Initial(ref h, name);
            h.Close(Tag.Button);
        }
        h.Close(Tag.Div);

        if (Widgets.Count > 0)
        {
            h.Open(Tag.Div); h.Class("l-widgets"u8);
            for (var i = 0; i < Widgets.Count && i < 2; i++) { h.Open(Tag.Div); h.Class("l-widget"u8); Widgets[i].Write(ref h); h.Close(Tag.Div); }
            h.Close(Tag.Div);
        }

        // the favourites: the tiles of the grid, with the context menu of an app
        h.Open(Tag.Div); h.Class("tiles"u8); h.Class("l-fav"u8);
        foreach (var id in state.Favourites) if (byId.TryGetValue(id, out var app)) DeskTiles.Write(ref h, app, state, action, true);
        h.Close(Tag.Div);

        // the apps of the dock, in a row above the search pill
        h.Open(Tag.Div); h.Class("l-dock"u8);
        var shown = 0;
        foreach (var id in state.Pinned)
            if (shown < 4 && byId.TryGetValue(id, out var app)) { shown++; DeskTiles.Write(ref h, app, state, action, true); }
        h.Close(Tag.Div);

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
        h.Close(Tag.Div);
    }

    private void WriteDrawer(ref Html h)
    {
        var open = DeskFrame.Searching(Query);
        DeskFrame.OpenPanel(ref h, DrawerId, "l-drawer", "l-shown", open);
        h.Open(Tag.Div); h.Class("l-handle"u8); h.Close(Tag.Div);
        if (open) new LinkButton(action, "common.close", ButtonKind.Quiet) { IconName = Ic.X, IconOnly = true }.Write(ref h);
        new AppGrid(apps, state, Query, action) { IdPrefix = "l-", ContextMenus = true, Manage = true, SaveTo = SaveTo }.Write(ref h);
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
            new AppIcon(app.IconHref, app.Name).Write(ref h);
            h.Open(Tag.Span); h.Text(app.Name); h.Close(Tag.Span);
            h.Close(Tag.A);
        }
        if (!any) new EmptyState(Ic.Clock, "desk.recents_none", "desk.recents_none_text").Write(ref h);
        h.Close(Tag.Div);
    }
}
