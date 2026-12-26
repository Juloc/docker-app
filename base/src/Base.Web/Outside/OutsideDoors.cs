using System.Security.Cryptography;
using System.Text;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Door;

namespace Base.Web;

/// <summary>
/// The two doors of the connect of an outside account and the hub's door about its Google grant (<see cref="OutsideHubGrant"/>), which are not pages (SEC-03, decision 367), in the shape of the hub's flow (<see cref="HubDoors"/>), mapped only while the app names a provider and listed in <see cref="RawDoors.Outside"/>:
/// <list type="bullet">
/// <item><c>POST /outside/{provider}/connect</c>: the form of a page of a signed-in person (its own origin, the session, the session's form token, and the provider's permission; the fields <c>add</c>, <c>account</c> and <c>more</c> say what it is for, <see cref="OutsideAsk"/>). It makes the flow (<see cref="OutsideConnect.BeginAsync"/>), sets a short
/// <c>SameSite=Lax</c> cookie that holds the state (the one cookie that must come along with the navigation back from the provider), and answers with a page that moves on (<see cref="GoOn"/>: a 303 from a form to another server is refused by
/// <c>form-action 'self'</c>, decision 239) to the provider's host and no other (<see cref="OutRedirect"/>, decision 363). The state is a random value; only its hash is kept.</item>
/// <item><c>GET /outside/{provider}/callback</c>: the provider sends the browser here, OUTSIDE <c>/api</c>. The session cookie is <c>SameSite=Strict</c> and does not come on that cross-site navigation, so this door never reads a session. The state is looked up (once, ten
/// minutes) and must equal the <c>Lax</c> cookie; the code is stored sealed in the flow and the person goes on to the app's return path, where <c>FinishOutsideConnect</c> finishes it under THEIR OWN session (the flow holds the hash of the session that began it).
/// The flow is spent on the first look, also when the cookie does not match, the provider reports an error or the code is missing; every way out is a page that moves on into the app, to a local path the app named and a fixed result word.</item>
/// </list>
/// </summary>
internal static class OutsideDoors
{
    public static void MapOutsideDoors(this IEndpointRouteBuilder app)
    {
        app.MapPost(OutsidePaths.ConnectPattern, ConnectAsync).ExcludeFromDescription();
        app.MapGet(OutsidePaths.CallbackPattern, CallbackAsync).ExcludeFromDescription();
        app.MapPost(HubPaths.GoogleGrant, GrantAsync).ExcludeFromDescription();
    }

    /// <summary>The hub's server, no cookie and no origin: the signed token is the proof (SEC-04), and the body is cut off while it is read (<see cref="OutsideHubGrant"/>).</summary>
    private static async Task<IResult> GrantAsync(HttpContext ctx, OutsideHubGrant grant) => HubDoors.CutOff(ctx) ?? await grant.HandleAsync(ctx);

    private sealed class GoOnResult(string to) : IResult
    {
        public Task ExecuteAsync(HttpContext ctx) => GoOn.WriteAsync(ctx, ctx.RequestServices.GetRequiredService<TextCatalog>().For(null, ctx.Request.Headers.AcceptLanguage), to);
    }

    private static CookieOptions FlowOptions(HttpRequest request, TimeSpan maxAge) => new()
    {
        HttpOnly = true, Secure = request.IsHttps, SameSite = SameSiteMode.Lax,       // Lax on purpose: this cookie must come with the navigation from the provider
        Path = "/", MaxAge = maxAge, IsEssential = true,
    };

    /// <summary>One cookie per provider, so two connects in one browser do not overwrite each other.</summary>
    private static string CookieName(HttpContext ctx, OutsideProvider provider) => Cookies.Name(ctx.RequestServices.GetRequiredService<AppId>(), "oflow_" + provider.Name, ctx.Request.IsHttps);

    private static Task NotFound(HttpContext ctx) => ctx.RequestServices.GetRequiredService<ErrorPages>().WriteAsync(ctx, Error.NotFound());

    private const string WindowMark = ".w";

    /// <summary>Where a way out leads: the app's landing page, or for a flow in a window of its own the page that tells the waiting one (<see cref="OutsideWindow.DonePath"/>). Only the provider's name and a fixed word.</summary>
    internal static string End(OutsideProvider p, string result, bool window) =>
        window ? ConnectRules.WithQuery(OutsideWindow.DonePath, ("outside", p.Name), ("result", result)) : p.LandingFor(result);

