namespace Base.Ui;

/// <summary>One page of a <see cref="DocView"/>: <paramref name="Src"/> its picture (a path of THIS server), <paramref name="Width"/> and <paramref name="Height"/> its size in pixels (the picture keeps its proportions; a long narrow receipt stays long).</summary>
public readonly record struct DocPage(string Src, int Width, int Height);

/// <summary>One line of the outline of a <see cref="DocView"/>: <paramref name="Title"/> plain text, <paramref name="Page"/> the page it stands on (1 to the number of pages), <paramref name="Level"/> 1 or 2 (2 is indented).</summary>
public readonly record struct DocOutline(string Title, int Page, int Level = 1);

/// <summary>
/// A document of pages (a long receipt photo, a PDF drawn as page pictures, scanned notes) in two forms that belong together. The part draws nothing itself: the app gives it the page pictures (a PDF becomes pictures with
/// <c>Base.Ocr</c>'s <c>PdfRender.RenderPageAsync</c>, stored and served by the app like any picture). Every picture is a path of THIS server (the check of <see cref="Gallery"/>, KIT-04): a URL, "//host" or ".." is an
/// <see cref="ArgumentException"/> when the part is made, as are an outline page out of range, a level other than 1 or 2 and a blank title.
/// <list type="bullet">
/// <item><b>Inline</b> (the default): a card with a bar (zoom out, the zoom in %, zoom in; "Page n of m" with previous and next; a link to full screen) over the pages stacked in a scroll box on the quiet field colour.</item>
/// <item><b>Full</b> (<see cref="Full"/>): the whole window. A head with a close link (<see cref="CloseHref"/>), the title, the zoom and the download link; wide, a side column with the outline and the page thumbnails; on a phone no column,
/// a foot bar with an "Outline" button that opens the outline as a <see cref="BottomSheet"/> (by its address), "Page n of m", previous and next.</item>
/// </list>
/// Without script (PAGE-01) the pages are stacked pictures with ids (<c>&lt;id&gt;-p&lt;n&gt;</c>), the outline and the thumbnails are anchors to them, the full-screen link is a link to the app's full page; the zoom and
/// the previous/next keys are not shown. With script (<c>DocView.js</c>): zoom in steps (fit width, 50 to 400 %), ctrl+wheel, pinch, the keys + - 0 and PageUp/PageDown, the current page follows the scroll. Nothing moves on load.
/// </summary>
public sealed class DocView : IComponent
{
    /// <summary>The most pages one document shows; more is an <see cref="ArgumentException"/> (a longer one is a page of its own).</summary>
    public const int MaxPages = 60;

    private static readonly Attr Loading = Attr.Of("loading"), Decoding = Attr.Of("decoding"), DataOf = Attr.Data("of"), DataFit = Attr.Data("fit"), DataPercent = Attr.Data("percent"), DataPage = Attr.Data("page"), DataAct = Attr.Data("act");
    private readonly string _id, _title;
    private readonly DocPage[] _pages;
    private readonly DocOutline[] _outline;
    private string? _download, _fullHref, _closeHref;

    /// <param name="id">The id of the part and the start of its anchors: 1 to 40 characters of a-z, 0-9, dash, underscore (like a sheet's), so two documents on a page never share an anchor.</param>
    /// <param name="title">The title, plain text (the name of the document for a screen reader, in the head of the full form).</param>
    /// <param name="pages">The pages in order, 1 to <see cref="MaxPages"/>.</param>
    /// <param name="outline">Optional outline lines in reading order.</param>
    public DocView(string id, string title, DocPage[] pages, params DocOutline[] outline)
    {
        if (!BottomSheet.IsId(id)) throw new ArgumentException("A document id is 1 to 40 characters of a-z, 0-9, dash, underscore.", nameof(id));
        if (string.IsNullOrWhiteSpace(title) || title.Length > 200) throw new ArgumentException("A document has a title of 1 to 200 characters.", nameof(title));
        if (pages.Length is 0 or > MaxPages) throw new ArgumentException($"A document has 1 to {MaxPages} pages.", nameof(pages));
        foreach (var p in pages)
        {
            if (!Base.Service.RequestChecks.IsOwnImagePath(p.Src)) throw new ArgumentException("A page picture is a path of this server (KIT-04).", nameof(pages));
            if (p.Width is < 1 or > 20000 || p.Height is < 1 or > 40000) throw new ArgumentException("A page has a size in pixels.", nameof(pages));
        }
        foreach (var o in outline)
        {
            if (string.IsNullOrWhiteSpace(o.Title) || o.Title.Length > 120) throw new ArgumentException("An outline line has a title of 1 to 120 characters.", nameof(outline));
            if (o.Page < 1 || o.Page > pages.Length) throw new ArgumentException("An outline page is one of the pages of the document.", nameof(outline));
            if (o.Level is not (1 or 2)) throw new ArgumentException("An outline level is 1 or 2.", nameof(outline));
        }
        (_id, _title, _pages, _outline) = (id, title, pages, outline);
    }

