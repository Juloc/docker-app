using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Pages;

/// <summary>
/// The consent page of connect (CONTRACT-03, the granting half): another app of the family sent the browser here to ask for a key. The page shows the name the app gave (marked as its claim, never as the identity) over its ORIGIN, large (punycode, so a look-alike letter shows as
/// <c>xn--…</c>), and the scopes it asks for, which the administrator can untick; the return address and everything else technical stand in a closed "Details". Nothing is fetched from the app. <b>Bad parameters give an error page here, never a redirect to an address
/// that was not checked.</b> The page needs the session and the permission of the settings; a visit that arrives from another site is bounced once so a signed-in person is recognised (<see cref="PageAttribute.BounceCrossSite"/>).
/// Allow and Deny are two buttons of ONE form of this page: it carries the session's form token (SEC-04) and posts to this very address, so everything is read again from the address, checked again, and nothing the browser could have changed is trusted.
/// The page is never framed (<see cref="PageAttribute.NeverFramed"/>, also for an embeddable app), and it grants nothing while this app is reached over plain http from a host that is not this machine (the key would travel in clear).
/// Allow is the confirmation of the grant (AUTH-15, decision 465: the form names the purpose), and it serves this one grant; there is no page of confirmation first. Allow and Deny go on to the asking app's checked return address (<see cref="PageResult.GoOn"/>): the code
/// (or <c>error=access_denied</c>), the <c>state</c> and <c>iss</c>, the address of this app as the browser used it, which the asking app compares with the granter it sent the person to. The key never passes through the browser: the asking app's server
/// exchanges the code at <c>POST /api/connect/token</c>.
/// </summary>
// Budget: the caller and the connected app of the origin are two trips; the grant is one write transaction (counted apart).
[Budget(Calls = 3, Trips = 3)]
[Page("/connect", BasePermissions.Settings, MaxBody = 8192, BounceCrossSite = true, NeverFramed = true)]
internal sealed class ConnectPage(ReadConnectedApp readApp, GrantConnect grant, DenyConnect deny, ConnectOptions options, BaseAppOptions app) : Page
{
    private ConnectRequest? _request;
    private string? _problem;
    private ConnectedApp? _existing;
    private IReadOnlyDictionary<string, ConnectUnavailable> _off = new Dictionary<string, ConnectUnavailable>();
    private bool _insecure;
    private string _appName = "";
    private string _here = "/connect";

    /// <summary>The request out of the address of THIS request. A value given twice counts as not given: nobody may hide a second return address behind the first.</summary>
    private (ConnectRequest? Request, string? Error) Read(PageContext c)
    {
        return ConnectRules.CheckRequest(options, c.QueryOnce);
    }

    public override async ValueTask Load(PageContext c)
    {
        _here = c.Here;
        _appName = app.NameOnPage(c);
        _insecure = ConnectRules.IssProblem(ConnectRules.OriginOf(c.Origin)) is not null;      // this app reached over plain http from a host that is not this machine
        (_request, _problem) = Read(c);
        if (_request is null) { c.Respond(StatusCodes.Status400BadRequest); return; }
        var existing = await c.Run(readApp, _request.Origin);
        if (existing.Ok) _existing = existing.Value;
        _off = await options.UnavailableAsync(_request.Want, _request.Origin, c.Request.HttpContext.RequestAborted);
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        _here = c.Here;
        _appName = app.NameOnPage(c);
        var (request, problem) = Read(c);
        if (request is null) { _problem = problem; return PageResult.Render(StatusCodes.Status400BadRequest); }
        _request = request;
        // this app as the browser reached it, in the one form of an origin (lower case, no default port): what the asking app compares with the granter it sent the person to
        if (ConnectRules.OriginOf(c.Origin) is not { } iss) return PageResult.Fail(Error.Invalid("invalid", "The address of this app is not valid."));
        switch (form.Get("do"))
        {
            case "deny":
                var denied = await c.Run(deny, request);
                if (!denied.Ok) return PageResult.Fail(denied.Error!);
                return PageResult.GoOn(ConnectRules.WithQuery(request.Return, ("error", "access_denied"), ("state", request.State), ("iss", iss)));

            case "allow":
                var scopes = request.Want.Where(s => form.Get("scope_" + s) == "1").ToArray();
                var done = await c.Run(grant, new ConnectGrantInput(request, scopes, form.Get("replace") == "1", iss));
                if (!done.Ok)
                    // a step that no press confirmed shows "Really?" on this page (the pipeline); anything else shows the consent again with the words of the error
                    return done.Error!.Code is "return_changed" or "connect.no_scope" or "connect.nothing" ? PageResult.Again(done.Error) : PageResult.From(done.Error);
                return PageResult.GoOn(ConnectRules.WithQuery(request.Return, ("code", done.Value.Code), ("state", request.State), ("iss", iss)));

            default:
                return PageResult.Fail(Error.Invalid("invalid", "This page takes no such step."));
        }
    }

