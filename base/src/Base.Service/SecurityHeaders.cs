using Microsoft.AspNetCore.Http;

namespace Base.Service;

/// <summary>
/// The security headers of every answer (SEC-01), for the 0.x API and for the pages and files of 1.0 alike (it lives here so both layers reach it). The content policy allows only what the app itself serves: no inline script, no inline style,
/// no foreign origin, no framing except by the connected hub when the app allows it, and no frames in a page except the windows of a desktop, which frame exactly the origins its host knows (SEC-02). That is why the look has no build step and no CDN: everything comes from this server.
/// </summary>
public static class SecurityHeaders
{
    public const string Csp = "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data: blob:; font-src 'self'; connect-src 'self'; "
                            + "manifest-src 'self'; worker-src 'self'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'";

    /// <summary>The policy when the app may be shown in a window of the connected hub: only that origin may frame it (an origin from <c>HubUrl.Normalize</c> in Base.Web, so it holds no space or semicolon).</summary>
    public static string CspFramedBy(string origin) => Csp.Replace("frame-ancestors 'none'", "frame-ancestors " + origin, StringComparison.Ordinal);

    /// <summary>Where a page that shows windows of other apps (a Desktop workspace, SEC-02) leaves the <c>frame-src</c> list for the rest of the request: a value only the server's own code writes, never a request.</summary>
    public const string FrameSrcKey = "base.frame-src";

    /// <summary>The policy of a Desktop page: the origins its host knows, and no others, may be framed (none: nothing). Every origin was checked by <c>DeskFrames.Normalize</c>, so it holds no space or semicolon.</summary>
    public static string CspFraming(string csp, IReadOnlyList<string> origins, bool self = false) =>
        csp + "; frame-src " + (self ? "'self'" + (origins.Count == 0 ? "" : " ") : origins.Count == 0 ? "'none'" : "") + string.Join(' ', origins);

    /// <summary>Set by server code only (decision 402), never from a request: a Desktop page that frames a widget of its own server gets <c>frame-src 'self'</c>.</summary>
    public const string FrameSelfKey = "base.frame-self";

    /// <summary>Marks the answer of a widget page (server code only): its own origin may frame it (<c>frame-ancestors 'self'</c>, next to the hub's when the app allows it), nobody else.</summary>
    public const string WidgetPageKey = "base.widget-page";

    /// <summary>Marks the answer of a place of an app whose desk shows its own places as windows (server code only, decision 502): its own origin may frame it (<c>frame-ancestors 'self'</c>), nobody else.</summary>
    public const string OwnPlaceKey = "base.own-place";

    /// <summary>
    /// Where a page that declared <c>StyleNonce</c> leaves its nonce for the rest of the request (SEC-02, decision 420): a value only the server's own code writes (128 random bits, new for each answer), never a request.
    /// It opens <c>style-src-elem</c> (the &lt;style&gt; elements a script makes) for that nonce and nothing else: <c>script-src</c> and the style attributes (<c>style-src-attr</c>, from <c>style-src 'self'</c>) stay as they are.
    /// </summary>
    public const string StyleNonceKey = "base.style-nonce";