    /// <summary>The whole window form instead of the card. It needs <see cref="CloseHref"/>.</summary>
    public bool Full { get; init; }

    /// <summary>The page shown as the current one when it is written (1 to the number of pages); the script follows the scroll from there.</summary>
    public int Current { get; init; } = 1;

    /// <summary>The address of the download (a path of this server); null: no download link.</summary>
    public string? DownloadHref { get => _download; init => _download = Own(value); }

    /// <summary>Inline form: the address of the app's full page of this document (a path of this server); null: no full-screen link.</summary>
    public string? FullHref { get => _fullHref; init => _fullHref = Own(value); }

    /// <summary>Full form: where the close link goes (the page the person came from; a path of this server). Required.</summary>
    public string? CloseHref { get => _closeHref; init => _closeHref = Own(value); }

    /// <summary>Holds the full form in its box instead of fixing it to the window (for the catalogue, which shows it among other things). A page never sets it.</summary>
    public bool Held { get; init; }

    private static string? Own(string? href) => href is null || Base.Service.RequestChecks.IsOwnImagePath(href) ? href : throw new ArgumentException("An address of a document is a path of this server.", nameof(href));

    public void Write(ref Html h)
    {
        if (Full && _closeHref is null) throw new InvalidOperationException("The full form of a document needs the address its close link goes to.");
        if (Current < 1 || Current > _pages.Length) throw new ArgumentException("The current page is one of the pages of the document.", nameof(Current));
        h.Use("c/DocView.js");
        h.Open(Tag.BDoc); h.AttrT(DataOf, "docview.of"); h.AttrT(DataFit, "docview.fit"); h.AttrT(DataPercent, "docview.percent");
        if (Full) WriteFull(ref h); else WriteInline(ref h);
        h.Close(Tag.BDoc);
    }

    private void WriteInline(ref Html h)
    {
        h.Open(Tag.Section); h.Class("card"u8); h.Class("dv"u8); h.Class("dv-inline"u8); h.Set(Attr.Id, _id);
        h.Open(Tag.Div); h.Class("dv-bar"u8);
        ZoomControls(ref h, small: true);
        h.Open(Tag.Span); h.Class("grow"u8); h.Close(Tag.Span);
        PageControls(ref h);
        if (_fullHref is not null) LinkIcon(ref h, _fullHref, "docview.full", Ic.External, small: true);
        h.Close(Tag.Div);
        Pages(ref h, false);
        h.Close(Tag.Section);
    }

    private void WriteFull(ref Html h)
    {
        h.Open(Tag.Div); h.Class("dv"u8); h.Class("dv-full"u8); if (Held) h.Class("held"u8); h.Set(Attr.Id, _id); h.Set(Attr.Role, "region"); h.Set(Attr.AriaLabel, _title);
        h.Open(Tag.Div); h.Class("dv-fhead"u8);
        LinkIcon(ref h, _closeHref!, "common.close", Ic.X, small: false);
        h.Open(Tag.B); h.Class("dv-ftitle"u8); h.Text(_title); h.Close(Tag.B);
        h.Open(Tag.Span); h.Class("grow"u8); h.Close(Tag.Span);
        ZoomControls(ref h, small: false);
        if (_download is not null) { LinkIcon(ref h, _download, "docview.download", Ic.Download, small: false); }
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("dv-fbody"u8);
        h.Open(Tag.Nav); h.Class("dv-side"u8); h.AttrT(Attr.AriaLabel, "docview.outline");
        if (_outline.Length > 0)
        {
            h.Open(Tag.P); h.Class("dv-side-t"u8); h.T("docview.outline"); h.Close(Tag.P);
            OutlineLinks(ref h);
        }
        h.Open(Tag.P); h.Class("dv-side-t"u8); h.T("docview.pages"); h.Close(Tag.P);
        h.Open(Tag.Div); h.Class("dv-thumbs"u8);
        for (var i = 0; i < _pages.Length; i++)
        {
            h.Open(Tag.A); h.Set(Attr.Href, "#" + _id + "-p" + (i + 1)); h.Set(DataPage, (i + 1).ToString()); if (i + 1 == Current) { h.Class("on"u8); h.Set(Attr.AriaCurrent, "page"); }
            h.AttrT(Attr.AriaLabel, "docview.of", [("n", i + 1), ("m", _pages.Length)]);
            h.Open(Tag.Img); h.Class("dv-thumb"u8); h.Set(Attr.Src, _pages[i].Src); h.Set(Attr.Alt, ""); h.Set(Attr.Width, _pages[i].Width.ToString()); h.Set(Attr.Height, _pages[i].Height.ToString()); h.Set(Loading, "lazy"); h.Set(Decoding, "async"); h.Close(Tag.Img);
            h.Number(i + 1);
            h.Close(Tag.A);
        }
        h.Close(Tag.Div);
        h.Close(Tag.Nav);
        Pages(ref h, true);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("dv-ffoot"u8);
        if (_outline.Length > 0)
        {
            h.Open(Tag.A); h.Class("btn"u8); h.Class("sm"u8); h.Set(Attr.Href, BottomSheet.Opener(_id + "-outline")); Icon.Write(ref h, Ic.List); h.T("docview.outline"); h.Close(Tag.A);
        }
        PageControls(ref h);
        h.Close(Tag.Div);
        if (_outline.Length > 0) new BottomSheet(_id + "-outline", "docview.outline", new OutlineSheet(this)).Write(ref h);
        h.Close(Tag.Div);
    }

