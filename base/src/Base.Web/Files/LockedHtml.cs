using System.Text;
using System.Text.RegularExpressions;
using Base.Ui;

namespace Base.Web.Files;

/// <summary>
/// Sends HTML that is not ours (an HTML mail) so that it can do nothing (decision 869, SEC-02): the answer carries a content policy that puts it in a sandbox without scripts, forms and its own origin, and allows no connection, no frame, no
/// script, no stylesheet file and no font or picture from outside (pictures from https only when the person asked, <paramref name="allowOutsideImages"/>); <c>nosniff</c>, no referrer, never cached. There is no sanitiser: the sandbox
/// and the policy are the safety, and they are written on EVERY answer of this class, whatever the HTML holds (a <c>&lt;script&gt;</c>, a form, an <c>iframe</c>, an <c>onerror</c> are inert, not removed; only meta and link tags go).
/// <para>
/// The HTML is changed in three places only: every <c>&lt;meta&gt;</c> and <c>&lt;link&gt;</c> tag is taken out (a refresh, a referrer policy of the mail and a DNS prefetch work without a click and no policy stops them); a <c>&lt;base target="_blank"&gt;</c> and <c>&lt;meta name="referrer" content="no-referrer"&gt;</c> stand first (so every link opens a new tab and sends no referrer), and a small
/// stylesheet at the end shows the real target of a link at the foot of the frame while it is hovered or focused. In the page the HTML is shown by <see cref="LockedFrame"/>.
/// </para>
/// The endpoint that calls this decides WHO may read the HTML (a page's <c>Load</c> with <c>c.File(LockedHtml.Answer(html, images))</c> has the session and the permission checked first, SEC-03) and whether pictures are allowed
/// (<see cref="ImagesRequested"/> reads the flag of <see cref="LockedFrame.ImagesParam"/>).
/// </summary>
public static partial class LockedHtml
{
    /// <summary>The content policy of the answer. Only the pictures differ: <c>https:</c> is in <c>img-src</c> only with <paramref name="allowOutsideImages"/>.</summary>
    public static string Policy(bool allowOutsideImages) =>
        "sandbox allow-popups allow-popups-to-escape-sandbox; default-src 'none'; style-src 'unsafe-inline'; img-src data: cid:" + (allowOutsideImages ? " https:" : "")
        + "; font-src data:; form-action 'none'; frame-ancestors 'self'; base-uri 'none'";

    /// <summary>What goes first: links open in a new tab, and none sends the page that holds the mail as its referrer.</summary>
    internal const string Head = "<base target=\"_blank\"><meta name=\"referrer\" content=\"no-referrer\">";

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
    public static string Prepare(string? html)
    {
        html = WithoutMetaAndLink(html ?? "");
        var at = Doctype().Match(html) is { Success: true } d ? d.Length : 0;
        return string.Concat(html.AsSpan(0, at), Head, html.AsSpan(at), Tail);
    }

    /// <summary>Whether this request asks for the pictures from outside (<c>?images=1</c>, <see cref="LockedFrame.ImagesParam"/>). The frame sets it only after the person pressed "Bilder laden".</summary>
    public static bool ImagesRequested(HttpRequest request) => request.Query[LockedFrame.ImagesParam] == "1";

    /// <summary>Writes the headers of the answer over what the middleware wrote (it says DENY and <c>frame-ancestors 'none'</c>; this answer is framed by this origin and nobody else).</summary>
    public static void WriteHeaders(HttpContext ctx, bool allowOutsideImages)
    {
        var h = ctx.Response.Headers;
        h.ContentSecurityPolicy = Policy(allowOutsideImages);
        h["X-Content-Type-Options"] = "nosniff";
        h["Referrer-Policy"] = "no-referrer";
        h.CacheControl = "private, no-store";
        h["X-Frame-Options"] = "SAMEORIGIN";            // DENY would still win over frame-ancestors 'self' in a browser that reads both
        ctx.Response.ContentType = "text/html; charset=utf-8";
    }

    /// <summary>Sends <paramref name="html"/> locked: status 200, the headers of <see cref="WriteHeaders"/> and <see cref="Prepare"/>d bytes.</summary>
    public static async Task WriteAsync(HttpContext ctx, string? html, bool allowOutsideImages)
    {
        WriteHeaders(ctx, allowOutsideImages);
        var bytes = Encoding.UTF8.GetBytes(Prepare(html));
        ctx.Response.StatusCode = StatusCodes.Status200OK;
        ctx.Response.ContentLength = bytes.Length;
        if (HttpMethods.IsHead(ctx.Request.Method)) return;
        await ctx.Response.Body.WriteAsync(bytes, ctx.RequestAborted);
    }

    /// <summary>The same as an answer of a page: <c>c.File(LockedHtml.Answer(html, images))</c> in <c>Load</c>, after the page has checked that the person may read this HTML.</summary>
    public static IFileAnswer Answer(string? html, bool allowOutsideImages) => new LockedAnswer(html, allowOutsideImages);

    private sealed class LockedAnswer(string? html, bool images) : IFileAnswer
    {
        public Task ExecuteAsync(HttpContext httpContext) => WriteAsync(httpContext, html, images);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
