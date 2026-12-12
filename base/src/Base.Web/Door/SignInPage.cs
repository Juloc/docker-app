using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Door;

/// <summary>
/// The sign-in, step 1: name and password only (AUTH-01, decision 417). A failure shows the same words whatever was wrong (AUTH-08), keeps the name and empties the password;
/// a lockout says how long to wait. A right password makes no session: the server keeps a pending second step (its token only in an HttpOnly cookie, never the password) and leads to <see cref="SignInCodePage"/>, which asks for the code (AUTH-06); only a right password
/// together with a remembered device of that person (its cookie, AUTH-18) makes the session at once.
/// <c>next</c> (a path of this server, else the start) travels on to that page. A signed-in person goes to the start; while
/// no account exists the page leads to the setup. While a hub is switched on and complete (and nobody is signed in) the button "Sign in with <name>" stands on top, as in 0.x (AUTH-13): a form that posts to the hub's begin door
/// (<see cref="HubPaths.Begin"/>), with the next stop. The own form works whether the hub is there or not; a flow that failed comes back with <c>?hub_error=&lt;code&gt;</c>, and only a code that has a text is shown.
/// </summary>
// Budget: the password hash and the session write are Execute services whose logic owns its connections (the person, the recovery code, the session, the audit line: 6 trips), PERF-02.
[Budget(Calls = 3, Trips = 6)]
[Page("/sign-in", PageAttribute.Public, MaxBody = DoorPage.MaxBody)]
internal sealed class SignInPage(ReadDoorState doorState, SignIn signIn, ReadHubOffer hubOffer, ReadRegistration registration, DoorBrand brand, BaseAppOptions options, PasskeySite passkeys) : Page
{
    private string? _next;
    private string _hub = "";
    private string? _hubError;
    private string? _goOn;
    private bool _canRegister;
    private bool _hubOnly;
    private bool _inFrame;

    public override async ValueTask Load(PageContext c)
    {
        if (c.Caller is not null) { c.Redirect("/"); return; }
        var door = await c.Run(doorState, default);
        if (!door.Ok) { c.Fail(door.Error!); return; }
        if (door.Value.SetupOpen) { c.Redirect("/setup"); return; }
        _hubOnly = door.Value.HubOnly;
        _inFrame = FramedSignIn.InFrame(c.Request);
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
        var result = await c.Run(signIn, new SignInInput(form.Get("user"), form.Get("password"), c.DeviceToken));
        if (!result.Ok) return PageResult.Again(result.Error!);
        var next = RequestChecks.LocalOrNull(form.Get("next"));
        // the password was right and this person's remembered device came with it (AUTH-18): the session is made, the code is not asked again
        if (result.Value.Done is { } done) return PageResult.SignedIn(next ?? "/", done.Token, done.RecoveryLeft <= 3 ? "auth.recovery_few" : null);
        // the password was right: no session yet, the code is asked for on the next page (the password goes no further than this request)
        return PageResult.NextStep(SignInCodePage.Path + (next is null ? "" : "?next=" + Uri.EscapeDataString(next)), result.Value.StepToken!);
    }

    public override void Define(PageBody page)
    {
        // what was entered (a failed post) wins over what the address said: the next stop travels in a hidden field
        var next = RequestChecks.LocalOrNull(Form.Value("next", _next ?? ""));

        var fields = new List<IComponent>
        {
            new FormControl("user", "auth.user", Form, maxLength: 100).LabelHidden().Hints(passkeys.Available ? "username webauthn" : "username").Raw().Required().Autofocus(),      // "webauthn": the browser offers the passkeys of this address in the field
            new FormControl("password", "auth.password", Form, ControlKind.Password).LabelHidden().Hints("current-password").Reveal().Required().NoEcho(),
        };
        if (next is not null) fields.Add(new HiddenField("next", next));
        fields.Add(new Button("auth.next") { Wide = true });

        // a flow of the hub that failed says why in the head of the card; a failed post of the own form says its own words
        var problem = Form.Problem ?? (_hubError is null ? null : new Error(ErrorKind.Invalid, _hubError, ""));
        var body = new List<IComponent>();
        // linked to the hub and nobody can sign in yet (AUTH-09, decision 463): the hub is the only way, so the page is its button alone; with script it is pressed at once, except after a failed flow (no loop)
        if (_hubOnly && _hub.Length > 0)
        {
            var hubForm = HubButton(next);
            body.Add(_hubError is null ? new AutoStart(hubForm) : hubForm);
            page.Door().Title("auth.title").Add(WithGoOn(new AuthCard(brand.Mark, "auth.title", new LocalizedText(brand.Line), problem, 0, 0, [.. body])));
            return;
        }
        // a page in a window of a desk (decision 467): the hub's flow starts by itself once; the way back carries a marker, so a second arrival without a session shows the button (no loop)
        if (FramedSignIn.ShouldStart(_inFrame, _hub.Length > 0, _hubError is not null, next))
        {
            body.Add(new AutoStart(HubButton(FramedSignIn.Mark(next))));
            page.Door().Title("auth.title").Add(WithGoOn(new AuthCard(brand.Mark, "auth.title", new LocalizedText(brand.Line), problem, 0, 0, [.. body])));
            return;
        }
        // a passkey is the first way where the app has an address for it (AUTH-17); the button is shown by script only, so without script the card is the password form and the hub's button as before
        if (passkeys.Available)
            body.Add(new Passkey(PasskeyMode.SignIn) { Next = next, DividerKey = _hub.Length > 0 ? "auth.or" : "passkey.or_password" });
        if (_hub.Length > 0)
        {
            body.Add(HubButton(next));
            body.Add(new El(Tag.Div, new T("auth.or")).Class("auth-or").Set(Attr.Role, "separator"));
        }
        body.Add(new Form("/sign-in", [.. fields]) { Layout = "auth-form" });
        if (_canRegister) body.Add(new El(Tag.Div, new QuietLink("/register", "auth.register")).Class("auth-aside"));
        var card = new AuthCard(brand.Mark, "auth.title", new LocalizedText(brand.Line), problem, 0, 0, [.. body]);
        // the line under the card: a fixed text, the host written encoded (the app's own server made it for this visit)
        page.Door().Title("auth.title").Add(WithGoOn(card));
    }

    private Form HubButton(string? next) =>
        new(HubPaths.Begin, [.. next is null ? [] : new IComponent[] { new HiddenField("next", next) }, new Button("auth.hub", ButtonKind.Neutral) { Wide = true, IconName = Ic.Globe, Words = [("name", _hub)] }]) { Layout = "auth-form" };

    private IComponent WithGoOn(IComponent card) =>
        _goOn is null ? card : new El(Tag.Div, card, new El(Tag.P, new Say("auth.go_on", ("host", _goOn))).Class("auth-after")).Class("auth-wrap");
}

/// <summary>Constants of the door's pages.</summary>
internal static class DoorPage
{
    /// <summary>The body of a post to a door page at most: a form of three short fields (as the 0.x door, <c>MaxAuthBody</c>).</summary>
    public const int MaxBody = 4096;
}
