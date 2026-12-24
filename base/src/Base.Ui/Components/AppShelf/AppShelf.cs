using Base.Service;

namespace Base.Ui;

/// <summary>
/// One app on a shelf of a store (<see cref="AppShelf"/>): its picture, the name as the link to its page, one line, its tags and ONE key (Open, Update, Install; the page gives it, with its icon). The whole plate opens the page; the key sits above that link.
/// With <see cref="Preview"/> and a shelf that is <see cref="AppShelf.Large"/> it is a card with the picture of the app at work; else a row. Name and line are the data's words (encoded).
/// </summary>
/// <param name="name">The app's name.</param>
/// <param name="href">Its page (a path of this server).</param>
public sealed class ShelfApp(string name, string href)
{
    private string? _image, _preview;

    internal string Name => name;
    internal string Href { get; } = RequestChecks.LocalOrNull(href) ?? throw new ArgumentException("An app's page is a path of this server.", nameof(href));

    /// <summary>The app's picture (a path of this server); null draws the first letter in a tile.</summary>
    public string? ImageHref { get => _image; init => _image = Own(value, nameof(ImageHref)); }

    /// <summary>What the app looks like at work, 16:10 (a path of this server): the top of a card on a large shelf; null shows the app's picture on a plain ground there.</summary>
    public string? Preview { get => _preview; init => _preview = Own(value, nameof(Preview)); }

    /// <summary>The app's picture has square corners of its own (one that is not of the family's set): they are rounded like a tile.</summary>
    public bool Rounded { get; init; }

    /// <summary>One line of what the app is for.</summary>
    public string? Line { get; init; }

    /// <summary>What is worth a mark: "New", "Update 2.3". Few; most apps have none.</summary>
    public Badge[] Tags { get; init; } = [];

    /// <summary>The one key: a link or a post button of the page.</summary>
    public IComponent? Action { get; init; }

    /// <summary>The app's "⋮", the second place of a shelf with <see cref="AppShelf.TwoPlaces"/>.</summary>
    public Menu? More { get; init; }

    private static string? Own(string? path, string what) =>
        path is null || RequestChecks.IsOwnImagePath(path) ? path : throw new ArgumentException("The picture is a path of this server (KIT-04).", what);

    internal void WritePicture(ref Html h)
    {
        h.Open(Tag.Span); h.Class("as-pic"u8); if (Rounded) h.Class("round"u8); if (_image is null) h.Class("sym"u8); h.Set(Attr.AriaHidden, "true");
        if (_image is not null) { h.Open(Tag.Img); h.Set(Attr.Src, _image); h.Set(Attr.Alt, ""); h.Set(Attr.Width, "128"); h.Set(Attr.Height, "128"); h.Close(Tag.Img); }
        else { h.Text(name.Length > 0 ? name[..1] : "?"); }
        h.Close(Tag.Span);
    }

    internal void WriteTags(ref Html h)
    {
        if (Tags.Length == 0) return;
        h.Open(Tag.Span); h.Class("as-tags"u8);
        foreach (var t in Tags) t.Write(ref h);
        h.Close(Tag.Span);
    }
}

/// <summary>
/// A shelf of a store (decision 942): a title and, under it, a set-in well with its apps as raised plates (the title stands above the well, decision 956), the material of the update list. Small (the default): rows, as many columns as fit. <see cref="Large"/>: cards with a preview picture. On a phone
/// the well is not drawn, only the plates are raised.
/// </summary>
/// <param name="title">The title, the page's words.</param>
/// <param name="apps">The apps, in the page's order.</param>
public sealed class AppShelf(string title, IReadOnlyList<ShelfApp> apps) : IComponent
{
    private static readonly Attr Loading = Attr.Of("loading");

    /// <summary>One quiet line under the title; null for none.</summary>
    public string? Note { get; init; }

    /// <summary>Cards with preview pictures instead of rows.</summary>
    public bool Large { get; init; }

