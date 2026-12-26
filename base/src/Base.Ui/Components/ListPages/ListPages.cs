using System.Globalization;

namespace Base.Ui;

/// <summary>
/// Where one is in a long list that goes on by itself (<see cref="Pager"/>), and the way to another place of it (the owner, 21 and 22 Dec): "Page 2 of 4" is an action of the page (<see cref="Action"/>, in the pill of a computer and in the "⋮" of a phone) that opens a
/// sheet with the range shown, one wide bar with the arrows and the page's number to type, and how many entries a page has. Everything is a link or a GET form, so it works without script. A list with one page of the smallest size has no such action (<see cref="IsNeeded"/>).
/// </summary>
/// <param name="page">The page shown first (from 1).</param>
/// <param name="size">How many entries a page has, one of <see cref="Sizes"/>.</param>
/// <param name="total">How many entries the list has with its filters.</param>
/// <param name="href">The page's address for a page and a size, with everything else of the address kept.</param>
public sealed class ListPages(int page, int size, int total, Func<int, int, string> href) : IComponent
{
    private const string SheetId = "list-pages";

    /// <summary>The sizes to choose from.</summary>
    public int[] Sizes { get; init; } = [25, 50, 100];

    /// <summary>The name of the page's number in the address.</summary>
    public string PageField { get; init; } = "page";

    /// <summary>Where the typed number is sent (the page's path).</summary>
    public required string Path { get; init; }

    /// <summary>The rest of the page's address, kept as hidden fields.</summary>
    public IReadOnlyList<(string Name, string Value)> Keep { get; init; } = [];

    public int Pages => Math.Max(1, (int)Math.Ceiling(total / (double)size));

    /// <summary>Whether there is anything to choose: more entries than the smallest page holds.</summary>
    public bool IsNeeded => total > Sizes[0];

    /// <summary>"Page 2 of 4", for the page's <see cref="ActionBar"/>.</summary>
    public LinkButton Action => new(BottomSheet.Opener(SheetId), "pages.at", ButtonKind.Quiet) { IconName = Ic.Book, InMenu = false, Words = [("page", Text(page)), ("pages", Text(Pages))] };

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);

    public void Write(ref Html h)
    {
        if (!IsNeeded) return;
        h.Use("c/ListPages.css");
        new BottomSheet(SheetId, "pages.title", new Written(WriteBody)).Write(ref h);
    }

    private void WriteBody(ref Html h)
    {
        h.Open(Tag.Div); h.Class("list-pages"u8);
        h.Open(Tag.P); h.Class("list-pages-range"u8); h.T("pages.range", ("from", Math.Min(total, (page - 1) * size + 1)), ("to", Math.Min(total, page * size)), ("total", total)); h.Close(Tag.P);
        Form.Begin(ref h, Path, "list-pages-bar", get: true);
        foreach (var (name, value) in Keep) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value); }
        Arrow(ref h, page - 1, "pages.before", Ic.Left);
        h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Type, "number"); h.Set(Attr.NameOf, PageField); h.Set(Attr.Min, "1"); h.Set(Attr.Max, Text(Pages)); h.Set(Attr.Value, Text(page)); h.AttrT(Attr.AriaLabel, "pages.number"); h.Set(PartWords.EnterKeyHint, "go"); h.Close(Tag.Input);
        h.Open(Tag.Span); h.Class("list-pages-of"u8); h.T("pages.of", ("pages", Pages)); h.Close(Tag.Span);
        new Button("pages.go", ButtonKind.Tonal).Write(ref h);
        Arrow(ref h, page + 1, "pages.after", Ic.Right);
        h.Close(Tag.Form);
        h.Open(Tag.Div); h.Class("list-pages-sizes"u8);
        h.Open(Tag.Span); h.T("pages.per"); h.Close(Tag.Span);
        new Capsule("pages.per", [.. Sizes.Select(n => new NavLink(href(1, n), "pages.per", n == size) { Text = Text(n) })]).Write(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    // an arrow at an end stands there without an address, so the bar keeps its form
    private void Arrow(ref Html h, int to, string key, string icon)
    {
        var there = to >= 1 && to <= Pages;
        h.Open(Tag.A); ButtonLook.Classes(ref h, ButtonKind.Neutral, iconOnly: true, wide: false); if (there) h.Set(Attr.Href, href(to, size)); else h.Set(Attr.AriaDisabled, "true"); h.AttrT(Attr.AriaLabel, key); h.AttrT(Attr.Title, key);
        Icon.Write(ref h, icon);
        h.Close(Tag.A);
    }
}
