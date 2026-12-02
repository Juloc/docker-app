using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Door;

namespace Base.Web.Pages;

/// <summary>
/// The page behind an invitation link, <c>/invite/&lt;token&gt;</c> (AUTH-11; the token is in the path, so the link works without script; the owner's decision D5). It is public: the link is the only proof, and every try is limited
/// per address by the logic. Step 1 (the visit) says who is invited and asks for a password; its post answers with step 2, never a redirect: the key of the authenticator as text and as a QR code, the recovery codes (shown once, AUTH-07)
/// and the form for the first code. Step 2 signs the person in. A link that is wrong, used, out of date or replaced shows ONE calm card, with the same words and the same status (404), so nothing says which it was. Too many tries say how long
/// to wait (429). The page is never cached (SEC-01), and the token is never written to the log by the base (the route stands in the log, never the path; see <c>PagesErrorBoundary</c>).
/// </summary>
// Budget: the check of the link is an Execute service whose logic owns its connections (2 trips to look, 14 to take the password, create the person, the session and the audit line), PERF-02.
[Budget(Calls = 3, Trips = 14)]
[Page("/invite/{token}", PageAttribute.Public, MaxBody = DoorPage.MaxBody)]
internal sealed class InvitePage(CheckInvite check, BeginInvite begin, FinishInvite finish, DoorBrand brand, AppInfo app, AppRoles roles) : Page
{
    private InviteInfo? _info;
    private SetupStart? _started;
    private bool _dead, _retry;
    private string _token = "";

    private static string TokenOf(PageContext c) => c.Route("token") ?? "";

    public override async ValueTask Load(PageContext c)
    {
        _token = TokenOf(c);
        var result = await c.Run(check, new InviteToken(_token));
        if (result.Ok) { _info = result.Value; return; }
        if (result.Error!.Kind == ErrorKind.TooMany) { c.Fail(result.Error); return; }
        _dead = true;
        c.Respond(StatusCodes.Status404NotFound);
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var token = _token = TokenOf(c);
        if (form.Get("step") != "2")
        {
            var started = await c.Run(begin, new BeginInviteInput(token, form.Get("password")));
            if (!started.Ok) return Failed(started.Error!);
            _started = started.Value;
            return PageResult.Render();
        }

        _retry = true;
        // the recovery codes were shown once: the person says they have kept them before the account is confirmed
        if (form.Get("saved") != "1") return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "Some fields are not valid.", new Dictionary<string, string> { ["saved"] = Validator.Required }));
        var done = await c.Run(finish, new FinishInviteInput(token, form.Get("totp")));
        if (done.Ok) return PageResult.SignedIn("/", done.Value.Token, done.Value.RecoveryLeft <= 3 ? "auth.recovery_few" : null);
        var error = done.Error!;
        // the wrong code stands at the code's own field, as the setup shows it
        if (error.Code == "totp.wrong") error = new Error(error.Kind, error.Code, error.Message, new Dictionary<string, string> { ["totp"] = "totp.wrong" }, error.RetryAfter);
        return Failed(error);
    }

    /// <summary>A dead link answers the same card and status whichever step meets it; a lockout and the other problems stand in their form.</summary>
    private PageResult Failed(Error error)
    {
        if (error.Code != "invite.invalid") return PageResult.Again(error);
        _dead = true;
        return PageResult.Render(StatusCodes.Status404NotFound);
    }

    /// <summary>"Ada was invited to the app (role: Member). Choose a password...": the words of the page's language, the data of the invitation encoded.</summary>
    private sealed class Intro(string user, string appName, AppRoles roles, string? role) : IComponent
    {
        public void Write(ref Html h) => h.T("invite.intro", ("user", user), ("app", appName), ("role", Words.Role(roles, role, h.Texts.Language)));
    }

    public override void Define(PageBody page)
    {
        page.Door().Title("invite.title");
        if (_dead)
        {
            page.Add(new AuthCard(brand.Mark, "invite.title", null, null, 0, 0,
                new Notice("", new T("err.invite.invalid")),
                new El(Tag.Div, new LinkButton("/sign-in", "auth.sign_in", ButtonKind.Primary) { Wide = true }).Class("auth-form")));
            return;
        }
        if (_started is null && !_retry)
        {
            page.Add(new AuthCard(brand.Mark, "invite.title", new Intro(_info?.User ?? "", app.Name, roles, _info?.Role), Form.Problem, 1, 2,
                new Form(Address, new FormControl("password", "auth.password", Form, ControlKind.Password).LabelHidden("invite.password_placeholder").Hints("new-password").Required().NoEcho().Autofocus(),
                    new Button("common.next") { Wide = true }) { Layout = "auth-form" }));
            return;
        }
        var saved = Form.Value("saved") == "1";
        var parts = new List<IComponent> { new HiddenField("step", "2") };
        if (_started is { } s)
        {
            parts.Add(new El(Tag.Div,
                new QrCode(s.Uri, "setup.qr_label"),
                new El(Tag.P, new T("setup.secret_hint")).Class("field-hint").Class("center"),
                new El(Tag.Div, new El(Tag.Code, new Text(Groups.OfFour(s.Secret))).Class("secret").Class("grow")).Class("line")).Class("stack").Class("s"));
            parts.Add(new El(Tag.Div,
                new El(Tag.H2, new T("setup.recovery_title")).Class("section-title"),
                new El(Tag.P, new T("setup.recovery_intro")).Class("field-hint"),
                new El(Tag.Div, [.. s.Recovery.Select(code => (IComponent)new El(Tag.Span, new Text(code)))]).Class("codes")).Class("stack").Class("s"));
        }
        else parts.Add(new El(Tag.P, new T("setup.totp_retry")).Class("field-hint"));
        parts.Add(new FormControl("totp", "setup.totp_code", Form).LabelHidden().InputClass("code").Hints("one-time-code", "numeric").Raw().Required().NoEcho().Autofocus());
        if (_started is not null || !saved) parts.Add(new SavedBox(Form.Error("saved") is not null));
        else parts.Add(new HiddenField("saved", "1"));
        parts.Add(new Button("setup.finish") { Wide = true });
        page.Add(new AuthCard(brand.Mark, "setup.totp_title", new T("setup.totp_intro"), Form.Problem, 2, 2, new Form(Address, [.. parts]) { Layout = "auth-form" }));
    }

    /// <summary>The address the forms of this page post to: this page's own, with the token as it came (a token is URL-safe; the escape is for a link somebody mistyped).</summary>
    private string Address => "/invite/" + Uri.EscapeDataString(_token);
}
