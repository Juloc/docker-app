using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Auth;
using Base.Web.Door;

namespace Base.Web.Pages;

/// <summary>
/// Several accounts on one browser (decision 1156): every account signed in here, one press to switch, "another account", and removing one. Public, because after a sign-out the others are chosen with nobody signed in; the proof is the kept cookie
/// (<c>SameSite=Strict</c>) and what it resolves to. A change is a post of a whole page load, from this app's own page (with the session's form token while somebody is signed in), never from a frame, and counted per address.
/// Of the form only the move and the session id are read. Only an app with <c>BaseAppOptions.SeveralAccounts</c> has this page.
/// </summary>
[Budget(Calls = 3, Trips = 24)]
[Page(Path, PageAttribute.Public, MaxBody = DoorPage.MaxBody, NeverFramed = true)]
internal sealed class AccountSwitchPage(ReadKeptAccounts read, MoveKeptAccount move, DropHubJoin dropJoin, HubJoinCookies joinCookies, AppRoles roles, AppId app, RateLimit limit, DoorBrand brand) : Page
{
    public const string Path = "/account-switch";

    /// <summary>Changes per address and minute.</summary>
    private const int PerMinute = 30;

    private IReadOnlyList<KeptAccount> _others = [];
    private (string Name, string Role)? _me;

    public override async ValueTask Load(PageContext c)
    {
        var tokens = Cookies.ReadKept(app, c.Request);
        var result = await c.Run(read, tokens);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _others = [.. result.Value.Accounts.Where(a => a.UserId != c.Caller?.UserId)];
        _me = c.Caller is { } me ? (me.Name, me.Role) : null;
        if (_me is null && _others.Count == 0) { c.Redirect("/sign-in"); return; }
        // what no longer resolves is dropped from the cookie, silently
        if (result.Value.Accounts.Count != tokens.Length) Cookies.WriteKept(c.Request.HttpContext.Response, c.Request, app, [.. result.Value.Accounts.Select(a => a.Token)]);
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var ctx = c.Request.HttpContext;
        // a whole page load of this origin with the normal cookie, never a frame or a script (the framed cookie of a desk never switches)
        if (!RequestChecks.IsTopLevelNavigation(c.Request) || Cookies.ReadSession(app, c.Request).Framed) return PageResult.Fail(Error.Forbidden("request.refused", "Request refused."));
        if (!limit.Allow("account-switch", ctx.ClientIp(), PerMinute, out var wait)) return PageResult.Fail(Error.TooMany(wait));
        KeptMove? asked = form.Get("do") switch { "switch" => KeptMove.Switch, "add" => KeptMove.Add, "remove" => KeptMove.Remove, _ => null };
        if (asked is not { } what) return PageResult.Fail(Error.Invalid("invalid", "The form could not be read."));
        _ = Guid.TryParse(form.Get("id"), out var target);

        var browser = DeviceMark.Read(c.Request, app);
        if (browser is null) ctx.Response.Cookies.Append(DeviceMark.CookieName(app, c.Request.IsHttps), browser = DeviceMark.New(), DeviceMark.Options(c.Request));

        var result = await c.Run(move, new KeptAsk(what, Cookies.ReadKept(app, c.Request), target, browser,
            c.Caller is { } who ? new KeptCurrent(who.SessionId, who.UserId, who.Name) : null));
        if (!result.Ok) return PageResult.Fail(result.Error!);
        if (result.Value.Kept is not { } kept) return PageResult.Redirect(Path);          // nothing changed (another tab was faster, or it is gone): no cookie is touched

        Cookies.WriteKept(ctx.Response, c.Request, app, kept);
        if (what == KeptMove.Remove) return PageResult.Redirect(Path);

        // what belongs to the account that left is not the next one's: a sign-in through the hub that waits, and the small cookies that name a place or a window
        if (joinCookies.Read(c.Request) is { } waiting) await c.Run(dropJoin, waiting);
        joinCookies.Clear(ctx);
        AccountCookies.ForgetPerson(ctx, app);
        if (result.Value.Token is not { } token) return PageResult.LeftAccount("/sign-in");          // "another account": as a sign-out, only the session and the device's worker and push stay
        ctx.Response.Headers["Clear-Site-Data"] = "\"cache\"";          // never "storage": it would remove the device's worker and push subscription; the next page clears the keys by the mark of the person
        return PageResult.SignedIn("/", token);
    }

    public override void Define(PageBody page)
    {
        var rows = new List<IComponent>();
        if (_me is { } me)
            rows.Add(new ListRow(new Avatar(me.Name), new Text(me.Name), me.Role.Length > 0 ? new RoleWord(roles, me.Role) : null, new RowEnd(new CurrentMark())));
        foreach (var a in _others)
            rows.Add(new ListRow(new Avatar(a.Name), new Text(a.Name), a.Roles.FirstOrDefault() is { } role ? new RoleWord(roles, role) : null,
                new RowEnd(Move("switch", a, new Button("accounts.use", ButtonKind.Tonal) { IconName = Ic.Right }), Move("remove", a, new Button("accounts.remove", ButtonKind.Quiet) { IconName = Ic.X }))));

        var body = new List<IComponent> { new RowList([.. rows]) };
        if (_others.Count >= KeptSessions.Max && _me is not null) body.Add(new Muted("accounts.full"));
        else if (_me is not null) body.Add(new Form(Path, new HiddenField("do", "add"), new Button("accounts.add", ButtonKind.Neutral) { Wide = true, IconName = Ic.UserPlus }) { Native = true });
        else body.Add(new LinkButton("/sign-in", "accounts.add", ButtonKind.Neutral) { Wide = true, IconName = Ic.UserPlus });

        if (_me is not null) page.Title("accounts.title").AddDialog(new DialogCard("accounts.title", "/", [.. body], [], []));
        else page.Door().Title("accounts.title").Add(new AuthCard(brand.Mark, "accounts.title", new LocalizedText(brand.Line), null, 0, 0, [.. body]));
    }

    private static Form Move(string what, KeptAccount a, Button key) =>
        new(Path, new HiddenField("do", what), new HiddenField("id", a.SessionId.ToString("D")), key) { Layout = "", Native = true };

    private sealed class RoleWord(AppRoles roles, string role) : IComponent
    {
        public void Write(ref Html h) => h.Text(Words.Role(roles, role, h.Texts.Language));
    }

    private sealed class CurrentMark : IComponent
    {
        public void Write(ref Html h)
        {
            Icon.WriteSmall(ref h, Ic.Check);
            h.Open(Tag.Span); h.T("accounts.current"); h.Close(Tag.Span);
        }
    }
}

/// <summary>The small cookies that name a place or a window of the person who leaves this browser.</summary>
internal static class AccountCookies
{
    public static void ForgetPerson(HttpContext ctx, AppId app)
    {
        var request = ctx.Request;
        foreach (var name in new[] { Cookies.FromName(app, request.IsHttps), Cookies.Name(app, "return", request.IsHttps), FloatWindows.CookieName(app, request.IsHttps) })
            if (request.Cookies.ContainsKey(name)) ctx.Response.Cookies.Append(name, "", Cookies.Options(request, TimeSpan.Zero));
    }
}
