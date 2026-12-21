namespace Base.Ui;

/// <summary>One picture of a <see cref="Gallery"/>: <paramref name="Src"/> its thumbnail, <paramref name="Caption"/> plain text under it, <paramref name="Href"/> the full picture (optional). Both addresses are paths of THIS server.</summary>
public readonly record struct GalleryItem(string Src, string Caption, string? Href = null);

/// <summary>
/// Pictures in a row of fixed-size thumbnails (KIT-04, decision 824), each with its caption as plain text under it, for the screenshots of an app or the pictures of a record. A picture is shown ONLY from THIS server's own origin:
/// <c>Src</c> and <c>Href</c> must be local paths (one slash, no "//", no scheme, no backslash, no ".."), else <see cref="ArgumentException"/> when the part is made; a host stores such a picture re-encoded (<c>IconImage</c> or the
/// file derivatives) and serves it from its own origin with <c>nosniff</c>. A thumbnail is <c>object-fit: cover</c> in the size of the part's own stylesheet (the <c>img</c> carries the same width and height), lazy and async. With an
/// <c>Href</c> the thumbnail and its caption are one link (reachable by keyboard, named by the caption); without it a thumbnail is a picture only. At most <see cref="MaxItems"/> items.
/// </summary>
public sealed class Gallery : IComponent
{
    /// <summary>The most pictures one gallery shows; more is an <see cref="ArgumentException"/> (a longer list is a page of its own).</summary>
    public const int MaxItems = 24;

    private static readonly Attr Loading = Attr.Of("loading"), Decoding = Attr.Of("decoding");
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

    public void Write(ref Html h)
    {
        if (_items.Length == 0) return;
        h.Open(Tag.Ul); h.Class("gallery"u8);
        foreach (var item in _items)
        {
            h.Open(Tag.Li);
            h.Open(item.Href is null ? Tag.Div : Tag.A); h.Class("gal-item"u8);
            if (item.Href is not null) h.Set(Attr.Href, item.Href);
            h.Open(Tag.Img); h.Class("gal-img"u8); h.Set(Attr.Src, item.Src); h.Set(Attr.Alt, ""); h.Set(Attr.Width, "144"); h.Set(Attr.Height, "108"); h.Set(Loading, "lazy"); h.Set(Decoding, "async");
            h.Close(Tag.Img);
            h.Open(Tag.Span); h.Class("gal-cap"u8); h.Text(item.Caption); h.Close(Tag.Span);
            h.Close(item.Href is null ? Tag.Div : Tag.A);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ul);
    }
}
