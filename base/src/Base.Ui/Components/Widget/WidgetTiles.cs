namespace Base.Ui;

/// <summary>
/// The widget tiles of a desk and of a phone's home (SHELL-04, decision 402): the person's widgets (<see cref="DeskState.Widgets"/>) resolved against what the host knows (<see cref="WidgetEntry"/>; one the host no longer knows is not drawn), each at a size
/// the widget has. A tile is a box of a fixed size from the stylesheet (<c>wg-1x1</c>, <c>wg-2x1</c>, <c>wg-2x2</c>), so nothing jumps (SHELL-02): behind the content stands a skeleton of the same box, and the content comes later, a frame (another app's widget, or
/// an own one: the app's own <see cref="Widget"/> page) or the host's own markup. Another app's content is NEVER put into this page: it stays in its own origin in a sandboxed frame (decision 402). The tile is a context menu (sizes, earlier, later, remove),
/// a small forms-without-script set of posts to the desktop page, and a grip that only the script shows (<c>Widgets.js</c> orders the tiles by dragging).
/// </summary>
internal static class WidgetTiles
{
    /// <summary>The sandbox of a frame: the widget is the app's own page, so it keeps its origin (the session cookie), scripts and forms; it may open a link in a new tab; it may NOT navigate this page, open dialogs, lock the pointer or start a download.</summary>
    public const string Sandbox = "allow-same-origin allow-scripts allow-forms allow-popups allow-popups-to-escape-sandbox";

    public const string PickerId = "d-wadd";

    /// <summary>The person's widgets that the host knows, in the person's order, each with the size it gets (<see cref="WidgetEntry.Fit"/>).</summary>
    public static List<(WidgetEntry Entry, string Size)> Resolve(DeskState state, IReadOnlyList<WidgetEntry> catalog)
    {
        var list = new List<(WidgetEntry, string)>();
        foreach (var w in state.Widgets)
            foreach (var e in catalog)
                if (e.AppId == w.App && e.Id == w.Widget) { list.Add((e, e.Fit(w.Size))); break; }
        return list;
    }

    /// <summary>Whether a tile frames this server's own page (the policy of the desk page then names <c>'self'</c> as a frame source).</summary>
    public static bool NeedsSelf(DeskState state, IReadOnlyList<WidgetEntry> catalog) => Resolve(state, catalog).Any(t => t.Entry.IsOwn);

    private static readonly Attr Sandboxed = Attr.Of("sandbox"), Referrer = Attr.Of("referrerpolicy"), Loading = Attr.Of("loading");

    public static void WriteAll(ref Html h, List<(WidgetEntry Entry, string Size)> tiles, IReadOnlyCollection<string> origins, string action, IReadOnlyList<DeskIcon>? icons = null)
    {
        foreach (var (entry, size) in tiles) Write(ref h, entry, size, origins, action, icons?.FirstOrDefault(i => i.Widget == entry.Id && i.App == entry.AppId));
    }

    /// <summary>One tile. <paramref name="place"/> is the cells the person gave it in the free grid (decision 900): written as classes (<c>ic-c</c>, <c>ic-r</c>, <c>ic-w</c>, <c>ic-h</c>); without it the tile has the cells of its preset size and the script places it.</summary>
    internal static void Write(ref Html h, WidgetEntry entry, string size, IReadOnlyCollection<string> origins, string action, DeskIcon? place = null)
    {
        h.Use("c/DeskFrame.css");
        var (w, hh) = place is null ? WidgetSize.Cells(size) : (place.W, place.H);
        var cells = w.ToString(System.Globalization.CultureInfo.InvariantCulture) + "x" + hh.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var host = new Inline((ref Html w) =>
        {
            w.Open(Tag.Div); w.Class("wg-skel"u8); w.Close(Tag.Div);
            if (entry.Content is { } own) { w.Open(Tag.Div); w.Class("wg-inline"u8); own.Write(ref w); w.Close(Tag.Div); }
            else if (entry.IsOwn || DeskFrames.Framable(entry.Src, origins))
            {
                w.Open(Tag.Iframe); w.Class("wg-frame"u8); w.Set(Attr.Src, entry.Src + "?size=" + cells); w.Set(Attr.Title, entry.Name);
                w.Set(Sandboxed, Sandbox); w.Set(Referrer, "no-referrer"); w.Set(Loading, "lazy");
                w.Close(Tag.Iframe);
            }
            else
            {
                // an app the host does not list as a program: the name, and a link to the app (in a new tab, as every program of that kind)
                w.Open(Tag.A); w.Class("wg-link"u8); if (DeskFrames.OriginOf(entry.Src) is { } origin) { w.Set(Attr.Href, origin + "/"); w.NewTab(); }
                w.Open(Tag.B); w.Text(entry.Name); w.Close(Tag.B);
                w.Open(Tag.Span); w.Text(entry.AppName); w.Close(Tag.Span);
                w.Close(Tag.A);
            }
            // the pencil that starts the editing of the widgets (Widgets.js; only the script shows it): the frame itself takes every press, so a tile is moved and sized in the editing, where a cover lies over it (the owner, 21 Dec)
            w.Open(Tag.Button); w.Class("wg-grip"u8); w.Set(Attr.Type, "button"); w.Set(Attr.Data("act"), "edit"); w.AttrT(Attr.AriaLabel, "desk.widgets_edit"); w.AttrT(Attr.Title, "desk.widgets_edit");
            Icon.Write(ref w, Ic.Edit);
            w.Close(Tag.Button);
            // what the editing needs to keep a change: the app, the widget and the sizes it has
            w.Open(Tag.Span); w.Class("wg-meta"u8); w.Flag(Attr.Hidden); w.Set(Attr.Data("app"), entry.AppId); w.Set(Attr.Data("wid"), entry.Id); w.Set(Attr.Data("sizes"), string.Join(' ', entry.Sizes)); w.Set(Attr.Data("cells"), cells); if (place is { Page: > 0 }) w.Set(Attr.Data("p"), place.Page.ToString(System.Globalization.CultureInfo.InvariantCulture)); w.Set(Attr.Data("src"), entry.IsOwn || DeskFrames.Framable(entry.Src, origins) ? entry.Src : ""); w.Close(Tag.Span);
        });
        new ContextMenu("widget", TileMenu(entry, size, action), host) { Class = "wg" + (place is null ? "" : " ic-c" + place.Col + " ic-r" + place.Row) + " ic-w" + w + " ic-h" + hh, Mark = ("widget", entry.Key) }.Write(ref h);
    }

