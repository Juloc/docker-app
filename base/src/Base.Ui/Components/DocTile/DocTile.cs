using Base.Service;
using HtmlTag = Base.Ui.Tag;

namespace Base.Ui;

/// <summary>The snippet of a search hit of a <see cref="DocTile"/>: <paramref name="Text"/> the words around the place in the document and <paramref name="Words"/> the words that were searched, both plain text (encoded when written). Every place a word stands (upper and lower case alike) is marked.</summary>
public sealed record DocHit(string Text, params string[] Words);

/// <summary>The tiles of a list of documents in columns: two on a phone, about 188 px wide on a laptop, about 236 px from 1600 px of window. <c>new DocGrid(tiles)</c>. Works without script.</summary>
public sealed class DocGrid(params DocTile[] tiles) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use(DocTile.Css);
        h.Open(HtmlTag.Div); h.Class("doc-grid"u8);
        foreach (var tile in tiles) tile.Write(ref h);
        h.Close(HtmlTag.Div);
    }
}

/// <summary>
/// One document in a <see cref="DocGrid"/>: its first page whole on an A4 box (210:297, so nothing jumps), the title under it, at most two muted lines, a <see cref="Badge"/> and, after a search, a quoted snippet with the words marked.
/// The whole tile is one link. A picture of another proportion (a long receipt) is shown whole on a quiet ground; without one the box is a quiet card with the file icon, and so it is when the picture cannot be loaded (a small script takes it away; without script the browser draws its own mark there).
/// The title, the lines and the hit are data and written encoded. <paramref name="href"/> and <see cref="Picture"/> are paths of THIS server (KIT-04).
/// </summary>
public sealed class DocTile(string href, string title) : IComponent
{
    internal const string Css = "c/DocTile.css";
    private readonly string _href = Base.Service.RequestChecks.IsLocalPath(href) ? href : throw new ArgumentException("A tile leads to a path of this server.", nameof(href));
    private string? _picture;
    private string[] _lines = [];
    private int _pages = 1;

    /// <summary>The picture of the first page (a path of this server); null: the quiet card with the file icon.</summary>
    public string? Picture { get => _picture; init => _picture = OwnPicture(value); }

    /// <summary>At most two short muted lines under the title (the sender, the date), each cut to one line.</summary>
    public string[] Lines { get => _lines; init => _lines = CheckLines(value); }

    /// <summary>The number of pages; from 2 a small label "3 pages" stands on the picture.</summary>
    public int Pages { get => _pages; init => _pages = value >= 1 ? value : throw new ArgumentOutOfRangeException(nameof(Pages), "A document has at least one page."); }

    /// <summary>One badge under the lines; null for none.</summary>
    public Badge? Tag { get; init; }

    /// <summary>The snippet of a search hit; null for none.</summary>
    public DocHit? Hit { get; init; }

    internal static string? OwnPicture(string? path) => path is null || RequestChecks.IsOwnImagePath(path) ? path : throw new ArgumentException("A picture is a path of this server (KIT-04).", nameof(path));

    internal static string[] CheckLines(string[] lines) => lines.Length <= 2 ? lines : throw new ArgumentException("A document has at most two lines under its title.", nameof(lines));

    public void Write(ref Html h)
    {
        h.Use(Css);
        h.Open(HtmlTag.A); h.Class("doc-tile"u8); h.Set(Attr.Href, _href);
        h.Open(HtmlTag.BPage); h.Class("doc-pic"u8);
        Page(ref h, _picture);
        if (_pages > 1) { h.Open(HtmlTag.Span); h.Class("doc-n"u8); h.T("doctile.pages", ("n", _pages)); h.Close(HtmlTag.Span); }
        h.Close(HtmlTag.BPage);
        h.Open(HtmlTag.Span); h.Class("doc-t"u8); h.Text(title); h.Close(HtmlTag.Span);
        MutedLines(ref h, _lines);
        if (Hit is { } hit) { h.Open(HtmlTag.Q); h.Class("doc-hit"u8); Marked(ref h, hit.Text, hit.Words); h.Close(HtmlTag.Q); }
        Tag?.Write(ref h);
        h.Close(HtmlTag.A);
    }

    // inside a <b-page>: the file icon under the picture, and DocPicture.js takes a picture that fails to load away, so the icon shows
    internal static void Page(ref Html h, string? picture)
    {
        Icon.Write(ref h, "file", "l");
        if (picture is null) return;
        h.Use("c/DocPicture.js");
        h.Open(HtmlTag.Img); h.Set(Attr.Src, picture); h.Set(Attr.Alt, ""); h.Set(Attr.Width, "210"); h.Set(Attr.Height, "297"); h.Set(Attr.Of("loading"), "lazy"); h.Set(Attr.Of("decoding"), "async"); h.Close(HtmlTag.Img);
    }

    internal static void MutedLines(ref Html h, string[] lines)
    {
        foreach (var line in lines) { h.Open(HtmlTag.Span); h.Class("doc-m"u8); h.Text(line); h.Close(HtmlTag.Span); }
    }

    // the text in pieces, each encoded, with a <mark> round every place one of the words stands; places that touch or overlap are one mark
    private static void Marked(ref Html h, string text, string[] words)
    {
        var marked = new bool[text.Length];
        foreach (var word in words)
        {
            if (string.IsNullOrWhiteSpace(word)) continue;
            for (var i = text.IndexOf(word, StringComparison.OrdinalIgnoreCase); i >= 0; i = text.IndexOf(word, i + 1, StringComparison.OrdinalIgnoreCase))
                marked.AsSpan(i, word.Length).Fill(true);
        }
        for (var from = 0; from < text.Length;)
        {
            var to = from + 1;
            while (to < text.Length && marked[to] == marked[from]) to++;
            if (marked[from]) h.Open(HtmlTag.Mark);
            h.Text(text.AsSpan(from, to - from));
            if (marked[from]) h.Close(HtmlTag.Mark);
            from = to;
        }
    }
}
