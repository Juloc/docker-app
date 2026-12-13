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

    /// <summary>
    /// The language of a request: the person's own choice when they have one (one of the app's languages), else what the browser asks for (<c>Accept-Language</c>, the highest
    /// weight first), else German, the default of the family. A person who is not signed in (the door) so reads the page in the language of their browser.
    /// </summary>
    public TextSet For(string? language, string? acceptLanguage)
    {
        if (language is not null && sets.TryGetValue(language, out var own)) return own;
        if (string.IsNullOrEmpty(acceptLanguage) || acceptLanguage.Length > 200) return sets[Texts.Default];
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
        return best ?? sets[Texts.Default];
    }
}

public static class PageHost
{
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
        services.AddSingleton(new Assets(all, new Dictionary<string, byte[]> { [AccentPresets.SwatchFile] = AccentPresets.SwatchCss() }));
        // one memory of the posts that wait for a proof (AUTH-15) for every page of the app: the page that is refused and the confirm page are mapped by different calls
        services.AddSingleton(sp => new ResumeMemory(sp.GetService<TimeProvider>()));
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
        var sp = endpoints.ServiceProvider;
        sp.VerifyServices();
        var assets = sp.GetRequiredService<Assets>();
        assets.Map(endpoints);
        var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("Base.Ui.Pages");
        var texts = sp.GetRequiredService<TextCatalog>();
        var app = sp.GetRequiredService<AppId>();
        var shell = sp.GetService<ShellInfo>();
        var errors = sp.GetRequiredService<ErrorPages>();
        var typed = new StepUpMemory(sp.GetService<TimeProvider>());
        var resume = sp.GetRequiredService<ResumeMemory>();
        MapAccent(endpoints);
        var pageTypes = assemblies.SelectMany(a => a.GetTypes()).Where(t => !t.IsAbstract && t.IsAssignableTo(typeof(Page)) && include(t)).ToList();
        // the desk page of the app (decision 503): where a visit to one of its places leads when the app shows its places as windows
        if (DeskPlaces.DeskRoute(pageTypes.Select(t => t.GetCustomAttribute<PageAttribute>()).OfType<PageAttribute>()) is { } deskRoute) sp.GetService<DeskFrames>()?.NoteDeskPath(deskRoute);
        foreach (var type in pageTypes)
        {
            var info = type.GetCustomAttribute<PageAttribute>() ?? throw new InvalidOperationException($"The page {type.Name} has no [Page(route, permission)].");
            var runner = new PageRunner(ActivatorUtilities.CreateFactory(type, Type.EmptyTypes), OwnFiles(assets, type), info, type.GetCustomAttribute<BudgetAttribute>() ?? new BudgetAttribute { IsDefault = true }, assets, texts, app, log, shell, errors, typed, resume);
            if (!info.PostOnly) endpoints.MapGet(info.Route, runner.GetAsync).ExcludeFromDescription();
            // a page takes a post only when it overrides Post: any other page answers 405 to it
            if (type.GetMethod(nameof(Page.Post))!.DeclaringType != typeof(Page)) endpoints.MapPost(info.Route, runner.PostAsync).ExcludeFromDescription();
        }
        // a part is a page that answers its component alone (a fragment) when the loader asks, and a small whole page when a person opens its address
        foreach (var type in assemblies.SelectMany(a => a.GetTypes()).Where(t => !t.IsAbstract && t.IsAssignableTo(typeof(Part)) && include(t)))
        {
            var part = type.GetCustomAttribute<PartAttribute>() ?? throw new InvalidOperationException($"The part {type.Name} has no [Part(route, permission)].");
            var make = ActivatorUtilities.CreateFactory(type, Type.EmptyTypes);
            var info = new PageAttribute(part.Route, part.Permission);
            var runner = new PageRunner((sp, _) => new PartPage((Part)make(sp, null)), OwnFiles(assets, type), info, type.GetCustomAttribute<BudgetAttribute>() ?? new BudgetAttribute { IsDefault = true }, assets, texts, app, log, shell, errors, typed, resume, isPart: true, isWidget: type.IsAssignableTo(typeof(Widget)));
            endpoints.MapGet(info.Route, runner.GetAsync).ExcludeFromDescription();
        }
        return endpoints;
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
internal sealed class PageRunner(ObjectFactory make, string[] ownFiles, PageAttribute info, BudgetAttribute budget, Assets assets, TextCatalog texts, AppId app, ILogger log, ShellInfo? shell, ErrorPages errors, StepUpMemory typed, ResumeMemory resume, bool isPart = false, bool isWidget = false)
{
    /// <summary>The body of a posted page at most (SEC-04), unless the page declares its own limit: a form is small; a larger body is refused while it is read.</summary>
    private int MaxPostBytes => info.MaxBody;