    // ---- connect ----

    private static async Task<IResult> ConnectAsync(HttpContext ctx, string provider, OutsideRegistry registry, OutsideConnect connect)
    {
        if (registry.Find(provider) is not { } p) { await NotFound(ctx); return Results.Empty; }
        if (await HubDoors.OwnFormAsync(ctx) is not { } form) return Results.Empty;
        var request = ctx.Request;
        var scope = ctx.RequestServices.GetRequiredService<RequestScope>();
        scope.Enter();
        scope.SetClient(ctx.RequestServices.GetRequiredService<IClientReader>().Read(ctx));
        var caller = await scope.ResolveCallerAsync(Cookies.ReadSession(ctx.RequestServices.GetRequiredService<AppId>(), request).Value, ctx.RequestAborted);
        // a window a frame of another site's desk opened has not got the frame's (partitioned) session: it opens the app, where the person is signed in or signs in, and nothing is started (decision 1054)
        var window = HubDoors.OneOf(form, "window") == "1";
        if (caller is null) { if (window) return new GoOnResult(p.ReturnPath); await ctx.RequestServices.GetRequiredService<ErrorPages>().WriteAsync(ctx, Error.Unauthorized()); return Results.Empty; }
        // SEC-04 (c): the session's token in the form; and the permission the provider names (what is connected may send the person's data out)
        if (!RequestChecks.TokenEquals(HubDoors.OneOf(form, RequestChecks.TokenField), caller.FormToken)) { if (window) return new GoOnResult(p.ReturnPath); await HubDoors.Refuse(ctx, caller); return Results.Empty; }
        if (!scope.Allows(p.Permission)) { await HubDoors.Refuse(ctx, caller); return Results.Empty; }

        // a form that was sent inside a frame (a page without the part, or no script): the provider is never framed, so the answer is a page with one button that opens a new tab (decision 1054)
        var framed = !window && request.Headers.TryGetValue("Sec-Fetch-Dest", out var dest) && dest.ToString() == "iframe";
        var app = ctx.RequestServices.GetRequiredService<AppId>();
        // the session of a cross-site frame is its own (partitioned): a new tab has not got it, so the tab is the app itself, where the person presses once
        if (framed && Cookies.ReadSession(app, request).Framed) { await OpenInTabAsync(ctx, p, p.ReturnPath, "outside.new_tab", caller); return Results.Empty; }

        // what the start is for (decision 912): nothing, one more account, or one account again (with a larger set of permissions when named). A value that is not one of these is not a start
        var (account, more) = (HubDoors.OneOf(form, "account"), HubDoors.OneOf(form, "more"));
        Guid? again = Guid.TryParse(account, out var id) ? id : null;
        var begun = form.ContainsKey("account") && again is null
            ? Error.Invalid("outside.ask", "This connect cannot be started.")
            : await connect.BeginAsync(caller, p, $"{request.Scheme}://{request.Host}", new OutsideAsk(HubDoors.OneOf(form, "add") == "1", again, more.Length > 0 ? more : null), ctx.RequestAborted);
        if (!begun.Ok)
        {
            // a start that was refused for a reason the person can act on, or the hub not taking it (decision 892): the page the person lands on says so once, in words
            if (begun.Error!.Code is "outside.hub_unreachable" or "outside.too_many" or "outside.account_gone")
                ctx.Response.Cookies.Append(Cookies.HintName(ctx.RequestServices.GetRequiredService<AppId>(), request.IsHttps), HintCookie.Encode("err." + begun.Error.Code, [], null), Cookies.Options(request, TimeSpan.FromSeconds(30)));
            var word = begun.Error.Code == "outside.no_client" ? "noclient" : "failed";
            return new GoOnResult(End(p, word, window));
        }

        // the person goes to the provider's host and to no other (decision 363); a refusal is a mistake of the app's configuration: a 500 and a line with host and path, never the query
        // the same environment the page pipeline asks (PageHost.RedirectOutAsync)
        var env = (ctx.RequestServices.GetService<Microsoft.AspNetCore.Hosting.IWebHostEnvironment>() ?? ctx.RequestServices.GetService<Microsoft.Extensions.Hosting.IHostEnvironment>())!;
        var to = Uri.TryCreate(begun.Value.AuthorizeUrl, UriKind.Absolute, out var uri) ? uri : null;
        if (OutRedirect.Refusal(to, [p.AuthorizeHost], Microsoft.Extensions.Hosting.HostEnvironmentEnvExtensions.IsDevelopment(env)) is { } why)
        {
            ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Base.Web.Outside").LogError("Outside connect {Provider} wanted to redirect out to {Target}: refused, {Reason}", p.Name, OutRedirect.ForLog(to), why);
            await ctx.RequestServices.GetRequiredService<ErrorPages>().WriteAsync(ctx, StatusCodes.Status500InternalServerError, 0, "The redirect was refused.");
            return Results.Empty;
        }
        ctx.Response.Cookies.Append(CookieName(ctx, p), window ? begun.Value.State + WindowMark : begun.Value.State, FlowOptions(request, OutsideRules.FlowLifetime));
        if (framed)
        {
            var label = p.Name == OutsideProviders.GoogleName ? "outside.open_google" : "outside.open";
            await OpenInTabAsync(ctx, p, to!.AbsoluteUri, label, caller);
            return Results.Empty;
        }
        return new GoOnResult(to!.AbsoluteUri);
    }

