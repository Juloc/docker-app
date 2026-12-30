using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Pages;

namespace Base.Web.Door;

/// <summary>
/// The sign-in, step 1: name and password only (AUTH-01, decision 417). A failure shows the same words whatever was wrong (AUTH-08), keeps the name and empties the password;
/// a lockout says how long to wait. A right password makes no session: the server keeps a pending second step (its token only in an HttpOnly cookie, never the password) and leads to <see cref="SignInCodePage"/>, which asks for the code (AUTH-06); only a right password
/// together with a remembered device of that person (its cookie, AUTH-18) makes the session at once.
/// <c>next</c> (a path of this server, else the start) travels on to that page. A signed-in person goes to the start; while
/// no account exists the page leads to the setup. While a hub is switched on and complete (and nobody is signed in) the button "Sign in with <name>" stands on top, as in 0.x (AUTH-13): a form that posts to the hub's begin door
/// (<see cref="HubPaths.Begin"/>), with the next stop. An outside OpenID Connect provider named in the environment (AUTH-19) has its button too (<see cref="OidcPaths.Begin"/>); with no hub linked a visit goes straight to it (<see cref="OidcAutoStart"/>), except for <c>?local=1</c>, a failed flow
/// (<c>?oidc_error=&lt;code&gt;</c>) and a sign-out here, when the page is shown. The own form works whether the hub is there or not; a flow that failed comes back with <c>?hub_error=&lt;code&gt;</c>, and only a code that has a text is shown.
/// </summary>
// Budget: the password hash and the session write are Execute services whose logic owns its connections (the person, the recovery code, the session, the audit line: 6 trips), PERF-02.
// with accounts kept on the browser one more read, at most five sessions (decision 1156)
[Budget(Calls = 4, Trips = 12)]
[Page("/sign-in", PageAttribute.Public, MaxBody = DoorPage.MaxBody, SignedOutOnly = true)]
internal sealed class SignInPage(OpenerPaths openerPaths, ReadDoorState doorState, SignIn signIn, ReadHubOffer hubOffer, ReadRegistration registration, DoorBrand brand, BaseAppOptions options, PasskeySite passkeys, TimeProvider clock, SilentHubStart silent, OidcSignIn oidc, OidcAutoStart oidcStart, HubJoinCookies joinCookies, ReadKeptAccounts readKept, AppId app) : Page
{
    private string? _next;
    private string _hub = "";
    private string _oidc = "";
    private string? _hubError, _oidcError;
    private string? _goOn;
    private bool _canRegister;
    private bool _hubOnly;
    private bool _crossSiteFrame;
    private SetupStart? _setup;
    private IReadOnlyList<KeptAccount> _kept = [];

