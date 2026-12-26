namespace Base.Ui;

/// <summary>
/// A quiet small link with a trailing icon under a widget ("all bookings ›"): the way on to the whole list of what the widget shows. <paramref name="href"/> is an address the writer accepts; <paramref name="textKey"/> is the text key of the words.
/// (<see cref="LinkButton"/> is a button with a box of its own; this is plain quiet text, so it is a part of its own.)
/// </summary>
public sealed class MoreLink(string href, string textKey, string icon = Ic.Right) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.P); h.Class("more-link"u8);
        h.Open(Tag.A); h.Set(Attr.Href, href); h.T(textKey); Icon.WriteSmall(ref h, icon); h.Close(Tag.A);
        h.Close(Tag.P);
    }
}
