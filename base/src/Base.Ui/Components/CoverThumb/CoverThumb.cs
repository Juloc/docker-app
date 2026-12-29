namespace Base.Ui;

/// <summary>
/// A small portrait picture (3:4, the spine corners of a notebook, like <see cref="MediaShape.Notebook"/>) as the lead or the end of a <see cref="ListRow"/>: a notebook's cover, a document's first page. With more pictures (at most
/// three in all) they overlap as a small stack, the last one on top. <see cref="Large"/> is the size of a tile (48x64 instead of 36x48). Every address is a path of THIS server (the check of <see cref="AppLead.Image"/>), else an
/// exception when the part is made. <see cref="Square"/> is the cover of music; with <see cref="Sign"/> the tile carries a sign that shows when there is no picture (<see cref="Without"/>) or it cannot be loaded. It is decoration (the name stands next to it) unless <see cref="Label"/> names it.
/// </summary>
public sealed class CoverThumb : IComponent
{
    private const int Most = 3;
    private static readonly Attr Loading = Attr.Of("loading"), Decoding = Attr.Of("decoding");
    private readonly string[] _pictures;

    private CoverThumb() => _pictures = [];

    /// <summary>The tile of something that has no picture: its sign alone, as large as a cover beside it.</summary>
    public static CoverThumb Without(string sign, bool square = false, bool large = false) => new() { Sign = sign, Square = square, Large = large };

    public CoverThumb(string src, params string[] more)
    {
        _pictures = [src, .. more];
        if (_pictures.Length > Most) throw new ArgumentException("A stack holds at most three pictures.", nameof(more));
        foreach (var p in _pictures)
            if (!Base.Service.RequestChecks.IsOwnImagePath(p)) throw new ArgumentException("A cover is a picture of this server (a path without \"..\").", p == src ? nameof(src) : nameof(more));
    }

    /// <summary>The size of a tile, 48x64 px; default false: 36x48 px, the size beside a row.</summary>
    public bool Large { get; init; }

    /// <summary>A square cover (an album, a playlist), 44 px (large: 56); default false: the portrait of a notebook.</summary>
    public bool Square { get; init; }

    /// <summary>The sign (an icon's name) that shows in the tile when a single picture is missing or cannot be loaded; of a stack a picture that cannot be loaded is left out.</summary>
    public string? Sign { get; init; }

    /// <summary>What the picture shows, a ready text (a name from data), for a screen reader; null (default): decoration.</summary>
    public string? Label { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/CoverThumb.css");
        var single = _pictures.Length == 1;
        var (width, height) = (Square, Large) switch { (true, true) => ("56", "56"), (true, false) => ("44", "44"), (false, true) => ("48", "64"), _ => ("36", "48") };
        h.Open(Tag.Span); h.Class("cover-thumb"u8); if (Large) h.Class("cover-lg"u8); if (Square) h.Class("cover-sq"u8);
        var signed = Sign is not null && _pictures.Length < 2;
        if (signed) h.Class("cover-sign"u8);
        if (Label is null) h.Set(Attr.AriaHidden, "true");
        else if (!single) { h.Set(Attr.Role, "img"); h.Set(Attr.AriaLabel, Label); }
        if (signed) Icon.Write(ref h, Sign!);
        if (Sign is not null && _pictures.Length > 0) { h.Use("c/MediaPicture.css"); h.Use("c/MediaPicture.js"); }
        foreach (var p in _pictures)
        {
            h.Open(Tag.Img); h.Class("cover-img"u8); h.Set(Attr.Src, p); h.Set(Attr.Alt, single ? Label ?? "" : "");
            h.Set(Attr.Width, width); h.Set(Attr.Height, height); h.Set(Loading, "lazy"); h.Set(Decoding, "async");
            h.Close(Tag.Img);
            if (Sign is not null) { h.Open(Tag.BPicture); h.Close(Tag.BPicture); }
        }
        h.Close(Tag.Span);
    }
}
