using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Base.Web;

/// <summary>
/// The installable frame of every app, made from <see cref="BaseAppOptions"/> and served by the base (0.4): <c>/manifest.webmanifest</c>, the icons
/// (<c>/icon.svg</c>, <c>/icon-maskable.svg</c>, PNGs for 192, 512, maskable 512, the apple-touch-icon, the one-colour badge of a notification and a small one as <c>/favicon.ico</c>) and <c>/sw.js</c>. A file of the same name in the
/// app's own <c>wwwroot</c> wins: the base then maps no endpoint for that path, so the static files serve it (an endpoint would be chosen before them).
/// An app with its own artwork or worker keeps it. Anonymous, nothing private in any of them.
/// </summary>
internal static class Pwa
{
    public static void Check(BaseAppOptions o)
    {
        if (o.AccentColor is { } c && !Regex.IsMatch(c, "^#[0-9a-fA-F]{6}$")) throw new InvalidOperationException("AccentColor is a colour written #rrggbb.");
    }

    /// <summary>The worker of an app (see <see cref="PagesWorker"/>).</summary>
    public sealed record PagesParts(Func<string> Worker);

    public static void MapPwa(this IEndpointRouteBuilder app, AppInfo info, BaseAppOptions options, PagesParts pages, AppIconFiles icons)
    {
        var page = PageColour(options, dark: false);
        var files = new Dictionary<string, (string Type, Lazy<byte[]> Bytes)>(icons.Files, StringComparer.Ordinal)
        {
            ["/sw.js"] = ("text/javascript; charset=utf-8", new(() => Encoding.UTF8.GetBytes(pages.Worker()))),
        };
        foreach (var sample in Catalogue.CatalogueSamplePages.All)      // the made-up pages of the catalogue's document examples (nothing real, anonymous like the icons)
            files[Catalogue.CatalogueSamplePages.Path(sample.Name)] = ("image/svg+xml", new(() => Catalogue.CatalogueSamplePages.Read(sample.Name)!));
        if (options.AppPictures)      // opt-in: the picture of every embedded set, one fixed address each (an unknown id has no route)
            foreach (var id in AppIcons.Ids) files[AppPictures.PathOf(id)] = ("image/svg+xml", new(() => AppIcons.Read(id, "/icon.svg")));
        var own = app.ServiceProvider.GetRequiredService<IWebHostEnvironment>().WebRootFileProvider;
        // decision 1092: Chrome (144 and newer) never looks at an icon again whose address is the same, so the address in the manifest carries the picture's own mark: Chrome then offers the new icon in the three dots of the installed app, and the person says yes to it
        string Stamp(string path) => icons.Stamped(path);
        files["/manifest.webmanifest"] = ("application/manifest+json; charset=utf-8", new(() => Encoding.UTF8.GetBytes(Manifest(info, options, page, stamp: Stamp))));
        foreach (var (path, (type, bytes)) in files.Where(f => !own.GetFileInfo(f.Key).Exists))
        {
            // decision 994: an app with a name per language has one manifest per language of the request (the browser sends no cookie for it, so its Accept-Language); the ETag is that language's, Vary tells a cache
            var perLanguage = path == "/manifest.webmanifest" && options.LocalName is not null ? new ConcurrentDictionary<string, byte[]>(StringComparer.Ordinal) : null;
            app.MapGet(path, (HttpContext ctx) =>
            {
                byte[] data;
                if (perLanguage is null) data = bytes.Value;
                else
                {
                    var language = ctx.RequestServices.GetRequiredService<Base.Ui.TextCatalog>().For(null, ctx.Request.Headers.AcceptLanguage).Language;
                    data = perLanguage.GetOrAdd(language, l => Encoding.UTF8.GetBytes(Manifest(info, options, page, l, Stamp)));
                    ctx.Response.Headers.Vary = "Accept-Language";
                }
                var etag = "\"" + Convert.ToHexStringLower(SHA256.HashData(data))[..20] + "\"";
                ctx.Response.Headers.ETag = etag;
                ctx.Response.Headers.CacheControl = "no-cache";                  // the browser asks every time (ETag), so an update arrives at once
                if (ctx.Request.Headers.IfNoneMatch == etag) return Results.StatusCode(StatusCodes.Status304NotModified);
                return Results.Bytes(data, type);
            }).ExcludeFromDescription();
        }
    }

    // ---------- colours ----------

    /// <summary>The colour of the app: its own, or the light-scheme accent of tokens.css for its hue.</summary>
    public static (double R, double G, double B) Accent(BaseAppOptions o) => o.AccentColor is { } hex ? Parse(hex) : FromOklch(0.483, 0.15, o.AccentHue);

