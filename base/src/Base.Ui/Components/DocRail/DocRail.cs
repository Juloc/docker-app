using HtmlTag = Base.Ui.Tag;

namespace Base.Ui;

/// <summary>
/// The list of the documents that wait, beside the one in work (<see cref="DocBeside.Rail"/>): a navigation list of the small page, the title and one line; the current one is raised and has <c>aria-current</c>. It is shown only from 1600 px of
/// window and scrolls by itself. <c>new DocRail("app.waiting", items)</c>: the text key of the list's name for a reader, then the documents. Works without script.
/// </summary>
public sealed class DocRail(string labelKey, params DocRailItem[] items) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use(DocTile.Css);
        h.Use("c/DocRail.css");
        h.Open(HtmlTag.Nav); h.Class("doc-rail"u8); h.AttrT(Attr.AriaLabel, labelKey);
        foreach (var item in items) item.Write(ref h);
        h.Close(HtmlTag.Nav);
    }
}

/// <summary>One document of a <see cref="DocRail"/>: <paramref name="href"/> a path of this server, <paramref name="title"/> and <see cref="Line"/> data and written encoded.</summary>
public sealed class DocRailItem(string href, string title) : IComponent
{
    private readonly string _href = Base.Service.RequestChecks.IsLocalPath(href) ? href : throw new ArgumentException("A line of the list leads to a path of this server.", nameof(href));
    private string? _picture;

    /// <summary>The picture of the first page (a path of this server); null: the quiet card with the file icon.</summary>
    public string? Picture { get => _picture; init => _picture = DocTile.OwnPicture(value); }

    /// <summary>One muted line under the title (the sender), cut to one line; null for none.</summary>
    public string? Line { get; init; }

    /// <summary>The document in work: raised and <c>aria-current="page"</c>.</summary>
    public bool Current { get; init; }

    public void Write(ref Html h)
    {
        h.Open(HtmlTag.A); h.Class("doc-rr"u8); h.Set(Attr.Href, _href); if (Current) h.Set(Attr.AriaCurrent, "page");
        h.Open(HtmlTag.BPage); h.Class("doc-pic"u8); DocTile.Page(ref h, _picture); h.Close(HtmlTag.BPage);
        h.Open(HtmlTag.Span); h.Class("doc-rt"u8);
        h.Open(HtmlTag.Span); h.Class("doc-t"u8); h.Text(title); h.Close(HtmlTag.Span);
        if (Line is { } line) DocTile.MutedLines(ref h, [line]);
        h.Close(HtmlTag.Span);
        h.Close(HtmlTag.A);
    }
}
