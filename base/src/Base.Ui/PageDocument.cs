using Base.Service;
using Microsoft.AspNetCore.Http;

namespace Base.Ui;

/// <summary>The parts of an HTML document that every answer of the base shares: the head with the files of the look, the language and the person's light or dark.</summary>
internal static class PageDocument
{
    /// <summary>The always loaded files of the look, in this order: the tokens, the classes of 0.x, the few rules the server's markup needs, the one button, and the app's own stylesheet when it has one (COLOR-01: one variable in it).</summary>
    private static string FontFile(Font font) => font switch
    {
        Font.Manrope => "fonts/ManropeVariable.woff2",
        Font.Plex => "fonts/IBMPlexSansVariable.woff2",
        _ => "fonts/InterTightVariable.woff2",
    };
    private static readonly string[] Always = ["tokens.css", "kit.css", .. KitCss.CoreParts.Select(c => c.File)];      // the button and the other parts with a definition of their own belong to the core every page links (layer parts: they win over the legacy text whatever the order)

    /// <summary>
    /// The person's colour as the file name of a stylesheet: six hex digits in lower case, or null (no colour of their own, or a value that is none). Only these six characters ever reach the address.
    /// </summary>
    public static string? AccentFile(string? accent)
    {
        if (accent is not { Length: 7 } || accent[0] != '#') return null;
        foreach (var c in accent.AsSpan(1)) if (c is not ((>= '0' and <= '9') or (>= 'a' and <= 'f'))) return null;
        return accent[1..];
    }