    /// <summary>The small page of a start inside a frame: one link that opens a new tab (no handle on this page), to an address the server made (the provider's, or the app's landing page).</summary>
    private static Task OpenInTabAsync(HttpContext ctx, OutsideProvider p, string href, string label, Caller caller)
    {
        var card = new AuthCard(ctx.RequestServices.GetRequiredService<DoorBrand>().Mark, "outside.open_title", new T("outside.open_line"), null, 0, 0,
            new LinkButton(href, label, ButtonKind.Primary) { NewTab = true, Wide = true });
        return ctx.RequestServices.GetRequiredService<ErrorPages>().WriteCardAsync(ctx, StatusCodes.Status200OK, "outside.open_title", card, caller);
    }

    // ---- callback ----

    private static async Task<IResult> CallbackAsync(HttpContext ctx, string provider, OutsideRegistry registry, OutsideStore store)
    {
        if (registry.Find(provider) is not { } p) { await NotFound(ctx); return Results.Empty; }
        var q = ctx.Request.Query;
        var state = q["state"].Count == 1 ? q["state"][0] ?? "" : "";
        var code = q["code"].Count == 1 ? q["code"][0] ?? "" : "";
        var cookie = ctx.Request.Cookies[CookieName(ctx, p)] ?? "";
        ctx.Response.Cookies.Delete(CookieName(ctx, p), FlowOptions(ctx.Request, TimeSpan.Zero));      // the cookie has done its work whatever comes of it
        // a flow that runs in a window of its own says so after the state (a state has no dot); it only picks which of two fixed addresses the way back is
        var window = cookie.EndsWith(WindowMark, StringComparison.Ordinal);
        if (window) cookie = cookie[..^WindowMark.Length];
        if (!ConnectRules.StateShape(state)) return new GoOnResult(End(p, "failed", window));
        var hash = OutsideRules.StateHash(state);
        // the browser that began is the one that returns: the Lax cookie holds the same state. Anything else spends the flow.
        var sameBrowser = cookie.Length > 0 && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(cookie), Encoding.UTF8.GetBytes(state));
        if (!sameBrowser || q.ContainsKey("error") || code.Length is 0 or > 2048)
        {
            await store.SpendFlowAsync(hash, ctx.RequestAborted);
            var word = sameBrowser && q.ContainsKey("error") ? "denied" : "failed";          // the provider's own words are never passed on, only a fixed one
            return new GoOnResult(End(p, word, window));
        }
        // a second look at the same state finds the code set already: that spends the flow too, so a replay (or a prefetch) never leaves one waiting
        if (!await store.SetFlowCodeAsync(p.Name, hash, code, ctx.RequestAborted)) { await store.SpendFlowAsync(hash, ctx.RequestAborted); return new GoOnResult(End(p, "failed", window)); }
        return new GoOnResult(End(p, "ready", window));
    }
}