    public override async ValueTask Load(PageContext c)
    {
        if (c.Caller is not null) { c.Redirect("/"); return; }
        var door = await c.Run(doorState, default);
        if (!door.Ok) { c.Fail(door.Error!); return; }
        if (door.Value.SetupOpen) { c.Redirect("/setup"); return; }
        _hubOnly = door.Value.HubOnly;
        _crossSiteFrame = RequestChecks.IsCrossSiteFrame(c.Request);
        _next = RequestChecks.LocalOrNull(c.Query("next"));
        // a hub whose page a popup of an app's cross-site frame passes (decision 759): the sign-in on the way to its authorize path keeps the opener
        if (openerPaths.Matches(_next)) SecurityHeaders.KeepOpener(c.Request.HttpContext);
        // accounts kept on this browser (decision 1156): a way back without a password
        if (options.SeveralAccounts && !_crossSiteFrame && Cookies.ReadKept(app, c.Request) is { Length: > 0 } tokens && await c.Run(readKept, tokens) is { Ok: true } found) _kept = found.Value.Accounts;
        _goOn = HostName.OrNull(options.SignInHost?.Invoke(c.Request));
        _hubError = c.Query("hub_error") is { } code && HubSignIn.IsShown(code) ? code : null;
        // the name of the hub for the button; a hub that cannot be read is no button, and the own form is all there is
        var offer = await c.Run(hubOffer, default);
        if (offer.Ok) _hub = offer.Value;
        // an outside OpenID Connect provider named in the environment (AUTH-19): its button stands beside the hub's; a flow that failed comes back with ?oidc_error=<code>
        if (oidc.On) _oidc = oidc.DisplayName;
        _oidcError = c.Query("oidc_error") is { } outsideCode && OidcSignIn.IsShown(outsideCode) ? outsideCode : null;
        // a sign-in through the hub waits in this browser for the person's own sign-in (HubJoins): nothing goes away by itself, or it would never get there
        var waits = joinCookies.Read(c.Request) is not null;
        // no hub linked and an outside provider: the page goes straight to it (the loop guard is the silent hub start's: a navigation only, once in two minutes, never after a failed flow or a sign-out here); ?local=1 shows the own form
        if (!waits && _oidc.Length > 0 && _hub.Length == 0 && _hubError is null && _oidcError is null && c.Query("local") != "1" && await oidcStart.TryAsync(c.Request.HttpContext, _next) is { } outside) { c.Away(outside); return; }
        // a person who is signed in at the hub never sees this page (decision 758): the hub is asked silently (prompt=none) and the answer is the session, or the page again (no error text); once in two minutes, never after a failed flow
        if (!waits && _hub.Length > 0 && _hubError is null && await silent.TryAsync(c.Request.HttpContext, _next) is { } away) { c.Away(away); return; }
        // a person who has no account can ask for one where the mode of the installation lets a stranger (decision 401)
        if (options.Registration is not null && await c.Run(registration, default) is { Ok: true } state) _canRegister = state.Value.Open;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(signIn, new SignInInput(form.Get("user"), form.Get("password"), c.DeviceToken));
        if (!result.Ok) return PageResult.Again(result.Error!);
        var next = RequestChecks.LocalOrNull(form.Get("next"));
        // the password was right and this person's remembered device came with it (AUTH-18): the session is made, the code is not asked again
        if (result.Value.Done is { } done) return PageResult.SignedIn(next ?? "/", done.Token, done.AdminNotice ? "account.admin_hint" : done.RecoveryLeft <= 3 ? "auth.recovery_few" : null);
        // an imported person (decision 757): the old password was right, so the second factor is set up in this very sign-in. The key and the recovery codes are shown once, as the answer to this post, with the form of the invitation's setup;
        // the step's token goes into its cookie, and the session comes only with the first code (SignInSetupPage)
        if (result.Value.Setup is { } setup)
        {
            _setup = setup;
            _next = next;
            return PageResult.RenderStep(result.Value.StepToken!, SignInStepStore.SetupLifetime);
        }
        // the password was right: no session yet, the code is asked for on the next page (the password goes no further than this request)
        return PageResult.NextStep(SignInCodePage.Path + (next is null ? "" : "?next=" + Uri.EscapeDataString(next)), result.Value.StepToken!);
    }

