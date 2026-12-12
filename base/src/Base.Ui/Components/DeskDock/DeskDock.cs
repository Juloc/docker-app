namespace Base.Ui;

/// <summary>
/// The dock of the desktop (SHELL-03): the start button, then the apps the person pinned, each a link with its icon (and a context menu), at the bottom or at the left or right edge as the person chose (<c>DeskState.Dock</c>;
/// a side the desk does not know is the bottom). A program that has a window gets a dot (<c>data-running</c>, set by the script of the desk), and one that is open without being pinned is added by script into <c>data-open</c> (decision 390). The dock itself
/// has a menu too: the side it stands on, changed by a small form posted to <paramref name="action"/>, the page of the desktop.
/// </summary>
public sealed class DeskDock(string side, IReadOnlyList<AppEntry> pinned, string action) : IComponent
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

    /// <summary>The side the desk writes: <c>left</c>, <c>right</c>, else <c>bottom</c>.</summary>
    public static string Side(string? side) => side is "left" or "right" ? side : "bottom";

    public void Write(ref Html h)
    {
        var s = Side(side);
        var apps = pinned;
        var act = action;
        var host = new Inline((ref Html w) =>
        {
            w.Open(Tag.Button); w.Class("d-dk"u8); w.Set(Attr.Type, "button"); w.Set(Attr.PopoverTarget, DeskFrame.StartId); w.AttrT(Attr.AriaLabel, "desk.start");
            w.Open(Tag.Span); w.Class("ico"u8); w.Class("soft"u8); Icon.Write(ref w, Ic.Grid); w.Close(Tag.Span);
            w.Close(Tag.Button);
            w.Open(Tag.Span); w.Class("d-gap"u8); w.Close(Tag.Span);
            foreach (var app in apps)
            {
                var item = new Inline((ref Html i) =>
                {
                    i.Open(Tag.A); i.Class("d-dk"u8); i.Set(Attr.Href, app.Href); if (!Base.Service.RequestChecks.IsLocalPath(app.Href)) i.NewTab(); i.Set(Attr.AriaLabel, app.Name); i.Set(Attr.Title, app.Name); MarkFrame(ref i, app, dock: true);
                    new AppIcon(app).Write(ref i);
                    i.Close(Tag.A);
                });
                new ContextMenu("dock", DeskMenus.DockItem(app, act), item) { Class = "d-item" }.Write(ref w);
            }
            w.Open(Tag.Span); w.Class("d-open"u8); w.Set(DataOpen, ""); w.Close(Tag.Span);
        });
        new ContextMenu("dock", DeskMenus.Sides("desk.dock_menu", s, act), host) { Class = Inline ? "d-dock " + s + " inline" : "d-dock " + s, Role = "navigation", LabelKey = "desk.dock" }.Write(ref h);
    }
}
