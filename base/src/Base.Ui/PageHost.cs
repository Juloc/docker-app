using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Base.Core;
using Base.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Base.Ui;

/// <summary>The texts of every language, read once at start.</summary>
public sealed class TextCatalog(IReadOnlyDictionary<string, TextSet> sets)
{
    /// <summary>The languages the app offers, de and en first (decision 561).</summary>
    public IReadOnlyList<string> Languages => sets.TryGetValue(Texts.Default, out var d) ? d.Offered : Texts.Languages;

    /// <summary>Whether the app offers this language.</summary>
    public bool Offers(string? language) => language is not null && sets.ContainsKey(language);

    public TextSet For(string? language) => language is not null && sets.TryGetValue(language, out var s) ? s : sets[Texts.Default];

    private volatile string _fallback = Texts.Default;

    /// <summary>The language of a request that names none (no choice, no cookie, no browser language the app offers): the installation's default language (decision 802, the setting <c>lang</c> of the installation), else German, the default of the family.</summary>
    public string Fallback => _fallback;

    /// <summary>Takes over the stored installation setting (a JSON string); null, unreadable or a language the app does not offer means the family's default.</summary>
    public void ApplyDefault(string? json)
    {
        string? chosen = null;
        if (json is not null)
        {
            try { using var doc = System.Text.Json.JsonDocument.Parse(json); chosen = doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.String ? doc.RootElement.GetString() : null; }
            catch (System.Text.Json.JsonException) { /* an unreadable value counts as not set */ }
        }
        _fallback = chosen is not null && sets.ContainsKey(chosen) ? chosen : Texts.Default;
    }

    /// <summary>
    /// The language of a request: the person's own choice when they have one (one of the app's languages), else what the browser asks for (<c>Accept-Language</c>, the highest
    /// weight first), else German, the default of the family. A person who is not signed in (the door) so reads the page in the language of their browser.
    /// </summary>
    public TextSet For(string? language, string? acceptLanguage)
    {
        if (language is not null && sets.TryGetValue(language, out var own)) return own;
        if (string.IsNullOrEmpty(acceptLanguage) || acceptLanguage.Length > 200) return sets[_fallback];
        TextSet? best = null;
        var bestWeight = -1.0;
        foreach (var part in acceptLanguage.Split(','))
        {
            var pieces = part.Split(';', 2, StringSplitOptions.TrimEntries);
            var tag = pieces[0].Split('-')[0].ToLowerInvariant();
            var weight = 1.0;
            if (pieces.Length == 2 && pieces[1].StartsWith("q=", StringComparison.Ordinal) && !double.TryParse(pieces[1][2..], System.Globalization.NumberStyles.Float, CultureInfo.InvariantCulture, out weight)) weight = 0;
            if (weight > bestWeight && weight > 0 && sets.TryGetValue(tag, out var found)) { best = found; bestWeight = weight; }
        }
        return best ?? sets[_fallback];
    }
}

public static class PageHost
{
    /// <summary>
    /// The files of the look that the base makes at start instead of shipping them: <c>swatches.css</c> (the classes of the colour swatches) and <c>zone-flags.css</c> (the flags of the time zones), by the name
    /// a page asks for with <c>h.Use</c>. <see cref="AddUi(IServiceCollection, Assembly[])"/> serves them by itself; a host that serves the look without it (a preview of drafts) takes them from here.
    /// </summary>
    public static IReadOnlyDictionary<string, byte[]> MadeFiles() => new Dictionary<string, byte[]> { [AccentPresets.SwatchFile] = AccentPresets.SwatchCss(), [Flag.ZoneFile] = Flag.ZoneCss() };

    /// <summary>
    /// Registers what pages need: the texts and the files of the base and of the app (read and compressed once, now), and the compression of
    /// pages (Brotli at the fastest level, else gzip). Services come from <c>AddServices</c> of Base.Service.
    /// </summary>
    public static IServiceCollection AddUi(this IServiceCollection services, params Assembly[] appAssemblies) => services.AddUi(Texts.Languages, appAssemblies);

    /// <summary>The same for an app that offers more languages than German and English (decision 561).</summary>
    public static IServiceCollection AddUi(this IServiceCollection services, IReadOnlyList<string> languages, params Assembly[] appAssemblies)
    {
        Assembly[] all = [typeof(Page).Assembly, .. appAssemblies];
        services.AddSingleton(new TextCatalog(Texts.Load(languages, all)));
        services.AddSingleton<InlineParts>();
        services.AddSingleton<BackPlaces>();      // where a post may lead back to (decision 1061)
        services.AddSingleton(new Assets(all, MadeFiles()));
        services.AddSingleton(sp => new ErrorPages(sp.GetRequiredService<TextCatalog>(), sp.GetRequiredService<Assets>(), sp.GetService<ShellInfo>(), sp.GetService<AppId>()));
        services.AddResponseCompression(o =>
        {
            o.Providers.Add<BrotliCompressionProvider>();
            o.Providers.Add<GzipCompressionProvider>();
        });
        services.Configure<BrotliCompressionProviderOptions>(o => o.Level = System.IO.Compression.CompressionLevel.Fastest);
        services.Configure<GzipCompressionProviderOptions>(o => o.Level = System.IO.Compression.CompressionLevel.Fastest);
        return services;
    }

    /// <summary>Maps every class with <see cref="PageAttribute"/> as a plain endpoint (no MVC, no Razor), and the files under the build id.</summary>
    public static IEndpointRouteBuilder MapPages(this IEndpointRouteBuilder endpoints, params Assembly[] assemblies) => endpoints.MapPages(null, assemblies);

    /// <summary>
    /// The same, for the pages and parts whose class <paramref name="include"/> accepts (an app that leaves out some of the base's pages): a page that is not mapped is a 404. Null takes every one.
    /// </summary>
    public static IEndpointRouteBuilder MapPages(this IEndpointRouteBuilder endpoints, Func<Type, bool>? include, params Assembly[] assemblies)
    {
        include ??= static _ => true;
        var given = endpoints;
        endpoints = endpoints.MapGroup("").WithMetadata(BaseEndpoint.Mark);      // what is mapped here is one of base's endpoints
        var sp = endpoints.ServiceProvider;
        sp.VerifyServices();
        var assets = sp.GetRequiredService<Assets>();
        assets.Map(endpoints);
        var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("Base.Ui.Pages");
        var texts = sp.GetRequiredService<TextCatalog>();
        var app = sp.GetRequiredService<AppId>();
        var shell = sp.GetService<ShellInfo>();
        var errors = sp.GetRequiredService<ErrorPages>();
        var inline = sp.GetRequiredService<InlineParts>();
        var backs = sp.GetRequiredService<BackPlaces>();
        MapAccent(endpoints);
        assemblies = [.. assemblies.Distinct()];
        var pageTypes = assemblies.SelectMany(a => a.GetTypes()).Where(t => !t.IsAbstract && t.IsAssignableTo(typeof(Page)) && include(t)).ToList();
        var partTypes = assemblies.SelectMany(a => a.GetTypes()).Where(t => !t.IsAbstract && t.IsAssignableTo(typeof(Part)) && include(t)).ToList();
        CheckRoutes(pageTypes, partTypes);
        // the desk page of the app (decision 503): where a visit to one of its places leads when the app shows its places as windows
        if (DeskPlaces.DeskRoute(pageTypes.Select(t => t.GetCustomAttribute<PageAttribute>()).OfType<PageAttribute>()) is { } deskRoute) sp.GetService<DeskFrames>()?.NoteDeskPath(deskRoute);
        foreach (var type in pageTypes)
        {
            var info = type.GetCustomAttribute<PageAttribute>() ?? throw new InvalidOperationException($"The page {type.Name} has no [Page(route, permission)].");
            var runner = new PageRunner(ActivatorUtilities.CreateFactory(type, Type.EmptyTypes), OwnFiles(assets, type), info, type.GetCustomAttribute<BudgetAttribute>() ?? new BudgetAttribute { IsDefault = true }, assets, texts, app, log, shell, errors, setup: sp.GetService<IShellSetup>(), inline: inline);
            backs.Add(info);
            if (!info.PostOnly) endpoints.MapGet(info.Route, runner.GetAsync).ExcludeFromDescription();
            // a page takes a post only when it overrides Post: any other page answers 405 to it
            if (type.GetMethod(nameof(Page.Post))!.DeclaringType != typeof(Page)) endpoints.MapPost(info.Route, runner.PostAsync).ExcludeFromDescription();
        }
        // a part is a page that answers its component alone (a fragment) when the loader asks, and a small whole page when a person opens its address
        foreach (var type in partTypes)
        {
            var part = type.GetCustomAttribute<PartAttribute>() ?? throw new InvalidOperationException($"The part {type.Name} has no [Part(route, permission)].");
            var make = ActivatorUtilities.CreateFactory(type, Type.EmptyTypes);
            var info = new PageAttribute(part.Route, part.Permission);
            var runner = new PageRunner((sp, _) => new PartPage((Part)make(sp, null)), OwnFiles(assets, type), info, type.GetCustomAttribute<BudgetAttribute>() ?? new BudgetAttribute { IsDefault = true }, assets, texts, app, log, shell, errors, isPart: true, isWidget: type.IsAssignableTo(typeof(Widget)), inline: inline);
            inline.Add(info.Route, runner);
            endpoints.MapGet(info.Route, runner.GetAsync).ExcludeFromDescription();
        }
        return given;
    }

    /// <summary>
    /// A path that two pages or parts answer the same way (a get, or a post) would be a request that cannot be routed: with assemblies of parts (decision 791) it stops the start and names both classes and their assemblies.
    /// </summary>
    internal static void CheckRoutes(IEnumerable<Type> pages, IEnumerable<Type> parts)
    {
        var seen = new Dictionary<(string Method, string Route), Type>();
        void Add(string method, string route, Type type)
        {
            if (!seen.TryAdd((method, route.ToLowerInvariant()), type))
            {
                var first = seen[(method, route.ToLowerInvariant())];
                throw new InvalidOperationException($"The path {route} ({method}) is taken twice: by {first.Name} in {first.Assembly.GetName().Name} and by {type.Name} in {type.Assembly.GetName().Name}. Give one of them another path.");
            }
        }
        foreach (var type in pages)
        {
            if (type.GetCustomAttribute<PageAttribute>() is not { } info) continue;       // the loop below says what is missing
            if (!info.PostOnly) Add("GET", info.Route, type);
            if (type.GetMethod(nameof(Page.Post))!.DeclaringType != typeof(Page)) Add("POST", info.Route, type);
        }
        foreach (var type in parts)
            if (type.GetCustomAttribute<PartAttribute>() is { } part) Add("GET", part.Route, type);
    }

