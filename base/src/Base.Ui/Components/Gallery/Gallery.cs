namespace Base.Ui;

/// <summary>One picture of a <see cref="Gallery"/>: <paramref name="Src"/> its thumbnail, <paramref name="Caption"/> plain text under it, <paramref name="Href"/> the full picture (optional). Both addresses are paths of THIS server.</summary>
public readonly record struct GalleryItem(string Src, string Caption, string? Href = null)
{
    /// <summary>A symbol before the caption (form A).</summary>
    public string? IconName { get; init; }
}

/// <summary>
/// Pictures with their captions as plain text (KIT-04, decision 824), for the screenshots of an app or the pictures of a record. A picture is shown ONLY from THIS server's own origin:
/// <c>Src</c> and <c>Href</c> must be local paths (one slash, no "//", no scheme, no backslash, no ".."), else <see cref="ArgumentException"/> when the part is made; a host stores such a picture re-encoded (<c>IconImage</c> or the
/// file derivatives) and serves it from its own origin with <c>nosniff</c>. Two forms (decision 984, <see cref="PartForms.Gallery"/>): A (the default) cards in a grid, a tap shows the picture large (arrows, Escape closes);
/// B one large picture with arrows, its caption and a strip of previews, and a swipe on a phone. Without script every card and preview is a link to the full picture (<c>Href</c>, else <c>Src</c>). At most <see cref="MaxItems"/> items.
/// </summary>
public sealed class Gallery : IComponent
{
    /// <summary>The most pictures one gallery shows; more is an <see cref="ArgumentException"/> (a longer list is a page of its own).</summary>
    public const int MaxItems = 24;

    private static readonly Attr Loading = Attr.Of("loading"), Decoding = Attr.Of("decoding"), DataStep = Attr.Data("step"), DataClose = Attr.Data("close"), DataSwipes = Attr.Data("swipes"), Popover = Attr.Of("popover");
    private readonly GalleryItem[] _items;

    public Gallery(params GalleryItem[] items)
    {
        if (items.Length > MaxItems) throw new ArgumentException($"A gallery shows at most {MaxItems} pictures.", nameof(items));
        foreach (var item in items)
        {
            if (!Base.Service.RequestChecks.IsOwnImagePath(item.Src)) throw new ArgumentException("A gallery picture is a path of this server (KIT-04).", nameof(items));
            if (item.Href is not null && !Base.Service.RequestChecks.IsOwnImagePath(item.Href)) throw new ArgumentException("The full picture of a gallery item is a path of this server (KIT-04).", nameof(items));
            if (string.IsNullOrWhiteSpace(item.Caption)) throw new ArgumentException("Every gallery picture has a caption.", nameof(items));
        }
        _items = items;
    }

    /// <summary>The form of this gallery: <see cref="PartForm.App"/> (the default) is what <see cref="Look.Forms"/> says.</summary>
    public PartForm Form { get; init; }

    public void Write(ref Html h)
    {
        if (_items.Length == 0) return;
        h.Use("c/Gallery.js");
        var one = PartForms.Of(Form, h.Forms.Gallery) == PartForm.B;
        h.Open(Tag.BGallery); if (one) h.Class("f-b"u8);
        if (one) WriteOne(ref h); else WriteCards(ref h);
        h.Close(Tag.BGallery);
    }

    private void WriteCards(ref Html h)
    {
        h.Open(Tag.Ul); h.Class("gallery"u8);
        foreach (var item in _items)
        {
            h.Open(Tag.Li);
            h.Open(Tag.A); h.Class("gal-item"u8); h.Set(Attr.Href, item.Href ?? item.Src);
            Picture(ref h, item.Src, "", lazy: true);
            h.Open(Tag.Span); h.Class("gal-cap"u8);
            if (item.IconName is { } icon) Icon.Write(ref h, icon);
            h.Open(Tag.Span); h.Text(item.Caption); h.Close(Tag.Span);
            h.Close(Tag.Span);
            h.Close(Tag.A);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ul);
        LargeWindow(ref h, _items.Length);
    }

    /// <summary>The large picture over the page (also <see cref="AppGallery"/>): a popover (no script, not shown) that the script fills and opens; Escape, Back and a press beside it close it.</summary>
    internal static void LargeWindow(ref Html h, int count)
    {
        h.Open(Tag.Div); h.Class("gal-lb"u8); h.Set(Popover, "auto"); h.Set(Attr.Role, "dialog"); h.AttrT(Attr.AriaLabel, "gallery.big");
        h.Open(Tag.Img); h.Set(Attr.Alt, ""); h.Close(Tag.Img);
        h.Open(Tag.Div); h.Class("gal-nav"u8);
        if (count > 1) Key(ref h, Ic.Left, "gallery.prev", DataStep, "-1");
        h.Open(Tag.B); h.Set(Attr.AriaLive, "polite"); h.Close(Tag.B);
        if (count > 1) Key(ref h, Ic.Right, "gallery.next", DataStep, "1");
        Key(ref h, Ic.X, "common.close", DataClose, "1");
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    private void WriteOne(ref Html h)
    {
        var first = _items[0];
        h.Open(Tag.Figure); h.Class("gal-stage"u8); h.Flag(DataSwipes);
        Picture(ref h, first.Href ?? first.Src, first.Caption, lazy: false);
        h.Close(Tag.Figure);
        h.Open(Tag.Div); h.Class("gal-nav"u8);
        if (_items.Length > 1) Key(ref h, Ic.Left, "gallery.prev", DataStep, "-1");
        h.Open(Tag.B); h.Set(Attr.AriaLive, "polite"); h.Text(first.Caption); h.Close(Tag.B);
        if (_items.Length > 1) Key(ref h, Ic.Right, "gallery.next", DataStep, "1");
        h.Close(Tag.Div);
        if (_items.Length < 2) return;
        h.Open(Tag.Ul); h.Class("gal-strip"u8);
        var at = 0;
        foreach (var item in _items)
        {
            h.Open(Tag.Li);
            h.Open(Tag.A); h.Set(Attr.Href, item.Href ?? item.Src);
            if (at++ == 0) { h.Class("on"u8); h.Set(Attr.AriaCurrent, "true"); }
            Picture(ref h, item.Src, item.Caption, lazy: true);
            h.Close(Tag.A);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ul);
    }

    private static void Picture(ref Html h, string src, string alt, bool lazy)
    {
        h.Open(Tag.Img); h.Class("gal-img"u8); h.Set(Attr.Src, src); h.Set(Attr.Alt, alt); h.Set(Attr.Width, "320"); h.Set(Attr.Height, "200");
        if (lazy) h.Set(Loading, "lazy");
        h.Set(Decoding, "async");
        h.Close(Tag.Img);
    }

    private static void Key(ref Html h, string icon, string labelKey, Attr data, string value)
    {
        h.Open(Tag.Button); ButtonLook.Classes(ref h, ButtonKind.Tonal, true, false); h.Class("gal-key"u8); h.Set(Attr.Type, "button"); h.Set(data, value);
        h.AttrT(Attr.AriaLabel, labelKey); h.AttrT(Attr.Title, labelKey);
        Icon.Write(ref h, icon);
        h.Close(Tag.Button);
    }
}