    /// <summary>Whether the client asks for a page: a browser's <c>Accept</c> names <c>text/html</c>. A script or a tool that does not keeps the short plain text.</summary>
    public static bool AcceptsHtml(HttpRequest request) => request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase);

    public static void WriteHead(Html h, string? titleKey, string? titleText, string? appName, TextSet set, Caller? caller, Assets assets, PageUses uses, bool installable = false, Look? look = null, string? styleNonce = null, string? deskOrigin = null, HeadIcons? icons = null, string? scheme = null, bool keyboardResizes = false, bool appTouch = false, bool deskBackOnly = false, string? person = null)
    {
        h.Raw("<!doctype html>"u8);
        h.Open(Tag.Html);
        if (appTouch) h.Class("app-touch"u8);      // decision 996: AppTouch.css and AppTouch.js read it
        h.Set(Attr.Lang, set.Language);
        // the person's choice sits on the root element from the first byte, so the page never flashes the wrong light or dark (the 0.x scheme attribute of tokens.css)
        // a preview of the catalogue names the scheme for this answer only (PageBody.Alone); it wins over the person's choice and is never stored
        if (scheme is "light" or "dark") h.Set(Attr.DataScheme, scheme);
        else if (caller is { Theme: "light" or "dark" } themed) h.Set(Attr.DataScheme, themed.Theme);
        // the steps of the look (COLOR-01) sit on the root element too, from the first byte; the person's own density wins over the app's
        var steps = look ?? Look.Default;
        h.Set(Attr.DataRadius, Look.Word(steps.Radius)); h.Set(Attr.DataDensity, steps.DensityFor(caller?.Density));
        h.Set(Attr.DataElevation, Look.Word(steps.Elevation)); h.Set(Attr.DataFont, Look.Word(steps.Font));
        h.Set(Attr.DataCards, Look.Word(steps.Cards)); h.Set(Attr.DataLists, Look.Word(steps.Lists));     // the default variants of cards and lists (decision 387)
        if (steps.Side == Side.Narrow) h.Set(Attr.DataSide, Look.Word(steps.Side));      // opt-in: written only for an app that names it
        if (steps.Hover == Hover.Strong) h.Set(Attr.DataHover, Look.Word(steps.Hover));      // opt-in as well
        // for a person who came through the hub: what counts for them now, so an open window can ask whether that changed (decision 1138, dock.js)
        if (caller is { Hub: not null }) h.Set(Attr.Data("look"), string.Join('|', caller.Language, caller.Theme, caller.Accent, caller.Density, caller.Zone));
        h.Open(Tag.Head);
        h.Open(Tag.Meta); h.Set(Attr.Charset, "utf-8");
        h.Open(Tag.Meta); h.Set(Attr.NameOf, "viewport"); h.Set(Attr.Content, (keyboardResizes, appTouch) switch
        {
            (false, false) => "width=device-width, initial-scale=1",
            (true, false) => "width=device-width, initial-scale=1, interactive-widget=resizes-content",
            (false, true) => "width=device-width, initial-scale=1, maximum-scale=1, user-scalable=no",
            (true, true) => "width=device-width, initial-scale=1, interactive-widget=resizes-content, maximum-scale=1, user-scalable=no",
        });
        // who the page is for (decision 1156): a hash that is no id anywhere else. Person.first.js runs before any other script reads this browser's storage and clears it when another person was here
        if (person is not null && assets.Has("c/Person.first.js"))
        {
            h.Open(Tag.Meta); h.Set(Attr.NameOf, "base-person"); h.Set(Attr.Content, person);
            h.Open(Tag.Script); h.Set(Attr.Src, assets.Url("c/Person.first.js")); h.Close(Tag.Script);
        }
        // light or dark before the first stylesheet is there: without it the browser draws the empty page white, a white flash between two pages of a dark app. The scheme the page is fixed to, else the one of the device
        h.Open(Tag.Meta); h.Set(Attr.NameOf, "color-scheme"); h.Set(Attr.Content, scheme is "light" or "dark" ? scheme : caller?.Theme is "light" or "dark" ? caller.Theme : "light dark");
        // the nonce of a page that declared StyleNonce, for its script to read (SEC-02); no other page has the element
        if (styleNonce is not null) { h.Open(Tag.Meta); h.Set(Attr.NameOf, "style-nonce"); h.Set(Attr.Content, styleNonce); }
        // an app that opted in to the dock (decision 475) names the origin of the desk that frames it, taken from its own settings by the server (the one it allows in frame-ancestors), never from a request; dock.js posts to that origin only
        if (deskOrigin is not null) { h.Open(Tag.Meta); h.Set(Attr.NameOf, "base-desk"); h.Set(Attr.Content, deskOrigin); if (deskBackOnly) h.Set(Attr.Data("only"), "back"); }
        h.Open(Tag.Title);
        if (titleKey is not null) h.T(titleKey); else if (titleText is not null) h.Text(titleText);
        if (appName is not null) { if (titleKey is not null || titleText is not null) h.Text(" · "); h.Text(appName); }
        h.Close(Tag.Title);
        if (icons is not null)
        {
            // on every page, the sign-in and a refusal too: the picture of the tab and of a phone's home screen, each address with the mark of its bytes (decision 1173). The svg for browsers that take it, the png and the ico for the others
            h.Open(Tag.Link); h.Set(Attr.Rel, "icon"); h.Set(Attr.Type, "image/svg+xml"); h.Set(Attr.Href, icons.Svg);
            h.Open(Tag.Link); h.Set(Attr.Rel, "icon"); h.Set(Attr.Type, "image/png"); h.Set(Attr.Sizes, "32x32"); h.Set(Attr.Href, icons.Png);
            h.Open(Tag.Link); h.Set(Attr.Rel, "icon"); h.Set(Attr.Sizes, "48x48"); h.Set(Attr.Href, icons.Ico);
            h.Open(Tag.Link); h.Set(Attr.Rel, "apple-touch-icon"); h.Set(Attr.Href, icons.Apple);
            // the bar over the window of an installed app and a phone's status bar have the colour of the page below them; the manifest knows only one colour, so a dark app stood under a white bar
            var fixedTo = scheme is "light" or "dark" ? scheme : caller?.Theme;
            foreach (var dark in new[] { false, true })
            {
                h.Open(Tag.Meta); h.Set(Attr.NameOf, "theme-color"); h.Set(Attr.Media, dark ? "(prefers-color-scheme: dark)" : "(prefers-color-scheme: light)");
                h.Set(Attr.Content, fixedTo switch { "light" => false, "dark" => true, _ => dark } ? icons.BarDark : icons.BarLight);
            }
        }
        // an installable app (the default) names its manifest and registers its worker with one small module: the only script a page without scripted parts has (1.0 step 6a). Only for a signed-in person's pages.
        if (installable && caller is not null)
        {
            h.Open(Tag.Link); h.Set(Attr.Rel, "manifest"); h.Set(Attr.Href, "/manifest.webmanifest"); h.Set(Attr.Crossorigin, "use-credentials");      // fetched with the cookies: behind a proxy with its own sign-in it is redirected without them
        }
        // the font of the look is asked for at once, with the stylesheets, not only when the first text has been laid out: it is the exact address tokens.css names, so it is fetched once.
        // A font that comes after the first paint moves the text (a sheet at the bottom of a phone moves with its height); crossorigin is needed for a font, even from the same server.
        // only the face the page's look uses (Look.Font); the other two are never fetched
        var fontFile = FontFile(steps.Font);
        if (assets.Has(fontFile))
        {
            h.Open(Tag.Link); h.Set(Attr.Rel, "preload"); h.Set(Attr.As, "font"); h.Set(Attr.Type, "font/woff2"); h.Set(Attr.Crossorigin, "anonymous"); h.Set(Attr.Href, assets.Url(fontFile));
        }
        // decision 996: first of all stylesheets, so its layer of touch-action is the lowest of all and every part with a touch-action of its own keeps it
        if (appTouch) Style(ref h, assets, "c/AppTouch.css");
        foreach (var file in Always) Style(ref h, assets, file);
        // a part that names a file the build does not have is a mistake of the code: it stops here, not in the browser as a 404
        foreach (var file in uses.Files) if (!assets.Has(file)) throw new InvalidOperationException($"A part of the page uses the file '{file}', which is not in the build.");
        // the parts linked on use (decision 1083) stand right behind the base's files, in the order of kit.parts: they are its layer legacy
        foreach (var file in assets.Parts.Files) if (uses.Files.Contains(file)) Style(ref h, assets, file);
        // the order of the cascade: the base's files, the files of the parts the page used, the app's stylesheet, then the files of the page itself (a later one may refine an earlier one)
        foreach (var file in uses.Files) if (IsStyle(file) && !IsPageFile(file) && !KitCss.AfterApp.Contains(file) && !assets.Parts.Files.Contains(file)) Style(ref h, assets, file);
        if (assets.Has("app.css")) Style(ref h, assets, "app.css");
        // the views that override the app's frame around them (KitCss.AfterApp, decision 972)
        foreach (var file in uses.Files) if (KitCss.AfterApp.Contains(file)) Style(ref h, assets, file);
        foreach (var file in uses.Files) if (IsStyle(file) && IsPageFile(file)) Style(ref h, assets, file);
        if (AccentFile(caller?.Accent) is { } accent)
        {
            h.Open(Tag.Link); h.Set(Attr.Rel, "stylesheet"); h.Set(Attr.Href, "/accent/" + accent + ".css");
        }
        // the mark of a pull to refresh (decision 1132): a page that names a desk may stand in the phone shell's frame, where dock.js loads FramePull.js
        if (deskOrigin is not null && assets.Has("dock.js")) Style(ref h, assets, "c/FramePull.css");
        // the look of the printed page (decision 951), last, so it wins on paper. Its rules stand in "@media print" and the file is linked like the others (decision 1086): with media="print" it arrived after the first
        // paint, and the browser then laid the page out again with the font that had come meanwhile
        if (assets.Has("print.css")) Style(ref h, assets, "print.css");
        // the modules last: a module is deferred by the browser anyway, and a page that used no scripted part links none (CODE-06, PAGE-01)
        if (deskOrigin is not null && assets.Has("dock.js")) { h.Open(Tag.Script); h.Set(Attr.Type, "module"); h.Set(Attr.Src, assets.Url("dock.js")); h.Close(Tag.Script); }      // first, so the page's own modules find baseDock
        if (appTouch) { h.Open(Tag.Script); h.Set(Attr.Type, "module"); h.Set(Attr.Src, assets.Url("c/AppTouch.js")); h.Close(Tag.Script); }
        // a live region keeps a copy of the markup the server wrote, so its module runs before any other changes it (module scripts run in the order they are linked)
        foreach (var file in uses.Files.OrderByDescending(static f => f == "c/LiveRegion.js"))
            if (file.EndsWith(".js", StringComparison.Ordinal))
            {
                // a "*.first.js" file is a classic script that the head waits for: it must have run before the first paint (SplitList: the list stands where it was); everything else is a module
                h.Open(Tag.Script); if (!file.EndsWith(".first.js", StringComparison.Ordinal)) h.Set(Attr.Type, "module"); h.Set(Attr.Src, assets.Url(file)); h.Close(Tag.Script);
            }
        if (installable && caller is not null)
        {
            // the module only registers /sw.js; a new version needs no click (decision 742)
            h.Open(Tag.Script); h.Set(Attr.Type, "module"); h.Set(Attr.Src, assets.Url("pwa.js")); h.Close(Tag.Script);
        }
        h.Close(Tag.Head);
    }

    /// <summary>The name of the header that lists the stylesheets of the parts an answer holds (addresses, comma separated).</summary>
    public const string StylesHeader = "X-Base-Styles";

    /// <summary>The name of the header that lists the scripts of the parts an answer holds (addresses, comma separated).</summary>
    public const string ScriptsHeader = "X-Base-Scripts";

    /// <summary>
    /// A part that arrives after the page (a deferred part, a swap, a stream, a dialog fetched by script) brings its stylesheets: the answer names them in this header, and the script of the part waits for them before it
    /// shows the part (<c>styled()</c> in dom.js), so nothing ever appears without its look. A file the page has linked is not linked twice (the script looks), a page that holds the part itself links it in its head.
    /// </summary>
    public static void WriteStylesHeader(HttpResponse response, Assets assets, PageUses uses)
    {
        string? list = null;
        // the parts linked on use first and in the order of kit.parts, as a page's head has them
        foreach (var file in assets.Parts.Files.Where(uses.Files.Contains).Concat(uses.Files.Where(f => !assets.Parts.Files.Contains(f))))
            if (IsStyle(file) && assets.Has(file)) list = list is null ? assets.Url(file) : list + "," + assets.Url(file);
        if (list is not null) response.Headers[StylesHeader] = list;
        // its modules too: a part the page did not hold (a button of a dialog that copies) would otherwise never start. Not a "*.first.js" file: that runs before the first paint or not at all
        string? scripts = null;
        foreach (var file in uses.Files)
            if (file.EndsWith(".js", StringComparison.Ordinal) && !file.EndsWith(".first.js", StringComparison.Ordinal) && assets.Has(file)) scripts = scripts is null ? assets.Url(file) : scripts + "," + assets.Url(file);
        if (scripts is not null) response.Headers[ScriptsHeader] = scripts;
    }

    private static bool IsStyle(string file) => file.EndsWith(".css", StringComparison.Ordinal);

    /// <summary>The file of a page of the app (<c>p/ItemsPage.css</c>): it comes after the app's own stylesheet.</summary>
    private static bool IsPageFile(string file) => file.StartsWith("p/", StringComparison.Ordinal);

    private static void Style(ref Html h, Assets assets, string file)
    {
        h.Open(Tag.Link); h.Set(Attr.Rel, "stylesheet"); h.Set(Attr.Href, assets.Url(file));
    }
}