    /// <summary>
    /// The files that sit beside a page or a part of the app, found by the name of its class: <c>ItemsPage.css</c> and <c>ItemsPage.js</c> are embedded as <c>p/ItemsPage.css</c> and <c>p/ItemsPage.js</c> and linked
    /// exactly when that page is shown (design 5.2). A page without them links nothing extra.
    /// </summary>
    internal static string[] OwnFiles(Assets assets, Type type) =>
        [.. new[] { "p/" + type.Name + ".css", "p/" + type.Name + ".js" }.Where(assets.Has)];

    /// <summary>
    /// The person's colour as a tiny stylesheet: <c>/accent/rrggbb.css</c> answers <c>:root{--accent-person:#rrggbb}</c> (COLOR-01). It holds nothing private (a colour is in the address), so it needs no session and is
    /// kept for good. Only six hex digits pass; anything else is 404, so no other text can ever be made into a stylesheet.
    /// </summary>
    private static void MapAccent(IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/accent/{file}", (HttpContext ctx, string file) =>
        {
            Base.Service.SecurityHeaders.Apply(ctx);
            var hex = file.EndsWith(".css", StringComparison.Ordinal) ? file[..^4] : "";
            if (hex.Length != 6 || hex.AsSpan().IndexOfAnyExcept("0123456789abcdefABCDEF") >= 0)
            {
                ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                return Task.CompletedTask;
            }
            ctx.Response.ContentType = "text/css; charset=utf-8";
            ctx.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            return ctx.Response.WriteAsync($":root{{--accent-person:#{hex.ToLowerInvariant()}}}", ctx.RequestAborted);
        }).ExcludeFromDescription();
}

/// <summary>
/// The steps of one request for one page. Made once per page at start; holds nothing of a request. This is the one place where a page is guarded
/// (SEC-03): the session, the permission and, for a changing request, the origin and the form token (SEC-04).
/// </summary>
internal sealed class PageRunner(ObjectFactory make, string[] ownFiles, PageAttribute info, BudgetAttribute budget, Assets assets, TextCatalog texts, AppId app, ILogger log, ShellInfo? shell, ErrorPages errors, bool isPart = false, bool isWidget = false, IShellSetup? setup = null, InlineParts? inline = null)
{
    /// <summary>The body of a posted page at most (SEC-04), unless the page declares its own limit: a form is small; a larger body is refused while it is read.</summary>
    private int MaxPostBytes => info.MaxBody;

    /// <summary>How long the hint cookie lives: it only has to reach the next page.</summary>
    private static readonly TimeSpan HintAge = TimeSpan.FromSeconds(30);

    /// <summary>What this page may ask for, sent with every page so the walkthrough compares the counts of <c>X-Base-Counts</c> with the page's own budget (TEST-04): <c>calls=3, trips=3, kb=100</c>.</summary>
    private readonly string _budgetHeader = string.Create(CultureInfo.InvariantCulture, $"calls={budget.Calls}, trips={budget.Trips}, kb={budget.Kb}") + (budget.IsDefault ? "" : ", declared=1") + (isPart || budget.Ms > 0 ? string.Create(CultureInfo.InvariantCulture, $", ms={(budget.Ms > 0 ? budget.Ms : Part.Milliseconds)}") : "");

    private readonly ObjectFactory _make = make;

    private static double Ms(long from, long to) => Stopwatch.GetElapsedTime(from, to).TotalMilliseconds;

    /// <summary>The texts of this request: the person's language, else the browser's.</summary>
    private TextSet SetFor(HttpContext ctx, Caller? caller) =>
        caller is null && ctx.Items.TryGetValue(PageContext.SpeakKey, out var spoken) && spoken is string say && texts.Offers(say) ? texts.For(say) :
        texts.For(caller?.Language ?? (caller is null ? Cookies.LanguageValue(ctx.Request.Cookies[Cookies.LanguageName(app, ctx.Request.IsHttps)], texts.Languages) : null), ctx.Request.Headers.AcceptLanguage);

    /// <summary>
    /// The zone and the moment "now" of this request, for the server's formats (<c>h.At</c>, <c>h.Ago</c>, ...). The clock is the app's (CODE-05). The zone is the person's (<see cref="Zones"/>: their choice, else the zone their device told, else the
    /// installation's), made from what the caller statement already brought, so it costs no trip; a request without a person, or an app without <see cref="Zones"/>, shows UTC.
    /// </summary>
    private static FormatContext FormatFor(HttpContext ctx, Caller? caller) =>
        new(ctx.RequestServices.GetService<Zones>()?.For(caller) ?? TimeZoneInfo.Utc, (ctx.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System).GetUtcNow());

    /// <summary>The caller of the cookie (one statement), and the renewed cookie when the session was renewed (only when <paramref name="renew"/>: a top-level page load). Also where the request's client (address, user agent) is read, once.</summary>
    private async ValueTask<Caller?> ResolveAsync(HttpContext ctx, RequestScope scope, bool renew = false)
    {
        var request = ctx.Request;
        var client = ctx.RequestServices.GetService<IClientReader>()?.Read(ctx) ?? new ClientInfo(ctx.Connection.RemoteIpAddress?.ToString() ?? "?", request.Headers.UserAgent.ToString(), ClientInfo.Plain(ctx.Connection.RemoteIpAddress), Host: ClientInfo.HostOf(request));
        scope.SetClient(client with { Device = DeviceMark.Read(request, app) });
        var read = Cookies.ReadSession(app, request);
        // the framed cookie (decision 759) is also renewed on a frame navigation: in a frame of a desk there is no top-level page load to do it
        var caller = await scope.ResolveCallerAsync(read.Value, ctx.RequestAborted, renew || (read.Framed && HttpMethods.IsGet(request.Method) && RequestChecks.IsFrameNavigation(request)));
        if (scope.NewSessionToken is { } fresh)
        {
            Cookies.WriteSession(ctx.Response, request, app, fresh, read.Framed);
        }
        return caller;
    }

    /// <summary>The security headers of the answer (SEC-01). A page that is <see cref="PageAttribute.NeverFramed"/> drops the frame ancestor the middleware may have allowed, so it is never framed by anybody.</summary>
    private void Headers(HttpContext ctx)
    {
        if (info.NeverFramed) { ctx.Items.Remove(Base.Service.SecurityHeaders.FrameKey); ctx.Items.Remove(Base.Service.SecurityHeaders.PlatformFrameKey); }
        if (isWidget) ctx.Items[Base.Service.SecurityHeaders.WidgetPageKey] = true;
        // a place of an app whose desk shows its places as windows may be framed by its own origin (decision 502); never the desk itself (it names the workspace), a page that is never framed, a part
        if (!isPart && !info.NeverFramed && !info.IsWorkspace && OwnPlaces(ctx)) { ctx.Items[Base.Service.SecurityHeaders.OwnPlaceKey] = true; ctx.Response.Headers.Append("Vary", "Sec-Fetch-Dest, Sec-Fetch-Site"); }       // the page differs in a window of the desk (decision 507)
        if (info.StyleNonce) ctx.Items[Base.Service.SecurityHeaders.StyleNonceKey] = Base.Service.SecurityHeaders.NewStyleNonce();
        Base.Service.SecurityHeaders.Apply(ctx);
    }

    // the desk a page names for dock.js: in a window of the app's own desk this server itself (decision 1065; the browser says the frame is of the same origin), else the hub that may frame the app: for an app that opted in (decision 475)
    // the whole channel, for every other app only on a page in a frame and only for the arrow of the title bar (decision 1069). The origin is the server's own setting, never the request's
    private static string? DeskOrigin(HttpContext ctx, ShellInfo? shell, Caller? caller) =>
        caller is null || shell is null ? null
        : InDeskWindow(ctx) ? Base.Service.SecurityHeaders.FrameOrigin(ctx.Request.Scheme + "://" + ctx.Request.Host.Value)
        : shell.Dock || InFrame(ctx) ? ctx.Items[Base.Service.SecurityHeaders.FrameKey] as string : null;

