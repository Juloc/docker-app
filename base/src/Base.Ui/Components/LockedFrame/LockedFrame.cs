using System.Text.RegularExpressions;

namespace Base.Ui;

/// <summary>The height of a <see cref="LockedFrame"/>: a few lines, about a screen of a phone, or the comfortable height for a long mail.</summary>
public enum LockedSize { Long, Medium, Short }

/// <summary>
/// Shows HTML that is not ours (an HTML mail) inside a page, locked (decision 869, SEC-02): an <c>iframe</c> whose <c>sandbox</c> lets only popups out (<see cref="Sandbox"/>): no script, no form, no own origin
/// (never <c>allow-scripts</c>, <c>allow-same-origin</c> or <c>allow-forms</c>), <c>referrerpolicy="no-referrer"</c> and <c>loading="lazy"</c>. The address is an endpoint of the app's own that answers with
/// <c>LockedHtml</c> (Base.Web), which adds the content policy; this component only holds the frame and the way to the pictures. A link in the HTML opens in a new tab (the frame says so with <c>&lt;base target&gt;</c>).
/// <para>
/// Pictures from outside stay blocked: the endpoint is asked WITHOUT the images flag, so its policy has no <c>https:</c> in <c>img-src</c>, and next to the frame a notice says so with a small button that is a plain link
/// (<see cref="LoadImagesHref"/>, usually the page itself with the flag, a GET, no script). With <see cref="OutsideImages"/> the frame address gets <c>images=1</c> and the notice is not written.
/// </para>
/// <para>
/// The height is fixed, comfortable and scrolls inside the frame (<c>LockedFrame.css</c>): a frame can only grow to its content with script inside the frame (or in the page, which cannot reach a frame without an origin of its own), and
/// neither is allowed here. A mail of any length is read by scrolling in the frame. <see cref="Size"/> gives a short one less empty room: the server guesses it from the HTML (<c>LockedHtml.SizeOf</c>) before the page is written.
/// </para>
/// </summary>
/// <param name="src">The app's own endpoint that answers with the locked HTML: a path starting with a single <c>/</c>, with or without a query. Anything else throws (a frame never shows another origin).</param>
public sealed class LockedFrame(string src) : IComponent
{
    /// <summary>The words of the sandbox: popups only (a link opens a new tab that is not sandboxed). Never scripts, never the own origin, never forms.</summary>
    public const string Sandbox = "allow-popups allow-popups-to-escape-sandbox";

    /// <summary>The query name of the flag that lets pictures from outside through (<c>images=1</c>); <c>LockedHtml.ImagesRequested</c> reads it.</summary>
    public const string ImagesParam = "images";

    private static readonly Attr Sandboxed = Attr.Of("sandbox"), Referrer = Attr.Of("referrerpolicy"), Loading = Attr.Of("loading");

    /// <summary>A text key for the frame's title (a screen reader says it); default "Embedded content".</summary>
    public string TitleKey { get; init; } = "locked.title";

    /// <summary>Whether pictures from outside are allowed now (the person pressed "Bilder laden"): the frame address then carries <c>images=1</c>.</summary>
    public bool OutsideImages { get; init; }

    /// <summary>The address of THIS page with the images flag (a GET link, no script). Given, and while pictures are blocked, a notice with "Bilder laden" stands above the frame.</summary>
    public string? LoadImagesHref { get; init; }

    /// <summary>How high the frame is: a step the server chose for this HTML (<c>LockedHtml.SizeOf</c>). The default is the long one; a guess that is too small only means scrolling inside the frame.</summary>
    public LockedSize Size { get; init; } = LockedSize.Long;

    /// <summary>The address of the frame as it is written: <paramref name="src"/> with <c>images=1</c> when pictures are allowed.</summary>
    public string FrameAddress => OutsideImages ? src + (src.Contains('?') ? '&' : '?') + ImagesParam + "=1" : src;