    private static string SizeText(string size) => size switch { WidgetSize.Wide => "desk.widget_2x1", WidgetSize.Large => "desk.widget_2x2", _ => "desk.widget_1x1" };

    private static Menu TileMenu(WidgetEntry e, string size, string action)
    {
        var items = new List<MenuItem> { MenuItem.Heading("desk.widget_size") };
        foreach (var s in e.Sizes)
            items.Add(MenuItem.Post(SizeText(s), action, Ic.Monitor, false, ("kind", "widget"), ("value", e.AppId), ("widget", e.Id), ("size", s)) with { Current = s == size });
        // no "earlier" and "later" (the owner, 21 Dec: unclear): the order is changed by dragging in the editing
        items.Add(MenuItem.Separator());
        items.Add(MenuItem.Link("desk.widgets_edit", "#wedit", Ic.Edit));
        items.Add(MenuItem.Separator());
        items.Add(MenuItem.Post("desk.widget_remove", action, Ic.Trash, true, ("kind", "widget"), ("value", e.AppId), ("widget", e.Id), ("on", "0")));
        return new Menu("desk.widget_menu", [.. items]);
    }

    /// <summary>
    /// The picker (a panel the menu of the desktop opens by a link, <c>?widgets=1</c>): every widget the host knows, each a small form that posts to the desktop page with a button per size it has; one that is on the desk shows its size as current and
    /// a button to take it away. Works without script (PAGE-01).
    /// </summary>
    public static void WritePicker(ref Html h, DeskState state, IReadOnlyList<WidgetEntry> catalog, string action, bool open)
    {
        h.Use("c/DeskFrame.css");
        DeskFrame.OpenPanel(ref h, PickerId, "d-wadd", "d-shown", open);
        if (open) new LinkButton(action, "common.close", ButtonKind.Quiet) { IconName = Ic.X, IconOnly = true }.Write(ref h);
        h.Open(Tag.H2); h.Class("grid-title"u8); h.T("desk.widgets"); h.Close(Tag.H2);
        if (catalog.Count == 0) new EmptyState(Ic.Grid, "desk.widgets_none", "desk.widgets_none_text").Write(ref h);
        string? app = null;
        foreach (var e in catalog)
        {
            if (e.AppId != app) { app = e.AppId; h.Open(Tag.H3); h.Class("wa-app"u8); h.Text(e.AppName); h.Close(Tag.H3); }
            var on = state.Widgets.FirstOrDefault(w => w.App == e.AppId && w.Widget == e.Id);
            Form.Begin(ref h, action, "wa-row");
            Hidden(ref h, "kind", "widget"); Hidden(ref h, "value", e.AppId); Hidden(ref h, "widget", e.Id);
            h.Open(Tag.Span); h.Class("wa-name"u8); h.Text(e.Name); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("wa-sizes"u8);
            foreach (var s in e.Sizes)
            {
                h.Open(Tag.Button); ButtonLook.Classes(ref h, on is not null && e.Fit(on.Size) == s ? ButtonKind.Primary : ButtonKind.Tonal, false, false);
                h.Set(Attr.Type, "submit"); h.Set(Attr.NameOf, "size"); h.Set(Attr.Value, s); h.T(SizeText(s)); h.Close(Tag.Button);
            }
            if (on is not null) { h.Open(Tag.Button); ButtonLook.Classes(ref h, ButtonKind.QuietDanger, false, false); h.Set(Attr.Type, "submit"); h.Set(Attr.NameOf, "on"); h.Set(Attr.Value, "0"); h.T("desk.widget_remove"); h.Close(Tag.Button); }
            h.Close(Tag.Span);
            h.Close(Tag.Form);
        }
        h.Close(Tag.Div);
    }

    private static void Hidden(ref Html h, string name, string value)
    {
        h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value);
    }
}

/// <summary>One widget tile as the desk writes it (SHELL-04): the box of the size's fixed height with its skeleton, its content (a frame, a link or the entry's own <see cref="WidgetEntry.Content"/>), the grip and the context menu. The desk and the launcher write them for the person's widgets; this is the same tile for a page of its own.</summary>
public sealed class WidgetFrame(WidgetEntry entry, string size, string action, IReadOnlyList<string>? origins = null) : IComponent
{
    public void Write(ref Html h) => WidgetTiles.Write(ref h, entry, WidgetSize.Parse(size) ?? entry.Fit(size), DeskFrames.Clean(origins ?? []), action);
}
