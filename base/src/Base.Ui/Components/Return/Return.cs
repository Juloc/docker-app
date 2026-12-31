namespace Base.Ui;

/// <summary>
/// The round arrow before the heading on a computer (decision 1061): one place on every page with the side menu, so the heading never moves. The server writes it with the page's own way back, else grey
/// (<c>aria-disabled</c>, no address); Return.js lets it lead to the place the person came from, and Arrow.first.js shows it as usable before the first paint when the history has one. A phone, a narrow window and paper do not show it,
/// a page that is itself an entry of the side menu neither (<c>.menu-page</c>, decision 1172),
/// and a desk that draws the arrow in its title bar (<c>base.desk.backbar</c>, a desk before decision 1074) has it taken out.
/// </summary>
internal sealed class BackArrow(string? href) : IComponent
{
    private static readonly Attr Mark = Attr.Data("back"), Off = Attr.Of("aria-disabled");

    public void Write(ref Html h)
    {
        h.Use("c/Return.css"); h.Use("c/Arrow.first.js");
        h.Open(Tag.A); h.Class("head-arrow"u8); if (href is not null) h.Set(Attr.Href, href); h.Flag(Mark); if (href is null) h.Set(Off, "true");
        h.AttrT(Attr.AriaLabel, "common.back"); h.AttrT(Attr.Title, "common.back");
        Icon.Write(ref h, Ic.ArrowLeft);
        h.Close(Tag.A);
    }
}
