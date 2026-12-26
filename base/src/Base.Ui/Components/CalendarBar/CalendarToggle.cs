namespace Base.Ui;

/// <summary>A choice on or off beside the date of a calendar ("only mine"), the <see cref="CalendarBar.Trailing"/> of a bar with <see cref="CalendarBar.Keys"/>: a key that leads to the address with the choice switched, so it needs no script; on a phone a round key of its icon.</summary>
public sealed class CalendarToggle(string href, string labelKey, string icon, bool on) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.A); h.Class("btn"u8); h.Class("sm"u8); h.Class("calbar-toggle"u8); h.Set(Attr.Href, href); if (on) h.Set(Attr.AriaCurrent, "true"); h.AttrT(Attr.Title, labelKey);
        Icon.Write(ref h, icon);
        h.Open(Tag.Span); h.T(labelKey); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("sr-only"u8); h.T(on ? "toggle.on" : "toggle.off"); h.Close(Tag.Span);
        h.Close(Tag.A);
    }
}
