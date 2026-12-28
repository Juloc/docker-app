namespace Base.Ui;

/// <summary>One of the three areas of a <see cref="TriPane"/>: a label for a screen reader, an optional head line, an optional bar under it and the body that scrolls.</summary>
public sealed record TriArea(string LabelKey, IComponent Body)
{
    public IComponent? Head { get; init; }
    public IComponent? Bar { get; init; }
    /// <summary>The id of the scrolling body, for a pager that goes on in it (<see cref="Pager.Endless"/>).</summary>
    public string? Id { get; init; }
    /// <summary>A plate (a card) instead of a set-in area: for what is read.</summary>
    public bool Plate { get; init; }
}

/// <summary>
/// Three areas side by side (who | what of them | the one that is open), each scrolling by itself (<c>new TriPane(a, b, c) { Step = 1 }</c>, decision 990). Below 900 px one area at a time, chosen by <see cref="Step"/> (0, 1, 2);
/// the page writes the way back in the area's head with the class <c>tri-back</c> (and <c>data-step</c> to only turn the step), shown only there. A row of the second area is a plain link to the page that shows it: the server writes the three areas with it open, and the step comes from the address (decision 1091, no script).
/// The page writes what is open first: when the address names none, the third area holds the first row's content and that row is marked, so nothing changes after the page is seen (decision 878). Up to 1250 px the third area takes the place of the second: it is a page
/// of its own, Back leads to the list, and the list opens with its chosen row in sight where the browser knows <c>scroll-initial-target</c>.
/// </summary>
public sealed class TriPane(TriArea first, TriArea second, TriArea third) : IComponent
{
    public int Step { get; init; }
    /// <summary>The page is the screen: the areas take the height left under the page's head and scroll by themselves.</summary>
    public bool Fill { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/TriPane.css");
        h.Open(Tag.BTriPane); h.Class("tri-pane"u8); h.Class(Step switch { 1 => "s1", 2 => "s2", _ => "s0" }); if (Fill) h.Class("fill"u8);
        Area(ref h, first, "a1");
        Area(ref h, second, "a2");
        Area(ref h, third, "a3");
        h.Close(Tag.BTriPane);
    }

    private static void Area(ref Html h, TriArea a, string place)
    {
        h.Open(Tag.Section); h.Class("tri-area"u8); h.Class(place); if (a.Plate) h.Class("plate"u8); h.AttrT(Attr.AriaLabel, a.LabelKey);
        if (a.Head is not null) { h.Open(Tag.Div); h.Class("tri-head"u8); a.Head.Write(ref h); h.Close(Tag.Div); }
        if (a.Bar is not null) { h.Open(Tag.Div); h.Class("tri-bar"u8); a.Bar.Write(ref h); h.Close(Tag.Div); }
        h.Open(Tag.Div); h.Class("tri-scroll"u8); if (a.Id is not null) h.Set(Attr.Id, a.Id);
        a.Body.Write(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Section);
    }
}
