namespace Base.Ui;

/// <summary>
/// The bar in a phone's top bar (decision 910): below 900 px the bar in the page is not drawn; the top bar shows the date with a chevron and the view menu in place of the page's name, then the page's actions and the person as ever.
/// The view menu is a sheet from below (the browser's popover, so it opens without script) with the <see cref="MenuExtra"/> under its entries; the date opens a sheet with the <see cref="Month"/> and "Today"
/// (<c>CalendarTop.js</c>; without script it is the link to the date page). A swipe goes back and on (<see cref="SwipeNav"/>).
/// </summary>
public sealed partial class CalendarBar
{
    /// <summary>The bar stands in the phone's top bar. Add such a bar to the page itself (<c>page.Add</c>), not inside another part; it takes the page's <see cref="PageBody.TopBarSlot"/>.</summary>
    public bool InTopBar { get; init; }

    /// <summary>A part under the views in the phone's view sheet (a <see cref="CalendarList"/> with an id of its own). A wide screen has it in the side menu.</summary>
    public IComponent? MenuExtra { get; init; }

    /// <summary>The small month of the phone's date sheet; its arrows open the sheet again on the page they lead to. Without it the date is a plain link to the date page.</summary>
    public MiniMonth? Month { get; init; }

    private const string ViewSheet = "cal-views", DateSheet = "cal-date";
    private static readonly Attr Sheet = Attr.Data("sheet");

    internal IComponent Top => new TopForm(this);

    // the date and the view's key in one line on a phone. The same for every view, so the page's keys do not come and go with the view; what has no room beside them stands behind the "⋮"
    private const int Room = 190;

    /// <summary>The room a part in the phone's bar asks for (<see cref="BarFit"/>); 0 for a part that is no calendar bar.</summary>
    internal static int RoomOf(IComponent? slot) => slot is TopForm ? Room : 0;

    private sealed class TopForm(CalendarBar bar) : IComponent
    {
        public void Write(ref Html h) => bar.WriteTop(ref h);
    }

    private void WriteTop(ref Html h)
    {
        h.Use("c/CalendarTop.css");
        if (Month is not null) h.Use("c/CalendarTop.js");
        h.Open(Tag.BCalTop); h.Class("slot-phone"u8); h.Class("cal-top"u8);

        // without an address to choose a date (dateHref null) the date is plain text, unless the bar has its own small month to open
        var link = dateHref is not null || Month is not null;
        h.Open(link ? Tag.A : Tag.Span); h.Class("cal-date"u8); if (link) { h.Set(Attr.Href, dateHref ?? "#" + DateSheet); h.AttrT(Attr.Title, "calbar.date"); }
        if (Month is not null) h.Set(Sheet, DateSheet);
        else if (DateDialog && link) { h.Use("c/DialogHost.js"); h.Flag(Attr.DataDialog); }
        h.Open(Tag.Span); h.Text(dateShort); h.Close(Tag.Span);
        if (link) Icon.Write(ref h, Ic.Down);
        h.Close(link ? Tag.A : Tag.Span);

        h.Open(Tag.Button); h.Class("btn"u8); h.Class("sm"u8); h.Class("cal-view"u8); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, ViewSheet); h.Set(Attr.AriaHasPopup, "menu"); h.AttrT(Attr.Title, "calbar.view");
        h.T(viewKey);
        Icon.Write(ref h, Ic.Down);
        h.Close(Tag.Button);

        new SwipeNav(previousHref, nextHref).Write(ref h);

        h.Open(Tag.Div); h.Class("menu"u8); h.Class("cal-sheet"u8); h.Set(Attr.Id, ViewSheet); h.Set(Attr.Popover, "");
        // without a small month there is no date sheet: "Today" stands on top of the views, or a phone would have none
        if (Month is null) { Menu.Lines(ref h, [MenuItem.Link("calbar.today", todayHref), MenuItem.Separator()]); }
        Menu.Lines(ref h, views);
        if (MenuExtra is { } extra) { h.Open(Tag.Div); h.Class("cal-extra"u8); extra.Write(ref h); h.Close(Tag.Div); }
        h.Close(Tag.Div);

        if (Month is { } month)
        {
            h.Open(Tag.Div); h.Class("menu"u8); h.Class("cal-sheet"u8); h.Set(Attr.Id, DateSheet); h.Set(Attr.Popover, ""); h.Set(Attr.Role, "dialog"); h.AttrT(Attr.AriaLabel, "calbar.date");
            month.Write(ref h, "#" + DateSheet);
            h.Open(Tag.Div); h.Class("cal-today"u8);
            new LinkButton(todayHref, "calbar.today").Write(ref h);
            h.Close(Tag.Div);
            h.Close(Tag.Div);
        }
        h.Close(Tag.BCalTop);
    }
}