    public void Write(ref Html h)
    {
        if (!IsOwnPath(src)) throw new ArgumentException("A locked frame shows an endpoint of the app itself: a path that starts with a single '/' (no other origin, no backslash, no control character).", nameof(src));
        h.Open(Tag.Div); h.Class("locked"u8);
        if (!OutsideImages && LoadImagesHref is { } load)
        {
            h.Open(Tag.Div); h.Class("locked-note"u8);
            Notice.Info(new El(Tag.Div, new El(Tag.Span, new T("locked.images_blocked")), new LinkButton(load, "locked.load_images", ButtonKind.Neutral) { Mini = true }).Class("locked-line")).Write(ref h);
            h.Close(Tag.Div);
        }
        h.Open(Tag.Iframe); h.Class("locked-frame"u8);
        if (Size == LockedSize.Short) h.Class("locked-short"u8); else if (Size == LockedSize.Medium) h.Class("locked-medium"u8);
        h.Set(Attr.Src, FrameAddress); h.AttrT(Attr.Title, TitleKey);
        h.Set(Sandboxed, Sandbox); h.Set(Referrer, "no-referrer"); h.Set(Loading, "lazy");
        h.Close(Tag.Iframe);
        h.Close(Tag.Div);
    }

    /// <summary>A path of this server: one <c>/</c> at the start, not <c>//</c> (another host), no backslash, no control character.</summary>
    internal static bool IsOwnPath(string path) =>
        path.Length > 1 && path[0] == '/' && path[1] is not ('/' or '\\') && path.All(c => c >= 0x20 && c != 0x7f && c != '\\');
}

/// <summary>
/// A mail (or any text) that has only plain text: shown as text, never as markup (SEC-05), with its line breaks, and the web addresses in it as links that open in a new tab (<c>rel="noopener noreferrer"</c>). Only <c>http://</c> and
/// <c>https://</c> become links; <c>javascript:</c>, <c>data:</c> and the like stay text. The link says its own address (what you read is where it goes). No frame is needed: nothing of it is markup.
/// </summary>
/// <param name="text">The plain text as it came.</param>
public sealed partial class PlainTextBody(string text) : IComponent
{
    /// <summary>An address of at most 2000 characters; a longer run is cut there and the rest stays text.</summary>
    [GeneratedRegex(@"https?://[^\s<>""'`]{1,2000}", RegexOptions.IgnoreCase)]
    private static partial Regex Address();

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("locked-text"u8);
        var at = 0;
        foreach (Match m in Address().Matches(text))
        {
            var url = Trim(m.Value);
            if (url.Length <= "https://".Length || HasHiddenCharacter(url)) continue;     // an address with a control or format character (U+202E turns the text around) stays text
            h.Text(text[at..m.Index]);
            h.Open(Tag.A); h.Set(Attr.Href, url); h.NewTab(); h.Text(url); h.Close(Tag.A);
            at = m.Index + url.Length;
        }
        h.Text(text[at..]);
        h.Close(Tag.Div);
    }

    private static bool HasHiddenCharacter(string url)
    {
        foreach (var c in url)
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.Control or System.Globalization.UnicodeCategory.Format) return true;
        return false;
    }

    /// <summary>Takes the marks of a sentence off the end of an address (a full stop, a comma, a closing bracket without its opening one).</summary>
    private static string Trim(string url)
    {
        var end = url.Length;
        while (end > 0)
        {
            var c = url[end - 1];
            if (c is '.' or ',' or ';' or ':' or '!' or '?' or '"') { end--; continue; }
            if (c is ')' or ']' or '}' && Count(url.AsSpan(0, end), c) > Count(url.AsSpan(0, end), c == ')' ? '(' : c == ']' ? '[' : '{')) { end--; continue; }
            break;
        }
        return url[..end];
    }

    private static int Count(ReadOnlySpan<char> s, char c) { var n = 0; foreach (var x in s) if (x == c) n++; return n; }
}