    /// <summary>How long the hint cookie lives: it only has to reach the next page.</summary>
    private static readonly TimeSpan HintAge = TimeSpan.FromSeconds(30);

    /// <summary>What this page may ask for, sent with every page so the walkthrough compares the counts of <c>X-Base-Counts</c> with the page's own budget (TEST-04): <c>calls=3, trips=3, kb=100</c>.</summary>
    private readonly string _budgetHeader = string.Create(CultureInfo.InvariantCulture, $"calls={budget.Calls}, trips={budget.Trips}, kb={budget.Kb}") + (budget.IsDefault ? "" : ", declared=1") + (isPart || budget.Ms > 0 ? string.Create(CultureInfo.InvariantCulture, $", ms={(budget.Ms > 0 ? budget.Ms : Part.Milliseconds)}") : "");

    private readonly ObjectFactory _make = make;

    /// <summary>The fields the page keeps across a step-up (its attribute); null when it names none, which is the default: nothing is kept.</summary>
    private readonly HashSet<string>? _keep = info.KeepOnStepUp.Length == 0 ? null : [.. info.KeepOnStepUp];

    private static double Ms(long from, long to) => Stopwatch.GetElapsedTime(from, to).TotalMilliseconds;

    /// <summary>The texts of this request: the person's language, else the browser's.</summary>
    private TextSet SetFor(HttpContext ctx, Caller? caller) =>
        texts.For(caller?.Language ?? (caller is null ? Cookies.LanguageValue(ctx.Request.Cookies[Cookies.LanguageName(app, ctx.Request.IsHttps)], texts.Languages) : null), ctx.Request.Headers.AcceptLanguage);

    /// <summary>
    /// The zone and the moment "now" of this request, for the server's formats (<c>h.At</c>, <c>h.Ago</c>, ...). The clock is the app's (CODE-05). The zone is the person's (<see cref="Zones"/>: their choice, else the zone their device told, else the
    /// installation's), made from what the caller statement already brought, so it costs no trip; a request without a person, or an app without <see cref="Zones"/>, shows UTC.
    /// </summary>
    private static FormatContext FormatFor(HttpContext ctx, Caller? caller) =>
        new(ctx.RequestServices.GetService<Zones>()?.For(caller) ?? TimeZoneInfo.Utc, (ctx.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System).GetUtcNow());

    /// <summary>The caller of the cookie (one statement), and the renewed cookie when the session was renewed. Also where the request's client (address, user agent) is read, once.</summary>
    private async ValueTask<Caller?> ResolveAsync(HttpContext ctx, RequestScope scope)
    {
        var request = ctx.Request;
        var client = ctx.RequestServices.GetService<IClientReader>()?.Read(ctx) ?? new ClientInfo(ctx.Connection.RemoteIpAddress?.ToString() ?? "?", request.Headers.UserAgent.ToString(), ClientInfo.Plain(ctx.Connection.RemoteIpAddress), Host: ClientInfo.HostOf(request));
        scope.SetClient(client with { Device = DeviceMark.Read(request, app) });
        var caller = await scope.ResolveCallerAsync(request.Cookies[Cookies.SessionName(app, request.IsHttps)], ctx.RequestAborted);
        if (scope.NewSessionToken is { } fresh)
            ctx.Response.Cookies.Append(Cookies.SessionName(app, request.IsHttps), fresh, Cookies.Options(request, TimeSpan.FromDays(Cookies.SessionDays)));
        return caller;
    }