    /// <summary>The page of the app (<c>--bg</c> of tokens.css): the start picture of an installed app and the bar over its window.</summary>
    public static (double R, double G, double B) PageColour(BaseAppOptions o, bool dark)
    {
        var (_, c, hue) = ToOklch(Accent(o));
        return dark ? FromOklch(0.115, Math.Min(c, 0.01), hue) : FromOklch(0.997, Math.Min(c, 0.003), hue);
    }

    /// <summary>The two colours of a drawn picture, from its upper to its lower edge: light and strong like the family's pictures, whatever the app's own colour is; an app without a colour gets a grey one.</summary>
    public static Ink InkOf((double R, double G, double B) accent)
    {
        var (_, c, hue) = ToOklch(accent);
        return c < 0.03 ? new(FromOklch(0.64, 0.01, hue), FromOklch(0.45, 0.01, hue)) : new(FromOklch(0.74, 0.135, hue), FromOklch(0.58, 0.17, hue));
    }

    /// <summary>The same for an app of another address, of which the desk knows the hue or nothing.</summary>
    public static Ink InkOfHue(int? hue) => InkOf(hue is { } h ? FromOklch(0.483, 0.15, h) : FromOklch(0.483, 0, 0));

    public readonly record struct Ink((double R, double G, double B) Top, (double R, double G, double B) Low);

