using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Pages;

/// <summary>
/// The way back of <see cref="OutsideAllowPage"/>: a short <c>SameSite=Strict</c>, <c>HttpOnly</c> cookie that holds the NAME of the provider and, for a flow in a window of its own, <c>.w</c>. Never an address: <see cref="ConnectBackPage"/> reads the
/// name in the app's providers and builds the landing page's address itself.
/// </summary>
internal static class OutsideAllow
{
    private const string WindowMark = ".w";

    /// <summary>The name of the connect page's own window in <c>/outside/window</c> (decision 1145): no provider, its landing is <see cref="ConnectAskPage.Address"/>.</summary>
    public const string Connect = "base-connect";

    /// <summary>A connect of the connect page that runs in a window of its own (a frame of a desk, an installed app): its way back ends there.</summary>
    public static void RememberConnect(HttpContext ctx, AppId app) => ctx.Response.Cookies.Append(Name(app, ctx.Request.IsHttps), Connect + WindowMark, Options(ctx.Request));

    private static string Name(AppId app, bool https) => Cookies.Name(app, "allowfor", https);

    private static CookieOptions Options(HttpRequest request) => Cookies.Options(request, TimeSpan.FromMinutes(10));

    public static void Remember(HttpContext ctx, AppId app, string provider, bool window) =>
        ctx.Response.Cookies.Append(Name(app, ctx.Request.IsHttps), window ? provider + WindowMark : provider, Options(ctx.Request));

    /// <summary>Reads the cookie and takes it away: null when there is none or it names no provider of this app.</summary>
    public static (OutsideProvider? Provider, bool Window)? Take(HttpContext ctx, AppId app, OutsideRegistry registry, bool ai)
    {
        var name = Name(app, ctx.Request.IsHttps);
        if (!ctx.Request.Cookies.TryGetValue(name, out var value)) return null;
        Forget(ctx, app);
        var window = value.EndsWith(WindowMark, StringComparison.Ordinal);
        if (value == Connect + WindowMark) return (null, true);
        return AiLink.Find(registry, window ? value[..^WindowMark.Length] : value, ai) is { } provider ? (provider, window) : null;
    }

    public static void Forget(HttpContext ctx, AppId app)
    {
        var name = Name(app, ctx.Request.IsHttps);
        if (ctx.Request.Cookies.ContainsKey(name)) ctx.Response.Cookies.Delete(name, Options(ctx.Request));
    }
}

/// <summary>
/// "Allow in JulOS" (decision 1054): the app is linked to its hub but holds no right for Google (or, decision 1059, for the AI) there. One press asks the stored hub for the rights the connection already has plus <c>google</c> (<c>ai</c>), with the same service and the same proof as the connect page
/// (<see cref="BeginConnectAsk"/>, <c>connect.ask</c>); in a frame or an installed app it runs in a window of its own (<see cref="OutsideWindow"/>). The way back (<see cref="ConnectBackPage"/>) then leads to the provider's landing page with
/// <c>result=allowed</c>.
/// </summary>
[Page(OutsideAllowPage.Route, BasePermissions.Settings, MaxBody = 4096)]
internal sealed class OutsideAllowPage(OutsideRegistry registry, ReadConnectAsk read, BeginConnectAsk begin, BaseAppOptions options, AppId app, ShellInfo? shell = null) : Page
{
    public const string Route = "/settings/outside/{provider}/allow";

    private OutsideProvider? _provider;
    private ConnectionRow? _hub;
    private bool _framed;

    private async ValueTask<bool> ReadAsync(PageContext c)
    {
        // only Google's client and the AI can come from a hub
        if (AiLink.Find(registry, c.Route("provider"), options.BaseApp.HasFlag(BasePageSet.Ai)) is not { Name: OutsideProviders.GoogleName or AiLink.Name } p) { c.Fail(Error.NotFound()); return false; }
        var view = await c.Run(read, default);
        if (!view.Ok) { c.Fail(view.Error!); return false; }
        (_provider, _hub) = (p, view.Value.Connections.FirstOrDefault(r => r.Kind == ConnectionKind.Hub));
        return true;
    }

    public override async ValueTask Load(PageContext c)
    {
        // the session of a frame of another site is its own (partitioned): a window has not got it, so the way on is this page in a tab
        _framed = Cookies.ReadSession(app, c.Request).Framed;
        if (await ReadAsync(c) && _hub is null) c.Redirect(ConnectAskPage.Address);
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!await ReadAsync(c)) return PageResult.Fail(Error.NotFound());
        if (_hub is null) return PageResult.Redirect(ConnectAskPage.Address);
        // what the connection holds and this app may still ask for, plus Google or the AI (the name of the right is the name here)
        var scopes = AskRules.AskMore(options, _hub.Scopes, _provider!.Name == AiLink.Name ? AiLink.Name : OutsideHubClient.Scope);
        var started = await c.Run(begin, new ConnectStartInput(_hub.Origin, ConnectionKind.Hub, scopes, c.Origin));
        // this page has no fields, so a reason that belongs to a field of the connect page would be shown nowhere: here it is the reason of the whole press
        if (!started.Ok) return PageResult.Again(started.Error! with { Fields = null });
        OutsideAllow.Remember(c.Request.HttpContext, app, _provider!.Name, form.Get("window") == "1");
        return PageResult.GoOn(started.Value.Url);
    }

    public override void Define(PageBody page)
    {
        if (_provider is null) return;
        page.Title("outside.allow_title").Layout("narrow stack");
        SettingsBack.Apply(page, shell);
        var address = "/settings/outside/" + _provider.Name + "/allow";
        List<IComponent> parts = [new Muted(_provider.Name == AiLink.Name ? "outside.ai_allow_text" : "outside.allow_text")];
        if (Form.Problem is { } problem)
            // JulOS was not asked: say so, why, and where the connection can be looked at
            parts.Add(Notice.State(NoticeKind.Danger, new T("outside.allow_failed"), new ProblemText(problem), new LinkButton(ConnectAskPage.Address, "outside.allow_connection", ButtonKind.Neutral)));
        parts.Add(_framed ? new LinkButton(address, "outside.new_tab", ButtonKind.Primary) { NewTab = true, Wide = true } : new OutsideWindow(_provider.Name, new Form(address, new Button("outside.allow", ButtonKind.Primary)) { Confirms = "connect.ask" }));
        page.Add(new Card(null, [.. parts]));
    }
}