    /// <summary>The security headers of the answer (SEC-01). A page that is <see cref="PageAttribute.NeverFramed"/> drops the frame ancestor the middleware may have allowed, so it is never framed by anybody.</summary>
    private void Headers(HttpContext ctx)
    {
        if (info.NeverFramed) ctx.Items.Remove(Base.Service.SecurityHeaders.FrameKey);
        if (isWidget) ctx.Items[Base.Service.SecurityHeaders.WidgetPageKey] = true;
        // a place of an app whose desk shows its places as windows may be framed by its own origin (decision 502); never the desk itself (it names the workspace), a page that is never framed, a part
        if (!isPart && !info.NeverFramed && !info.IsWorkspace && OwnPlaces(ctx)) { ctx.Items[Base.Service.SecurityHeaders.OwnPlaceKey] = true; ctx.Response.Headers.Append("Vary", "Sec-Fetch-Dest, Sec-Fetch-Site"); }       // the page differs in a window of the desk (decision 507)
        if (info.StyleNonce) ctx.Items[Base.Service.SecurityHeaders.StyleNonceKey] = Base.Service.SecurityHeaders.NewStyleNonce();
        Base.Service.SecurityHeaders.Apply(ctx);
    }

    /// <summary>
    /// Whether the page is shown in a window of the desk of its own app (decision 507): the app's desk shows its places as windows (<c>OwnPlaces</c>) and the browser says the page is in a frame of the same origin. Such a page has no navigation of places.
    /// </summary>
    internal static bool InDeskWindow(HttpContext ctx) =>
        OwnPlaces(ctx) && ctx.Request.Headers.TryGetValue("Sec-Fetch-Dest", out var dest) && dest.ToString() == "iframe"
        && ctx.Request.Headers.TryGetValue("Sec-Fetch-Site", out var site) && site.ToString() == "same-origin";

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

        // the shell: the caller, one trip; then the permission, in memory
        var caller = await ResolveAsync(ctx, scope);
        if (caller is null && !info.IsPublic)
        {
            if (info.BounceCrossSite && await BounceAsync(ctx, scope, t0)) return;
            ToSignIn(ctx, info.BounceCrossSite);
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

        // load: all data, before the first byte is written
        var page = (Page)_make(ctx.RequestServices, null);
        page.Begin(_keep);
        var pc = new PageContext(scope, caller, ctx.Request, ct, memory: resume, app: app);
        try
        {
            await page.Load(pc);
            if (pc.StepUp is { } confirm) { SeeOther(ctx, scope, ConfirmAddress(ctx.Request.Path.ToUriComponent() + ctx.Request.QueryString.ToUriComponent(), confirm, null), t0, t1); return; }
            if (pc.Error is { } failed) { await Plain(ctx, failed, caller); return; }
            if (pc.RedirectTo is { } to) { SeeOther(ctx, scope, to, t0, t1); return; }
            if (pc.Answered is { } file) { await AnswerFileAsync(ctx, scope, file, t0, t1); return; }
            var t2 = Stopwatch.GetTimestamp();
            // back from the confirm page: the form shows what was typed before the step-up asked for a proof (once)
            if (caller is not null && typed.Take(caller.SessionId, ctx.Request.Path.Value ?? "/") is { } back) page.SetForm(new FormState(back, null));

            await RenderAsync(ctx, scope, caller, page, pc.StatusCode ?? StatusCodes.Status200OK, await ReadHintAsync(ctx, caller, ct), t0, t1, t2);
        }
        finally { await pc.DisposeFilesAsync(); }       // a file answer that lost to a failure, a redirect or a step-up, or that never ran, does not keep its stream open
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
        var b = new Html(content, set, caller?.FormToken, new IconSet(assets.Url("icons.svg"), shell?.FilledIcons ?? false), new PageUses(), FormatFor(ctx, caller));
        page.Part.Define().Write(ref b);
        var t3 = Stopwatch.GetTimestamp();

        var response = ctx.Response;
        response.StatusCode = StatusCodes.Status200OK;
        response.ContentType = "text/html; charset=utf-8";
        response.Headers.CacheControl = "no-store";
        response.Headers["Server-Timing"] = string.Create(CultureInfo.InvariantCulture,
            $"shell;dur={Ms(t0, t1):0.0}, data;dur={Ms(t1, t2):0.0}, render;dur={Ms(t2, t3):0.0}, total;dur={Ms(t0, t3):0.0}");
        SetCountsHeader(response, scope, content.WrittenCount);
        response.Headers["X-Base-Budget"] = _budgetHeader;
        response.ContentLength = content.WrittenCount;
        CheckBudget(scope, content.WrittenCount);
        var writer = response.BodyWriter;
        writer.Write(content.WrittenSpan);
        await writer.FlushAsync(ctx.RequestAborted);
    }

