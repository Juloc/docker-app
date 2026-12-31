namespace Base.Ui;

/// <summary>
/// The taskbar of the desktop on a PC (SHELL-03, decision 500; the owner's pattern D1): one bar at the bottom, full width, about 48 px: in the middle the start button (the house), then the apps the person pinned, each a link with its icon (and a context menu), then, from script,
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
        if (app.Frame) MarkDock(ref h, app);
    }

    // what the desk knows of the app's manifest (decisions 475 and 1069), three states: data-dock it says Dock, data-dock="no" it was read and says not, nothing while it is not known
    internal static void MarkDock(ref Html h, AppEntry app)
    {
        if (app.Dock) h.Flag(DataDock);
        else if (app.NoDock) h.Set(DataDock, "no");
    }

    /// <summary>The picture of the start button (decision 850): a path of this server; null (or any other address) keeps the kit's grid symbol, which also stands under the picture while it loads.</summary>
    public string? StartImage { get; init; }

    /// <summary>What stands at the right of the bar: the overview, the status, the clock with the number of notices and the person (written by <see cref="DeskFrame"/>).</summary>
    public IComponent? Tray { get; init; }

    /// <summary>What stands between the start button and the keys, a search for instance (a host gives it).</summary>
    public IComponent? Lead { get; init; }

    /// <summary>The windows the page is written with: their keys carry their strokes from the start (decision 878), as <c>Desk.js</c> would mark them.</summary>
    internal IReadOnlyList<DeskWin> Windows { get; init; } = [];

    /// <summary>The pinned machines of the person (decision 969). When the page is written none of them is open, so each stands as its pale mark from the first byte, as <c>Desk.js</c> would draw it (decision 878).</summary>
    internal IReadOnlyList<DeskMachine> Machines { get; init; } = [];

    /// <summary>The Remote app: while there are machines its key stands, pinned or not (null: the desk shows none).</summary>
    internal AppEntry? Remote { get; init; }

    private static readonly Attr DataMachine = Attr.Data("machine"), DataName = Attr.Data("name");

    private TaskKey Key(AppEntry app)
    {
        var front = Windows.FirstOrDefault(w => w.Focus && !w.Minimised);
        var open = Windows.Count(w => w.App.Id == app.Id);
        var active = front is not null && front.App.Id == app.Id;
        return new TaskKey(app) { Dock = true, Strokes = active ? open : 0, Background = !active && open > 0 };
    }

    public void Write(ref Html h)
    {
        h.Use("c/DeskFrame.css");
        var apps = pinned;
        var act = action;
        h.Open(Tag.Nav); h.Class(Inline ? "d-dock bottom inline" : "d-dock bottom"); h.AttrT(Attr.AriaLabel, "desk.dock");
        h.Open(Tag.Button); h.Class("d-dk"u8); h.Class("d-start-btn"u8); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, DeskFrame.StartId); h.AttrT(Attr.AriaLabel, "desk.start");
        if (Base.Service.RequestChecks.IsOwnImagePath(StartImage)) new AppIcon("/icon.svg", "Start", Ic.Grid, StartImage).Write(ref h);
        else { h.Open(Tag.Span); h.Class("ico"u8); h.Class("soft"u8); Icon.WriteSmall(ref h, Ic.Grid); h.Close(Tag.Span); }
        h.Close(Tag.Button);
        Lead?.Write(ref h);
        // the keys of the apps, one group with the start button in the middle: the pinned ones, then (from script) the ones that are open without being pinned, local and remote alike (decision 817)
        h.Open(Tag.Span); h.Class("d-keys"u8);
        foreach (var app in apps) new ContextMenu("dock", DeskMenus.DockItem(app, act), Key(app)) { Class = app.Id == Remote?.Id ? "d-item d-remote-key" : "d-item" }.Write(ref h);
        h.Open(Tag.Span); h.Class("d-open"u8); h.Set(DataOpen, ""); h.Close(Tag.Span);
        if (Machines.Count > 0) WriteMachines(ref h);
        h.Close(Tag.Span);
        Tray?.Write(ref h);
        h.Close(Tag.Nav);
    }

    // what DeskGroupsView.draw and the loop over the keys in Desk.js would add after the load: the Remote app's key when it is not pinned, then one pale mark per machine
    private void WriteMachines(ref Html h)
    {
        if (Remote is { } remote && !pinned.Any(a => a.Id == remote.Id))
            new ContextMenu("dock", DeskMenus.DockExtra(action), new TaskKey(remote) { Dock = true, Extra = true }) { Class = "d-item d-remote-key" }.Write(ref h);
        h.Use("c/DeskGroups.css");
        foreach (var m in Machines)
        {
            h.Open(Tag.Button); h.Class("d-gk"u8); h.Class("d-gpin"u8); h.Set(Attr.Type, "button"); h.Set(Attr.AriaHasPopup, "menu");
            h.Set(DataMachine, m.App + "|" + m.Path); h.Set(Attr.Title, m.Name); h.Set(DataName, m.Name); h.Set(Attr.AriaLabel, m.Name + " \u00b7 " + h.Plain("desk.tb_pinned"));
            ServerMark.Write(ref h, m.Path, m.Name, m.Kind == "terminal" ? Ic.Terminal : Ic.Monitor, m.Colour, m.Label);
            h.Close(Tag.Button);
        }
    }
}