    /// <summary>Every plate ends in two places of one width: the key (<see cref="ShelfApp.Action"/>; the place stays without one) and the "⋮" (<see cref="ShelfApp.More"/>). On a narrow screen both are round keys.</summary>
    public bool TwoPlaces { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/AppShelf.css"); h.Use("c/ShelfBadge.css"); if (TwoPlaces) h.Use("c/RowKeys.css");
        h.Open(Tag.Section); h.Class("as-shelf"u8); if (TwoPlaces) h.Class("as-two"u8);
        h.Open(Tag.Div); h.Class("as-head"u8);
        h.Open(Tag.Div);
        h.Open(Tag.H2); h.Class("ct"u8); h.Text(title); h.Close(Tag.H2);
        if (Note is not null) { h.Open(Tag.Div); h.Class("muted"u8); h.Text(Note); h.Close(Tag.Div); }
        h.Close(Tag.Div);
        h.Open(Tag.Span); h.Class("as-count"u8); h.Number(apps.Count); h.Close(Tag.Span);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("card"u8); h.Class("as-well"u8); if (Large) h.Class("large"u8);
        h.Open(Tag.Ul); h.Class("as-list"u8);
        foreach (var app in apps)
        {
            h.Open(Tag.Li); h.Class("as-app"u8);
            if (Large)
            {
                h.Open(Tag.Span); h.Class("as-shot"u8); if (app.Preview is null) h.Class("plain"u8); h.Set(Attr.AriaHidden, "true");
                if (app.Preview is { } shot) { h.Open(Tag.Img); h.Set(Attr.Src, shot); h.Set(Attr.Alt, ""); h.Set(Loading, "lazy"); h.Close(Tag.Img); }
                else app.WritePicture(ref h);
                h.Close(Tag.Span);
                app.WriteTags(ref h);
            }
            h.Open(Tag.Div); h.Class("as-foot"u8);
            app.WritePicture(ref h);
            h.Open(Tag.Div); h.Class("as-text"u8);
            h.Open(Tag.Span); h.Class("as-top"u8);
            h.Open(Tag.A); h.Class("as-name"u8); h.Set(Attr.Href, app.Href); h.Text(app.Name); h.Close(Tag.A);
            if (!Large) app.WriteTags(ref h);
            h.Close(Tag.Span);
            if (app.Line is not null) { h.Open(Tag.Span); h.Class("as-line"u8); h.Text(app.Line); h.Close(Tag.Span); }
            h.Close(Tag.Div);
            if (app.Action is not null || TwoPlaces) { h.Open(Tag.Div); h.Class("as-do"u8); app.Action?.Write(ref h); h.Close(Tag.Div); }
            if (TwoPlaces && app.More is { } more) { h.Open(Tag.Div); h.Class("as-more"u8); more.Write(ref h); h.Close(Tag.Div); }
            h.Close(Tag.Div);
            h.Close(Tag.Li);
        }
        h.Close(Tag.Ul);
        h.Close(Tag.Div);
        h.Close(Tag.Section);
    }
}

/// <summary>
/// The pictures of an app on its page (decision 942): large, 16:10, side by side in a well that is swiped or scrolled; each opens in full in a new tab. Decoration beside the words of the page: a picture has the caption as its name. The well takes the focus, so the arrow keys scroll it.
/// </summary>
/// <param name="pictures">Paths of this server with a caption each, at most <see cref="Max"/>.</param>
public sealed class AppGallery(IReadOnlyList<(string Src, string Caption)> pictures) : IComponent
{
    public const int Max = 12;

    public void Write(ref Html h)
    {
        if (pictures.Count > Max) throw new ArgumentException($"An app shows at most {Max} pictures.", nameof(pictures));
        h.Use("c/AppShelf.css");
        h.Open(Tag.Ul); h.Class("card"u8); h.Class("as-pictures"u8); h.Set(Attr.Tabindex, "0"); h.AttrT(Attr.AriaLabel, "appgallery.label");
        foreach (var (src, caption) in pictures)
        {
            if (!RequestChecks.IsOwnImagePath(src)) throw new ArgumentException("The picture is a path of this server (KIT-04).", nameof(pictures));
            h.Open(Tag.Li); h.Open(Tag.A); h.Set(Attr.Href, src); h.NewTab();
            h.Open(Tag.Img); h.Set(Attr.Src, src); h.Set(Attr.Alt, caption); h.Close(Tag.Img);
            h.Close(Tag.A); h.Close(Tag.Li);
        }
        h.Close(Tag.Ul);
    }
}
