namespace Base.Ui;

/// <summary>
/// The one-line bar of a calendar (decision 893): Today, back, forward, the date and a menu of views. Every button is a link, so it works without script; <c>Menu.js</c> only closes the menu as the others close.
/// The date stands in two wordings, the long one from 900 px and the short one below; the hidden one is <c>display: none</c>, so a screen reader does not read it either. On a narrow phone the date is cut with an
/// ellipsis, never a button. The dates and the addresses are the app's; <paramref name="viewKey"/> is the text key of the current view's name.
/// </summary>
/// <param name="todayHref">The address of the view at today.</param>
/// <param name="previousHref">The address one step back.</param>
/// <param name="nextHref">The address one step on.</param>
/// <param name="dateLong">The date in words from 900 px on ("21.–27. Dezember 2026 · KW 52").</param>
/// <param name="dateShort">The date in words below 900 px ("21.–27. Dez.").</param>
/// <param name="dateHref">The address to choose a date (see <see cref="DateDialog"/>); null: the date is plain text.</param>
/// <param name="viewKey">The text key of the current view's name, the words of the menu's button.</param>
/// <param name="views">The lines of the menu; the current view with <c>current: true</c>.</param>
public sealed partial class CalendarBar(string todayHref, string previousHref, string nextHref, string dateLong, string dateShort, string? dateHref, string viewKey, params MenuItem[] views) : IComponent
{
    /// <summary>The date's address is a dialog page, opened over the page like <see cref="LinkButton.Dialog"/>; without script it is a page of the shell.</summary>
    public bool DateDialog { get; init; }

    /// <summary>The arrow before the heading, on a page whose bar stands in the heading's place (decision 1061); set by the page pipeline.</summary>
    internal IComponent? HeadArrow { get; set; }

    /// <summary>A part before the menu (a search button). Hidden below 900 px, where the top bar has the search.</summary>
    public IComponent? Trailing { get; init; }

    /// <summary>The id of the <see cref="Endless"/> view this bar belongs to: with script the date, the arrows and Today follow it (<c>Endless.js</c>). Null: every key is a link only.</summary>
    public string? For { get; init; }

    /// <summary>The views as one track of words from 900 px on, in the place of the menu, which then stands on a phone only; empty: the menu at every width.</summary>
    public NavLink[] Segments { get; init; } = [];

    /// <summary>The two forms of the view (tiles or list) as a switch of icons after the views, at every width; empty: none.</summary>
    public NavLink[] Forms { get; init; } = [];

    /// <summary>A phone shows the date first and Today as a round key of its icon; back and forward are left out, because the view under the bar is swiped (an <see cref="Endless"/>). For a bar that also has <see cref="Forms"/>, which needs their room.</summary>
    public bool PhoneSwipes { get; init; }

    /// <summary>
    /// The views stand as one track of words at every width, without the menu, and every key is a raised one. On a phone (below 700 px) the first line is back, date, forward, then Today and what <see cref="Trailing"/> is (a <see cref="CalendarToggle"/>) as round keys
    /// with their icons, and the views stand on a line of their own below, which stays under the top bar while the page scrolls. Needs <see cref="Segments"/>.
    /// </summary>
    public bool Keys { get; init; }

    private static readonly Attr DataFor = Attr.Data("for");

    public void Write(ref Html h)
    {
        if (!Keys) h.Use("c/Menu.js");
        h.Use("c/CalendarKeys.css");
        h.Open(Tag.Div); h.Class("calbar"u8); if (InTopBar) { h.Use("c/CalendarTop.css"); h.Class("in-top"u8); } if (Segments.Length > 0) h.Class("segs"u8); if (PhoneSwipes) h.Class("swipes"u8); if (Keys) h.Class("keys"u8); if (For is not null) h.Set(DataFor, For); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, "calbar.label");
        if (Keys) { h.Open(Tag.Div); h.Class("calbar-line"u8); }
        HeadArrow?.Write(ref h);

        h.Open(Tag.A); h.Class("btn"u8); h.Class("sm"u8); h.Class("calbar-today"u8); h.Set(Attr.Href, todayHref);
        if (PhoneSwipes || Keys) { h.AttrT(Attr.Title, "calbar.today"); Icon.Write(ref h, Ic.Calendar); h.Open(Tag.Span); h.T("calbar.today"); h.Close(Tag.Span); } else h.T("calbar.today");
        h.Close(Tag.A);
        h.Open(Tag.Span); h.Class("calbar-step"u8);
        Arrow(ref h, previousHref, "calbar.previous", Ic.Left);
        Arrow(ref h, nextHref, "calbar.next", Ic.Right);
        h.Close(Tag.Span);

        h.Open(dateHref is null ? Tag.Span : Tag.A); h.Class("calbar-date"u8); if (dateHref is not null) { h.Set(Attr.Href, dateHref); h.AttrT(Attr.Title, "calbar.date"); }
        if (DateDialog && dateHref is not null) { h.Use("c/DialogHost.js"); h.Flag(Attr.DataDialog); }
        h.Open(Tag.Span); h.Class("calbar-long"u8); h.Text(dateLong); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("calbar-short"u8); h.Text(dateShort); h.Close(Tag.Span);
        if (dateHref is not null) Icon.WriteSmall(ref h, Ic.Down);
        h.Close(dateHref is null ? Tag.Span : Tag.A);

        h.Open(Tag.Span); h.Class("calbar-end"u8);
        if (Trailing is { } trailing) { h.Open(Tag.Span); h.Class("calbar-extra"u8); trailing.Write(ref h); h.Close(Tag.Span); }
        if (!Keys) WriteViews(ref h);
        if (!Keys)
        {
            h.Open(Tag.BMenu);
            Menu.Begin(ref h, alignStart: false);
            h.Open(Tag.Summary); h.Class("btn"u8); h.Class("sm"u8); h.AttrT(Attr.Title, "calbar.view");
            h.T(viewKey);
            Icon.WriteSmall(ref h, Ic.Down);
            h.Close(Tag.Summary);
            Menu.Items(ref h, views);
            h.Close(Tag.Details);
            h.Close(Tag.BMenu);
        }
        if (Forms.Length > 0) new Capsule("calbar.form", Forms) { IconsOnly = true }.Write(ref h);
        h.Close(Tag.Span);

        if (Keys) { h.Close(Tag.Div); WriteViews(ref h); }      // beside the line, not in it: on a phone they stay in sight while the line scrolls away
        h.Close(Tag.Div);
    }

    private void WriteViews(ref Html h)
    {
        if (Segments.Length == 0) return;
        h.Open(Tag.Span); h.Class("calbar-segs"u8); new Capsule("calbar.view", Segments).Write(ref h); h.Close(Tag.Span);
    }

    private static void Arrow(ref Html h, string href, string labelKey, string icon)
    {
        h.Open(Tag.A); h.Class("btn"u8); h.Class("ghost"u8); h.Class("icon-only"u8); h.Set(Attr.Href, href);
        h.AttrT(Attr.AriaLabel, labelKey); h.AttrT(Attr.Title, labelKey);
        Icon.Write(ref h, icon);
        h.Close(Tag.A);
    }
}
