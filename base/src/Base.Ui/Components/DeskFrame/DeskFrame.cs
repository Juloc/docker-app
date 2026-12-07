using System.Globalization;
using Base.Service;

namespace Base.Ui;

/// <summary>
/// A window of the desktop as the server writes it (decision 389 part 4): the app, its place and state from the person's desk (<see cref="DeskWindow"/>: fractions of the work area, drawn in steps of 5 %, and the state
/// <c>normal</c>, <c>min</c>, <c>max</c>, <c>left</c>, <c>right</c>), a title bar with the app's icon, its name and the "⋯" menu (the context menu of a window), and its <paramref name="body"/>. The windows that move, resize, snap, minimise
/// and close come with the script of a later part; what the server writes is the window where the person left it. A page inside a window keeps its own shell: the body is the app's own, never the frame of this one.
/// </summary>
public sealed class DeskWin(AppEntry app, DeskWindow place, IComponent body) : IComponent
{
    /// <summary>The window that has the focus (the highest, with the clear shadow); the menu bar names its app.</summary>
    public bool Focus { get; init; }

    public AppEntry App => app;

    /// <summary>A fraction of the work area as the step of 5 % a stylesheet class names (0 to 100).</summary>
    private static string Step(string prefix, double fraction) => prefix + ((int)Math.Round(Math.Clamp(fraction, 0, 1) * 20, MidpointRounding.AwayFromZero) * 5).ToString(CultureInfo.InvariantCulture);