    private static Task FragmentFailed(HttpContext ctx, Error error)
    {
        ctx.Response.StatusCode = error.Status;
        ctx.Response.Headers.CacheControl = "no-store";
        ctx.Response.ContentType = "text/plain; charset=utf-8";
        return ctx.Response.WriteAsync($"{error.Status} {error.Message}", ctx.RequestAborted);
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

        await RunPostAsync(ctx, scope, caller, form, null, t0, t1);
    }

    /// <summary>
    /// What the page does with a form that has passed the guard, and what the pipeline does with its answer. Also the re-run of a post after a proof (AUTH-15, <paramref name="resumed"/>): the guard of the original post (origin, fetch site, body limit, token) has passed
    /// then and is checked once more by <see cref="Holds"/>, the request that brings it here is the confirm page's own post (which passed the same guard), and the permission is asked again, here.
    /// </summary>
    private async Task RunPostAsync(HttpContext ctx, RequestScope scope, Caller? caller, FormData form, ResumedPost? resumed, long t0, long t1)
    {
        var request = ctx.Request;
        var ct = ctx.RequestAborted;
        if (resumed is not null && caller is not null && !info.IsPublic && !scope.Allows(info.Permission)) { await Plain(ctx, Error.Forbidden(), caller); return; }
        // a post that is run again after a proof reads the request it was posted as: the original path, query, route values and form (the confirm page's own request carries none of them); put back when it is over
        Microsoft.AspNetCore.Http.PathString savedPath = default;
        Microsoft.AspNetCore.Http.QueryString savedQuery = default;
        Microsoft.AspNetCore.Http.IFormCollection? savedForm = null;
        Microsoft.AspNetCore.Routing.RouteValueDictionary? savedRoute = null;
        if (resumed is not null)
        {
            savedPath = request.Path; savedQuery = request.QueryString; savedForm = request.Form; savedRoute = request.RouteValues;
            request.Path = resumed.Path;
            request.QueryString = new Microsoft.AspNetCore.Http.QueryString(resumed.Query);
            request.Form = form.Raw;
            request.RouteValues = new Microsoft.AspNetCore.Routing.RouteValueDictionary(resumed.Route.ToDictionary(r => r.Key, r => (object?)r.Value));
        }
        try { await FinishPostAsync(ctx, scope, caller, form, resumed, t0, t1); }
        finally
        {
            if (resumed is not null)
            {
                request.Path = savedPath; request.QueryString = savedQuery; request.Form = savedForm!; request.RouteValues = savedRoute!;
            }
        }
    }

