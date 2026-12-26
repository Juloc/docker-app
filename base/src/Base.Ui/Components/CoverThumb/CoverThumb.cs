namespace Base.Ui;

/// <summary>
/// A small portrait picture (3:4, the spine corners of a notebook, like <see cref="MediaShape.Notebook"/>) as the lead or the end of a <see cref="ListRow"/>: a notebook's cover, a document's first page. With more pictures (at most
/// three in all) they overlap as a small stack, the last one on top. <see cref="Large"/> is the size of a tile (48x64 instead of 36x48). Every address is a path of THIS server (the check of <see cref="AppLead.Image"/>), else an
/// exception when the part is made. It is decoration (the name stands next to it) unless <see cref="Label"/> names it.
/// </summary>
public sealed class CoverThumb : IComponent
{
    private const int Most = 3;
    private static readonly Attr Loading = Attr.Of("loading"), Decoding = Attr.Of("decoding");
    private readonly string[] _pictures;

    public CoverThumb(string src, params string[] more)
    {
        _pictures = [src, .. more];
        if (_pictures.Length > Most) throw new ArgumentException("A stack holds at most three pictures.", nameof(more));
        foreach (var p in _pictures)
            if (!Base.Service.RequestChecks.IsOwnImagePath(p)) throw new ArgumentException("A cover is a picture of this server (a path without \"..\").", p == src ? nameof(src) : nameof(more));
    }

    /// <summary>The size of a tile, 48x64 px; default false: 36x48 px, the size beside a row.</summary>
    public bool Large { get; init; }

    /// <summary>What the picture shows, a ready text (a name from data), for a screen reader; null (default): decoration.</summary>
    public string? Label { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/CoverThumb.css");
        var single = _pictures.Length == 1;
        h.Open(Tag.Span); h.Class("cover-thumb"u8); if (Large) h.Class("cover-lg"u8);
        if (Label is null) h.Set(Attr.AriaHidden, "true");
        else if (!single) { h.Set(Attr.Role, "img"); h.Set(Attr.AriaLabel, Label); }
        foreach (var p in _pictures)
        {
            h.Open(Tag.Img); h.Class("cover-img"u8); h.Set(Attr.Src, p); h.Set(Attr.Alt, single ? Label ?? "" : "");
            h.Set(Attr.Width, Large ? "48" : "36"); h.Set(Attr.Height, Large ? "64" : "48"); h.Set(Loading, "lazy"); h.Set(Decoding, "async");
            h.Close(Tag.Img);
        }
        h.Close(Tag.Span);
    }
}