    public void Write(ref Html h)
    {
        h.Open(Tag.Section); h.Class("d-win"u8);
        if (Focus) h.Class("focus"u8);
        if (place.State is "min" or "max" or "left" or "right") h.Class("st-" + place.State);
        h.Class(Step("wx-", place.X)); h.Class(Step("wy-", place.Y)); h.Class(Step("ww-", place.W)); h.Class(Step("wh-", place.H));
        h.Set(Attr.AriaLabel, app.Name);
        var a = app;
        var title = new Inline((ref Html w) =>
        {
            new AppIcon(a.IconHref, a.Name).Write(ref w);
            w.Open(Tag.B); w.Text(a.Name); w.Close(Tag.B);
            w.Open(Tag.Span); w.Class("d-grow"u8); w.Close(Tag.Span);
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
    public const string StartId = "d-start", NoticesId = "d-notices";

    /// <summary>The words of the app search (<c>?q=</c>) the page came back with: the start popover and the drawer of the launcher show, filtered on the server.</summary>
    public string? Query { get; init; }

    /// <summary>The windows the page writes, in the order they are drawn (the last is the highest).</summary>
    public IReadOnlyList<DeskWin> Windows { get; init; } = [];

    /// <summary>The widgets on the wall (each a part of the app that gives it).</summary>
    public IReadOnlyList<IComponent> Widgets { get; init; } = [];

    /// <summary>What is at a glance on the launcher of a phone.</summary>
    public IComponent? Glance { get; init; }

    /// <summary>The notices the bell opens; none: the bell says there is nothing new. <see cref="NoticeCount"/> is the number on the bell.</summary>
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
        var focus = Windows.FirstOrDefault(w => w.Focus)?.App.Name ?? info.AppName;
        var side = DeskDock.Side(state.Dock);
        var byId = new Dictionary<string, AppEntry>(StringComparer.Ordinal);
        foreach (var app in apps) byId.TryAdd(app.Id, app);
        var pinned = new List<AppEntry>();
        foreach (var id in state.Pinned) if (byId.TryGetValue(id, out var app)) pinned.Add(app);

        h.Open(Tag.Div); h.Class("d-desk"u8); h.Set(Attr.Data("dock"), side);
        h.Open(Tag.A); h.Class("skip"u8); h.Set(Attr.Href, "#main"); h.T("shell.skip"); h.Close(Tag.A);
        new ContextMenu("desk", DeskMenus.Sides("desk.desk_menu", side, action), new Inline(static (ref Html _) => { })) { Class = "d-wall" }.Write(ref h);
        WriteBar(ref h, focus, caller);
        h.Open(Tag.Main); h.Class("d-work"u8); h.Set(Attr.Id, "main"); h.Set(Attr.Tabindex, "-1");
        if (Widgets.Count > 0) { h.Open(Tag.Div); h.Class("d-widgets"u8); foreach (var w in Widgets) { h.Open(Tag.Div); h.Class("d-widget"u8); w.Write(ref h); h.Close(Tag.Div); } h.Close(Tag.Div); }
        foreach (var window in Windows) window.Write(ref h);
        h.Close(Tag.Main);
        new DeskDock(side, pinned, action).Write(ref h);
        WriteStart(ref h);
        WriteNotices(ref h);
        h.Close(Tag.Div);

        new Launcher(state, apps, action) { Query = Query, Glance = Glance, Widgets = Widgets, PersonName = caller.Name }.Write(ref h);
        ShellFrame.PersonMenu(ref h, info, scope, caller, next, "d-menu");
        ZoneReporter.Write(ref h, caller);
    }

    private void WriteBar(ref Html h, string focusName, Caller caller)
    {
        h.Open(Tag.Header); h.Class("d-bar"u8);
        h.Open(Tag.Button); h.Class("d-mb"u8); h.Class("d-start-btn"u8); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, StartId); h.AttrT(Attr.AriaLabel, "desk.start");
        Icon.Write(ref h, Ic.Grid);
        h.Close(Tag.Button);
        h.Open(Tag.Span); h.Class("d-mb"u8); h.Open(Tag.B); h.Text(focusName); h.Close(Tag.B); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("d-gap"u8); h.Close(Tag.Span);
        // the search opens the start popover, whose first line is the search field
        h.Open(Tag.Button); h.Class("d-mb"u8); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, StartId); h.AttrT(Attr.AriaLabel, "desk.search");
        Icon.Write(ref h, Ic.Search);
        h.Close(Tag.Button);
        h.Open(Tag.Button); h.Class("d-mb"u8); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, NoticesId); h.AttrT(Attr.AriaLabel, "desk.notices");
        h.Open(Tag.Span); h.Class("d-rel"u8);
        Icon.Write(ref h, Ic.Bell);
        if (NoticeCount > 0) { h.Open(Tag.Span); h.Class("d-cnt"u8); h.Text(NoticeCount.ToString(CultureInfo.InvariantCulture)); h.Close(Tag.Span); }
        h.Close(Tag.Span);
        h.Close(Tag.Button);
        h.Open(Tag.Span); h.Class("d-mb"u8); h.Class("d-clock"u8); h.ShortDate(h.Context.Now); h.Text(" "); h.Clock(h.Context.Now); h.Close(Tag.Span);
        h.Open(Tag.Button); h.Class("d-mb"u8); h.Class("d-person"u8); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, "person-menu"); h.Set(Attr.AriaHasPopup, "menu"); h.AttrT(Attr.AriaLabel, "shell.person_menu");
        Initial(ref h, caller.Name);
        h.Close(Tag.Button);
        h.Close(Tag.Header);
    }

    private void WriteStart(ref Html h)
    {
        var open = Searching(Query);
        OpenPanel(ref h, StartId, "d-start", "d-shown", open);
        if (open) new LinkButton(action, "common.close", ButtonKind.Quiet) { IconName = Ic.X, IconOnly = true }.Write(ref h);
        new AppGrid(apps, state, Query, action) { IdPrefix = "s-", ContextMenus = true }.Write(ref h);
        h.Close(Tag.Div);
    }

    private void WriteNotices(ref Html h)
    {
        OpenPanel(ref h, NoticesId, "d-notices", "d-shown", false);
        h.Open(Tag.H2); h.Class("grid-title"u8); h.T("desk.notices"); h.Close(Tag.H2);
        if (Notices is { } n) n.Write(ref h);
        else new EmptyState(Ic.Bell, "desk.notices_none", "desk.notices_none_text").Write(ref h);
        h.Close(Tag.Div);
    }
}