    private async Task FinishPostAsync(HttpContext ctx, RequestScope scope, Caller? caller, FormData form, ResumedPost? resumed, long t0, long t1)
    {
        var request = ctx.Request;
        var ct = ctx.RequestAborted;
        var page = (Page)_make(ctx.RequestServices, null);
        page.Begin(_keep);
        var pc = new PageContext(scope, caller, request, ct, resumed, resume, app);
        var result = await page.Post(pc, form);
        if (pc.StepUp is { } confirm)
        {
            if (result.Answer is { } lostToStepUp) await lostToStepUp.DisposeAsync();
            // the person is sent to confirm and back to this page: what they typed (but nothing secret) waits for them in the memory of this server, for this session and this page,
            // and the whole post waits for the proof (a post that is run again after a proof does not wait a second time: the person confirms again and presses again)
            var path = resumed?.Path ?? request.Path.Value ?? "/";
            if (caller is not null) if (_keep is not null) typed.Keep(caller.SessionId, path, form.Raw, _keep);
            var kept = resumed is null && caller is not null ? KeepForProof(ctx, caller, form) : null;
            SeeOther(ctx, scope, ConfirmAddress(resumed?.PathAndQuery ?? request.Path.ToUriComponent() + request.QueryString.ToUriComponent(), confirm, kept), t0, t1);
            return;
        }
        if (pc.Error is { } failed) { if (result.Answer is { } lostToFailure) await lostToFailure.DisposeAsync(); await Plain(ctx, failed, caller); return; }

        if (result.Which == PageResult.Kind.Resume)
        {
            // only the confirm page may answer so, and only after its proof succeeded (its Post says so): the person has a proof now, which this request's caller does not know yet
            if (info.Route != StepUpRule.ConfirmPath || caller is null) { await Plain(ctx, Error.Invalid("invalid", "This page takes no such step."), caller); return; }
            scope.MarkConfirmed((ctx.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System).GetUtcNow());
            caller = scope.Caller!;
            var post = resume.Take(caller.SessionId, result.ResumeId);
            if (post is not null && post.Runner.Holds(post, caller))
            {
                var data = new FormData(new Microsoft.AspNetCore.Http.FormCollection(post.Fields.ToDictionary(f => f.Key, f => f.Value)));
                await post.Runner.RunPostAsync(ctx, scope, caller, data, post, t0, t1);
                return;
            }
            // nothing is kept any more (too old, the server started again, another session): never nothing, the person is told to press again
            result = PageResult.Redirect(result.To!, "stepup.resume_lost");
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
                if (result.SessionToken is { } session)
                    ctx.Response.Cookies.Append(Cookies.SessionName(app, request.IsHttps), session, Cookies.Options(request, TimeSpan.FromDays(Cookies.SessionDays)));
                else if (result.EndSession)
                {
                    ctx.Response.Cookies.Append(Cookies.SessionName(app, request.IsHttps), "", Cookies.Options(request, TimeSpan.Zero));
                    // nothing of the signed-out person stays in this browser (decision 615): storage (local and session storage, IndexedDB, service workers, Cache Storage) and the HTTP cache of this origin; the cookies stay (the device and language cookies belong to the device)
                    ctx.Response.Headers["Clear-Site-Data"] = "\"cache\", \"storage\"";
                    // the sign-in that follows speaks the language this device used (decision 553): a plain cookie of one of the app's languages, nothing else
                    if (Cookies.LanguageValue(SetFor(ctx, caller).Language, texts.Languages) is { } used) ctx.Response.Cookies.Append(Cookies.LanguageName(app, request.IsHttps), used, Cookies.LanguageOptions(request));
                }
                if (result.DeviceToken is { } device)
                    ctx.Response.Cookies.Append(Cookies.DeviceName(app, request.IsHttps), device, Cookies.DeviceOptions(request, TimeSpan.FromDays(Cookies.DeviceDays)));
                if (result.StepToken is { } step)
                    ctx.Response.Cookies.Append(Cookies.StepName(app, request.IsHttps), step, Cookies.StepOptions(request, TimeSpan.FromMinutes(5)));
                else if (result.ClearStep)
                    ctx.Response.Cookies.Append(Cookies.StepName(app, request.IsHttps), "", Cookies.StepOptions(request, TimeSpan.Zero));
                if (result.Hint is { } key && SetFor(ctx, caller).Has(key))
                    ctx.Response.Cookies.Append(Cookies.HintName(app, request.IsHttps), HintCookie.Encode(key, result.HintValues, result.HintAction, result.HintItem), Cookies.Options(request, HintAge));
                if (RequestChecks.IsLocalPath(result.To!)) SeeOther(ctx, scope, result.To!, t0, t1);
                else { SetCounts(ctx, scope, 0, t0, t1); await GoOn.WriteAsync(ctx, SetFor(ctx, caller), result.To!); }       // another server: a page that moves on, not a redirect a form-action would refuse
                return;

            case PageResult.Kind.Show:
                // the answer is the page as the post left it: nothing is loaded again, nothing is kept
                await RenderAsync(ctx, scope, caller, page, result.ShowStatus, null, t0, t1, Stopwatch.GetTimestamp());
                return;

            case PageResult.Kind.ShowAgain:
                // the page is rendered again: its data is loaded as for a visit, the fields show what was entered and each error stands at its field
                await page.Load(pc);
                if (pc.StepUp is { } confirmAgain) { SeeOther(ctx, scope, ConfirmAddress(resumed?.PathAndQuery ?? request.Path.ToUriComponent() + request.QueryString.ToUriComponent(), confirmAgain, null), t0, t1); return; }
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
    /// Keeps the post of this request for the step-up that refused it (AUTH-15) and returns the id for the confirm page's address; null when it is not kept (the page opted out, an upload is part of it, it is the confirm page itself, the memory is full): the person then presses again.
    /// The token field is not kept (the session's own token is checked at the re-run against what the post carried).
    /// </summary>
    private string? KeepForProof(HttpContext ctx, Caller caller, FormData form)
    {
        var request = ctx.Request;
        if (!info.ResumeOnStepUp || info.Route == StepUpRule.ConfirmPath || info.IsPublic || request.Form.Files.Count > 0) return null;
        var fields = new Dictionary<string, Microsoft.Extensions.Primitives.StringValues>();
        long size = 0;
        foreach (var (name, values) in form.Raw)
        {
            if (name == RequestChecks.TokenField) continue;
            size += name.Length + values.Sum(v => (long)(v?.Length ?? 0));
            if (size > MaxPostBytes) return null;                     // cannot be larger than the body that was let in, but the memory never relies on that
            fields[name] = values;
        }
        var route = request.RouteValues.Where(r => r.Value is not null).ToDictionary(r => r.Key, r => Convert.ToString(r.Value, CultureInfo.InvariantCulture) ?? "");
        return resume.Keep(new ResumedPost
        {
            Session = caller.SessionId, Runner = this, Path = request.Path.Value ?? "/", Query = request.QueryString.ToUriComponent(), Route = route, Fields = fields,
            Token = request.Headers[RequestChecks.Header] == "1" ? null : form.Get(RequestChecks.TokenField), Until = resume.UntilFromNow(),
        });
    }

    /// <summary>The check of the form token once more, at the re-run: the post carried the session's token (or the script header), and the session is still the one that has it.</summary>
    private bool Holds(ResumedPost post, Caller caller) => post.Token is null || RequestChecks.TokenEquals(post.Token, caller.FormToken);

    private static readonly Error Refused = Error.Forbidden("request.refused", "Request refused.");
    private static readonly Error TooLarge = new(ErrorKind.TooLarge, "too_large", "The request is too large.");

    // ---- the answer ----

    private async Task RenderAsync(HttpContext ctx, RequestScope scope, Caller? caller, Page page, int status, HintData? hint, long t0, long t1, long t2)
    {
        // render: the body into a pooled buffer, then the head (it knows the title and which files the parts used), then one write
        var set = SetFor(ctx, caller);
        var body = new PageBody();
        page.Define(body);
        if (body.DesktopFrame is { } desktop) DesktopAnswer(ctx, scope, desktop);
        using var content = new PooledBuffer(16 * 1024);
        using var head = new PooledBuffer(2048);
        var uses = new PageUses();
        foreach (var file in ownFiles) uses.Add(file);
        uses.Workspace = info.Workspace;
        var icons = new IconSet(assets.Url("icons.svg"), shell?.FilledIcons ?? false);
        var b = new Html(content, set, caller?.FormToken, icons, uses, FormatFor(ctx, caller), page.PostedForm);
        b.Open(Tag.Body);
        var here = RequestChecks.LocalOrNull(ctx.Request.Path.ToUriComponent() + ctx.Request.QueryString.ToUriComponent()) ?? "/";
        if (body.IsBare)
        {
            // a widget: the tile's content and nothing around it (SHELL-04); the stylesheet makes the page transparent. Opened at its own address a part is still a page (PAGE-01): a heading nobody sees
            // (the widget's title, else the app's name) and the title of the document, so a screen reader and a tab say what it is
            b.Open(Tag.H1); b.Class("sr-only"u8); if (body.TitleKey is not null) b.T(body.TitleKey); else if (body.TitleText is not null) b.Text(body.TitleText); else b.Text(shell?.AppName ?? ""); b.Close(Tag.H1);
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
        }
        else if (caller is not null && shell is not null)
        {
            // the frame of every page of a signed-in person (SHELL-01): it reads nothing, everything it shows came with the caller
            var path = ctx.Request.Path.ToString();
            var inDesk = InDeskWindow(ctx);
            ShellFrame.Begin(ref b, shell, scope, caller, path, body.BackHref, body.TitleKey, body.TitleText, body.Badges, body.TopSlot, body.HeadMenuItems, inDesk: inDesk, place: body.NamedPlace);
            if (ctx.Request.Query.ContainsKey(DeskPlaces.NoDesk)) b.Use("kit.js");     // kit.js takes ?nodesk=1 out of the address (decision 509); a plain page loads it only then (JulOS)
            Hint.Of(hint).Write(ref b);
            // the way back is ONE, top left (UI-13): the page's own, or under the settings the settings (decision 488)
            if (!body.NoHead) new PageHead(body.TitleKey, body.TitleText, body.SubKey, body.SubText, body.BackHref ?? ShellFrame.SettingsBack(shell, path), body.ActionList, HeadWide(body), body.KeepsTitle).Write(ref b);
            b.Open(Tag.Div); b.Class("page"u8); b.Class(body.LayoutClasses);
            // the action bars of the page do not stay in the page: the pill of the frame carries them (a phone: "+" and "⋯"; wide: the floating bar)
            List<ActionBar>? bars = null;
            foreach (var c in body.Children)
            {
                if (c is ActionBar bar) (bars ??= []).Add(bar);
                else if (c is SettingsAreas areas) ShellFrame.AreaList(ref b, shell, scope, areas.Parent);
                else c.Write(ref b);
            }
            b.Close(Tag.Div);
            ShellFrame.End(ref b, shell, scope, caller, path, here, body.Badges, bars, inDesk: inDesk, place: body.NamedPlace);
        }
        else
        {
            b.Open(Tag.Main); b.Class("page"u8); b.Class(body.LayoutClasses);
            Hint.Of(hint).Write(ref b);
            if (!body.NoHead && (body.TitleKey is not null || body.TitleText is not null)) new PageHead(body.TitleKey, body.TitleText, body.SubKey, body.SubText, body.BackHref, body.ActionList).Write(ref b);
            foreach (var c in body.Children) c.Write(ref b);
            b.Close(Tag.Main);
        }
        b.Close(Tag.Body);
        b.Close(Tag.Html);
        PageDocument.WriteHead(new Html(head, set), body.TitleKey, body.TitleText, shell?.AppName, set, caller, assets, uses, shell?.Installable ?? false, shell?.Look, ctx.Items[Base.Service.SecurityHeaders.StyleNonceKey] as string,
            shell is { Dock: true } && caller is not null ? ctx.Items[Base.Service.SecurityHeaders.FrameKey] as string : null);
        var t3 = Stopwatch.GetTimestamp();

        var bytes = head.WrittenCount + content.WrittenCount;
        var response = ctx.Response;
        response.StatusCode = status;
        response.ContentType = "text/html; charset=utf-8";
        response.Headers.CacheControl = "no-store";
        response.Headers["Server-Timing"] = string.Create(CultureInfo.InvariantCulture,
            $"shell;dur={Ms(t0, t1):0.0}, data;dur={Ms(t1, t2):0.0}, render;dur={Ms(t2, t3):0.0}, total;dur={Ms(t0, t3):0.0}");
        SetCountsHeader(response, scope, bytes);
        response.Headers["X-Base-Budget"] = _budgetHeader;
        if (info.IsWorkspace) response.Headers["X-Base-Workspace"] = WorkspaceStart.Name(info.Workspace);
        response.ContentLength = bytes;
        CheckBudget(scope, bytes);

        var writer = response.BodyWriter;
        writer.Write(head.WrittenSpan);
        writer.Write(content.WrittenSpan);
        await writer.FlushAsync(ctx.RequestAborted);
    }

    /// <summary>
    /// What only a desktop page's answer has (SEC-02, decision 390 and 391): the content policy names the origins of the programs its host lists as the only ones a window may frame (never a value of the request; the page is still
    /// never framed itself), and a device that has no mark yet gets one, a long-lived cookie that says which device of the person asks. Both are set before the first byte is written.
    /// </summary>
    private void DesktopAnswer(HttpContext ctx, RequestScope scope, DeskFrame desktop)
    {
        desktop.Symbols = ctx.RequestServices.GetService<IAppSymbols>();
        ctx.Items[Base.Service.SecurityHeaders.FrameSrcKey] = desktop.Origins;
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
        await GoOn.WriteAsync(ctx, SetFor(ctx, null), here + (here.Contains('?') ? "&" : "?") + PageAttribute.BounceMark + "=1");
        return true;
    }

    private static void ToSignIn(HttpContext ctx, bool dropBounceMark = false)
    {
        // where to come back to: this page and its query; only a path of this server (an odd request path is dropped, never passed on)
        var query = ctx.Request.QueryString.ToUriComponent();
        if (dropBounceMark && ctx.Request.Query.ContainsKey(PageAttribute.BounceMark))
            query = QueryString.Create(ctx.Request.Query.Where(q => q.Key != PageAttribute.BounceMark)).ToUriComponent();
        var next = RequestChecks.LocalOrNull(ctx.Request.Path.ToUriComponent() + query);
        ctx.Response.StatusCode = StatusCodes.Status303SeeOther;
        ctx.Response.Headers.Location = next is null ? "/sign-in" : "/sign-in?next=" + Uri.EscapeDataString(next);
        ctx.Response.Headers.CacheControl = "no-store";
    }

    /// <summary>
    /// Where a step that needs a fresh proof leads (AUTH-15): the confirm page, with what the proof is for and the page to come back to, which is this request's own address (a page of a step has a get).
    /// Only a path of this server is ever passed on.
    /// </summary>
    private static string ConfirmAddress(string address, Error needed, string? resumeId)
    {
        var back = RequestChecks.LocalOrNull(address);
        var purpose = needed.Fields is { } f && f.TryGetValue(StepUpRule.PurposeField, out var p) ? p : null;
        var parts = new List<string>(3);
        if (purpose is not null) parts.Add("purpose=" + Uri.EscapeDataString(purpose));
        if (back is not null) parts.Add("next=" + Uri.EscapeDataString(back));
        if (resumeId is not null) parts.Add("resume=" + resumeId);              // base64url: nothing to escape
        return parts.Count == 0 ? StepUpRule.ConfirmPath : StepUpRule.ConfirmPath + "?" + string.Join('&', parts);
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
    internal const string DialogHeader = "X-Base-Dialog", ProbeHeader = "X-Base-Probe";

    /// <summary>The own actions of the bars that opted in to stand in the page head on a computer (<see cref="ActionBar.InHeadWide"/>).</summary>
    private static List<IComponent>? HeadWide(PageBody body)
    {
        List<IComponent>? list = null;
        foreach (var c in body.Children) if (c is ActionBar { InHeadWide: true } bar) (list ??= []).AddRange(bar.Actions);
        return list;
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

    private static void SetCountsHeader(HttpResponse response, RequestScope scope, int bytes) =>
        response.Headers["X-Base-Counts"] = string.Create(CultureInfo.InvariantCulture,
            $"calls={scope.ServiceCalls}, trips={scope.Trips}, statements={scope.Statements}, bytes={bytes}, wtrips={scope.WriteTrips}, wstatements={scope.WriteStatements}, conns={scope.Connections}, fconns={scope.ForeignConnections}, rtrips={scope.Renewal.Trips}");

    private void CheckBudget(RequestScope scope, int bytes)
    {
        if (scope.ServiceCalls <= budget.Calls && scope.Trips <= budget.Trips && bytes <= budget.Kb * 1000) return;
        log.LogWarning("Page {Route} is over its budget: calls {Calls}/{MaxCalls}, trips {Trips}/{MaxTrips}, bytes {Bytes}/{MaxBytes}",
            info.Route, scope.ServiceCalls, budget.Calls, scope.Trips, budget.Trips, bytes, budget.Kb * 1000);
    }

    /// <summary>The answer to an error: a page in the look of the base for a browser, the short plain text for anything else.</summary>
    private Task Plain(HttpContext ctx, Error error, Caller? caller = null) => errors.WriteAsync(ctx, error, caller);
}