    public override void Define(PageBody page)
    {
        if (_setup is not null)
        {
            page.Door().Title("setup.totp_title");
            SecondFactorSetup.Add(page, brand, clock, Form, SignInSetupPage.Path, _setup, _next is null ? [] : [new HiddenField("next", _next)]);
            return;
        }
        // what was entered (a failed post) wins over what the address said: the next stop travels in a hidden field
        var next = RequestChecks.LocalOrNull(Form.Value("next", _next ?? ""));

        var fields = new List<IComponent>
        {
            new FormControl("user", "auth.user", Form, maxLength: 100).LabelHidden().Hints(passkeys.Available ? "username webauthn" : "username").Raw().Required().Autofocus(),      // "webauthn": the browser offers the passkeys of this address in the field
            new FormControl("password", "auth.password", Form, ControlKind.Password).LabelHidden().Hints("current-password").Reveal().Required().NoEcho(),
        };
        if (next is not null) fields.Add(new HiddenField("next", next));
        fields.Add(new Button("auth.next", ButtonKind.Primary) { Wide = true });

        // a flow of the hub that failed says why in the head of the card; a failed post of the own form says its own words
        var problem = Form.Problem ?? (_hubError is null && _oidcError is null ? null : new Error(ErrorKind.Invalid, _hubError ?? _oidcError!, ""));
        var body = new List<IComponent>();
        // a page in a frame of ANOTHER site's desk (decision 759): the frame cannot go to the hub and a window needs a tap, so the page is the hub's button, which opens the window; the way back brings a hand-over code
        if (_crossSiteFrame && _hub.Length > 0)
        {
            body.Add(new HubFrame(HubForm(next), next));
            page.Door().Title("auth.title").Add(WithGoOn(new AuthCard(brand.Mark, "auth.title", new LocalizedText(brand.Line), problem, 0, 0, [.. body])));
            return;
        }
        // linked to the hub and nobody can sign in yet (AUTH-09, decision 463): the hub is the only way, so the page is its button alone; with script it is pressed at once, except after a failed flow (no loop)
        if (_hubOnly && _hub.Length > 0)
        {
            var hubForm = HubButton(next);
            body.Add(_hubError is null ? new AutoStart(hubForm) : hubForm);
            page.Door().Title("auth.title").Add(WithGoOn(new AuthCard(brand.Mark, "auth.title", new LocalizedText(brand.Line), problem, 0, 0, [.. body])));
            return;
        }
        // a passkey is the first way where the app has an address for it (AUTH-17); the button is shown by script only, so without script the card is the password form and the hub's button as before
        if (passkeys.Available)
            body.Add(new Passkey(PasskeyMode.SignIn) { Next = next, DividerKey = _hub.Length > 0 || _oidc.Length > 0 ? "auth.or" : "passkey.or_password" });
        if (_hub.Length > 0) body.Add(HubButton(next));
        if (_oidc.Length > 0) body.Add(OidcForm(next));
        if (_hub.Length > 0 || _oidc.Length > 0) body.Add(new El(Tag.Div, new T("auth.or")).Class("auth-or").Set(Attr.Role, "separator"));
        body.Add(new Form("/sign-in", [.. fields]) { Layout = "auth-form" });
        // the way back to the account left last; the others are one press further
        if (_kept.Count > 0)
        {
            var last = _kept[^1];
            body.Add(new Form(AccountSwitchPage.Path, new HiddenField("do", "switch"), new HiddenField("id", last.SessionId.ToString("D")),
                new Button("accounts.back", ButtonKind.Neutral) { Wide = true, IconName = Ic.Left, Words = [("name", Short(last.Name))] }) { Layout = "auth-form", Native = true });
            if (_kept.Count > 1) body.Add(new El(Tag.Div, new QuietLink(AccountSwitchPage.Path, "accounts.others") { IconName = Ic.Users }).Class("auth-aside"));
        }
        if (_canRegister) body.Add(new El(Tag.Div, new QuietLink("/register", "auth.register") { IconName = Ic.Plus }).Class("auth-aside"));
        // a person with a passkey alone who lost it (AUTH-07, AUTH-17): the link leads to the form with the name and a recovery code; it is there for everyone, so it tells nothing about any person
        if (passkeys.Available) body.Add(new El(Tag.Div, new QuietLink(PasskeyLostPage.Path, "auth.lost_link") { IconName = Ic.Help }).Class("auth-aside"));
        var card = new AuthCard(brand.Mark, "auth.title", new LocalizedText(brand.Line), problem, 0, 0, [.. body]);
        // the line under the card: a fixed text, the host written encoded (the app's own server made it for this visit)
        page.Door().Title("auth.title").Add(WithGoOn(card));
    }

    // in an installed app the script opens the hub's flow in a window of its own (decision 749); without script and in a browser tab the form posts in place
    private HubWindow HubButton(string? next) => new(HubForm(next));

    private Form HubForm(string? next) =>
        new(HubPaths.Begin, [.. next is null ? [] : new IComponent[] { new HiddenField("next", next) }, new Button("auth.hub", ButtonKind.Neutral) { Wide = true, IconName = Ic.Globe, Words = [("name", _hub)] }]) { Layout = "auth-form" };

    // a button does not break its words: a long name is cut, so the card stays as wide as the phone
    private static string Short(string name) => name.Length > 18 ? name[..17] + "…" : name;

    private Form OidcForm(string? next) =>
        new(OidcPaths.Begin, [.. next is null ? [] : new IComponent[] { new HiddenField("next", next) }, new Button("auth.oidc", ButtonKind.Neutral) { Wide = true, IconName = Ic.Key, Words = [("name", _oidc)] }]) { Layout = "auth-form" };

    private IComponent WithGoOn(IComponent card) =>
        _goOn is null ? card : new El(Tag.Div, card, new El(Tag.P, new Say("auth.go_on", ("host", _goOn))).Class("auth-after")).Class("auth-wrap");
}

/// <summary>Constants of the door's pages.</summary>
internal static class DoorPage
{
    /// <summary>The body of a post to a door page at most: a form of three short fields (as the 0.x door, <c>MaxAuthBody</c>).</summary>
    public const int MaxBody = 4096;
}
