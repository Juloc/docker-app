using Base.Service;
using Base.Web.Net;
using System.Buffers;
using System.Buffers.Text;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Base.Ui;

namespace Base.Web.Files;

/// <summary>
/// Sends HTML that is not ours (an HTML mail) so that it can do nothing (decision 869, SEC-02): the answer carries a content policy that puts it in a sandbox without scripts, forms and its own origin, and allows no connection, no frame, no
/// script, no stylesheet file and no font or picture from outside (pictures from https only when the person asked, <paramref name="allowOutsideImages"/>); <c>nosniff</c>, no referrer, never cached. There is no sanitiser: the sandbox
/// and the policy are the safety, and they are written on EVERY answer of this class, whatever the HTML holds (a <c>&lt;script&gt;</c>, a form, an <c>iframe</c>, an <c>onerror</c> are inert, not removed; only meta and link tags go).
/// <para>
/// The HTML is changed in three places only: every <c>&lt;meta&gt;</c> and <c>&lt;link&gt;</c> tag is taken out (a refresh, a referrer policy of the mail and a DNS prefetch work without a click and no policy stops them); a <c>&lt;base target="_blank"&gt;</c> and <c>&lt;meta name="referrer" content="no-referrer"&gt;</c> stand first (so every link opens a new tab and sends no referrer) with a small stylesheet behind them (<see cref="Look"/>: wrapping, no broken-picture mark), and a small
/// stylesheet at the end shows the real target of a link at the foot of the frame while it is hovered or focused. In the page the HTML is shown by <see cref="LockedFrame"/>.
/// </para>
/// The endpoint that calls this decides WHO may read the HTML (a page's <c>Load</c> with <c>c.File(LockedHtml.Answer(html, images))</c> has the session and the permission checked first, SEC-03) and whether pictures are allowed
/// (<see cref="ImagesRequested"/> reads the flag of <see cref="LockedFrame.ImagesParam"/>).
/// </summary>
public static partial class LockedHtml
{
    /// <summary>The content policy of the answer. Only the pictures differ: <c>https:</c> is in <c>img-src</c> only with <paramref name="allowOutsideImages"/>.</summary>
    /// <param name="ancestors">What may stand around the frame, from <see cref="SecurityHeaders.AncestorsOf"/>: a browser compares EVERY window above the frame, so an app shown in a window of the hub names the hub too, else its mails stay empty there.</param>
    public static string Policy(bool allowOutsideImages, string? ancestors = null) =>
        "sandbox allow-popups allow-popups-to-escape-sandbox; default-src 'none'; style-src 'unsafe-inline'; img-src data: cid:" + (allowOutsideImages ? " https:" : "")
        + "; font-src data:; form-action 'none'; frame-ancestors " + Around(ancestors) + "; base-uri 'none'";

    private static string Around(string? ancestors) => string.IsNullOrEmpty(ancestors) ? "'self'" : ancestors.StartsWith("'self'", StringComparison.Ordinal) ? ancestors : "'self' " + ancestors;

    /// <summary>What goes first: links open in a new tab, and none sends the page that holds the mail as its referrer.</summary>
    internal const string Head = "<base target=\"_blank\"><meta name=\"referrer\" content=\"no-referrer\">";

    /// <summary>
    /// The base's look of the mail, after <see cref="Head"/> and before the mail, so the mail's own rules come later: long words and addresses wrap instead of running out of the frame (a link also in a table cell), and a picture
    /// the policy blocks is not seen, so no broken-picture mark stands in its place (its room stays). Only a look: what is loaded is the policy's alone (<see cref="Policy"/>).
    /// </summary>
    internal static string Look(bool allowOutsideImages, int width = 0) => "<style>body{overflow-wrap:break-word}a{overflow-wrap:anywhere}pre{white-space:pre-wrap}"
        // only in a narrow frame (a phone): a picture written for a wide one stays inside it
        + "@media (max-width:640px){img{max-width:min(100%,calc(100vw - 16px))!important;height:auto!important}td,th{overflow-wrap:anywhere}}"
        + (width > 0 ? Fit(width) : "")
        + (allowOutsideImages ? "img[src^=\"http:\" i],img[src^=\"cid:\" i]" : "img:not([src^=\"data:\" i])") + "{opacity:0!important}</style>";

