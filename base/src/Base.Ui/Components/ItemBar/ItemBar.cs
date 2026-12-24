namespace Base.Ui;

/// <summary>One fact of an item bar: a text key and the words of the page for its places (<c>{name}</c>); every value is encoded.</summary>
public readonly record struct BarFact(string Key, params (string Name, string Value)[] Values);

/// <summary>An icon button of an item bar: a link that leads somewhere, with a label (a text key) for a screen reader and as its tip.</summary>
public readonly record struct BarButton(string Href, string Icon, string LabelKey);

/// <summary>
/// The bar over the pages of one item (decision 652, from Rechner's machine bar): a switch between the items (<see cref="Switch"/>, links, so it works without script), or a bold name when there is no
/// switch; a line of facts (<see cref="Facts"/>, wrapped under the bar and hidden below 900 px); one fact that stays on the phone (<see cref="Summary"/>); the Live mark; and icon buttons. A part that is
/// empty is not written.
/// </summary>
public sealed class ItemBar : IComponent
{
    /// <summary>The item switch (a <see cref="Chips"/> whose chips link to the same page for another item).</summary>
    public Chips? Switch { get; init; }
    /// <summary>With no switch: the icon of the bold name.</summary>
    public string? NameIcon { get; init; }
    /// <summary>With no switch: the bold name, a text key with its words.</summary>
    public BarFact? Name { get; init; }
    /// <summary>One fact that stays visible on a phone, right after the name.</summary>
    public BarFact? Summary { get; init; }
    /// <summary>The facts of the item, a wrapped line under the bar; hidden below 900 px.</summary>
    public BarFact[] Facts { get; init; } = [];
    /// <summary>The Live mark: a dot and the word (<c>bar.live</c>); the word carries the meaning, the dot is only a mark.</summary>
    public bool Live { get; init; }
    /// <summary>Icon buttons at the end of the bar.</summary>
    public BarButton[] Buttons { get; init; } = [];

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("item-bar"u8);
        if (Switch is not null) Switch.Write(ref h);
        else if (Name is { } name)
        {
            h.Open(Tag.Span); h.Class("ib-name"u8);
            if (NameIcon is not null) Icon.WriteSmall(ref h, NameIcon);
            Put(ref h, name);
            h.Close(Tag.Span);
        }
        if (Summary is { } summary) Item(ref h, summary);
        if (Facts.Length > 0)
        {
            h.Open(Tag.Span); h.Class("ib-facts"u8);
            foreach (var fact in Facts) Item(ref h, fact);
            h.Close(Tag.Span);
        }
        h.Open(Tag.Span); h.Class("ib-grow"u8); h.Close(Tag.Span);
        if (Live) { h.Open(Tag.Span); h.Class("ib-live"u8); Icon.WriteSmall(ref h, Ic.Activity); h.T("bar.live"); h.Close(Tag.Span); }
        if (Buttons.Length > 0)
        {
            h.Open(Tag.Span); h.Class("ib-ic"u8);
            foreach (var b in Buttons)
            {
                h.Open(Tag.A); h.Class("btn"u8); h.Class("sm"u8); h.Class("quiet"u8); h.Class("icon-only"u8);
                h.Set(Attr.Href, b.Href); h.AttrT(Attr.AriaLabel, b.LabelKey); h.AttrT(Attr.Title, b.LabelKey);
                Icon.WriteSmall(ref h, b.Icon);
                h.Close(Tag.A);
            }
            h.Close(Tag.Span);
        }
        h.Close(Tag.Div);
    }

    private static void Item(ref Html h, BarFact fact) { h.Open(Tag.Span); h.Class("ib-i"u8); Put(ref h, fact); h.Close(Tag.Span); }

    private static void Put(ref Html h, BarFact fact)
    {
        if (fact.Values is { Length: > 0 } values) h.T(fact.Key, values); else h.T(fact.Key);
    }
}