    public static string Hex((double R, double G, double B) c) => $"#{Byte(c.R):x2}{Byte(c.G):x2}{Byte(c.B):x2}";
    private static int Byte(double v) => (int)Math.Round(Math.Clamp(v, 0, 1) * 255);
    private static (double, double, double) Parse(string hex) =>
        (int.Parse(hex.AsSpan(1, 2), NumberStyles.HexNumber) / 255.0, int.Parse(hex.AsSpan(3, 2), NumberStyles.HexNumber) / 255.0, int.Parse(hex.AsSpan(5, 2), NumberStyles.HexNumber) / 255.0);
    private static double Lin(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    private static double Gamma(double c) => c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055;

    private static (double L, double C, double H) ToOklch((double R, double G, double B) c)
    {
        double r = Lin(c.R), g = Lin(c.G), b = Lin(c.B);
        var l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        var m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        var s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
        double L = 0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s;
        double A = 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s;
        double B = 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s;
        var h = Math.Atan2(B, A) * 180 / Math.PI;
        return (L, Math.Sqrt(A * A + B * B), h < 0 ? h + 360 : h);
    }

    /// <summary>oklch to sRGB; a colour outside the screen gamut loses chroma until it fits.</summary>
    public static (double R, double G, double B) FromOklch(double L, double C, double H)
    {
        for (var i = 0; i < 40; i++)
        {
            var a = C * Math.Cos(H * Math.PI / 180);
            var b = C * Math.Sin(H * Math.PI / 180);
            var l = Math.Pow(L + 0.3963377774 * a + 0.2158037573 * b, 3);
            var m = Math.Pow(L - 0.1055613458 * a - 0.0638541728 * b, 3);
            var s = Math.Pow(L - 0.0894841775 * a - 1.2914855480 * b, 3);
            double r = 4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s;
            double g = -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s;
            double bl = -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s;
            const double eps = 0.0005;
            if (r is >= -eps and <= 1 + eps && g is >= -eps and <= 1 + eps && bl is >= -eps and <= 1 + eps || C < 1e-4)
                return (Gamma(Math.Clamp(r, 0, 1)), Gamma(Math.Clamp(g, 0, 1)), Gamma(Math.Clamp(bl, 0, 1)));
            C *= 0.92;
        }
        return (Gamma(L), Gamma(L), Gamma(L));
    }

    // ---------- manifest ----------

    public static string Manifest(AppInfo info, BaseAppOptions o, (double R, double G, double B) page, string? language = null, Func<string, string>? stamp = null)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            var german = o.Description?.De is { Length: > 0 };
            var local = language is not null && o.LocalName is not null;
            var name = local ? o.NameFor(language!) : o.Name;
            w.WriteStartObject();
            w.WriteString("id", "/");
            w.WriteString("name", name);
            w.WriteString("short_name", ShortName(name));
            w.WriteString("description", local ? o.Description?.For(language!) ?? name : (german ? o.Description!.De : o.Description?.En) ?? o.Name);
            w.WriteString("lang", local ? language : german || o.Description is null ? "de" : "en");
            w.WriteString("start_url", o.Start);
            w.WriteString("scope", "/");
            w.WriteString("display", "standalone");
            w.WriteString("background_color", Hex(page));                         // the splash: the page colour with the icon on it
            w.WriteString("theme_color", Hex(page));
            if (Base.Ui.IconSprite.Has(o.Icon)) w.WriteString("base_symbol", o.Icon);       // the app's own glyph name, for the themed icon of a desk that lists it (KIT-04, decision 468)
            if (o.Dock) w.WriteBoolean("base_dock", true);                                  // the app sends sub-items to the dock of a desk that lists it (decision 475); written only when declared
            w.WriteStartArray("icons");
            foreach (var (src, sizes, type, purpose) in new[]
            {
                ("/icon-192.png", "192x192", "image/png", "any"), ("/icon-512.png", "512x512", "image/png", "any"),
                ("/icon-maskable-512.png", "512x512", "image/png", "maskable"), ("/icon.svg", "any", "image/svg+xml", "any"), ("/icon-badge-96.png", "96x96", "image/png", "monochrome"),      // the one-colour sign, for what a phone draws in its own colour
            })
            {
                w.WriteStartObject();
                w.WriteString("src", stamp?.Invoke(src) ?? src); w.WriteString("sizes", sizes); w.WriteString("type", type); w.WriteString("purpose", purpose);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    /// <summary>What fits under an icon: the name when it is short, else its first word, else its first 12 characters.</summary>
    public static string ShortName(string name)
    {
        if (name.Length <= 12) return name;
        var first = name.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        return first.Length <= 12 ? first : first[..12];
    }

    // ---------- the worker and the page without a network ----------

    /// <summary>
    /// The worker of an app of pages (SEC-08): it takes the phone push and nothing else. It has no fetch handler and no routes, so no page and no file ever goes through it, and it keeps nothing (decision 1081): the browser asks the
    /// server itself, as for any web page. A worker of an older version is replaced at once (742): its routes end with it and what it kept is deleted.
    /// </summary>
    public static string PagesWorker(AppInfo info)
    {
        string Json(string x) => JsonSerializer.Serialize(x);
        return $$"""
            /* Service worker of {{info.Name}} (made by the base): it shows the phone push. It answers no request and keeps nothing (decision 1081). */
            self.addEventListener('install', () => self.skipWaiting());
            self.addEventListener('activate', (e) => {
              // what an older worker left behind: its kept files and its navigation preload
              const ahead = self.registration.navigationPreload;
              e.waitUntil(Promise.all([ahead ? ahead.disable().catch(() => {}) : null, caches.keys().then((keys) => Promise.all(keys.map((k) => caches.delete(k))))]).then(() => self.clients.claim()));
            });

            // The phone push (decision 403): a message of the server is shown as a notification, always (a browser wants one for every push). What it holds is plain text cut short (invisible and control characters become blanks), and the
            // link is a path of THIS site only: another origin, a "//host" or a script address is not followed, the person lands on the list of notifications instead. The click brings a window of this site forward or opens one.
            // The picture (decision 1089): a message about another app carries only that app's id, never an address; an id of the strict form becomes this site's icon door, anything else the own icon. A door that answers 404 or 401
            // (signed out, app gone) or a redirect to something that is no picture does not stop the message: the browser drops the picture and shows the rest (Notifications API, "fetch steps" for images).
            const APP = {{Json(info.Name)}};
            const LIST = '{{Base.Ui.Bell.Address}}';
            const plain = (x, n) => String(x == null ? '' : x).replace(/[\u0000-\u001f\u007f-\u009f\u00ad\u061c\u200b-\u200f\u2028-\u202e\u2060-\u2069\ufeff]/g, ' ').replace(/\s+/g, ' ').trim().slice(0, n);
            const here = (u) => {
              if (typeof u !== 'string' || !u) return LIST;
              try { const x = new URL(u, self.location.origin); return x.origin === self.location.origin ? x.pathname + x.search + x.hash : LIST; } catch { return LIST; }
            };
            const ID = /^[a-z0-9-]{1,64}$/;
            const picture = (id) => (typeof id === 'string' && ID.test(id) ? '/desk/icons/' + id + '.png' : '/icon-192.png');
            self.addEventListener('push', (e) => {
              let m = null;
              try { m = e.data ? e.data.json() : null; } catch { m = null; }
              if (!m || typeof m !== 'object') m = {};
              e.waitUntil(self.registration.showNotification(plain(m.t, 100) || APP, { body: plain(m.b, 300), tag: plain(m.g, 60) || 'push', icon: picture(m.a), badge: '/icon-badge-96.png', data: { u: here(m.u) } }));
            });
            self.addEventListener('notificationclick', (e) => {
              e.notification.close();
              const url = here(e.notification.data && e.notification.data.u);
              e.waitUntil(self.clients.matchAll({ type: 'window', includeUncontrolled: true }).then((list) => {
                const open = list.find((c) => new URL(c.url).origin === self.location.origin);
                if (!open) return self.clients.openWindow(url);
                return open.focus().then((c) => (c && 'navigate' in c ? c.navigate(url) : c)).catch(() => self.clients.openWindow(url));
              }));
            });

            """;
    }

    // ---------- the mark ----------

    /// <summary>The drawing of the app's icon: the parts of its glyph in the icon file of the base (a 24 px grid, strokes of 2); the icon "grid" when the name is not there.</summary>
    public static string Glyph(string name) =>
        Base.Ui.IconSprite.Glyph(name) ?? Base.Ui.IconSprite.Glyph("grid") ?? "<circle cx=\"12\" cy=\"12\" r=\"7\"/>";

    /// <summary>
    /// The drawn icon in the look of the family's pictures: the mark in the app's colour on a tile of light glass, a dark one where the device is dark. An app whose picture nobody has drawn yet looks like the others beside it.
    /// <see cref="Raster.Kind.Mark"/>: the mark alone, as large as it goes, for the tab of a browser.
    /// </summary>
    public static string Svg(string glyph, Ink ink, Raster.Kind kind)
    {
        var scale = 512 * Raster.Fraction(kind) / 24;
        var at = (512 - 24 * scale) / 2;
        var f = (double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        // the gradient runs over the whole drawing (userSpaceOnUse on the glyph's grid): over each part's own box a straight line has none and vanishes
        var defs = $"<defs><linearGradient id=\"m\" gradientUnits=\"userSpaceOnUse\" x1=\"12\" y1=\"2\" x2=\"12\" y2=\"22\"><stop stop-color=\"{Hex(ink.Top)}\"/><stop offset=\"1\" stop-color=\"{Hex(ink.Low)}\"/></linearGradient>"
                 + "<linearGradient id=\"t\" x1=\"0\" y1=\"0\" x2=\".76\" y2=\"1\"><stop stop-color=\"var(--a)\"/><stop offset=\".5\" stop-color=\"var(--b)\"/><stop offset=\"1\" stop-color=\"var(--c)\"/></linearGradient></defs>";
        var tile = kind switch { Raster.Kind.Mark => "", Raster.Kind.Any => "<rect width=\"512\" height=\"512\" rx=\"116\" fill=\"url(#t)\"/>", _ => "<rect width=\"512\" height=\"512\" fill=\"url(#t)\"/>" };
        string Drawn(double down, string paint, string more) =>
            $"<g class=\"{(more.Length > 0 ? "s" : "m")}\" transform=\"translate({f(at)} {f(at + down)}) scale({f(scale)})\" fill=\"none\" stroke=\"{paint}\" stroke-width=\"2\" stroke-linecap=\"round\" stroke-linejoin=\"round\"{more}>{glyph}</g>";
        // the shadow is the mark again, a little lower and faint: a filter is blurred on an iPhone (decision 992)
        var shadow = kind == Raster.Kind.Mark ? "" : Drawn(18, Hex(ink.Low), " opacity=\".1\"") + Drawn(9, Hex(ink.Low), " opacity=\".16\"");
        return $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 512 512\"><style>svg{{--a:#fff;--b:#f5f6f7;--c:#d6dce1}}@media(prefers-color-scheme:dark){{svg{{--a:#3a4147;--b:#23282d;--c:#171a1c}}}}.d{{fill-rule:evenodd;stroke:none}}.m .d{{fill:url(#m)}}.s .d{{fill:{Hex(ink.Low)}}}</style>"
             + defs + tile + shadow + Drawn(0, "url(#m)", "") + "</svg>";
    }
}

/// <summary>Draws the glyph into a PNG without any library: shapes are flattened to line pieces, a pixel's coverage comes from its distance to them.</summary>
internal static class Raster
{
    /// <summary>Any: a tile with round corners. Maskable and Apple: a tile to the edge, the phone cuts it. Badge: the mark alone, white on a transparent ground. Mark: the mark alone in its colour, for the tab of a browser.</summary>
    public enum Kind { Any, Maskable, Apple, Badge, Mark }

    /// <summary>How much of the square the mark's grid takes. A maskable icon keeps its mark inside the safe circle (80 % of the width; the drawing itself leaves a free edge of 2 in its 24).</summary>
    public static double Fraction(Kind kind) => kind switch { Kind.Maskable => 0.58, Kind.Badge or Kind.Mark => 1.0, _ => 0.68 };

    public static byte[] Png(int size, string glyph, Pwa.Ink ink, Kind kind)
    {
        var scale = size * Fraction(kind) / 24;
        var at = (size - 24 * scale) / 2;
        var cover = new double[size * size];
        var dist = new float[size * size];
        foreach (var shape in Shapes(glyph))                                       // in the order of the drawing: a shape lies over what came before
        {
            (double X, double Y) Map((double X, double Y) p) => (at + p.X * scale, at + p.Y * scale);
            if (shape.Dot is { } dot)
            {
                var (cx, cy, r) = (at + dot.X * scale, at + dot.Y * scale, dot.R * scale);
                for (var y = Math.Max(0, (int)(cy - r - 2)); y <= Math.Min(size - 1, (int)(cy + r + 2)); y++)
                    for (var x = Math.Max(0, (int)(cx - r - 2)); x <= Math.Min(size - 1, (int)(cx + r + 2)); x++)
                        Paint(cover, y * size + x, shape.Opacity * Math.Clamp(r + 0.5 - Math.Sqrt((x + 0.5 - cx) * (x + 0.5 - cx) + (y + 0.5 - cy) * (y + 0.5 - cy)), 0, 1));
            }
            else if (shape.Rings is { } rings)
                Fill(cover, size, [.. rings.Select(ring => ring.Select(Map).ToList())], shape.Opacity);
            else
            {
                var r = shape.Width / 2 * scale;
                var pts = shape.Points.Select(Map).ToList();
                Array.Fill(dist, float.MaxValue);
                for (var i = 0; i + 1 < pts.Count; i++) Segment(dist, size, pts[i], pts[i + 1], r);
                for (var i = 0; i < dist.Length; i++) Paint(cover, i, shape.Opacity * Math.Clamp(r + 0.5 - dist[i], 0, 1));
            }
        }

        var tile = kind is not (Kind.Badge or Kind.Mark);
        var shade = tile ? Soft(cover, size, Math.Max(1, size / 64), Math.Max(1, size * 14 / 512)) : [];
        var radius = kind == Kind.Any ? size * 116 / 512.0 : 0;                    // only the plain icon has rounded corners; a mask or the phone rounds the others
        var raw = new byte[size * (size * 4 + 1)];
        for (var y = 0; y < size; y++)
        {
            raw[y * (size * 4 + 1)] = 0;
            var down = Math.Clamp((y + 0.5 - at) / (24 * scale), 0, 1);
            var mark = Mix(ink.Top, ink.Low, down);
            for (var x = 0; x < size; x++)
            {
                var c = Math.Min(cover[y * size + x], 1);
                var o = y * (size * 4 + 1) + 1 + x * 4;
                if (kind == Kind.Badge) { raw[o] = raw[o + 1] = raw[o + 2] = 255; raw[o + 3] = Q(c); continue; }
                if (kind == Kind.Mark) { raw[o] = Q(mark.R); raw[o + 1] = Q(mark.G); raw[o + 2] = Q(mark.B); raw[o + 3] = Q(c); continue; }
                var across = Math.Clamp((0.76 * (x + 0.5) + (y + 0.5)) / (size * 1.76), 0, 1);
                var ground = across < 0.5 ? Mix(TileTop, TileMiddle, across * 2) : Mix(TileMiddle, TileLow, across * 2 - 1);
                var seen = Mix(Mix(ground, ink.Low, 0.34 * shade[y * size + x]), mark, c);
                raw[o] = Q(seen.R); raw[o + 1] = Q(seen.G); raw[o + 2] = Q(seen.B);
                raw[o + 3] = Q(radius == 0 ? 1.0 : Inside(x + 0.5, y + 0.5, size, radius));
            }
        }
        return Encode(size, raw);
    }

    // the light glass of the family's tiles (the light half of Pwa.Svg; a PNG has one scheme)
    private static readonly (double R, double G, double B) TileTop = (1, 1, 1), TileMiddle = (0.961, 0.965, 0.969), TileLow = (0.839, 0.863, 0.882);

    private static (double R, double G, double B) Mix((double R, double G, double B) a, (double R, double G, double B) b, double t) => (a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);

    /// <summary>The soft shadow of the mark: its cover moved down and averaged twice over a small square.</summary>
    private static double[] Soft(double[] cover, int size, int reach, int down)
    {
        var from = new double[size * size];
        for (var y = down; y < size; y++) for (var x = 0; x < size; x++) from[y * size + x] = Math.Min(cover[(y - down) * size + x], 1);
        for (var round = 0; round < 2; round++)
            foreach (var step in new[] { 1, size })
            {
                var to = new double[from.Length];
                for (var line = 0; line < size; line++)
                {
                    var start = step == 1 ? line * size : line;
                    double sum = 0;
                    for (var i = -reach; i < size; i++)
                    {
                        if (i + reach < size) sum += from[start + (i + reach) * step];
                        if (i - reach - 1 >= 0) sum -= from[start + (i - reach - 1) * step];
                        if (i >= 0) to[start + i * step] = sum / (2 * reach + 1);
                    }
                }
                from = to;
            }
        return from;
    }

    private static void Paint(double[] cover, int i, double a) => cover[i] += (1 - cover[i]) * a;

    // A filled area, even-odd over all its rings: four lines per pixel row, each cut exactly, so the edges are smooth.
    private static void Fill(double[] cover, int size, List<List<(double X, double Y)>> rings, double opacity)
    {
        var row = new double[size];
        var cuts = new List<double>();
        for (var y = 0; y < size; y++)
        {
            Array.Clear(row);
            for (var k = 0; k < 4; k++)
            {
                var sy = y + (k + 0.5) / 4;
                cuts.Clear();
                foreach (var ring in rings)
                    for (var i = 0; i < ring.Count; i++)
                    {
                        var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
                        if ((a.Y <= sy) != (b.Y <= sy)) cuts.Add(a.X + (sy - a.Y) / (b.Y - a.Y) * (b.X - a.X));
                    }
                cuts.Sort();
                for (var i = 0; i + 1 < cuts.Count; i += 2)
                    for (var x = Math.Max(0, (int)cuts[i]); x < size && x < cuts[i + 1]; x++)
                        row[x] += Math.Max(0, Math.Min(x + 1, cuts[i + 1]) - Math.Max(x, cuts[i])) / 4;
            }
            for (var x = 0; x < size; x++) Paint(cover, y * size + x, opacity * Math.Min(row[x], 1));
        }
    }

    private static byte Q(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);

    /// <summary>Coverage of a rounded square of the given corner radius at a pixel centre.</summary>
    private static double Inside(double x, double y, int size, double r)
    {
        var dx = Math.Abs(x - size / 2.0) - (size / 2.0 - r);
        var dy = Math.Abs(y - size / 2.0) - (size / 2.0 - r);
        var d = Math.Sqrt(Math.Max(dx, 0) * Math.Max(dx, 0) + Math.Max(dy, 0) * Math.Max(dy, 0)) + Math.Min(Math.Max(dx, dy), 0) - r;
        return Math.Clamp(0.5 - d, 0, 1);
    }

    private static void Segment(float[] dist, int size, (double X, double Y) a, (double X, double Y) b, double r)
    {
        int x0 = Math.Max(0, (int)(Math.Min(a.X, b.X) - r - 2)), x1 = Math.Min(size - 1, (int)(Math.Max(a.X, b.X) + r + 2));
        int y0 = Math.Max(0, (int)(Math.Min(a.Y, b.Y) - r - 2)), y1 = Math.Min(size - 1, (int)(Math.Max(a.Y, b.Y) + r + 2));
        double vx = b.X - a.X, vy = b.Y - a.Y, len2 = vx * vx + vy * vy;
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
            {
                double px = x + 0.5 - a.X, py = y + 0.5 - a.Y;
                var t = len2 == 0 ? 0 : Math.Clamp((px * vx + py * vy) / len2, 0, 1);
                var dx = px - t * vx; var dy = py - t * vy;
                var d = (float)Math.Sqrt(dx * dx + dy * dy);
                if (d < dist[y * size + x]) dist[y * size + x] = d;
            }
    }

    // ---------- shapes of a glyph ----------

    public sealed record Shape(List<(double X, double Y)> Points, (double X, double Y, double R)? Dot = null)
    {
        /// <summary>A filled area: its rings; null for a line.</summary>
        public List<List<(double X, double Y)>>? Rings { get; init; }
        public double Width { get; init; } = 2;
        public double Opacity { get; init; } = 1;
    }

    private static readonly Regex Element = new(@"<(?<tag>path|circle|ellipse|rect)\b(?<attrs>[^>]*?)/?>", RegexOptions.Compiled);
    private static readonly Regex Attribute = new(@"(?<k>[a-z-]+)=""(?<v>[^""]*)""", RegexOptions.Compiled);

    public static IEnumerable<Shape> Shapes(string glyph)
    {
        foreach (Match m in Element.Matches(glyph))
        {
            var a = Attribute.Matches(m.Groups["attrs"].Value).ToDictionary(x => x.Groups["k"].Value, x => x.Groups["v"].Value);
            double N(string k, double d = 0) => a.TryGetValue(k, out var v) ? double.Parse(v, CultureInfo.InvariantCulture) : d;
            var dot = a.TryGetValue("class", out var cls) && cls.Contains('d');
            var (width, opacity) = (N("stroke-width", 2), N("opacity", 1));
            switch (m.Groups["tag"].Value)
            {
                case "path":
                    var rings = Flatten(a.GetValueOrDefault("d", ""));
                    if (dot) yield return new Shape([]) { Rings = rings, Opacity = opacity };
                    else foreach (var sub in rings) yield return new Shape(sub) { Width = width, Opacity = opacity };
                    break;
                case "circle" when dot:
                    yield return new Shape([], (N("cx"), N("cy"), N("r")));
                    break;
                case "circle":
                    yield return new Shape(Ellipse(N("cx"), N("cy"), N("r"), N("r")));
                    break;
                case "ellipse":
                    yield return new Shape(Ellipse(N("cx"), N("cy"), N("rx"), N("ry")));
                    break;
                case "rect":
                    yield return new Shape(Rect(N("x"), N("y"), N("width"), N("height"), N("rx", N("ry"))));
                    break;
            }
        }
    }

    private static List<(double X, double Y)> Ellipse(double cx, double cy, double rx, double ry) =>
        [.. Enumerable.Range(0, 97).Select(i => (cx + rx * Math.Cos(i * Math.PI / 48), cy + ry * Math.Sin(i * Math.PI / 48)))];

    private static List<(double X, double Y)> Rect(double x, double y, double w, double h, double r)
    {
        r = Math.Min(r, Math.Min(w, h) / 2);
        var pts = new List<(double, double)>();
        void Corner(double cx, double cy, double from) { for (var i = 0; i <= 8; i++) { var t = (from + i * 10) * Math.PI / 180; pts.Add((cx + r * Math.Cos(t), cy + r * Math.Sin(t))); } }
        Corner(x + w - r, y + h - r, 0); Corner(x + r, y + h - r, 90); Corner(x + r, y + r, 180); Corner(x + w - r, y + r, 270);
        pts.Add(pts[0]);
        return pts;
    }

    /// <summary>An SVG path as polylines. Handles M L H V C S Q A Z in both cases (all that the icon file uses).</summary>
    public static List<List<(double X, double Y)>> Flatten(string d)
    {
        var result = new List<List<(double X, double Y)>>();
        List<(double X, double Y)>? cur = null;
        double x = 0, y = 0, sx = 0, sy = 0, cpx = 0, cpy = 0;
        char cmd = ' ', prev = ' ';
        var i = 0;
        bool Number(out double v)
        {
            while (i < d.Length && (d[i] is ' ' or ',' or '\n' or '\t')) i++;
            var s = i;
            if (i < d.Length && d[i] is '-' or '+') i++;
            var dot = false;
            while (i < d.Length && (char.IsAsciiDigit(d[i]) || (d[i] == '.' && !dot))) { if (d[i] == '.') dot = true; i++; }
            if (i < d.Length && d[i] is 'e' or 'E') { i++; if (i < d.Length && d[i] is '-' or '+') i++; while (i < d.Length && char.IsAsciiDigit(d[i])) i++; }
            return double.TryParse(d.AsSpan(s, i - s), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        }
        bool Flag(out bool v)
        {
            while (i < d.Length && (d[i] is ' ' or ',')) i++;
            v = i < d.Length && d[i] == '1';
            if (i < d.Length && d[i] is '0' or '1') { i++; return true; }
            return false;
        }

        while (true)
        {
            while (i < d.Length && (d[i] is ' ' or ',' or '\n' or '\t')) i++;
            if (i >= d.Length) break;
            if (char.IsAsciiLetter(d[i])) cmd = d[i++];
            else if (cmd is 'M') cmd = 'L'; else if (cmd is 'm') cmd = 'l';
            var rel = char.IsAsciiLetterLower(cmd);
            var c = char.ToUpperInvariant(cmd);
            if (c == 'Z') { if (cur is not null) { cur.Add((sx, sy)); } x = sx; y = sy; cur = null; prev = cmd; continue; }
            switch (c)
            {
                case 'M':
                    if (!Number(out var mx) || !Number(out var my)) return result;
                    x = rel ? x + mx : mx; y = rel ? y + my : my; sx = x; sy = y;
                    cur = [(x, y)]; result.Add(cur);
                    break;
                case 'L':
                    {
                        if (!Number(out var lx) || !Number(out var ly)) return result;
                        x = rel ? x + lx : lx; y = rel ? y + ly : ly; Begin(); cur!.Add((x, y));
                        break;
                    }
                case 'H':
                    { if (!Number(out var hx)) return result; x = rel ? x + hx : hx; Begin(); cur!.Add((x, y)); break; }
                case 'V':
                    { if (!Number(out var vy)) return result; y = rel ? y + vy : vy; Begin(); cur!.Add((x, y)); break; }
                case 'C' or 'S':
                    {
                        double x1, y1;
                        if (c == 'C')
                        {
                            if (!Number(out x1) || !Number(out y1)) return result;
                            if (rel) { x1 += x; y1 += y; }
                        }
                        else if (char.ToUpperInvariant(prev) is 'C' or 'S') { x1 = 2 * x - cpx; y1 = 2 * y - cpy; }
                        else { x1 = x; y1 = y; }
                        if (!Number(out var x2) || !Number(out var y2) || !Number(out var x3) || !Number(out var y3)) return result;
                        if (rel) { x2 += x; y2 += y; x3 += x; y3 += y; }
                        Begin();
                        for (var s = 1; s <= 20; s++)
                        {
                            var t = s / 20.0; var u = 1 - t;
                            cur!.Add((u * u * u * x + 3 * u * u * t * x1 + 3 * u * t * t * x2 + t * t * t * x3, u * u * u * y + 3 * u * u * t * y1 + 3 * u * t * t * y2 + t * t * t * y3));
                        }
                        cpx = x2; cpy = y2; x = x3; y = y3;
                        break;
                    }
                case 'Q':
                    {
                        if (!Number(out var qx) || !Number(out var qy) || !Number(out var qex) || !Number(out var qey)) return result;
                        if (rel) { qx += x; qy += y; qex += x; qey += y; }
                        Begin();
                        for (var s = 1; s <= 16; s++)
                        {
                            var t = s / 16.0; var u = 1 - t;
                            cur!.Add((u * u * x + 2 * u * t * qx + t * t * qex, u * u * y + 2 * u * t * qy + t * t * qey));
                        }
                        x = qex; y = qey;
                        break;
                    }
                case 'A':
                    {
                        if (!Number(out var rx) || !Number(out var ry) || !Number(out var rot) || !Flag(out var large) || !Flag(out var sweep) || !Number(out var ex) || !Number(out var ey)) return result;
                        if (rel) { ex += x; ey += y; }
                        Begin();
                        Arc(cur!, x, y, rx, ry, rot, large, sweep, ex, ey);
                        x = ex; y = ey;
                        break;
                    }
                default:
                    return result;                                                   // a command the icon file does not use: stop with what we have
            }
            prev = cmd;
            continue;

            void Begin() { if (cur is null) { cur = [(x, y)]; result.Add(cur); } }
        }
        return result;
    }

    // the arc of the SVG specification (F.6.5): from the end points to a centre, then points along it
    private static void Arc(List<(double X, double Y)> pts, double x1, double y1, double rx, double ry, double rotDeg, bool large, bool sweep, double x2, double y2)
    {
        if (rx == 0 || ry == 0 || (x1 == x2 && y1 == y2)) { pts.Add((x2, y2)); return; }
        rx = Math.Abs(rx); ry = Math.Abs(ry);
        var phi = rotDeg * Math.PI / 180; double cosP = Math.Cos(phi), sinP = Math.Sin(phi);
        double dx = (x1 - x2) / 2, dy = (y1 - y2) / 2;
        double x1p = cosP * dx + sinP * dy, y1p = -sinP * dx + cosP * dy;
        var lambda = x1p * x1p / (rx * rx) + y1p * y1p / (ry * ry);
        if (lambda > 1) { var k = Math.Sqrt(lambda); rx *= k; ry *= k; }
        var num = rx * rx * ry * ry - rx * rx * y1p * y1p - ry * ry * x1p * x1p;
        var den = rx * rx * y1p * y1p + ry * ry * x1p * x1p;
        var coef = (large == sweep ? -1 : 1) * Math.Sqrt(Math.Max(0, num / den));
        double cxp = coef * rx * y1p / ry, cyp = -coef * ry * x1p / rx;
        double cx = cosP * cxp - sinP * cyp + (x1 + x2) / 2, cy = sinP * cxp + cosP * cyp + (y1 + y2) / 2;
        double Angle(double ux, double uy, double vx, double vy) => Math.Atan2(ux * vy - uy * vx, ux * vx + uy * vy);
        var theta = Angle(1, 0, (x1p - cxp) / rx, (y1p - cyp) / ry);
        var delta = Angle((x1p - cxp) / rx, (y1p - cyp) / ry, (-x1p - cxp) / rx, (-y1p - cyp) / ry);
        if (!sweep && delta > 0) delta -= 2 * Math.PI; else if (sweep && delta < 0) delta += 2 * Math.PI;
        var steps = Math.Max(4, (int)Math.Ceiling(Math.Abs(delta) / (Math.PI / 24)));
        for (var s = 1; s <= steps; s++)
        {
            var a = theta + delta * s / steps;
            pts.Add((cosP * rx * Math.Cos(a) - sinP * ry * Math.Sin(a) + cx, sinP * rx * Math.Cos(a) + cosP * ry * Math.Sin(a) + cy));
        }
    }

    // ---------- PNG ----------

    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n => { var c = (uint)n; for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; return c; }).ToArray();

    private static byte[] Encode(int size, byte[] scanlines)
    {
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header, size);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), size);
        header[8] = 8; header[9] = 6;                                                  // 8 bits, RGBA
        Chunk(ms, "IHDR", header);
        using (var z = new MemoryStream())
        {
            using (var zlib = new ZLibStream(z, CompressionLevel.SmallestSize, true)) zlib.Write(scanlines);
            Chunk(ms, "IDAT", z.ToArray());
        }
        Chunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        s.Write(len);
        var body = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        s.Write(body);
        var crc = 0xFFFFFFFF;
        foreach (var b in body) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(len, crc ^ 0xFFFFFFFF);
        s.Write(len);
    }
}
