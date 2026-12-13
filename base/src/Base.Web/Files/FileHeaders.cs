using Base.Service;
using Microsoft.Net.Http.Headers;

namespace Base.Web.Files;

/// <summary>
/// The ONE writer of the headers of an answer that is a file (FILE-03, decision 586): a stored file (<c>FileDoors</c>), its thumbnail and the answer of an app's own door or page (<see cref="FileAnswer"/>) all say the same thing, so no answer can forget one.
/// <c>Content-Disposition</c> (inline or attachment, the name encoded as RFC 6266 asks), <c>X-Content-Type-Options: nosniff</c>, <c>Cache-Control: private, no-store</c> and a content policy that allows nothing and puts the answer in a sandbox: <c>default-src 'none'</c>,
/// the inline styles of a drawing, <c>sandbox</c>, and <c>frame-ancestors</c> as the pages have it (SEC-01): the connected hub when the app is embeddable and the hub is switched on, else nobody. An inline PDF is the one answer without the sandbox, which the browser's own
/// viewer cannot draw in.
/// </summary>
internal static class FileHeaders
{
    /// <summary>The content policy of a file answer. <paramref name="sandbox"/> false only for a PDF the browser draws itself.</summary>
    public static string Policy(HttpContext ctx, bool sandbox = true)
    {
        // the ancestor the middleware kept for this request (the hub's origin from HubUrl.Normalize: no space, no semicolon), never a value of the request
        var ancestor = ctx.Items.TryGetValue(SecurityHeaders.FrameKey, out var kept) && kept is string origin && origin.Length > 0 ? origin : "'none'";
        return (sandbox ? "default-src 'none'; style-src 'unsafe-inline'; sandbox; " : "default-src 'none'; ") + "frame-ancestors " + ancestor;
    }

    /// <summary>Writes the headers of a file answer. <paramref name="fileName"/> is a name already cleaned (<see cref="FileNames.Clean"/>), or null for none; <paramref name="inline"/> says whether the browser may show it.</summary>
    public static void Write(HttpContext ctx, string type, bool inline, string? fileName)
    {
        var disposition = new ContentDispositionHeaderValue(inline ? "inline" : "attachment");
        if (fileName is not null) disposition.SetHttpFileName(fileName);
        var headers = ctx.Response.Headers;
        headers.ContentDisposition = disposition.ToString();
        headers.ContentSecurityPolicy = Policy(ctx, sandbox: !(inline && type == "application/pdf"));
        headers["X-Content-Type-Options"] = "nosniff";
        headers.CacheControl = "private, no-store";
    }
}