    public static string NewStyleNonce() => Base64Url(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));

    private static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>
    /// Set by the middleware from <c>BaseAppOptions.AllowWasm</c> (SEC-02, decision 450): a value only the app's own code writes, never a request. The policy then says <c>script-src 'self' 'wasm-unsafe-eval'</c>: WebAssembly may be compiled,
    /// and nothing else changes (never <c>'unsafe-eval'</c>, never <c>'unsafe-inline'</c>).
    /// </summary>
    public const string WasmKey = "base.allow-wasm";

    /// <summary>
    /// Marks the answer of a page that plays a video its own script puts together from pieces (<c>PageBody.Streams</c>, decision 1112; server code only, never from a request): the policy then has <c>media-src 'self' blob:</c>, for this answer alone.
    /// A <c>blob:</c> is what a script of this page made; no foreign address is opened by it.
    /// </summary>
    public const string StreamsKey = "base.streams";

    /// <summary>Set by the middleware from <c>BaseAppOptions.ConnectSources</c> (SEC-02, decision 450): the origins (already through <see cref="CleanConnect"/>) that follow <c>connect-src 'self'</c>, an <c>IReadOnlyList&lt;string&gt;</c> only the app's own code makes, never a request.</summary>
    public const string ConnectKey = "base.connect-src";

    /// <summary>At most this many extra origins in <c>connect-src</c>.</summary>
    public const int MaxConnectOrigins = 10;

    /// <summary>
    /// The origins of a list the app gave for <c>connect-src</c>, each through <see cref="ConnectOrigin"/>, none twice, the first <see cref="MaxConnectOrigins"/>; what is no origin is dropped.
    /// </summary>
    public static IReadOnlyList<string> CleanConnect(IEnumerable<string?>? given)
    {
        var list = new List<string>();
        foreach (var g in given ?? [])
        {
            if (ConnectOrigin(g) is { } origin && !list.Contains(origin)) list.Add(origin);
            if (list.Count == MaxConnectOrigins) break;
        }
        return list;
    }

    /// <summary>
    /// The origin as <c>connect-src</c> writes it (<c>https://name.example.com[:port]</c>, lower case, the default port left out, an international host in punycode), or null: only <c>https</c>, an absolute address, no user, no path but a single <c>/</c>,
    /// no query, no fragment, no wildcard, no character that could end or widen a source (space, semicolon, comma, quote, backslash).
    /// </summary>
    public static string? ConnectOrigin(string? given) => OriginOf(given, httpToo: false);

    /// <summary>
    /// The same shape for an origin that may FRAME the app (<c>MAT_FRAME_ANCESTORS</c>, decision 782): <c>https</c> (<c>http</c> only for <c>localhost</c> and <c>127.0.0.1</c>), an absolute address, no user, no path but a single <c>/</c>, no query, no fragment, no wildcard, none of the characters that could end or widen a source.
    /// </summary>
    public static string? FrameOrigin(string? given) => OriginOf(given, httpToo: true);

    private static bool IsThisMachine(string host) => host is "localhost" or "127.0.0.1";

    private static string? OriginOf(string? given, bool httpToo)
    {
        if (string.IsNullOrEmpty(given) || given.Length > 255 || given.Any(c => c <= ' ' || c >= 127 && c <= 159 || c == ';' || c == ',' || c == '\'' || c == '"' || c == '\\' || c == '*' || c == '?' || c == '#' || c == '@' || c == '%')) return null;
        if (!Uri.TryCreate(given, UriKind.Absolute, out var uri) || uri.Scheme != "https" && !(httpToo && uri.Scheme == "http" && IsThisMachine(uri.IdnHost)) || uri.UserInfo.Length > 0 || uri.Host.Length == 0) return null;
        var rest = given[(uri.Scheme.Length + 3)..];       // a Uri turns "https://a.example" into the path "/", so the text decides
        if (rest.Contains('/') && (rest.IndexOf('/') != rest.Length - 1)) return null;
        var host = uri.IdnHost.ToLowerInvariant();
        var text = uri.Scheme + "://" + host + (uri.IsDefaultPort ? "" : ":" + uri.Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return System.Text.RegularExpressions.Regex.IsMatch(text, @"^https?://[a-z0-9.\-\[\]:]+$") ? text : null;
    }

    /// <summary>
    /// Set by server code only, never from a request (decision 759): a <c>ctx.Items</c> key a door or a page sets before <see cref="Apply"/>, whose string value REPLACES <c>Cross-Origin-Opener-Policy: same-origin</c>. Only two values are allowed
    /// (<see cref="OpenerAllowed"/>), any other is ignored: <c>unsafe-none</c> for the documents a popup passes that a frame of another site's desk opened (the begin door, the way back, <c>/sign-in/window?frame=1</c>, and the pages of a hub on the
    /// paths <c>BaseAppOptions.OpenerPaths</c> names), because a popup whose chain passes a document with <c>same-origin</c> loses <c>window.opener</c> for good; and <c>same-origin-allow-popups</c> for the desk page, whose popups keep their opener
    /// when they reach another origin. Every other answer keeps <c>same-origin</c>.
    /// </summary>
    public const string OpenerKey = "base.opener";

    /// <summary>The two values a server may put in place of <c>same-origin</c>.</summary>
    public static bool OpenerAllowed(string? value) => value is "unsafe-none" or "same-origin-allow-popups";

    /// <summary>Sets the policy of this answer (<see cref="OpenerKey"/>), also on the header already written. A value that is not allowed is a mistake of the code that throws.</summary>
    public static void SetOpener(HttpContext ctx, string value)
    {
        if (!OpenerAllowed(value)) throw new ArgumentException("Only unsafe-none and same-origin-allow-popups replace same-origin.", nameof(value));
        ctx.Items[OpenerKey] = value;
        ctx.Response.Headers["Cross-Origin-Opener-Policy"] = value;
    }

    /// <summary>Lets the answer of this request keep the opener of its window: <c>unsafe-none</c> (<see cref="OpenerKey"/>).</summary>
    public static void KeepOpener(HttpContext ctx) => SetOpener(ctx, "unsafe-none");

    public const string Permissions = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";

    /// <summary>Set by the middleware from <c>BaseAppOptions.Microphone</c>, never from a request: the app's own pages may ask for the microphone (the browser still asks the person). Camera and the rest stay forbidden.</summary>
    public const string MicrophoneKey = "base.microphone";

    /// <summary>The origins of programs in a window that may ask for the microphone (decision 966): a list only the desktop's own code writes from what the owner connected, never from a request. Each is an https origin (or this machine's own, for a try on localhost), or it is left out.</summary>
    public const string MicrophoneForKey = "base.microphone-for";

    /// <summary>The policy with the microphone for this app's own pages (<paramref name="self"/>) and for <paramref name="origins"/>.</summary>
    internal static string PermissionsFor(bool self, IReadOnlyList<string>? origins)
    {
        List<string> who = self ? ["self"] : [];
        foreach (var o in origins ?? []) if (Uri.TryCreate(o, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.IsLoopback) && u.GetLeftPart(UriPartial.Authority) == o) who.Add("\"" + o + "\"");
        if (who.Count > 0 && !self) who.Insert(0, "self");          // a page can only hand on to a frame what it may use itself: without self the browser refuses the frame too
        return Permissions.Replace("microphone=()", "microphone=(" + string.Join(' ', who) + ")", StringComparison.Ordinal);
    }

    /// <summary>Where the middleware keeps the allowed frame ancestor for the rest of the request, so the pages and files that apply the headers again keep it (they know nothing of the hub).</summary>
    public const string FrameKey = "base.frame-ancestor";

    /// <summary>
    /// Set by server code only, never from a request (decision 782): the origins <c>MAT_FRAME_ANCESTORS</c> allows to frame the pages, already through <see cref="FrameOrigin"/> and joined by one space. The policy then says <c>frame-ancestors 'self' &lt;origins&gt;</c> (and the hub's, when it is connected)
    /// and no <c>X-Frame-Options</c>. A page that is never framed removes it with <see cref="FrameKey"/>.
    /// </summary>
    public const string PlatformFrameKey = "base.platform-frames";

    /// <summary>What may frame this answer, as the text after <c>frame-ancestors</c>: <c>'self'</c> and the origins of the platform, then the connected hub's origin; null when nobody may.</summary>
    public static string? AncestorsOf(HttpContext ctx)
    {
        var hub = ctx.Items.TryGetValue(FrameKey, out var kept) ? kept as string : null;
        var platform = ctx.Items.TryGetValue(PlatformFrameKey, out var origins) && origins is string { Length: > 0 } list ? list : null;
        return platform is null ? hub : "'self' " + platform + (hub is null ? "" : " " + hub);
    }

    /// <param name="frameAncestor">The origin of the connected hub when the app may be shown in its window (<c>BaseAppOptions.Embeddable</c>, on by default), else null: no framing at all. When a middleware gave one earlier in this request, a later call without one keeps it.</param>
    public static void Apply(HttpContext ctx, string? frameAncestor = null)
    {
        if (frameAncestor is not null) ctx.Items[FrameKey] = frameAncestor;
        frameAncestor = AncestorsOf(ctx);          // the hub's origin and, when MAT_FRAME_ANCESTORS is set, 'self' and its origins
        var h = ctx.Response.Headers;
        h["X-Content-Type-Options"] = "nosniff";
        h["Referrer-Policy"] = "no-referrer";
        var widget = ctx.Items.ContainsKey(WidgetPageKey) || ctx.Items.ContainsKey(OwnPlaceKey);
        if (frameAncestor is null) h["X-Frame-Options"] = widget ? "SAMEORIGIN" : "DENY";       // with an allowed ancestor only frame-ancestors speaks (X-Frame-Options cannot name one)
        var csp = frameAncestor is null ? Csp : CspFramedBy(frameAncestor);
        // a widget page may be framed by this origin too (the desk of an app that shows its own widgets)
        if (widget) csp = csp.Replace("frame-ancestors 'none'", "frame-ancestors 'self'", StringComparison.Ordinal);
        if (widget && frameAncestor is not null && !frameAncestor.StartsWith("'self'", StringComparison.Ordinal)) csp = csp.Replace("frame-ancestors " + frameAncestor, "frame-ancestors 'self' " + frameAncestor, StringComparison.Ordinal);
        if (ctx.Items.TryGetValue(FrameSrcKey, out var frames) && frames is IReadOnlyList<string> origins) csp = CspFraming(csp, origins, ctx.Items.ContainsKey(FrameSelfKey));
        if (ctx.Items.TryGetValue(StyleNonceKey, out var nonce) && nonce is string n) csp = csp.Replace("style-src 'self';", "style-src 'self'; style-src-elem 'self' 'nonce-" + n + "';", StringComparison.Ordinal);
        if (ctx.Items.ContainsKey(WasmKey)) csp = csp.Replace("script-src 'self';", "script-src 'self' 'wasm-unsafe-eval';", StringComparison.Ordinal);
        if (ctx.Items.TryGetValue(ConnectKey, out var connect) && connect is IReadOnlyList<string> { Count: > 0 } extra) csp = csp.Replace("connect-src 'self';", "connect-src 'self' " + string.Join(' ', extra) + ";", StringComparison.Ordinal);
        if (ctx.Items.ContainsKey(StreamsKey)) csp = csp.Replace("connect-src ", "media-src 'self' blob:; connect-src ", StringComparison.Ordinal);
        h["Content-Security-Policy"] = csp;
        h["Permissions-Policy"] = PermissionsFor(ctx.Items.ContainsKey(MicrophoneKey), ctx.Items.TryGetValue(MicrophoneForKey, out var mic) ? mic as IReadOnlyList<string> : null);
        h["Cross-Origin-Opener-Policy"] = ctx.Items.TryGetValue(OpenerKey, out var opener) && opener is string o && OpenerAllowed(o) ? o : "same-origin";
        h["Cross-Origin-Resource-Policy"] = "same-origin";
        if (ctx.Request.IsHttps) h["Strict-Transport-Security"] = "max-age=31536000";
        // answers of the API are never kept by a browser or a proxy
        if (ctx.Request.Path.StartsWithSegments("/api")) h["Cache-Control"] = "no-store";
    }
}