    // the mark of the person for this app's browser storage (decision 1156): the same person gives the same mark, and it names nobody
    private string? PersonMark(Caller? caller) =>
        caller is null ? null : Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("base.person:" + app.Value + ":" + caller.UserId.ToString("N"))))[..32];

    private static bool InFrame(HttpContext ctx) => ctx.Request.Headers.TryGetValue("Sec-Fetch-Dest", out var dest) && dest.ToString() == "iframe";

    // whether the page's dock.js offers only back (decision 1069): no opt-in, and no window of the own desk
    private static bool BackOnly(HttpContext ctx, ShellInfo? shell) => shell is { Dock: false } && !InDeskWindow(ctx);

    /// <summary>
    /// Whether the page is shown in a window of the desk of its own app (decision 507): the app's desk shows its places as windows (<c>OwnPlaces</c>) and the browser says the page is in a frame of the same origin. Such a page has no navigation of places.
    /// </summary>
    internal static bool InDeskWindow(HttpContext ctx) =>
        OwnPlaces(ctx) && ctx.Request.Headers.TryGetValue("Sec-Fetch-Dest", out var dest) && dest.ToString() == "iframe"
        && ctx.Request.Headers.TryGetValue("Sec-Fetch-Site", out var site) && site.ToString() == "same-origin";

    /// <summary>
    /// Whether the page is shown in a frame of another origin that the app lets frame it (the hub's desk, decision 851): the browser says <c>Sec-Fetch-Dest: iframe</c> from another site and an ancestor is allowed.
    /// The class <c>hub-framed</c> keeps the place of the back arrow (Return.css); the page keeps its bar of places at every width (decision 1077); a direct visit never has the class.
    /// </summary>
    internal static bool HubFramed(HttpContext ctx) =>
        ctx.Request.Headers.TryGetValue("Sec-Fetch-Dest", out var dest) && dest.ToString() == "iframe"
        && ctx.Request.Headers.TryGetValue("Sec-Fetch-Site", out var site) && site.ToString() is "same-site" or "cross-site"
        && Base.Service.SecurityHeaders.AncestorsOf(ctx) is not null;

    private static bool OwnPlaces(HttpContext ctx) => ctx.RequestServices.GetService<DeskFrames>() is { OwnPlaces: true };

    // ---- GET ----

    public async Task GetAsync(HttpContext ctx)
    {
        if (isPart && IsFragment(ctx.Request)) { await FragmentAsync(ctx); return; }
        var t0 = Stopwatch.GetTimestamp();
        Headers(ctx);
        var ct = ctx.RequestAborted;
        var scope = ctx.RequestServices.GetRequiredService<RequestScope>();
        scope.Enter();

        // the second visit of a bounce. Our page between made the browser say "same-origin", but the visit still came from another site: the reading of the session (never the framed cookie, decision 759), the page and every guard in it are told so,
        // and see the address without the mark (pwa.js takes it out of the address bar). A page that asked for the bounce itself takes the marked address as it is
        var bounced = !info.IsPublic && !info.BounceCrossSite && ctx.Request.Query.ContainsKey(PageAttribute.BounceMark);
        if (bounced)
        {
            ctx.Request.QueryString = new QueryString(WithoutBounceMark(ctx.Request));
            ctx.Request.Headers["Sec-Fetch-Site"] = "cross-site";
        }

        // the shell: the caller, one trip; then the permission, in memory. Only a top-level page load renews the session's cookie (decision 750)
        var caller = await ResolveAsync(ctx, scope, renew: RequestChecks.IsTopLevelNavigation(ctx.Request));
        if (caller is null && !info.IsPublic)
        {
            // a visit from another site carries no cookie even of a signed-in person: once over a page of ours, then it does (decision 1052)
            if (!bounced && (info.BounceCrossSite || (!isPart && RequestChecks.IsVisitFromAnotherSite(ctx.Request))) && await BounceAsync(ctx, scope, t0)) return;
            ToSignIn(ctx);
            return;
        }
        if (caller is not null && !info.IsPublic && !scope.Allows(info.Permission)) { await Plain(ctx, Error.Forbidden(), caller); return; }
        var t1 = Stopwatch.GetTimestamp();

        // a place of an app that shows its places as windows (decision 503): a visit from the address bar of a signed-in person leads to the desk with that window open; a page in a window (a frame), a tool and a door get the page
        if (caller is not null && ctx.RequestServices.GetService<DeskFrames>()?.DeskPath is { } deskRoute && !info.IsPublic && !info.PostOnly && !info.NeverFramed && !info.IsWorkspace && DeskPlaces.IsTopLevelVisit(ctx.Request) && OwnPlaces(ctx)
            && DeskPlaces.DeepLink(deskRoute, ctx.Request.Path.ToUriComponent() + ctx.Request.QueryString.ToUriComponent()) is { } toDesk)
        {
            ctx.Response.Headers.Append("Vary", "Sec-Fetch-Dest");
            SeeOther(ctx, scope, toDesk, t0, t1);
            return;
        }

        // the guided setup (decision 792): an administrator who opens the home of an app with steps for the first time is led into it, once
        if (setup is not null && caller is not null && !isPart && !info.IsPublic && ctx.Request.Path == "/" && IsRealVisit(ctx.Request) && await setup.FirstVisitAsync(scope, caller, ct) is { } first)
        {
            SeeOther(ctx, scope, first, t0, t1);
            return;
        }

        // load: all data, before the first byte is written
        var page = (Page)_make(ctx.RequestServices, null);
        var pc = new PageContext(scope, caller, ctx.Request, ct, app: app);
        try
        {
            await page.Load(pc);
            // the place a finished post led back to is gone: on to the next one, the notice stays for the page that shows (decision 1061)
            if (!isPart && StepBack(ctx, scope, pc.Error?.Status ?? pc.StatusCode ?? StatusCodes.Status200OK, t0, t1)) return;
            // a visit carries no press: a critical step run by a load is refused, never asked ("Really?" belongs to a post, decision 762)
            if (pc.StepUp is { } confirm) { await Plain(ctx, confirm, caller); return; }
            if (pc.Error is { } failed) { await Plain(ctx, failed, caller); return; }
            if (pc.RedirectTo is { } to) { SeeOther(ctx, scope, to, t0, t1); return; }
            if (pc.AwayTo is { } away) { Found(ctx, scope, away, t0, t1); return; }
            if (pc.Answered is { } file) { await AnswerFileAsync(ctx, scope, file, t0, t1); return; }
            var t2 = Stopwatch.GetTimestamp();

            await RenderAsync(ctx, scope, caller, page, pc.StatusCode ?? StatusCodes.Status200OK, await ReadHintAsync(ctx, caller, ct), t0, t1, t2);
        }
        finally { await pc.DisposeFilesAsync(); }       // a file answer that lost to a failure, a redirect or a step-up, or that never ran, does not keep its stream open
    }

    /// <summary>
    /// The landing of a post that went back (decision 1061): a GET of exactly the address the cookie was made for that finds nothing (404, 410) goes on to the next place, last to the page's own target; one that shows clears the cookie.
    /// A probe of the dialog script reads and writes nothing. True when answered.
    /// </summary>
    private bool StepBack(HttpContext ctx, RequestScope scope, int status, long t0, long t1)
    {
        var request = ctx.Request;
        var name = Cookies.Name(app, ReturnCookie, request.IsHttps);
        if (!request.Cookies.TryGetValue(name, out var cookie) || request.Headers.ContainsKey(ProbeHeader)) return false;
        if (status is not (StatusCodes.Status404NotFound or StatusCodes.Status410Gone))
        {
            if (status < 400 && BackPlaces.IsFor(cookie.Split('\n')[0], request)) ctx.Response.Cookies.Append(name, "", Cookies.Options(request, TimeSpan.Zero));
            return false;
        }
        if (ctx.RequestServices.GetRequiredService<BackPlaces>().Next(cookie, request) is not { } next) return false;
        ctx.Response.Cookies.Append(name, next.Cookie ?? "", Cookies.Options(request, next.Cookie is null ? TimeSpan.Zero : HintAge));
        SeeOther(ctx, scope, next.To, t0, t1);
        return true;
    }

    private const string ReturnCookie = "return";

    /// <summary>
    /// Where a post that finished something goes: the place the person came from (<c>_back</c>) instead of the page's own target, when <see cref="BackPlaces.Instead"/> allows it; else the target (decision 1061).
    /// </summary>
    private string Landing(HttpContext ctx, PageResult result, string back)
    {
        var to = result.To!;
        if (result is not { Hint: not null, Onwards: false, SessionToken: null, StepToken: null, DeviceToken: null, EndSession: false } || info.IsPublic) return to;
        var places = ctx.RequestServices.GetRequiredService<BackPlaces>();
        if (places.Instead(to, ctx.Request.Path.ToUriComponent(), back, shell?.Places.Select(p => p.Path)) is not { } found) return to;
        ctx.Response.Cookies.Append(Cookies.Name(app, ReturnCookie, ctx.Request.IsHttps), BackPlaces.Cookie(found[0], to, found.Skip(1)), Cookies.Options(ctx.Request, HintAge));
        return found[0];
    }

    // ---- a part asked for by the loader ----

    /// <summary>The loader of a page sends the marker header; a tool that does not take HTML gets the component too. A browser that opens the address (Accept takes HTML, no marker) gets the small page.</summary>
    private static bool IsFragment(HttpRequest request) => request.Headers[Part.Marker] == "1" || !PageDocument.AcceptsHtml(request);

    /// <summary>
    /// The part as the loader asks for it: the same guard as a page (the caller, one trip; the permission, in memory), the data loaded, then the component alone. A failure is a status and one short line
    /// of text, never a page: the loader shows its own failure and a button to try again.
    /// </summary>
    private async Task FragmentAsync(HttpContext ctx)
    {
        var t0 = Stopwatch.GetTimestamp();
        Headers(ctx);
        var scope = ctx.RequestServices.GetRequiredService<RequestScope>();
        scope.Enter();
        var caller = await ResolveAsync(ctx, scope);
        if (caller is null && !info.IsPublic) { await FragmentFailed(ctx, Error.Unauthorized()); return; }
        if (caller is not null && !info.IsPublic && !scope.Allows(info.Permission)) { await FragmentFailed(ctx, Error.Forbidden()); return; }
        var t1 = Stopwatch.GetTimestamp();

        var page = (PartPage)_make(ctx.RequestServices, null);
        var pc = new PageContext(scope, caller, ctx.Request, ctx.RequestAborted, app: app);
        await page.Load(pc);
        if (pc.Error is { } failed) { await FragmentFailed(ctx, failed); return; }
        if (pc.RedirectTo is not null) { await FragmentFailed(ctx, Error.NotFound()); return; }
        var t2 = Stopwatch.GetTimestamp();

        var set = SetFor(ctx, caller);
        using var content = new PooledBuffer(2 * 1024);
        var uses = new PageUses { KeysOff = caller?.KeysOff ?? false };
        var b = new Html(content, set, caller?.FormToken, new IconSet(assets.Url("icons.svg"), shell?.FilledIcons ?? false, assets.Url), uses, FormatFor(ctx, caller)) { Forms = shell?.Look.Forms ?? PartForms.Default };
        page.Part.Define().Write(ref b);
        using var whole = await InlineAsync(ctx, scope, caller, content, uses, set, b.Icons);
        var t3 = Stopwatch.GetTimestamp();

        var response = ctx.Response;
        response.StatusCode = StatusCodes.Status200OK;
        response.ContentType = "text/html; charset=utf-8";
        response.Headers.CacheControl = "no-store";
        assets.Parts.Add(whole.WrittenSpan, uses);
        PageDocument.WriteStylesHeader(response, assets, uses);        // the stylesheets of the parts in this answer: a script that shows it waits for them (decision 862)
        response.Headers["Server-Timing"] = string.Create(CultureInfo.InvariantCulture,
            $"shell;dur={Ms(t0, t1):0.0}, data;dur={Ms(t1, t2):0.0}, render;dur={Ms(t2, t3):0.0}, total;dur={Ms(t0, t3):0.0}");
        SetCountsHeader(response, scope, whole.WrittenCount);
        response.Headers["X-Base-Budget"] = _budgetHeader;
        response.ContentLength = whole.WrittenCount;
        CheckBudget(scope, whole.WrittenCount);
        var writer = response.BodyWriter;
        writer.Write(whole.WrittenSpan);
        await writer.FlushAsync(ctx.RequestAborted);
    }

    private static Task FragmentFailed(HttpContext ctx, Error error)
    {
        ctx.Response.StatusCode = error.Status;
        ctx.Response.Headers.CacheControl = "no-store";
        ctx.Response.ContentType = "text/plain; charset=utf-8";
        return ctx.Response.WriteAsync($"{error.Status} {error.Message}", ctx.RequestAborted);
    }

    // ---- the parts a page writes into itself (Deferred, decision 878) ----

    /// <summary>How deep a part may write a part into itself.</summary>
    private const int MaxPartDepth = 3;

    /// <summary>
    /// The page's buffer with every part's mark replaced by the part (or the same buffer when the page has none). Each part is loaded one after the other, on the request's own connection. <paramref name="content"/> is given back with the answer's buffer:
    /// the caller disposes what this returns.
    /// </summary>
    private async ValueTask<PooledBuffer> InlineAsync(HttpContext ctx, RequestScope scope, Caller? caller, PooledBuffer content, PageUses uses, TextSet set, IconSet icons, int depth = 0)
    {
        var result = new PooledBuffer(content.WrittenCount + 1024);
        if (inline is null || uses.Parts.Count == 0) { result.Write(content.WrittenSpan); return result; }
        var mark = System.Text.Encoding.ASCII.GetBytes(Html.PartMark);
        var made = new Dictionary<int, byte[]>();
        var at = 0;
        while (true)
        {
            var found = content.WrittenSpan[at..].IndexOf(mark);
            if (found < 0) break;
            result.Write(content.WrittenSpan.Slice(at, found));
            var digits = at + found + mark.Length;
            var end = digits + content.WrittenSpan[digits..].IndexOf((byte)'>') + 1;
            var n = int.Parse(content.WrittenSpan[digits..(end - 3)], CultureInfo.InvariantCulture);
            if (!made.TryGetValue(n, out var bytes)) made[n] = bytes = await PartAsync(ctx, scope, caller, uses.Parts[n], uses, set, icons, n, depth);
            result.Write(bytes);
            at = end;
        }
        result.Write(content.WrittenSpan[at..]);
        return result;
    }

    private async ValueTask<byte[]> PartAsync(HttpContext ctx, RequestScope scope, Caller? caller, string address, PageUses uses, TextSet set, IconSet icons, int n, int depth)
    {
        if (depth < MaxPartDepth && inline!.Find(ctx, address) is { } found)
            return await found.Runner.WriteIntoAsync(ctx, found.Request, scope, caller, uses, set, icons, n, depth + 1);
        log.LogWarning("Page {Route}: {Address} is no part of this server, or parts are written too deep", info.Route, address);
        return Failed(set, icons);
    }

    /// <summary>
    /// This part written into another page: the same guard as a request of its own (the permission, in memory; a part the person may not see writes nothing), the data loaded with a time limit, then the component alone.
    /// </summary>
    internal async ValueTask<byte[]> WriteIntoAsync(HttpContext ctx, HttpContext asked, RequestScope scope, Caller? caller, PageUses uses, TextSet set, IconSet icons, int n, int depth)
    {
        if (!info.IsPublic && (caller is null || !scope.Allows(info.Permission))) return [];
        var limit = TimeSpan.FromMilliseconds(budget.Ms > 0 ? budget.Ms * 10 : 2000);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        stop.CancelAfter(limit);
        try
        {
            var page = (PartPage)_make(ctx.RequestServices, null);
            var pc = new PageContext(scope, caller, asked.Request, stop.Token, app: app);
            try
            {
                await page.Load(pc);
                if (pc.Error is { } error) return error.Status == StatusCodes.Status403Forbidden ? [] : Failed(set, icons);
                if (pc.RedirectTo is not null || pc.AwayTo is not null || pc.StepUp is not null || pc.Answered is not null) return Failed(set, icons);
                stop.Token.ThrowIfCancellationRequested();
                foreach (var file in ownFiles) uses.Add(file);
                using var content = new PooledBuffer(2 * 1024);
                var b = new Html(content, set, caller?.FormToken, icons, uses, FormatFor(ctx, caller)) { RowSeq = (n + 1) * 10000 };
                page.Part.Define().Write(ref b);
                using var whole = await InlineAsync(ctx, scope, caller, content, uses, set, icons, depth);
                return whole.WrittenSpan.ToArray();
            }
            finally { await pc.DisposeFilesAsync(); }
        }
        catch (Exception e) when (e is not OutOfMemoryException && !ctx.RequestAborted.IsCancellationRequested)
        {
            log.LogError(e, "The part {Route} could not be written into a page", info.Route);
            return Failed(set, icons);
        }
    }

    /// <summary>The line a part that failed leaves in its place; the page stands.</summary>
    private static byte[] Failed(TextSet set, IconSet icons)
    {
        using var content = new PooledBuffer(256);
        var b = new Html(content, set, null, icons);
        b.Open(Tag.Div); b.Class("line-error"u8);
        Icon.WriteSmall(ref b, Ic.Alert);
        b.Open(Tag.Span); b.Set(Attr.Role, "alert"); b.T("deferred.failed"); b.Close(Tag.Span);
        b.Close(Tag.Div);
        return content.WrittenSpan.ToArray();
    }

    // ---- POST ----

    public async Task PostAsync(HttpContext ctx)
    {
        var t0 = Stopwatch.GetTimestamp();
        Headers(ctx);
        var request = ctx.Request;
        var ct = ctx.RequestAborted;

        // SEC-04 (a) and (b): from the app's own page, by headers alone, before anything is asked of the database
        if (!RequestChecks.SameOriginForm(request) || !RequestChecks.FetchSiteOk(request)) { await Plain(ctx, Refused); return; }
        if (request.ContentLength > MaxPostBytes) { await Plain(ctx, TooLarge); return; }

        var scope = ctx.RequestServices.GetRequiredService<RequestScope>();
        scope.Enter();
        var caller = await ResolveAsync(ctx, scope);
        if (caller is null && !info.IsPublic) { await Plain(ctx, Error.Unauthorized()); return; }
        if (caller is not null && !info.IsPublic && !scope.Allows(info.Permission)) { await Plain(ctx, Error.Forbidden(), caller); return; }
        var t1 = Stopwatch.GetTimestamp();

        // the body, cut off at the limit however it is sent
        FormData form;
        // a body that is no form (no Content-Type, or a type that is not a form's) is a refused request like any other, never a fault: ReadFormAsync throws for it (SEC-04)
        if (!request.HasFormContentType) { await Plain(ctx, Error.Invalid("invalid", "The form could not be read."), caller); return; }
        try
        {
            if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = MaxPostBytes;
            request.Body = new LimitedBody(request.Body, MaxPostBytes);
            form = new FormData(await request.ReadFormAsync(ct));
        }
        catch (BadHttpRequestException e) when (e.StatusCode == StatusCodes.Status413PayloadTooLarge) { await Plain(ctx, TooLarge); return; }
        catch (Exception e) when (e is BadHttpRequestException or InvalidDataException) { await Plain(ctx, Error.Invalid("invalid", "The form could not be read.")); return; }

        // the sign-in form of a person who has a session after all (the browser had withheld its cookie when the form was drawn): nothing of it is used, they go on and are told, for it may be another person's session
        if (caller is not null && info.SignedOutOnly)
        {
            ctx.Response.Cookies.Append(Cookies.HintName(app, request.IsHttps), HintCookie.Encode("auth.already_in", [], null, null), Cookies.Options(request, HintAge));
            SeeOther(ctx, scope, RequestChecks.LocalOrNull(form.Get("next")) ?? "/", t0, t1);
            return;
        }

        // SEC-04 (c): the header of a script, or the session's token in the form. A page without a session (a public one) has no token to hold.
        if (caller is not null && request.Headers[RequestChecks.Header] != "1" && !RequestChecks.TokenEquals(form.Get(RequestChecks.TokenField), caller.FormToken))
        {
            await Plain(ctx, Refused);
            return;
        }

        // the button of a step is its confirmation (decision 465, AUTH-15): the form names the purpose, and the token of the session is in the FORM (the header of a script does not count) next to the own origin checked above;
        // only a person's browser session can press, and the framework lets it count only for a service that declares exactly this purpose, in this request
        if (caller is { Via: Via.Browser } && form.Get(StepUpRule.ButtonField) is { Length: > 0 and <= 60 } pressed && RequestChecks.TokenEquals(form.Get(RequestChecks.TokenField), caller.FormToken))
            scope.ConfirmByButton(pressed);

        // where the person came from (Return.js, decision 1061): taken out of the form, so no page sees it; a notification's button has its own _back
        var back = form.Has(NoticeButtons.IdField) ? "" : form.Take(BackPlaces.Field);
        await FinishPostAsync(ctx, scope, caller, form, back, t0, t1);
    }

    /// <summary>
    /// What the page does with a form that has passed the guard, and what the pipeline does with its answer. A critical step (<see cref="ServiceInfo.StepUp"/>) that no press confirmed is answered here, whatever the page did with the error:
    /// the same page is shown again with "Really?" over it (<see cref="ReallyStep"/>), whose button posts the same form once more with the confirm field (AUTH-15, decision 762). Nobody is asked to sign in again.
    /// </summary>
    private async Task FinishPostAsync(HttpContext ctx, RequestScope scope, Caller? caller, FormData form, string places, long t0, long t1)
    {
        var request = ctx.Request;
        var ct = ctx.RequestAborted;
        var page = (Page)_make(ctx.RequestServices, null);
        var pc = new PageContext(scope, caller, request, ct, app);
        var result = await page.Post(pc, form);
        if (pc.StepUp is { } needed)
        {
            if (result.Answer is { } lostToStepUp) await lostToStepUp.DisposeAsync();
            await ReallyAsync(ctx, scope, caller, page, pc, form, places, needed, t0, t1);
            return;
        }
        if (pc.Error is { } failed) { if (result.Answer is { } lostToFailure) await lostToFailure.DisposeAsync(); await Plain(ctx, failed, caller); return; }

        // a button of a notification (decision 949): the page took the post, so the person goes back to where they pressed it, with the page's notice; a failed one (the form shown again, a refusal) changes nothing
        string? back = null;
        if (form.Get(NoticeButtons.IdField) is { Length: > 0 } pressedNotice && caller is not null && result is { SessionToken: null, StepToken: null, EndSession: false }
            && (result.Which == PageResult.Kind.Redirect || result.Which == PageResult.Kind.Show && result.ShowStatus == StatusCodes.Status200OK))
        {
            if (long.TryParse(pressedNotice, NumberStyles.None, CultureInfo.InvariantCulture, out var notice) && ctx.RequestServices.GetService<INoticeAnswers>() is { } answers)
                await answers.AnsweredAsync(scope, caller, notice, request.PathBase.Value + request.Path.Value, ct);
            back = RequestChecks.LocalOrNull(form.Get(NoticeButtons.BackField)) ?? Bell.Address;
        }

        switch (result.Which)
        {
            case PageResult.Kind.RedirectOut:
                await RedirectOutAsync(ctx, scope, caller, result, t0, t1);
                return;

            case PageResult.Kind.HandBack:
                await HandBackAsync(ctx, scope, caller, result, t0, t1);
                return;

            case PageResult.Kind.File:
                await AnswerFileAsync(ctx, scope, result.Answer!, t0, t1);
                return;

            case PageResult.Kind.Redirect:
                // the background save of a floating window (decision 930): the post did its work, and the script wants no page back
                if (request.Headers.ContainsKey(FloatWindows.SaveHeader) && result is { SessionToken: null, EndSession: false })
                {
                    SetCounts(ctx, scope, 0, t0, t1);
                    ctx.Response.StatusCode = StatusCodes.Status204NoContent;
                    return;
                }
                if (result.SessionToken is { } session)
                {
                    Cookies.WriteSession(ctx.Response, request, app, session, result.Framed);
                    Cookies.ClearSignedOut(ctx.Response, request, app);          // a sign-in on purpose: the silent start may work again (decision 758)
                }
                else if (result.EndSession)
                {
                    ctx.Response.Cookies.Append(Cookies.SessionName(app, request.IsHttps), "", Cookies.Options(request, TimeSpan.Zero));
                    ctx.Response.Cookies.Append(Cookies.FramedName(app, request.IsHttps), "", Cookies.FramedOptions(request, TimeSpan.Zero));         // both (decision 759)
                    // a sign-out here (not the hub's, which ends the hub's session too) holds: no silent start again until a sign-in on purpose (decision 758)
                    if (RequestChecks.IsLocalPath(result.To!)) ctx.Response.Cookies.Append(Cookies.SignedOutName(app, request.IsHttps), "1", Cookies.SignedOutOptions(request));
                    // nothing of the signed-out person stays in this browser (decision 615): storage (local and session storage, IndexedDB, service workers, Cache Storage) and the HTTP cache of this origin; the cookies stay (the device and language cookies belong to the device)
                    // an account that only leaves the active place (several accounts) keeps the worker and its push subscription: the storage is cleared by script, by the mark of the person
                    ctx.Response.Headers["Clear-Site-Data"] = result.KeepsDevice ? "\"cache\"" : "\"cache\", \"storage\"";
                    // the sign-in that follows speaks the language this device used (decision 553): a plain cookie of one of the app's languages, nothing else
                    if (Cookies.LanguageValue(SetFor(ctx, caller).Language, texts.Languages) is { } used) ctx.Response.Cookies.Append(Cookies.LanguageName(app, request.IsHttps), used, Cookies.LanguageOptions(request));
                }
                if (result.DeviceToken is { } device)
                    ctx.Response.Cookies.Append(Cookies.DeviceName(app, request.IsHttps), device, Cookies.DeviceOptions(request, TimeSpan.FromDays(Cookies.DeviceDays)));
                if (result.StepToken is { } step)
                    ctx.Response.Cookies.Append(Cookies.StepName(app, request.IsHttps), step, Cookies.StepOptions(request, result.StepLife));
                else if (result.ClearStep)
                    ctx.Response.Cookies.Append(Cookies.StepName(app, request.IsHttps), "", Cookies.StepOptions(request, TimeSpan.Zero));
                // a form that saves at once (AutoSave.js, decision 877): the post passed the same checks as a press; its answer is an empty 204 that only the script understands, with no hint left for a later page
                if (request.Headers[AutoSaveHeader] == "1" && result.SessionToken is null && result.StepToken is null && !result.EndSession)
                {
                    SetCounts(ctx, scope, 0, t0, t1);
                    ctx.Response.Headers[SavedHeader] = "1";
                    ctx.Response.StatusCode = StatusCodes.Status204NoContent;
                    return;
                }
                if (result.Hint is { } key && SetFor(ctx, caller).Has(key))
                    ctx.Response.Cookies.Append(Cookies.HintName(app, request.IsHttps), HintCookie.Encode(key, result.HintValues, result.HintAction, result.HintItem, result.HintProblem), Cookies.Options(request, HintAge));
                if (back is not null) SeeOther(ctx, scope, back, t0, t1);
                else if (RequestChecks.IsLocalPath(result.To!)) SeeOther(ctx, scope, Landing(ctx, result, places), t0, t1);
                else { SetCounts(ctx, scope, 0, t0, t1); await GoOn.WriteAsync(ctx, SetFor(ctx, caller), result.To!); }       // another server: a page that moves on, not a redirect a form-action would refuse
                return;

            case PageResult.Kind.Show:
                // the answer is the page as the post left it: nothing is loaded again, nothing is kept (only a step of a sign-in puts its token into its cookie)
                if (result.StepToken is { } shown) ctx.Response.Cookies.Append(Cookies.StepName(app, request.IsHttps), shown, Cookies.StepOptions(request, result.StepLife));
                if (result.SessionToken is { } signedIn)
                {
                    Cookies.WriteSession(ctx.Response, request, app, signedIn, result.Framed);          // a sign-in whose answer is a page shown once (RenderSignedIn)
                    Cookies.ClearSignedOut(ctx.Response, request, app);
                }
                await RenderAsync(ctx, scope, caller, page, result.ShowStatus, null, t0, t1, Stopwatch.GetTimestamp());
                return;

            case PageResult.Kind.ShowAgain:
                // the page is rendered again: its data is loaded as for a visit, the fields show what was entered and each error stands at its field
                await page.Load(pc);
                if (pc.StepUp is { } confirmAgain) { await Plain(ctx, confirmAgain, caller); return; }
                if (pc.Error is { } loadFailed) { await Plain(ctx, loadFailed, caller); return; }
                if (pc.RedirectTo is { } elsewhere) { SeeOther(ctx, scope, elsewhere, t0, t1); return; }
                page.SetForm(new FormState(form, result.Error!.Fields, result.Error.Fields is { Count: > 0 } ? null : result.Error));
                if (result.Error.RetryAfter > 0) ctx.Response.Headers.RetryAfter = result.Error.RetryAfter.ToString(CultureInfo.InvariantCulture);
                await RenderAsync(ctx, scope, caller, page, result.AgainStatus, null, t0, t1, Stopwatch.GetTimestamp());
                return;

            default:
                await Plain(ctx, result.Error!, caller);
                return;
        }
    }

    /// <summary>
    /// The answer to a post whose critical step no press confirmed (AUTH-15, decision 762): the step did not run, the same page is shown again (its data loaded as for a visit, its form with what was typed) and "Really?" stands over it.
    /// The button of the question posts the same form once more to the same address with the confirm field; nobody is asked to sign in again.
    /// </summary>
    private async Task ReallyAsync(HttpContext ctx, RequestScope scope, Caller? caller, Page page, PageContext pc, FormData form, string places, Error needed, long t0, long t1)
    {
        var request = ctx.Request;
        var purpose = needed.Fields is { } f && f.TryGetValue(StepUpRule.PurposeField, out var p) ? p : "";
        await page.Load(pc);
        if (pc.Error is { } loadFailed) { await Plain(ctx, loadFailed, caller); return; }
        if (pc.RedirectTo is { } elsewhere) { SeeOther(ctx, scope, elsewhere, t0, t1); return; }
        page.SetForm(new FormState(form, null));
        var here = RequestChecks.LocalOrNull(request.Path.ToUriComponent() + request.QueryString.ToUriComponent()) ?? "/";
        // the fields of the post, but not the session's token (the form writes it afresh) and not an earlier confirm field (the question sets its own)
        var fields = new List<KeyValuePair<string, string>>();
        foreach (var (name, values) in form.Raw)
            if (name != RequestChecks.TokenField && name != StepUpRule.ButtonField)
                foreach (var v in values) fields.Add(new(name, v ?? ""));
        if (places.Length > 0) fields.Add(new(BackPlaces.Field, places));
        page.Really = new ReallyStep(purpose, here, info.PostOnly ? "/" : here, fields);
        await RenderAsync(ctx, scope, caller, page, StatusCodes.Status200OK, null, t0, t1, Stopwatch.GetTimestamp());
    }

    private static readonly Error Refused = Error.Forbidden("request.refused", "Request refused.");
    private static readonly Error TooLarge = new(ErrorKind.TooLarge, "too_large", "The request is too large.");

    // ---- the answer ----

    private async Task RenderAsync(HttpContext ctx, RequestScope scope, Caller? caller, Page page, int status, HintData? hint, long t0, long t1, long t2)
    {
        // render: the body into a pooled buffer, then the head (it knows the title and which files the parts used), then one write
        var set = SetFor(ctx, caller);
        // a page that spoke another language for this device (PageContext.SpeakIn) keeps it for the pages that follow
        if (caller is null && ctx.Items.TryGetValue(PageContext.SpeakKey, out var spoke) && spoke is string spokenLanguage && texts.Offers(spokenLanguage))
            ctx.Response.Cookies.Append(Cookies.LanguageName(app, ctx.Request.IsHttps), spokenLanguage, Cookies.LanguageOptions(ctx.Request));
        var body = new PageBody();
        page.Define(body);
        if (page.Really is { } really) body.Children.Add(really);          // the question of a critical step stands over the page (decision 762)
        if (body.DesktopFrame is { } desktop) DesktopAnswer(ctx, scope, desktop);
        // the catalogue's preview: the bare answer may be framed by this origin only, the single view frames this origin only (set by server code, never from a request)
        if (body.FramedBySelf || body.FramesOwn || body.PlaysStreams)
        {
            if (body.PlaysStreams) ctx.Items[Base.Service.SecurityHeaders.StreamsKey] = true;
            if (body.FramedBySelf) ctx.Items[Base.Service.SecurityHeaders.WidgetPageKey] = true;
            if (body.FramesOwn) { ctx.Items[Base.Service.SecurityHeaders.FrameSrcKey] = (IReadOnlyList<string>)[]; ctx.Items[Base.Service.SecurityHeaders.FrameSelfKey] = true; }
            Base.Service.SecurityHeaders.Apply(ctx);
        }
        // the banner of the guided setup (decision 792) is asked before the writer exists: only the frame of a signed-in person, never a part; a window of the desk gets only the step header of a page opened with ?setup= (decision 803), never the general banner
        IComponent? banner = null;
        if (setup is not null && !isPart && caller is not null && shell is not null && !body.IsBare && !body.IsDoor && body.DesktopFrame is null && (!InDeskWindow(ctx) || ctx.Request.Query.ContainsKey("setup")) && !ctx.Request.Headers.ContainsKey(DialogHeader) && !ctx.Request.Headers.ContainsKey(ProbeHeader))
            banner = await setup.BannerAsync(scope, caller, ctx.Request.Path.ToString(), RequestChecks.LocalOrNull(ctx.Request.Path.ToUriComponent() + ctx.Request.QueryString.ToUriComponent()) ?? "/", ctx.RequestAborted, stepOnly: InDeskWindow(ctx));
        var floating = await FloatingAsync(ctx, scope, caller, body);
        using var content = new PooledBuffer(16 * 1024);
        using var head = new PooledBuffer(2048);
        var uses = new PageUses { FilePick = ctx.RequestServices.GetService<IFilePickView>(), KeysOff = caller?.KeysOff ?? false };
        foreach (var file in ownFiles) uses.Add(file);
        uses.Workspace = info.Workspace;
        var icons = new IconSet(assets.Url("icons.svg"), shell?.FilledIcons ?? false, assets.Url);
        var b = new Html(content, set, caller?.FormToken, icons, uses, FormatFor(ctx, caller), page.PostedForm) { Forms = shell?.Look.Forms ?? PartForms.Default, AccountMark = shell?.SeveralAccounts == true ? caller?.UserId.ToString("N") : null };
        b.Open(Tag.Body);
        var here = RequestChecks.LocalOrNull(ctx.Request.Path.ToUriComponent() + ctx.Request.QueryString.ToUriComponent()) ?? "/";
        uses.Here = here;
        if (body.IsBare)
        {
            // a widget: the tile's content and nothing around it (SHELL-04); the stylesheet makes the page transparent. Opened at its own address a part is still a page (PAGE-01): a heading nobody sees
            // (the widget's title, else the app's name) and the title of the document, so a screen reader and a tab say what it is
            b.Open(Tag.H1); b.Class("sr-only"u8); if (body.TitleKey is not null) b.T(body.TitleKey); else if (body.TitleText is not null) b.Text(body.TitleText); else b.Text(shell?.NameFor(set.Language) ?? ""); b.Close(Tag.H1);
            foreach (var c in body.Children) c.Write(ref b);
        }
        else if (body.IsDoor)
        {
            b.Open(Tag.Main); b.Class("auth"u8);
            Hint.Of(hint).Write(ref b);
            foreach (var c in body.Children) c.Write(ref b);
            b.Close(Tag.Main);
        }
        else if (caller is not null && shell is not null && body.DesktopFrame is { } desk)
        {
            // the desktop shell (SHELL-03) takes the place of the frame below: a page that names Workspace.Desktop; the page's other children are not written (the desktop is its frame)
            // the desk shows no heading of its own; the page's title stands for screen readers and a browser without script (PAGE-01, decision 462)
            if (body.TitleKey is not null || body.TitleText is not null)
            {
                b.Open(Tag.H1); b.Class("sr-only"u8); if (body.TitleKey is not null) b.T(body.TitleKey); else b.Text(body.TitleText!); b.Close(Tag.H1);
            }
            desk.Write(ref b, shell, scope, caller, here);
            Hint.Of(hint).Write(ref b);      // the notice of the post that led here, also on the desk (decision 949: the answer to a notification's button)
        }
        else if (caller is not null && shell is not null)
        {
            // the frame of every page of a signed-in person (SHELL-01): it reads nothing, everything it shows came with the caller
            var path = ctx.Request.Path.ToString();
            var inDesk = InDeskWindow(ctx);
            uses.Add("c/Return.js");      // back means back (decision 1061): every page of the frame
            uses.Add("c/DialogHost.js");  // an ordinary link to a dialog page opens as a window over this one (DIALOG-01, decision 1090)
            // a window of the desk may draw the arrow itself: also a frame without one takes its way back out of the top bar then, before the first paint
            if (DeskOrigin(ctx, shell, caller) is not null) { uses.Add("c/Return.css"); uses.Add("c/Arrow.first.js"); }
            // the action bars of the page do not stay in the page: the frame writes them in its top bar (a phone) and in the page's head (a computer), see PageActions
            List<ActionBar>? bars = null;
            foreach (var c in body.Children) if (c is ActionBar bar) (bars ??= []).Add(bar);
            // PageBody.Action feeds the same ONE list (decision 1091), before the bars' own actions: the page's head holds no action
            if (body.ActionList.Count > 0) (bars ??= []).Insert(0, new ActionBar(null, null, [.. body.ActionList]) { Pill = true });
            // a bar that stands in the content (ActionPlace.Under) is written by its Here, with the actions of all the page's bars
            if (bars?.FirstOrDefault(static x => x.Place == ActionPlace.Under) is not null)
            {
                var dock = !inDesk && shell.DocksActions ? PageActions.Of(bars) : null;
                foreach (var x in bars) if (x.Place == ActionPlace.Under) { x.Registered = true; x.Dock = dock; }
            }
            // a page's toolbar on a phone (decision of 14 Dec): its filters become icons in the top bar and the lines of its "⋮" join the top bar's one "⋮"; the toolbar keeps them for a wide screen
            var toolbar = body.Children.OfType<Toolbar>().FirstOrDefault() ?? body.Children.OfType<FilterBar>().FirstOrDefault(static f => f.Strip)?.PhoneKeys();
            var headItems = body.HeadMenuItems;
            if (toolbar?.Menu is Menu toolMenu && toolMenu.Entries.Length > 0)
                headItems = headItems is null ? toolMenu.Entries : [.. headItems, new MenuItem(MenuKind.Separator), .. toolMenu.Entries];
            // the place the person came from, for the "Back" of the swapped menu under the settings (decision 859): remembered when a place of work is shown, read when the settings are
            var fromName = Cookies.FromName(app, ctx.Request.IsHttps);
            ctx.Request.Cookies.TryGetValue(fromName, out var fromCookie);
            if (!inDesk && ShellFrame.PlaceToRemember(shell, scope, path, body.NamedPlace) is { } remember && remember != fromCookie && ctx.Request.Method == "GET")
                ctx.Response.Cookies.Append(fromName, remember, Cookies.FromOptions(ctx.Request));
            // the arrow before the heading (decision 1061): only where the side menu is, and in a window of the app's own desk (decision 1074). A page with no heading but a calendar's bar has it in that bar; a way back to the list of the settings leads nowhere new on a computer (the menu is the list)
            var barTitle = body.NoBarTitle || body.BarText is not null ? null : body.TitleKey;
            var barText = body.BarText ?? (body.NoBarTitle ? null : body.TitleText);
            BackArrow? arrow = null;
            var menuPage = false;          // an entry of the side menu shows no arrow (decision 1172); it stays in the page, so a desk's and a phone shell's Back still find it
            if (shell.Frame != AppFrame.TopBar)
            {
                var list = ShellFrame.SettingsBack(shell, path);
                var toList = list is not null && (body.BackHref is null || ShellFrame.WithoutFragment(body.BackHref) == list);
                arrow = new BackArrow(toList ? null : body.BackHref);
                menuPage = !inDesk && (toList || body.BackHref is null) && ShellFrame.IsMenuPage(shell, scope, path);
                if (!inDesk && ((barTitle is null && barText is null) || body.BarTitleOnPhoneOnly) && body.Children.OfType<CalendarBar>().FirstOrDefault() is { } calendar) { calendar.HeadArrow = arrow; arrow = null; }
            }
            ShellFrame.Begin(ref b, shell, scope, caller, path, body.BackHref, barTitle, barText, body.Badges, body.TopSlot, headItems, inDesk: inDesk, place: body.NamedPlace, bars: bars, toolbar: toolbar, from: fromCookie, headSlot: body.HeadSlotWanted, ownHeading: body.OwnHeading, hubFramed: !inDesk && HubFramed(ctx), titleOnPhoneOnly: body.BarTitleOnPhoneOnly, searchInPage: body.SearchStays, fitTitle: body.FitTitle, sideSlot: body.SidePart, marks: MarksOf(body) | (menuPage ? PageMarks.MenuPage : PageMarks.None), arrow: arrow);
            if (body.Large || body.SearchStays || body.FitTitle || body.TabsInHead is not null) b.Use("c/PageOptions.css");
            if (ctx.Request.Query.ContainsKey(DeskPlaces.NoDesk)) b.Use("kit.js");     // kit.js takes ?nodesk=1 out of the address (decision 509); a plain page loads it only then (JulOS)
            Hint.Of(hint).Write(ref b);
            banner?.Write(ref b);      // "N of M done" for an administrator (decision 792)
            PrintHead(ref b, body, shell);
            var acts = inDesk || shell.DocksActions ? null : PageActions.Of(bars);      // with ActionsDock the wide screen's actions stand in the bottom dock (ShellFrame.End), not in the page's head
            // the way back is ONE, top left (UI-13): the page's own, or under the settings the list (decisions 488 and 859); a wide screen has the menu's "Back" and hides this one under the settings
            var listBack = ShellFrame.SettingsBack(shell, path);
            var backIsList = listBack is not null && (body.BackHref is null || ShellFrame.WithoutFragment(body.BackHref) == listBack);
            if (!body.NoHead) new PageHead(body.TitleKey, body.TitleText, body.SubKey, body.SubText, body.BackHref ?? listBack, [], null, body.KeepsTitle) { Acts = acts, BackIsList = backIsList, Tabs = body.TabsInHead, Compact = body.Compact }.Write(ref b);
            else if (acts is not null) { b.Open(Tag.Div); b.Class("page-head"u8); b.Class("acts-only"u8); acts.WriteButtons(ref b, ShellFrame.PageMorePage, "page-acts"); b.Close(Tag.Div); }
            b.Open(Tag.Div); b.Class("page"u8); b.Class(body.LayoutClasses); if (body.Large) b.Class("large-heads"u8); if (body.SearchStays) b.Class("search-stays"u8); if (ShellFrame.InSettings(shell, path)) b.Class("settings-page"u8);      // under the settings and the administration the content uses the width beside the side menu (decision 859)
            foreach (var c in body.Children)
            {
                if (c is ActionBar) continue;
                if (c is SettingsAreas areas) ShellFrame.AreaList(ref b, shell, scope, areas.Parent, admin: areas.Admin, inDesk: inDesk, stay: ctx.Request.Query.ContainsKey("setup"));
                else c.Write(ref b);
            }
            b.Close(Tag.Div);
            ShellFrame.End(ref b, shell, scope, caller, path, here, body.Badges, bars, inDesk: inDesk, place: body.NamedPlace, frameBar: body.OwnBar ?? shell.FrameBar?.Invoke(), headMenu: headItems);
            floating?.Write(ref b);      // over the page, after it (decision 930)
        }
        else
        {
            b.Open(Tag.Main); b.Class("page"u8); b.Class(body.LayoutClasses);
            Hint.Of(hint).Write(ref b);
            if (!body.NoHead && (body.TitleKey is not null || body.TitleText is not null)) new PageHead(body.TitleKey, body.TitleText, body.SubKey, body.SubText, body.BackHref, body.ActionList).Write(ref b);
            foreach (var c in body.Children) c.Write(ref b);
            b.Close(Tag.Main);
        }
        if (!isPart && !body.IsBare) Going.Write(ref b);      // the next page is loading, said where the browser does not say it (decision 1176)
        b.Close(Tag.Body);
        b.Close(Tag.Html);
        using var whole = await InlineAsync(ctx, scope, caller, content, uses, set, icons);
        // a page that has a field of the file pick or a save line may frame the Files app the app is connected to, and nothing else (SEC-02, decision 887): server code writes the origin, never a request
        if (uses.FramesFiles && uses.FilePick is { } picking)
        {
            var frames = new List<string>(ctx.Items.TryGetValue(Base.Service.SecurityHeaders.FrameSrcKey, out var held) && held is IReadOnlyList<string> list ? list : []);
            foreach (var origin in new[] { picking.PickOrigin, picking.SaveOrigin })
                if (Base.Service.SecurityHeaders.FrameOrigin(origin) is { } ok && !frames.Contains(ok)) frames.Add(ok);
            if (frames.Count > 0) { ctx.Items[Base.Service.SecurityHeaders.FrameSrcKey] = frames; Base.Service.SecurityHeaders.Apply(ctx); }
        }
        assets.Parts.Add(whole.WrittenSpan, uses);
        PageDocument.WriteHead(new Html(head, set), body.TitleKey, body.TitleText, shell?.NameFor(set.Language), set, caller, assets, uses, (shell?.Installable ?? false) && !body.FramedBySelf, shell?.Look, ctx.Items[Base.Service.SecurityHeaders.StyleNonceKey] as string,
            DeskOrigin(ctx, shell, caller), shell?.HeadIcons, body.Scheme, shell?.KeyboardResizes ?? false, shell?.AppTouch ?? false, BackOnly(ctx, shell), PersonMark(caller));
        var t3 = Stopwatch.GetTimestamp();

        var bytes = head.WrittenCount + whole.WrittenCount;
        var response = ctx.Response;
        response.StatusCode = status;
        response.ContentType = "text/html; charset=utf-8";
        response.Headers.CacheControl = "no-store";
        PageDocument.WriteStylesHeader(response, assets, uses);
        response.Headers["Server-Timing"] = string.Create(CultureInfo.InvariantCulture,
            $"shell;dur={Ms(t0, t1):0.0}, data;dur={Ms(t1, t2):0.0}, render;dur={Ms(t2, t3):0.0}, total;dur={Ms(t0, t3):0.0}");
        SetCountsHeader(response, scope, bytes);
        response.Headers["X-Base-Budget"] = _budgetHeader;
        if (info.IsWorkspace) response.Headers["X-Base-Workspace"] = WorkspaceStart.Name(info.Workspace);
        response.ContentLength = bytes;
        CheckBudget(scope, bytes);

        var writer = response.BodyWriter;
        writer.Write(head.WrittenSpan);
        writer.Write(whole.WrittenSpan);
        await writer.FlushAsync(ctx.RequestAborted);
    }

    /// <summary>See <see cref="PageMarks"/>: asked of the parts that stand directly in the page (a table asks its head).</summary>
    private static PageMarks MarksOf(PageBody body)
    {
        var marks = body is { NoHead: false, KeepsTitle: true } ? PageMarks.KeepsTitle : PageMarks.None;
        if (body is { NoHead: false, TabsInHead: not null, BackHref: null }) marks |= PageMarks.HeadTabs;
        foreach (var c in body.Children)
            if (c is IMarksFrame part) marks |= part.Marks;
        return marks;
    }

    /// <summary>
    /// The app's floating window for this answer (<see cref="IFloatWindow"/>, decision 930), or null: only a whole page of a signed-in person in the shell (not a part, a widget, the desk, a dialog's fetch), and not the window's own page.
    /// The kept state is read from its cookie; a mark "just opened" is used once.
    /// </summary>
    private async ValueTask<FloatWindowView?> FloatingAsync(HttpContext ctx, RequestScope scope, Caller? caller, PageBody body)
    {
        var request = ctx.Request;
        if (isPart || caller is null || shell is null || body.IsBare || body.IsDoor || body.DesktopFrame is not null || request.Headers.ContainsKey(DialogHeader) || request.Headers.ContainsKey(ProbeHeader)) return null;
        if (ctx.RequestServices.GetService<IFloatWindow>() is not { } provider) return null;
        FloatWindow? window;
        try { window = await provider.OpenFor(scope, caller, ctx.RequestAborted); }
        catch (Exception e) when (e is not (OutOfMemoryException or OperationCanceledException))
        {
            log.LogWarning(e, "The floating window could not be asked.");
            return null;
        }
        if (window is null || window.PageHref?.Split('?', '#')[0] == request.Path.Value) return null;
        var name = FloatWindows.CookieName(app, request.IsHttps);
        var (state, focus) = FloatWindows.Read(request.Cookies[name], window.Key);
        if (focus) ctx.Response.Cookies.Append(name, FloatWindows.Encode(state, window.Key, false), Cookies.Options(request, FloatWindows.Kept));
        // every browser of a phone says "Mobi" of itself (also without client hints), a tablet and a computer do not
        if (window.ShrunkUnlessAsked) state = FloatWindows.Unasked(request.Cookies[name], window.Key, state, focus, request.Headers.UserAgent.ToString().Contains("Mobi", StringComparison.Ordinal));
        return new FloatWindowView(window, state) { Focus = focus, Next = RequestChecks.LocalOrNull(request.Path.ToUriComponent() + request.QueryString.ToUriComponent()) ?? "/" };
    }

    /// <summary>
    /// What only a desktop page's answer has (SEC-02, decision 390 and 391): the content policy names the origins of the programs its host lists as the only ones a window may frame (never a value of the request; the page is still
    /// never framed itself), and a device that has no mark yet gets one, a long-lived cookie that says which device of the person asks. Both are set before the first byte is written.
    /// </summary>
    private void DesktopAnswer(HttpContext ctx, RequestScope scope, DeskFrame desktop)
    {
        desktop.Symbols = ctx.RequestServices.GetService<IAppSymbols>();
        desktop.SeenBattery = Tray.ReadBattery(ctx.Request.Cookies[Tray.BatteryCookie]);
        desktop.SeenFront = ctx.Request.Cookies[DeskFront.Cookie];
        desktop.SeenInstallOffer = ctx.Request.Cookies[InstallAsk.Cookie] == "offered";
        ctx.Items[Base.Service.SecurityHeaders.FrameSrcKey] = desktop.Origins;
        if (desktop.MicrophoneOrigins is { Count: > 0 } microphone) ctx.Items[Base.Service.SecurityHeaders.MicrophoneForKey] = microphone;
        // a popup that an app's cross-site frame opens would lose its opener as soon as it reaches another origin: the desk lets its popups keep it (decision 759)
        ctx.Items[Base.Service.SecurityHeaders.OpenerKey] = "same-origin-allow-popups";
        var frames = ctx.RequestServices.GetService<DeskFrames>();
        desktop.OwnPlaces = frames is { OwnPlaces: true } && desktop.Places is not null;
        if (desktop.NeedsSelfFrame || frames is { FramesOwnSignIn: true } || desktop.OwnPlaces) ctx.Items[Base.Service.SecurityHeaders.FrameSelfKey] = true;
        Base.Service.SecurityHeaders.Apply(ctx);
        if (scope.Client.Device is null) ctx.Response.Cookies.Append(DeviceMark.CookieName(app, ctx.Request.IsHttps), DeviceMark.New(), DeviceMark.Options(ctx.Request));
    }

    /// <summary>The hint of the previous request, if it left one: the cookie is read and cleared in the same breath, so a hint is shown once.</summary>
    private async ValueTask<HintData?> ReadHintAsync(HttpContext ctx, Caller? caller, CancellationToken ct)
    {
        var name = Cookies.HintName(app, ctx.Request.IsHttps);
        if (ctx.Request.Path == OutsideWindow.DonePath) return null;          // the window of a connect only passes on: the hint is for the page that waits (decision 1054)
        if (ctx.Request.Headers.ContainsKey(ProbeHeader)) return null;        // the dialog script only asks whether the page is still there; the hint stays for the page it reloads
        if (!ctx.Request.Cookies.TryGetValue(name, out var raw)) return null;
        ctx.Response.Cookies.Append(name, "", Cookies.Options(ctx.Request, TimeSpan.Zero));
        var hint = HintCookie.Decode(raw);
        // a hint about a thing (decision 571): the name is asked once, and only when the text has a place for it
        if (hint?.Item is not null && SetFor(ctx, caller).TryGet(hint.Key, out var text) && System.Text.Encoding.UTF8.GetString(text).Contains("{" + HintNames.Place + "}"))
            hint = hint with { Name = await HintNames.AskAsync(hint, ctx.RequestServices.GetService<IHintNames>(), caller, ct) };
        return hint;
    }

    /// <summary>
    /// The one bounce of a page that another site sends people to (<see cref="PageAttribute.BounceCrossSite"/>): a visit without a session that may have arrived from another site, where the browser withheld the <c>SameSite=Strict</c> cookie, is answered with a
    /// page that goes on to the same address, marked as bounced. That second request starts on our own site, so a signed-in person's cookie comes with it and they are not asked to sign in again. No bounce when the browser says the visit came from this site or
    /// from nowhere (<c>same-origin</c>, <c>same-site</c>, <c>none</c>: the cookie would have come, so there really is no session) and none when it is the second request. True when answered.
    /// </summary>
    private async Task<bool> BounceAsync(HttpContext ctx, RequestScope scope, long t0)
    {
        var request = ctx.Request;
        if (!HttpMethods.IsGet(request.Method) || request.Query.ContainsKey(PageAttribute.BounceMark)) return false;
        if (request.Headers.TryGetValue("Sec-Fetch-Site", out var site) && site.ToString() is "same-origin" or "same-site" or "none") return false;
        var here = RequestChecks.LocalOrNull(request.Path.ToUriComponent() + request.QueryString.ToUriComponent());
        if (here is null) return false;
        SetCounts(ctx, scope, 0, t0, Stopwatch.GetTimestamp());
        await GoOn.WriteAsync(ctx, SetFor(ctx, null), here + (here.Contains('?') ? "&" : "?") + PageAttribute.BounceMark + "=" + (info.BounceCrossSite ? "1" : PageAttribute.BounceFromOutside));
        return true;
    }

    private static string WithoutBounceMark(HttpRequest request) => !request.Query.ContainsKey(PageAttribute.BounceMark)
        ? request.QueryString.ToUriComponent()
        : QueryString.Create(request.Query.Where(q => !string.Equals(q.Key, PageAttribute.BounceMark, StringComparison.OrdinalIgnoreCase))).ToUriComponent();      // the query finds a name in any case

    private static void ToSignIn(HttpContext ctx)
    {
        // where to come back to: this page and its query; only a path of this server (an odd request path is dropped, never passed on)
        var next = RequestChecks.LocalOrNull(ctx.Request.Path.ToUriComponent() + WithoutBounceMark(ctx.Request));
        ctx.Response.StatusCode = StatusCodes.Status303SeeOther;
        ctx.Response.Headers.Location = next is null ? "/sign-in" : "/sign-in?next=" + Uri.EscapeDataString(next);
        ctx.Response.Headers.CacheControl = "no-store";
    }

    /// <summary>
    /// The answer of <see cref="PageResult.RedirectOut"/>: checked by <see cref="OutRedirect"/> (with the environment: only Development lets a loopback address use http and any port), then a page that moves on to the normalised address (<see cref="GoOn"/>). A refusal is a mistake of the
    /// code of the page: it is logged (host and path, never the query or the fragment) and the answer is a 500 that names nothing of the address.
    /// </summary>
    private async Task RedirectOutAsync(HttpContext ctx, RequestScope scope, Caller? caller, PageResult result, long t0, long t1)
    {
        var development = (ctx.RequestServices.GetService<Microsoft.AspNetCore.Hosting.IWebHostEnvironment>() ?? ctx.RequestServices.GetService<Microsoft.Extensions.Hosting.IHostEnvironment>()) is { } env && Microsoft.Extensions.Hosting.HostEnvironmentEnvExtensions.IsDevelopment(env);
        var to = result.Out;
        if (OutRedirect.Refusal(to, result.OutHosts, development) is { } why)
        {
            log.LogError("Page {Route} wanted to redirect out to {Target}: refused, {Reason}", info.Route, OutRedirect.ForLog(to), why);
            await Plain(ctx, new Error(ErrorKind.Failed, "failed", "The redirect was refused."), caller);
            return;
        }
        log.LogInformation("Page {Route} redirects out to {Target}", info.Route, OutRedirect.ForLog(to));
        SetCounts(ctx, scope, 0, t0, t1);
        await GoOn.WriteAsync(ctx, SetFor(ctx, caller), to!.AbsoluteUri);
    }

    /// <summary>The answer of a page that gives a file (<see cref="PageContext.File"/>, <see cref="PageResult.File"/>, decision 586): the page's guard has run; the connection of the request is given back before the first byte, so a long download holds none.</summary>
    private static async Task AnswerFileAsync(HttpContext ctx, RequestScope scope, IFileAnswer file, long t0, long t1)
    {
        SetCounts(ctx, scope, 0, t0, t1);
        try
        {
            await scope.Sql.ReleaseAsync();
            await file.ExecuteAsync(ctx);
        }
        finally { await file.DisposeAsync(); }           // the answer closes its stream itself; this is for the road where the connection could not be given back
    }

    /// <summary>
    /// The answer of <see cref="PageResult.HandBack"/> (decision 587): only to a scheme on the app's list (<see cref="HandBackSchemes"/>), else a mistake of the code, logged with the scheme and the host and answered with a 500. The answer is 200 with
    /// <c>Refresh: 0; url=...</c> and the page of <see cref="HandBackPage"/>; the address is never logged (it holds a code).
    /// </summary>
    private async Task HandBackAsync(HttpContext ctx, RequestScope scope, Caller? caller, PageResult result, long t0, long t1)
    {
        var address = result.To!;
        if (ctx.RequestServices.GetService<HandBackSchemes>() is not { } schemes || !schemes.Allows(result.HandBackScheme!))
        {
            log.LogError("Page {Route} wanted to hand back to the scheme {Scheme}, which is not in HandBackSchemes: refused", info.Route, result.HandBackScheme);
            await Plain(ctx, new Error(ErrorKind.Failed, "failed", "The hand-back was refused."), caller);
            return;
        }
        ctx.Response.Headers["Refresh"] = "0; url=" + address;
        await RenderAsync(ctx, scope, caller, new HandBackPage(shell?.Mark ?? new Glyph(""), address), StatusCodes.Status200OK, null, t0, t1, Stopwatch.GetTimestamp());
    }

    /// <summary>The request header of a fetch made by the dialog script; <c>X-Base-Probe</c> asks for a page without reading the hint.</summary>
    /// <summary>A person opening a page: the browser says so (a document, not a prefetch, a prerender, a frame or a fetch). A request that says nothing is no visit: a tool or a link checker must not start the guided setup.</summary>
    private static bool IsRealVisit(HttpRequest request) =>
        RequestChecks.IsSilentCandidate(request) && request.Headers.TryGetValue("Sec-Fetch-Dest", out var dest) && dest.ToString() == "document" && !request.Headers.ContainsKey(DialogHeader) && !request.Headers.ContainsKey(ProbeHeader);

    internal const string DialogHeader = "X-Base-Dialog", ProbeHeader = "X-Base-Probe";
    internal const string AutoSaveHeader = "X-Base-Autosave", SavedHeader = "X-Base-Saved";

    /// <summary>The line on top of a printed page (decision 951): the page's name, the app and today's date. Hidden on screen (elements.css); print.css shows it.</summary>
    private static void PrintHead(ref Html b, PageBody body, ShellInfo shell)
    {
        b.Open(Tag.P); b.Class("print-head"u8);
        if (body.TitleKey is not null || body.TitleText is not null) { b.Open(Tag.B); if (body.TitleKey is not null) b.T(body.TitleKey); else b.Text(body.TitleText!); b.Close(Tag.B); }
        b.Open(Tag.Span); b.Text(shell.AppName); b.Close(Tag.Span);
        // the date alone as text: a <time> with the second would make two answers of the same page differ
        Span<char> date = stackalloc char[Format.BufferSize];
        b.Open(Tag.Span); b.Text(date[..Format.Date(date, b.Context.Now, b.Context.Zone, b.Texts.Format)]); b.Close(Tag.Span);
        b.Close(Tag.P);
    }

    /// <summary>A 302 to another server (<see cref="PageContext.Away"/>, a get): the silent sign-in through the hub (decision 758).</summary>
    private static void Found(HttpContext ctx, RequestScope scope, string to, long t0, long t1)
    {
        ctx.Response.StatusCode = StatusCodes.Status302Found;
        ctx.Response.Headers.Location = to;
        ctx.Response.Headers.CacheControl = "no-store";
        SetCounts(ctx, scope, 0, t0, t1);
    }

    private static void SeeOther(HttpContext ctx, RequestScope scope, string to, long t0, long t1)
    {
        // a dialog the script fetched (DialogHost.js, decision 483) must not follow the redirect (that would read the hint in the fetch): it gets the address in a header and decides itself
        if (ctx.Request.Headers.ContainsKey(DialogHeader)) { ctx.Response.StatusCode = StatusCodes.Status204NoContent; ctx.Response.Headers["X-Base-Location"] = to; }
        else { ctx.Response.StatusCode = StatusCodes.Status303SeeOther; ctx.Response.Headers.Location = to; }
        ctx.Response.Headers.CacheControl = "no-store";
        SetCounts(ctx, scope, 0, t0, t1);
    }

    private static void SetCounts(HttpContext ctx, RequestScope scope, int bytes, long t0, long t1)
    {
        ctx.Response.Headers["Server-Timing"] = string.Create(CultureInfo.InvariantCulture, $"shell;dur={Ms(t0, t1):0.0}, total;dur={Ms(t0, Stopwatch.GetTimestamp()):0.0}");
        SetCountsHeader(ctx.Response, scope, bytes);
    }

    private static void SetCountsHeader(HttpResponse response, RequestScope scope, int bytes)
    {
        response.Headers["X-Base-Counts"] = string.Create(CultureInfo.InvariantCulture,
            $"calls={scope.ServiceCalls}, trips={scope.Trips}, statements={scope.Statements}, bytes={bytes}, wtrips={scope.WriteTrips}, wstatements={scope.WriteStatements}, conns={scope.Connections}, fconns={scope.ForeignConnections}, rtrips={scope.Renewal.Trips}");
        // what this page paid to refill a shared cache that ran out (RequestScope.Refill): told apart, only when there was any, and never in the counts above
        if (scope.Refill.Trips > 0) response.Headers["X-Base-Refill"] = string.Create(CultureInfo.InvariantCulture, $"trips={scope.Refill.Trips}, statements={scope.Refill.Statements}");
    }

    private void CheckBudget(RequestScope scope, int bytes)
    {
        if (scope.ServiceCalls <= budget.Calls && scope.Trips <= budget.Trips && bytes <= budget.Kb * 1000) return;
        log.LogWarning("Page {Route} is over its budget: calls {Calls}/{MaxCalls}, trips {Trips}/{MaxTrips}, bytes {Bytes}/{MaxBytes}",
            info.Route, scope.ServiceCalls, budget.Calls, scope.Trips, budget.Trips, bytes, budget.Kb * 1000);
    }

    /// <summary>The answer to an error: a page in the look of the base for a browser, the short plain text for anything else.</summary>
    private Task Plain(HttpContext ctx, Error error, Caller? caller = null) => errors.WriteAsync(ctx, error, caller);
}
