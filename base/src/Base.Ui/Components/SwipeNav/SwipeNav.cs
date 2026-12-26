namespace Base.Ui;

/// <summary>
/// Swipe to the next or the previous page on a touch screen (decision 910): left is next, right is previous, anywhere on the <c>area</c> given (without one: the page's <c>main</c>). The part writes the two links themselves,
/// unseen until a keyboard reaches them and read by a screen reader, so nothing is missing without a finger or without script; from 900 px they are not there, where a bar with arrows stands. <c>SwipeNav.js</c> presses the
/// link; it leaves alone a mostly vertical move, a place that scrolls sideways, a field, a selection of text and a start within 24 px of the screen's edge (the phone's own back gesture).
/// </summary>
public sealed class SwipeNav(string previousHref, string nextHref, params IComponent[] area) : IComponent
{
    private static readonly Attr Swipe = Attr.Data("swipe"), Area = Attr.Data("swipe-area");

    public void Write(ref Html h)
    {
        h.Use("c/SwipeNav.css");
        h.Use("c/SwipeNav.js");
        if (area.Length > 0) { h.Open(Tag.Div); h.Class("swipe-area"u8); h.Flag(Area); }
        h.Open(Tag.BSwipeNav); h.Class("swipe-nav"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, "swipe.label");
        Link(ref h, previousHref, "prev", "calbar.previous");
        Link(ref h, nextHref, "next", "calbar.next");
        h.Close(Tag.BSwipeNav);
        if (area.Length == 0) return;
        foreach (var part in area) part.Write(ref h);
        h.Close(Tag.Div);
    }

    private static void Link(ref Html h, string href, string direction, string textKey)
    {
        h.Open(Tag.A); h.Class("swipe-step"u8); h.Set(Attr.Href, href); h.Set(Swipe, direction); h.T(textKey); h.Close(Tag.A);
    }
}
