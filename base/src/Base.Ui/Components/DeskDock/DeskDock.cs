namespace Base.Ui;

/// <summary>
/// The taskbar of the desktop on a PC (SHELL-03, decision 500; the owner's pattern D1): one bar at the bottom, full width, about 48 px: the start button, then the apps the person pinned, each a link with its icon (and a context menu), then, from script,
/// the apps that are open without being pinned (<c>data-open</c>); one icon per app, a dot under a running app, a short bar under the focused one. At the right stands the tray (<see cref="Tray"/>: search, the bell, the clock, the person).
/// An app with several windows shows the list of its windows above its icon (<c>Desk.js</c>). There is no choice of the side any more: the taskbar is at the bottom.
/// </summary>
public sealed class DeskDock(IReadOnlyList<AppEntry> pinned, string action) : IComponent
{
    private static readonly Attr DataOpen = Attr.Data("open");

    /// <summary>Only for the catalogue: the dock stands in the flow of the page, not at the edge of the screen.</summary>
    public bool Inline { get; init; }

    private static readonly Attr DataApp = Attr.Data("app"), DataFrame = Attr.Data("frame"), DataDock = Attr.Data("dock");

    /// <summary>
    /// On the link of an app: <c>data-app</c> (the id; always on a dock item, so the script can show a dot on the item of a program that has a window, and on a tile only for a program a window may show) and, for a program a window may show,
    /// the mark the script reads (<c>data-frame</c>): it opens a window instead of the tab, and <c>data-dock</c> when the app opted in to show pills in the dock. Without script the link stays what it is.
    /// </summary>
    internal static void MarkFrame(ref Html h, AppEntry app, bool dock = false)
    {
        if (dock || app.Frame) h.Set(DataApp, app.Id);
        if (app.Frame) h.Flag(DataFrame);
        if (app.Frame && app.Dock) h.Flag(DataDock);        // the app says in its manifest that it sends sub-items to the dock (decision 475): its window may be heard, no other
    }

    /// <summary>What stands at the right of the bar: the buttons of search, notifications, the clock and the person (written by <see cref="DeskFrame"/>).</summary>
    public IComponent? Tray { get; init; }

    public void Write(ref Html h)
    {
        var apps = pinned;
        var act = action;
        h.Open(Tag.Nav); h.Class(Inline ? "d-dock bottom inline" : "d-dock bottom"); h.AttrT(Attr.AriaLabel, "desk.dock");
        h.Open(Tag.Button); h.Class("d-dk"u8); h.Class("d-start-btn"u8); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, DeskFrame.StartId); h.AttrT(Attr.AriaLabel, "desk.start");
        h.Open(Tag.Span); h.Class("ico"u8); h.Class("soft"u8); Icon.Write(ref h, Ic.Grid); h.Close(Tag.Span);
        h.Close(Tag.Button);
        foreach (var app in apps)
        {
            var item = new Inline((ref Html i) =>
            {
                i.Open(Tag.A); i.Class("d-dk"u8); i.Set(Attr.Href, app.Href); if (!Base.Service.RequestChecks.IsLocalPath(app.Href)) i.NewTab(); i.Set(Attr.AriaLabel, app.Name); i.Set(Attr.Title, app.Name); MarkFrame(ref i, app, dock: true);
                new AppIcon(app).Write(ref i);
                i.Close(Tag.A);
            });
            new ContextMenu("dock", DeskMenus.DockItem(app, act), item) { Class = "d-item" }.Write(ref h);
        }
        h.Open(Tag.Span); h.Class("d-open"u8); h.Set(DataOpen, ""); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("d-gap"u8); h.Close(Tag.Span);
        Tray?.Write(ref h);
        h.Close(Tag.Nav);
    }
}