    private sealed class OutlineSheet(DocView owner) : IComponent
    {
        public void Write(ref Html h) { h.Open(Tag.Nav); h.Class("dv-sheet-outline"u8); h.AttrT(Attr.AriaLabel, "docview.outline"); owner.OutlineLinks(ref h); h.Close(Tag.Nav); }
    }

    private void OutlineLinks(ref Html h)
    {
        var current = CurrentOutline(Current);
        for (var i = 0; i < _outline.Length; i++)
        {
            var o = _outline[i];
            h.Open(Tag.A); h.Class("dv-o"u8); if (o.Level == 2) h.Class("sub"u8); if (i == current) { h.Class("on"u8); h.Set(Attr.AriaCurrent, "location"); }
            h.Set(Attr.Href, "#" + _id + "-p" + o.Page); h.Set(DataPage, o.Page.ToString());
            h.Text(o.Title); h.Close(Tag.A);
        }
    }

    /// <summary>The outline line that holds a page: the last one that starts on it or before it; -1 when none does.</summary>
    internal int CurrentOutline(int page)
    {
        var at = -1;
        for (var i = 0; i < _outline.Length; i++) if (_outline[i].Page <= page) at = i;
        return at;
    }

    private void Pages(ref Html h, bool full)
    {
        h.Open(Tag.Div); h.Class("dv-pages"u8); if (full) h.Class("dv-fpages"u8); h.Set(Attr.Tabindex, "0"); h.Set(Attr.Role, "region"); h.Set(Attr.AriaLabel, _title);
        for (var i = 0; i < _pages.Length; i++)
        {
            h.Open(Tag.Img); h.Class("dv-img"u8); h.Set(Attr.Id, _id + "-p" + (i + 1)); h.Set(Attr.Src, _pages[i].Src);
            h.AttrT(Attr.Alt, "docview.of", [("n", i + 1), ("m", _pages.Length)]);
            h.Set(Attr.Width, _pages[i].Width.ToString()); h.Set(Attr.Height, _pages[i].Height.ToString());
            h.Set(Loading, i == 0 ? "eager" : "lazy"); h.Set(Decoding, "async");
            h.Close(Tag.Img);
        }
        h.Close(Tag.Div);
    }

    private void ZoomControls(ref Html h, bool small)
    {
        h.Open(Tag.Span); h.Class("dv-js"u8); h.Class("dv-zoomctl"u8);
        ActButton(ref h, "out", "docview.zoomout", Ic.ZoomOut, small);
        h.Open(Tag.Span); h.Class("dv-zoom"u8); h.Set(Attr.AriaLive, "polite"); if (Full) h.T("docview.fit"); else h.T("docview.percent", ("n", 100)); h.Close(Tag.Span);
        ActButton(ref h, "in", "docview.zoomin", Ic.ZoomIn, small);
        h.Close(Tag.Span);
    }

    private void PageControls(ref Html h)
    {
        if (!Full)
        {
            ActButton(ref h, "prev", "docview.prev", Ic.Up, small: true); PageLabel(ref h); ActButton(ref h, "next", "docview.next", Ic.Down, small: true);
            return;
        }
        PageLabel(ref h);
        h.Open(Tag.Span); h.Class("dv-nav"u8);
        ActButton(ref h, "prev", "docview.prev", Ic.Left, small: true); ActButton(ref h, "next", "docview.next", Ic.Right, small: true);
        h.Close(Tag.Span);
    }

    private void PageLabel(ref Html h) { h.Open(Tag.Span); h.Class("dv-page"u8); h.T("docview.of", ("n", Current), ("m", _pages.Length)); h.Close(Tag.Span); }

    // a button only the script can use: written hidden by the stylesheet until the element says it is ready
    private static void ActButton(ref Html h, string act, string labelKey, string icon, bool small)
    {
        h.Open(Tag.Button); ButtonLook.Classes(ref h, ButtonKind.Quiet, true, false); if (small) h.Class("sm"u8); h.Class("dv-js"u8);
        h.Set(Attr.Type, "button"); h.Set(DataAct, act); h.AttrT(Attr.AriaLabel, labelKey); h.AttrT(Attr.Title, labelKey);
        Icon.Write(ref h, icon);
        h.Close(Tag.Button);
    }

    private static void LinkIcon(ref Html h, string href, string labelKey, string icon, bool small)
    {
        h.Open(Tag.A); ButtonLook.Classes(ref h, ButtonKind.Quiet, true, false); if (small) h.Class("sm"u8);
        h.Set(Attr.Href, href); h.AttrT(Attr.AriaLabel, labelKey); h.AttrT(Attr.Title, labelKey);
        Icon.Write(ref h, icon);
        h.Close(Tag.A);
    }
}