    public override void Define(PageBody page)
    {
        page.Title("connect.title").Layout("narrow stack");
        if (_request is null)
        {
            page.Add(new Card("connect.bad", Notice.Warn(new T("connect.bad_text"), new Text(" "), new Text(_problem ?? ""))));
            return;
        }
        // who asks: the name the app gives itself over its address; without a name the address is the headline and the missing name is a warning
        var items = new List<IComponent>();
        if (_request.GivenName is { } given) items.Add(new El(Tag.P, new Text(given)).Class("connect-name"));
        items.Add(new El(Tag.P, new Text(_request.Origin)).Class("connect-origin"));
        items.Add(_request.GivenName is null ? Notice.Warn("connect.no_name") : new Muted("connect.given_name"));
        items.Add(new El(Tag.P, _request.GivenName is { } name ? new Say("connect.wants", ("app", name), ("here", _appName)) : new Say("connect.wants_unnamed", ("here", _appName))).Class("connect-wants"));
        // what stays of an earlier connect (ConnectStore: a live key without newKey keeps the rights it had; a taken back or a renewed key holds only the ticked ones)
        if (_existing is not null)
            items.Add(_existing.RevokedAt is not null ? Notice.Info("connect.known_revoked")
                : _request.NewKey ? Notice.Warn("connect.new_key")
                : Notice.Info("connect.known"));
        items.Add(new ProblemNotice(Form.Problem));
        var details = new FoldCard("connect.details", [.. Details(_request)]);
        if (_insecure)
        {
            items.Add(Notice.Warn("connect.insecure_text"));
            page.Add(new Card(null, [.. items]));
            page.Add(details);
            return;
        }
        var form = new List<IComponent> { new El(Tag.P, new T("connect.scopes")).Class("muted") };
        foreach (var key in _request.Want)
        {
            var text = options.Scopes.First(s => s.Key == key).TextKey;
            // a right that cannot be given now (decision 1057): no tick, greyed, with the one sentence why
            form.Add(_off.TryGetValue(key, out var why)
                ? new El(Tag.Div, new FormCheck("scope_" + key, text, Form) { Disabled = true }, new El(Tag.P, new T("connect.off"), new Text(" "), new T(why.TextKey)).Class("muted")).Class("connect-off")
                : new FormCheck("scope_" + key, text, Form, start: true));
        }
        // another page of the SAME origin than last time (another origin is another app: the row is found by the origin), unless it is the family's own fixed one: the person says that they expect it, above the buttons
        if (_existing is { ReturnUri.Length: > 0 } last && ConnectRules.ReturnNeedsTick(last.ReturnUri, _request.Return))
        {
            form.Add(Notice.Warn(new Say("connect.return_was", ("was", ConnectRules.ReturnPath(last.ReturnUri)), ("now", ConnectRules.ReturnPath(_request.Return)))));
            form.Add(new FormSwitch("replace", "connect.replace", Form, false));
        }
        var nothing = _request.Want.All(_off.ContainsKey);
        if (nothing) form.Add(Notice.Warn("connect.nothing"));
        form.Add(new El(Tag.Div,
            new Button("connect.allow", ButtonKind.Primary) { Name = "do", Value = "allow", IconName = Ic.Check, Disabled = nothing },
            new Button("connect.deny", ButtonKind.Quiet) { Name = "do", Value = "deny", IconName = Ic.X }).Class("form-actions").Class("reverse"));
        // posts to this very address, query and all: the request is read again from it, and a step-up that comes back lands on the same page
        items.Add(new Form(_here, [.. form]) { Confirms = "connect.grant" });
        page.Add(new Card(null, [.. items]));
        page.Add(details);
    }

    /// <summary>Everything technical, in the closed "Details": where the answer goes (and where it went last time), the id at the hub, and what the app asks for besides its rights (decision 405), read-only, exactly what the granter will be told.</summary>
    private List<IComponent> Details(ConnectRequest request)
    {
        static IComponent Line(string key, string value) => new El(Tag.P, new T(key), new Text(" "), new El(Tag.Code, new Text(value)).Class("connect-return")).Class("muted");
        var lines = new List<IComponent> { Line("connect.return", ConnectRules.ReturnPath(request.Return)) };
        if (_existing is { ReturnUri.Length: > 0 } before && before.ReturnUri != request.Return) lines.Add(Line("connect.return_last", ConnectRules.ReturnPath(before.ReturnUri)));
        if (request.ClientId is not null) lines.Add(Line("connect.client_id", request.ClientId));
        if (request.ExtraValues.Count > 0)
        {
            lines.Add(new El(Tag.P, new T("connect.extras")).Class("muted"));
            foreach (var extra in options.Extras)
                if (request.ExtraValues.TryGetValue(extra.Name, out var value)) lines.Add(Line(extra.TextKey, value));
        }
        if (_existing is not null) lines.Add(new Muted(new Say("connect.known_detail", ("name", _existing.Name))));
        return lines;
    }
}
