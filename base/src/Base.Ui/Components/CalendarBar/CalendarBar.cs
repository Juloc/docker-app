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
/// <param name="dateHref">The address to choose a date (see <see cref="DateDialog"/>).</param>
/// <param name="viewKey">The text key of the current view's name, the words of the menu's button.</param>
/// <param name="views">The lines of the menu; the current view with <c>current: true</c>.</param>
public sealed partial class CalendarBar(string todayHref, string previousHref, string nextHref, string dateLong, string dateShort, string dateHref, string viewKey, params MenuItem[] views) : IComponent
{
    /// <summary>The date's address is a dialog page, opened over the page like <see cref="LinkButton.Dialog"/>; without script it is a page of the shell.</summary>
    public bool DateDialog { get; init; }

    /// <summary>A part before the menu (a search button). Hidden below 900 px, where the top bar has the search.</summary>
    public IComponent? Trailing { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/Menu.js"); h.Use("c/CalendarKeys.css");
        h.Open(Tag.Div); h.Class("calbar"u8); if (InTopBar) { h.Use("c/CalendarTop.css"); h.Class("in-top"u8); } h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, "calbar.label");

        h.Open(Tag.A); h.Class("btn"u8); h.Class("sm"u8); h.Class("calbar-today"u8); h.Set(Attr.Href, todayHref); h.T("calbar.today"); h.Close(Tag.A);
        h.Open(Tag.Span); h.Class("calbar-step"u8);
        Arrow(ref h, previousHref, "calbar.previous", Ic.Left);
        Arrow(ref h, nextHref, "calbar.next", Ic.Right);
        h.Close(Tag.Span);

        h.Open(Tag.A); h.Class("calbar-date"u8); h.Set(Attr.Href, dateHref); h.AttrT(Attr.Title, "calbar.date");
        if (DateDialog) { h.Use("c/DialogHost.js"); h.Flag(Attr.DataDialog); }
        h.Open(Tag.Span); h.Class("calbar-long"u8); h.Text(dateLong); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("calbar-short"u8); h.Text(dateShort); h.Close(Tag.Span);
        Icon.WriteSmall(ref h, Ic.Down);
        h.Close(Tag.A);

        h.Open(Tag.Span); h.Class("calbar-end"u8);
        if (Trailing is { } trailing) { h.Open(Tag.Span); h.Class("calbar-extra"u8); trailing.Write(ref h); h.Close(Tag.Span); }
        h.Open(Tag.BMenu);
        Menu.Begin(ref h, alignStart: false);
        h.Open(Tag.Summary); h.Class("btn"u8); h.Class("sm"u8); h.AttrT(Attr.Title, "calbar.view");
        h.T(viewKey);
        Icon.WriteSmall(ref h, Ic.Down);
        h.Close(Tag.Summary);
        Menu.Items(ref h, views);
        h.Close(Tag.Details);
        h.Close(Tag.BMenu);
        h.Close(Tag.Span);

        h.Close(Tag.Div);
    }

    private static void Arrow(ref Html h, string href, string labelKey, string icon)
    {
        h.Open(Tag.A); h.Class("btn"u8); h.Class("ghost"u8); h.Class("icon-only"u8); h.Set(Attr.Href, href);
        h.AttrT(Attr.AriaLabel, labelKey); h.AttrT(Attr.Title, labelKey);
        Icon.Write(ref h, icon);
        h.Close(Tag.A);
    }
}
