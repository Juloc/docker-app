using System.Globalization;

namespace Base.Ui;

/// <summary>
/// "Page x of y" of a list with page numbers, as one action of the page (<c>new ActionBar(null, null, main, new PageKey(place))</c>; a <see cref="ListSpec{T}.Place"/> adds it itself): on a computer a key in the page's bar that opens a small window,
/// on a phone a line of the "⋮" that opens the same as a sheet from below. The window and the sheet are written by the list's <see cref="Pager"/>. Without script the key is not shown (the pager has the links).
/// </summary>
public sealed class PageKey(ListPlace place) : IComponent
{
    private static readonly Attr DataPg = Attr.Data("pg");

    private void Open(ref Html h, string href)
    {
        h.Set(Attr.Href, href); h.Set(DataPg, place.Key); h.Set(Attr.AriaHasPopup, "dialog");
    }

    private void Words(ref Html h) => h.T("list.page_of", ("page", place.Page), ("total", place.Pages));

    internal void WriteKey(ref Html h, string cls)
    {
        h.Use("c/PagerPlace.css");
        h.Open(Tag.A); h.Class("btn"u8); h.Class("ghost"u8); h.Class("pg-key"u8); h.Class(cls); Open(ref h, BottomSheet.Opener("pg-" + place.Key));
        Icon.Write(ref h, Ic.Book);
        h.Open(Tag.Span); h.Class("act-label"u8); h.Class("pg-text"u8); Words(ref h); h.Close(Tag.Span);
        h.Close(Tag.A);
    }

    internal void WriteMenu(ref Html h)
    {
        h.Use("c/PagerPlace.css");
        h.Open(Tag.A); h.Class("menu-item"u8); h.Class("pg-key"u8); Open(ref h, BottomSheet.Opener("pg-" + place.Key)); h.Set(Attr.Role, "menuitem");
        Icon.Write(ref h, Ic.Book);
        h.Open(Tag.Span); h.Class("grow"u8); h.Class("pg-text"u8); Words(ref h); h.Close(Tag.Span);
        h.Close(Tag.A);
    }

    public void Write(ref Html h) => WriteKey(ref h, "sm");
}

/// <summary>What the window and the sheet of <see cref="PageKey"/> hold: where the person is, the rows shown, one stepper with the number of the page, and the rows per page. The script fills it as the person scrolls.</summary>
internal sealed class PageCard(ListPlace place, string where) : IComponent
{
    public void Write(ref Html h)
    {
        var number = CultureInfo.InvariantCulture;
        h.Open(Tag.Div); h.Class("pg-card"u8);
        h.Open(Tag.Div); h.Class("pg-head"u8);
        h.Open(Tag.Span); h.Class("pg-now"u8); h.T("list.page_of", ("page", place.Page), ("total", place.Pages)); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("pg-range"u8); h.Set(Attr.AriaLive, "polite"); h.T("list.range", ("from", Whole(place.From)), ("to", Whole(place.To)), ("total", Whole(place.Total))); h.Close(Tag.Span);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("step"u8); h.Class("pg-step"u8);
        Step(ref h, -1, "list.prev", Ic.Left, place.Page <= 1, where == "sheet");
        h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Type, "number"); h.Set(Attr.Inputmode, "numeric"); h.Set(Attr.Min, "1"); h.Set(Attr.Max, place.Pages.ToString(number)); h.Set(Attr.Value, place.Page.ToString(number)); h.AttrT(Attr.AriaLabel, "list.goto");
        Step(ref h, 1, "list.next", Ic.Right, place.Page >= place.Pages, where == "sheet");
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("pg-size"u8);
        h.Open(Tag.Span); h.T("list.per_page"); h.Close(Tag.Span);
        h.Open(Tag.Div); h.Class("mini"u8); h.Set(Attr.Role, "radiogroup"); h.AttrT(Attr.AriaLabel, "list.per_page");
        h.Open(Tag.Span); h.Class("thumb"u8); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Span);
        foreach (var size in ListPlace.Sizes)
        {
            h.Open(Tag.Label);
            h.Open(Tag.Input); h.Set(Attr.Type, "radio"); h.Set(Attr.NameOf, "pg-size-" + place.Key + "-" + where); h.Set(Attr.Value, size.ToString(number)); if (size == place.Size) h.Flag(Attr.Checked);
            h.Open(Tag.Span); h.Text(size.ToString(number)); h.Close(Tag.Span);
            h.Close(Tag.Label);
        }
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    private static int Whole(long n) => (int)Math.Min(n, int.MaxValue);

    private static void Step(ref Html h, int by, string labelKey, string icon, bool off, bool large)
    {
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("icon-only"u8); if (large) h.Class("lg"u8); h.Set(Attr.Type, "button"); h.Set(Attr.Data("step"), by.ToString(CultureInfo.InvariantCulture)); h.AttrT(Attr.AriaLabel, labelKey); h.AttrT(Attr.Title, labelKey);
        if (off) h.Flag(Attr.Disabled);
        Icon.Write(ref h, icon);
        h.Close(Tag.Button);
    }
}
