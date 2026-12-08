using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Pages;

/// <summary>
/// The consent page of connect (CONTRACT-03, the granting half): another app of the family sent the browser here to ask for a key. The page shows the asking app's ORIGIN large (punycode, so a look-alike letter shows as <c>xn--…</c>), the WHOLE return
/// address under it, the name it gave (marked as its claim, never as the identity) and the scopes it asks for, which the administrator can untick. Nothing is fetched from the app. <b>Bad parameters give an error page here, never a redirect to an address
/// that was not checked.</b> The page needs the session and the permission of the settings; a visit that arrives from another site is bounced once so a signed-in person is recognised (<see cref="PageAttribute.BounceCrossSite"/>).
/// Allow and Deny are two buttons of ONE form of this page: it carries the session's form token (SEC-04) and posts to this very address, so everything is read again from the address, checked again, and nothing the browser could have changed is trusted.
/// The page is never framed (<see cref="PageAttribute.NeverFramed"/>, also for an embeddable app), and it grants nothing while this app is reached over plain http from a host that is not this machine (the key would travel in clear).
/// A fresh proof of the last minutes is needed to allow (AUTH-15), and it is used up by the grant; without it the page shows only the way to confirm. Allow and Deny go on to the asking app's checked return address (<see cref="PageResult.GoOn"/>): the code
/// (or <c>error=access_denied</c>), the <c>state</c> and <c>iss</c>, the address of this app as the browser used it, which the asking app compares with the granter it sent the person to. The key never passes through the browser: the asking app's server
/// exchanges the code at <c>POST /api/connect/token</c>.
/// </summary>
// Budget: the caller and the connected app of the origin are two trips; the grant is one write transaction (counted apart).
[Budget(Calls = 3, Trips = 3)]
[Page("/connect", BasePermissions.Settings, MaxBody = 8192, BounceCrossSite = true, NeverFramed = true)]
internal sealed class ConnectPage(ReadConnectedApp readApp, GrantConnect grant, DenyConnect deny, ConnectOptions options, TimeProvider clock) : Page
{
    private ConnectRequest? _request;
    private string? _problem;
    private ConnectedApp? _existing;
    private bool _fresh, _insecure;
    private string _here = "/connect";

    /// <summary>The request out of the address of THIS request. A value given twice counts as not given: nobody may hide a second return address behind the first.</summary>
    private (ConnectRequest? Request, string? Error) Read(PageContext c)
    {
        return ConnectRules.CheckRequest(options, c.QueryOnce);
    }

    public override async ValueTask Load(PageContext c)
    {
        _here = c.Here;
        _fresh = StepUpRule.IsFresh(c.Caller!.ConfirmedAt, clock.GetUtcNow());
        _insecure = ConnectRules.IssProblem(ConnectRules.OriginOf(c.Origin)) is not null;      // this app reached over plain http from a host that is not this machine
        (_request, _problem) = Read(c);
        if (_request is null) { c.Respond(StatusCodes.Status400BadRequest); return; }
        var existing = await c.Run(readApp, _request.Origin);
        if (existing.Ok) _existing = existing.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        _here = c.Here;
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
                    // a step-up leads to the confirm page and back (the pipeline); anything else shows the consent again with the words of the error
                    return done.Error!.Code is "return_changed" or "connect.no_scope" ? PageResult.Again(done.Error) : PageResult.From(done.Error);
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
            page.Add(new Card("connect.bad", new Notice("warn", new T("connect.bad_text"), new Text(" "), new Text(_problem ?? ""))));
            return;
        }
        var items = new List<IComponent>
        {
            new El(Tag.P, new Text(_request.Origin)).Class("connect-origin"),
            new El(Tag.P, new T("connect.return"), new Text(" "), new El(Tag.Code, new Text(ConnectRules.ReturnPath(_request.Return))).Class("connect-return")).Class("muted"),
            new Muted(_request.GivenName is null ? "connect.no_name" : "connect.given_name"),
        };
        if (_request.GivenName is not null) items.Add(new El(Tag.P, new Text(_request.GivenName)).Class("muted"));
        if (_request.ClientId is not null) items.Add(new El(Tag.P, new T("connect.client_id"), new Text(" "), new El(Tag.Code, new Text(_request.ClientId))).Class("muted"));
        // what the app asks for besides its rights (decision 405): the sign-in addresses and roles of a hub; read-only, the person sees exactly what the granter will be told
        if (_request.ExtraValues.Count > 0)
        {
            items.Add(new El(Tag.P, new T("connect.extras")).Class("muted"));
            foreach (var extra in options.Extras)
                if (_request.ExtraValues.TryGetValue(extra.Name, out var value))
                    items.Add(new El(Tag.P, new T(extra.TextKey), new Text(" "), new El(Tag.Code, new Text(value))).Class("muted"));
        }
        if (_existing is not null)
        {
            var known = _existing.RevokedAt is null ? "connect.known" : "connect.known_revoked";
            items.Add(new Notice("", new Say(known, ("name", _existing.Name))));
            // the asking app wants the key renewed: say so, the old key stops (decision 369); without it the key is kept and only the rights grow
            if (_request.NewKey && _existing.RevokedAt is null) items.Add(new Notice("warn", new T("connect.new_key")));
        }
        items.Add(new ProblemNotice(Form.Problem));
        if (_insecure)
        {
            items.Add(new Notice("warn", new T("connect.insecure_text")));
            page.Add(new Card(null, [.. items]));
            return;
        }
        if (!_fresh)
        {
            items.Add(new Notice("warn", new T("connect.confirm_first"), new Text(" "),
                new El(Tag.A, new T("stepup.confirm")).Set(Attr.Href, StepUpRule.ConfirmPath + "?purpose=connect.grant&next=" + Uri.EscapeDataString(_here))));
            page.Add(new Card(null, [.. items]));
            return;
        }
        var form = new List<IComponent> { new El(Tag.P, new T("connect.scopes")).Class("muted") };
        foreach (var key in _request.Want)
            form.Add(new FormCheck("scope_" + key, options.Scopes.First(s => s.Key == key).TextKey, Form, start: true));
        if (_existing is { ReturnUri.Length: > 0 } before && before.ReturnUri != _request.Return)
        {
            form.Add(new Notice("warn", new Say("connect.return_was", ("was", ConnectRules.ReturnPath(before.ReturnUri)), ("now", ConnectRules.ReturnPath(_request.Return)))));
            form.Add(new FormSwitch("replace", "connect.replace", Form, false, "connect.replace_hint"));
        }
        form.Add(new El(Tag.Div,
            new Button(_existing is null ? "connect.allow" : "connect.allow_again") { Name = "do", Value = "allow", IconName = Ic.Check },
            new Button("connect.deny", ButtonKind.Quiet) { Name = "do", Value = "deny", IconName = Ic.X }).Class("form-actions").Class("reverse"));
        // posts to this very address, query and all: the request is read again from it, and a step-up that comes back lands on the same page
        items.Add(new Form(_here, [.. form]));
        page.Add(new Card(null, [.. items]));
    }
}
