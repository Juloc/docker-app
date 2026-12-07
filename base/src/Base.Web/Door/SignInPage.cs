using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Door;

/// <summary>
/// The sign-in: name, password and code in one form (AUTH-01). A failure shows the same words whatever was wrong (AUTH-08), keeps the name and empties password and code;
/// a lockout says how long to wait. A recovery code goes in the same field: <c>?recovery=1</c> shows the page with a plain text field instead of the number keyboard (a link, no script).
/// Success sets the session cookie (the pipeline does it) and leads to <c>next</c> when that is a path of this server, else to the start. A signed-in person goes to the start; while
/// no account exists the page leads to the setup. While a hub is switched on and complete (and nobody is signed in) the button "Sign in with <name>" stands on top, as in 0.x (AUTH-13): a form that posts to the hub's begin door
/// (<see cref="HubPaths.Begin"/>), with the next stop. The own form works whether the hub is there or not; a flow that failed comes back with <c>?hub_error=&lt;code&gt;</c>, and only a code that has a text is shown.
/// </summary>
// Budget: the password hash and the session write are Execute services whose logic owns its connections (the person, the recovery code, the session, the audit line: 6 trips), PERF-02.
[Budget(Calls = 3, Trips = 6)]
[Page("/sign-in", PageAttribute.Public, MaxBody = DoorPage.MaxBody)]
internal sealed class SignInPage(ReadSetupState setupState, SignIn signIn, ReadHubOffer hubOffer, ReadRegistration registration, DoorBrand brand, BaseAppOptions options, PasskeySite passkeys) : Page
{
    private bool _recovery;
    private string? _next;
    private string _hub = "";
    private string? _hubError;
    private string? _goOn;
    private bool _canRegister;

    public override async ValueTask Load(PageContext c)
    {
        if (c.Caller is not null) { c.Redirect("/"); return; }
        var open = await c.Run(setupState, default);
        if (!open.Ok) { c.Fail(open.Error!); return; }
        if (open.Value) { c.Redirect("/setup"); return; }
        _recovery = c.Query("recovery") == "1";
        _next = RequestChecks.LocalOrNull(c.Query("next"));
        _goOn = HostName.OrNull(options.SignInHost?.Invoke(c.Request));
        _hubError = c.Query("hub_error") is { } code && HubSignIn.IsShown(code) ? code : null;
        // the name of the hub for the button; a hub that cannot be read is no button, and the own form is all there is
        var offer = await c.Run(hubOffer, default);
        if (offer.Ok) _hub = offer.Value;
        // a person who has no account can ask for one where the mode of the installation lets a stranger (decision 401)
        if (options.Registration is not null && await c.Run(registration, default) is { Ok: true } state) _canRegister = state.Value.Open;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(signIn, new SignInInput(form.Get("user"), form.Get("password"), form.Get("code")));
        if (!result.Ok) return PageResult.Again(result.Error!);
        var signedIn = result.Value;
        return PageResult.SignedIn(RequestChecks.LocalOrNull(form.Get("next")) ?? "/", signedIn.Token, signedIn.RecoveryLeft <= 3 ? "auth.recovery_few" : null);
    }

    public override void Define(PageBody page)
    {
        // what was entered (a failed post) wins over what the address said: the mode and the next stop travel in hidden fields
        var recovery = Form.Value("recovery", _recovery ? "1" : "") == "1";
        var next = RequestChecks.LocalOrNull(Form.Value("next", _next ?? ""));
        var other = "/sign-in?" + string.Join('&', new[] { recovery ? null : "recovery=1", next is null ? null : "next=" + Uri.EscapeDataString(next) }.Where(p => p is not null));
        var code = recovery
            ? new FormControl("code", "auth.recovery_code", Form, maxLength: 40).LabelHidden("auth.recovery_placeholder").InputClass("code").Hints("one-time-code").Raw().Required().NoEcho()
            : new FormControl("code", "auth.code", Form).LabelHidden("auth.code_placeholder").Code().Required().NoEcho();

        var fields = new List<IComponent>
        {
            new FormControl("user", "auth.user", Form, maxLength: 100).LabelHidden().Hints(passkeys.Available ? "username webauthn" : "username").Raw().Required().Autofocus(),      // "webauthn": the browser offers the passkeys of this address in the field
            new FormControl("password", "auth.password", Form, ControlKind.Password).LabelHidden().Hints("current-password").Reveal().Required().NoEcho(),
            code,
            new El(Tag.Div, new QuietLink(other.TrimEnd('?'), recovery ? "auth.use_app" : "auth.use_recovery")).Class("auth-aside"),
        };
        if (next is not null) fields.Add(new HiddenField("next", next));
        if (recovery) fields.Add(new HiddenField("recovery", "1"));
        fields.Add(new Button("auth.sign_in") { Wide = true });

        // a flow of the hub that failed says why in the head of the card; a failed post of the own form says its own words
        var problem = Form.Problem ?? (_hubError is null ? null : new Error(ErrorKind.Invalid, _hubError, ""));
        var body = new List<IComponent>();
        // a passkey is the first way where the app has an address for it (AUTH-17); the button is shown by script only, so without script the card is the password form and the hub's button as before
        if (passkeys.Available)
            body.Add(new Passkey(PasskeyMode.SignIn) { Next = next, DividerKey = _hub.Length > 0 ? "auth.or" : "passkey.or_password" });
        if (_hub.Length > 0)
        {
            body.Add(new Form(HubPaths.Begin, [.. next is null ? [] : new IComponent[] { new HiddenField("next", next) }, new Button("auth.hub", ButtonKind.Neutral) { Wide = true, IconName = Ic.Globe, Words = [("name", _hub)] }]) { Layout = "auth-form" });
            body.Add(new El(Tag.Div, new T("auth.or")).Class("auth-or").Set(Attr.Role, "separator"));
        }
        body.Add(new Form("/sign-in", [.. fields]) { Layout = "auth-form" });
        if (_canRegister) body.Add(new El(Tag.Div, new QuietLink("/register", "auth.register")).Class("auth-aside"));
        var card = new AuthCard(brand.Mark, "auth.title", new LocalizedText(brand.Line), problem, 0, 0, [.. body]);
        // the line under the card: a fixed text, the host written encoded (the app's own server made it for this visit)
        page.Door().Title("auth.title").Add(_goOn is null ? card : new El(Tag.Div, card, new El(Tag.P, new Say("auth.go_on", ("host", _goOn))).Class("auth-after")).Class("auth-wrap"));
    }
}

/// <summary>Constants of the door's pages.</summary>
internal static class DoorPage
{
    /// <summary>The body of a post to a door page at most: a form of three short fields (as the 0.x door, <c>MaxAuthBody</c>).</summary>
    public const int MaxBody = 4096;
}
