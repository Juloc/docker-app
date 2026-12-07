namespace Base.Ui;

/// <summary>
/// The dock of the desktop (SHELL-03): the start button, then the apps the person pinned, each a link with its icon (and a context menu), at the bottom or at the left or right edge as the person chose (<c>DeskState.Dock</c>;
/// a side the desk does not know is the bottom). The apps that are open are added later by script into <c>data-open</c>, where the windows' own buttons will stand (decision 389, the windows come in a later part). The dock itself
/// has a menu too: the side it stands on, changed by a small form posted to <paramref name="action"/>, the page of the desktop.
/// </summary>
public sealed class DeskDock(string side, IReadOnlyList<AppEntry> pinned, string action) : IComponent
{
    private static readonly Attr DataOpen = Attr.Data("open");

    /// <summary>Only for the catalogue: the dock stands in the flow of the page, not at the edge of the screen.</summary>
    public bool Inline { get; init; }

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
                    i.Open(Tag.A); i.Class("d-dk"u8); i.Set(Attr.Href, app.Href); if (!Base.Service.RequestChecks.IsLocalPath(app.Href)) i.NewTab(); i.Set(Attr.AriaLabel, app.Name); i.Set(Attr.Title, app.Name);
                    new AppIcon(app.IconHref, app.Name).Write(ref i);
                    i.Close(Tag.A);
                });
                new ContextMenu("dock", DeskMenus.DockItem(app, act), item) { Class = "d-item" }.Write(ref w);
            }
            w.Open(Tag.Span); w.Class("d-open"u8); w.Set(DataOpen, ""); w.Close(Tag.Span);
        });
        new ContextMenu("dock", DeskMenus.Sides("desk.dock_menu", s, act), host) { Class = Inline ? "d-dock " + s + " inline" : "d-dock " + s, Role = "navigation", LabelKey = "desk.dock" }.Write(ref h);
    }
}