    /// <summary>
    /// A mail laid out <paramref name="width"/> px wide in a narrower frame is shown whole, scaled down (decision 1182): <c>zoom</c> is the frame's width (<c>100cqw</c> of the root, without a scrollbar) over the mail's width with the body's margin;
    /// <c>tan(atan2())</c> makes the number of the two lengths. The address of a link at the foot of the frame keeps its size. A browser that does not know it shows the mail as before, to be scrolled sideways.
    /// </summary>
    private static string Fit(int width)
    {
        var all = (width + Margins).ToString(CultureInfo.InvariantCulture);
        return "@media (max-width:" + (width + Margins - 1).ToString(CultureInfo.InvariantCulture) + "px){html{container-type:inline-size}body{zoom:min(1,tan(atan2(100cqw," + all + "px)))}"
            + "img{max-width:min(100%," + width.ToString(CultureInfo.InvariantCulture) + "px)!important}"
            + "body a[href]::after{zoom:max(1,tan(atan2(" + all + "px,100cqw)))}}";
    }

    private const int Margins = 16;                              // the body's own margin, left and right
    private const int NarrowestFixed = 340, WidestFixed = 1000;  // below it fits a phone anyway; above it no mail is laid out, and scaled it could not be read

    /// <summary>
    /// The width in px a mail is laid out for, or 0 when it fits a narrow frame by itself: the largest <c>width</c> attribute of a table, cell or div and the largest <c>width</c>/<c>min-width</c> in px of a style (never <c>max-width</c>,
    /// never of a picture: pictures shrink). A mail with a <c>max-width</c> media query that sets a width to 100% or auto, or a box to <c>display:block</c>, adapts by itself. A guess from the text, no layout is read.
    /// </summary>
    internal static int FixedWidth(string html)
    {
        try
        {
            // without comments: the tables Outlook alone reads (<!--[if mso]>) say nothing about this frame
            var text = ImgTag().Replace(Comment().Replace(html, ""), "");
            if (Adapts().IsMatch(text)) return 0;
            var width = 0;
            foreach (var matches in new[] { WidthAttribute().Matches(text), WidthStyle().Matches(text) })
                foreach (Match m in matches)
                    if (int.Parse(m.Groups[1].ValueSpan, CultureInfo.InvariantCulture) is var w && w <= WidestFixed) width = Math.Max(width, w);
            return width >= NarrowestFixed ? width : 0;
        }
        catch (RegexMatchTimeoutException) { return 0; }          // a mail made to be slow to judge is shown unscaled
    }

    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline | RegexOptions.NonBacktracking)]
    private static partial Regex Comment();

    [GeneratedRegex(@"@media[^{<]*max-(?:device-)?width[^{<]*\{(?:[^{}<]*\{[^{}<]*\})*?[^{}<]*\{[^{}<]*?(?:(?<![-\w])width\s*:\s*(?:100%|auto)|display\s*:\s*block)", RegexOptions.IgnoreCase, 200)]
    private static partial Regex Adapts();

    [GeneratedRegex(@"<img\b[^<>]*>", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex ImgTag();

    [GeneratedRegex(@"<(?:table|td|th|div)\b[^<>]*?\swidth\s*=\s*[""']?(\d{3,4})(?![\d%])", RegexOptions.IgnoreCase, 200)]
    private static partial Regex WidthAttribute();

    [GeneratedRegex(@"(?<![-\w(])(?:min-)?width\s*:\s*(\d{3,4})(?:\.\d+)?px", RegexOptions.IgnoreCase, 200)]
    private static partial Regex WidthStyle();

    /// <summary>What goes last: the real address of a link, at the foot of the frame, while it is hovered or has the focus (the browser's own status line is not there in a frame).</summary>
    internal const string Tail = "<style>a[href]:is(:hover,:focus-visible)::after{content:attr(href);position:fixed;inset:auto 0 0 0;z-index:2147483647;padding:.25em .6em;background:#f3f3f3;color:#111;border-top:1px solid #ccc;"
        + "font:12px/1.4 system-ui,sans-serif;text-decoration:none;overflow-wrap:anywhere;white-space:normal}</style>";

    [GeneratedRegex(@"\A\s*<!doctype[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex Doctype();

    // The tags no policy can stop: a meta refresh navigates the frame without a press, a later meta referrer replaces ours, a link rel dns-prefetch/preconnect/prefetch reaches the sender's DNS or server without a click.
    // Quote-aware (a '>' inside a quoted value does not end the tag), case-insensitive, a slash may separate (<meta/http-equiv=...>). NonBacktracking: the time is linear in the size of the mail (no ReDoS).
    [GeneratedRegex(@"<(?:meta|link)(?:[\s/](?:[^>""']|""[^""]*""|'[^']*')*)?>", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex MetaOrLinkTag();

    // What is left after that pass (a tag that the removal itself put together from the pieces around it, one never closed): its "<" becomes text, so no start tag of meta or link can stay.
    [GeneratedRegex(@"<((?:meta|link)[\s/>])", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex MetaOrLinkStart();

    /// <summary>The mail without any <c>&lt;meta&gt;</c> and <c>&lt;link&gt;</c> tag (the only things taken out of it): one pass over the tags, one over what could be left. Ours come after, in <see cref="Head"/>.</summary>
    internal static string WithoutMetaAndLink(string html) =>
        MetaOrLinkStart().Replace(MetaOrLinkTag().Replace(html, ""), "&lt;$1");

    /// <summary>
    /// The HTML as it is sent: <see cref="Head"/> after a doctype at the very start (else first of all; the parser then makes the document and its head around it and the mail's own <c>&lt;head&gt;</c> joins it), <see cref="Tail"/> at the end.
    /// Every <c>&lt;meta&gt;</c> and <c>&lt;link&gt;</c> of the mail is taken out first (<see cref="WithoutMetaAndLink"/>); nothing else is looked for, so a comment or a script that mimics a <c>&lt;head&gt;</c> cannot move the base elsewhere.
    /// </summary>
    public static string Prepare(string? html, bool allowOutsideImages = false)
    {
        html = WithoutMetaAndLink(html ?? "");
        var at = Doctype().Match(html) is { Success: true } d ? d.Length : 0;
        return string.Concat(html.AsSpan(0, at), Head, Look(allowOutsideImages, FixedWidth(html)), html.AsSpan(at)) + Tail;
    }

    /// <summary>
    /// A guess how high the frame for this HTML should be (<see cref="LockedFrame.Size"/>): one pass over it (linear), which counts the lines its text takes on a phone and the pictures. No layout is read, so it is only a guess; a mail that is longer
    /// than its frame scrolls inside it.
    /// </summary>
    public static LockedSize SizeOf(string? html)
    {
        const int PerPicture = 8, Phone = 360;
        // a wide mail is scaled down in a narrow frame, so it takes less height there (FixedWidth)
        var scale = FixedWidth(html ?? "") is > 0 and var wide ? (wide + Margins) / (double)Phone : 1;
        // its lines hold more letters and each is lower: both by the same factor
        int PerLine = (int)(42 * scale), Short = (int)(9 * scale), Medium = (int)(20 * scale);
        var s = html.AsSpan();
        int lines = 0, chars = 0;
        var space = true;
        for (var i = 0; i < s.Length && lines <= Medium; i++)
        {
            if (s[i] != '<')
            {
                var blank = char.IsWhiteSpace(s[i]);
                if (!(blank && space)) chars++;
                space = blank;
                continue;
            }
            var end = s[i..].IndexOf('>');
            if (end < 0) break;
            var tag = s[(i + 1)..(i + end)];
            i += end;
            if (tag is not ['/', ..] && (Is(tag, "style") || Is(tag, "script") || Is(tag, "title")) || tag.StartsWith("!--"))
            {
                // what is inside is no text of the mail; a comment ends at its own mark
                var close = tag.StartsWith("!--") ? (tag.EndsWith("--") ? 0 : s[i..].IndexOf("-->")) : s[i..].IndexOf("</");
                if (close < 0) break;
                i += tag.StartsWith("!--") ? (close == 0 ? 0 : close + 2) : close - 1;
                continue;
            }
            if (Is(tag, "img") && !Tiny(tag)) lines += PerPicture;
            else if (Is(tag, "br")) { lines += Math.Max(1, (chars + PerLine - 1) / PerLine); chars = 0; space = true; }
            else if (Is(tag, "p") || Is(tag, "div") || Is(tag, "tr") || Is(tag, "li") || Is(tag, "table") || Is(tag, "hr") || (tag.TrimStart('/') is [('h' or 'H'), >= '1' and <= '6', ..]))
            {
                lines += (chars + PerLine - 1) / PerLine;
                if (Is(tag, "p") && tag is ['/', ..]) lines++;           // the space after a paragraph
                chars = 0; space = true;
            }
        }
        lines += (chars + PerLine - 1) / PerLine;
        return lines <= Short ? LockedSize.Short : lines <= Medium ? LockedSize.Medium : LockedSize.Long;

        static bool Is(ReadOnlySpan<char> tag, string name)
        {
            tag = tag.TrimStart('/');
            return tag.StartsWith(name, StringComparison.OrdinalIgnoreCase) && (tag.Length == name.Length || !char.IsAsciiLetterOrDigit(tag[name.Length]));
        }

        // a counting pixel is no picture to look at
        static bool Tiny(ReadOnlySpan<char> tag) => tag.Contains("height=\"1\"", StringComparison.OrdinalIgnoreCase) || tag.Contains("height=1 ", StringComparison.OrdinalIgnoreCase) || tag.Contains("width=\"1\"", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether this request asks for the pictures from outside (<c>?images=1</c>, <see cref="LockedFrame.ImagesParam"/>). The frame sets it only after the person pressed "Bilder laden".</summary>
    public static bool ImagesRequested(HttpRequest request) => request.Query[LockedFrame.ImagesParam] == "1";

    /// <summary>Writes the headers of the answer over what the middleware wrote (it says DENY and <c>frame-ancestors 'none'</c>; this answer is framed by this origin, in the hub's window too when the app may be shown there, and by nobody else).</summary>
    public static void WriteHeaders(HttpContext ctx, bool allowOutsideImages)
    {
        var h = ctx.Response.Headers;
        var ancestors = SecurityHeaders.AncestorsOf(ctx);
        h.ContentSecurityPolicy = Policy(allowOutsideImages, ancestors);
        h["X-Content-Type-Options"] = "nosniff";
        h["Referrer-Policy"] = "no-referrer";
        h.CacheControl = "private, no-store";
        // DENY would still win over frame-ancestors in a browser that reads both; with the hub around it only frame-ancestors speaks (X-Frame-Options cannot name an origin)
        if (ancestors is null) h["X-Frame-Options"] = "SAMEORIGIN"; else h.Remove("X-Frame-Options");
        ctx.Response.ContentType = "text/html; charset=utf-8";
    }

    /// <summary>Sends <paramref name="html"/> locked: status 200, the headers of <see cref="WriteHeaders"/> and <see cref="Prepare"/>d bytes.</summary>
    public static async Task WriteAsync(HttpContext ctx, string? html, bool allowOutsideImages)
    {
        WriteHeaders(ctx, allowOutsideImages);
        var bytes = Encoding.UTF8.GetBytes(Prepare(html, allowOutsideImages));
        ctx.Response.StatusCode = StatusCodes.Status200OK;
        ctx.Response.ContentLength = bytes.Length;
        if (HttpMethods.IsHead(ctx.Request.Method)) return;
        await ctx.Response.Body.WriteAsync(bytes, ctx.RequestAborted);
    }

    /// <summary>The same as an answer of a page: <c>c.File(LockedHtml.Answer(html, images))</c> in <c>Load</c>, after the page has checked that the person may read this HTML.</summary>
    public static IFileAnswer Answer(string? html, bool allowOutsideImages) => new LockedAnswer(html, allowOutsideImages);

    /// <summary>
    /// The same for HTML with large pictures of the app's own making (<see cref="OutsidePictures"/>): wherever <paramref name="mark"/> stands, followed by the number of a picture and <c>;</c>, that picture is written as a
    /// <c>data:</c> address straight into the answer, a piece at a time, so no string and no buffer as large as the pictures is made (an image's heap has a hard ceiling). The mark must be one the HTML of a stranger cannot
    /// know (random for each answer). Pictures from outside stay blocked by the policy.
    /// </summary>
    /// <exception cref="ArgumentException">The mark is shorter than <see cref="ShortestMark"/> (an empty one would stand everywhere); without a picture to write, answer with <see cref="Answer(string?, bool)"/>.</exception>
    public static IFileAnswer Answer(string? html, string mark, IReadOnlyList<OutsidePicture> pictures) =>
        mark is { Length: >= ShortestMark } ? new PictureAnswer(html, mark, pictures) : throw new ArgumentException("A mark for pictures is random and at least " + ShortestMark + " characters long.", nameof(mark));

    /// <summary>The fewest characters a mark for pictures has.</summary>
    public const int ShortestMark = 16;

    private static string DataHead(OutsidePicture picture) => "data:" + picture.Type + ";base64,";

    private sealed class PictureAnswer(string? html, string mark, IReadOnlyList<OutsidePicture> pictures) : IFileAnswer
    {
        private const int Step = 48 * 1024;          // a multiple of 3: every step but the last is whole groups

        public async Task ExecuteAsync(HttpContext ctx)
        {
            var text = Prepare(html);
            var pieces = new List<(int Start, int Length, OutsidePicture? Picture)>();
            var from = 0;
            for (var at = text.IndexOf(mark, StringComparison.Ordinal); at >= 0; at = text.IndexOf(mark, at + mark.Length, StringComparison.Ordinal))
            {
                var number = at + mark.Length;
                var end = number;
                while (end < text.Length && end - number < 6 && char.IsAsciiDigit(text[end])) end++;
                if (end == number || end >= text.Length || text[end] != ';' || int.Parse(text.AsSpan(number, end - number), CultureInfo.InvariantCulture) is var n && n >= pictures.Count) continue;
                pieces.Add((from, at - from, pictures[int.Parse(text.AsSpan(number, end - number), CultureInfo.InvariantCulture)]));
                from = end + 1;
            }
            pieces.Add((from, text.Length - from, null));
            long length = 0;
            foreach (var (start, count, picture) in pieces)
                length += Encoding.UTF8.GetByteCount(text.AsSpan(start, count)) + (picture is null ? 0 : DataHead(picture).Length + (long)Base64.GetMaxEncodedToUtf8Length(picture.Data.Length));

            WriteHeaders(ctx, allowOutsideImages: false);
            ctx.Response.StatusCode = StatusCodes.Status200OK;
            ctx.Response.ContentLength = length;
            if (HttpMethods.IsHead(ctx.Request.Method)) return;
            var writer = ctx.Response.BodyWriter;
            foreach (var (start, count, picture) in pieces)
            {
                Encoding.UTF8.GetBytes(text.AsSpan(start, count), writer);
                await writer.FlushAsync(ctx.RequestAborted);
                if (picture is null) continue;
                Encoding.ASCII.GetBytes(DataHead(picture), writer);
                for (var offset = 0; offset < picture.Data.Length; offset += Step)
                {
                    Encode(writer, picture.Data.AsSpan(offset, Math.Min(Step, picture.Data.Length - offset)), offset + Step >= picture.Data.Length);
                    await writer.FlushAsync(ctx.RequestAborted);
                }
            }
        }

        private static void Encode(IBufferWriter<byte> writer, ReadOnlySpan<byte> data, bool last)
        {
            Base64.EncodeToUtf8(data, writer.GetSpan(Base64.GetMaxEncodedToUtf8Length(data.Length)), out _, out var written, last);
            writer.Advance(written);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class LockedAnswer(string? html, bool images) : IFileAnswer
    {
        public Task ExecuteAsync(HttpContext httpContext) => WriteAsync(httpContext, html, images);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
