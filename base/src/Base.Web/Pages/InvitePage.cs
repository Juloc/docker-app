using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Door;

namespace Base.Web.Pages;

/// <summary>
/// The page behind an invitation link, <c>/invite/&lt;token&gt;</c> (AUTH-11; the token is in the path, so the link works without script; the owner's decision D5). It is public: the link is the only proof, and every try is limited
/// per address by the logic. The visit says who is invited and offers two ways (decision 788). With script and an address for passkeys the first is the primary button "Create with a passkey" (the ceremony is <see cref="Passkey"/>; the page's own post <c>step=passkey</c> finishes
/// the invitation and answers with the recovery codes, shown once, AUTH-07, never after a redirect). The second is the password (always there, also without script, PAGE-01): its post answers with step 2, never a redirect: the key of the authenticator as text and as a QR code,
/// the recovery codes (shown once, AUTH-07) and the form for the first code, signs the person in with it and, while the second factor is optional (<c>BaseAppOptions.SecondFactor</c>, decision 789), has a button "Later" that finishes without an authenticator (<c>step=2&amp;later=1</c>).
/// A link that is wrong, used, out of date or replaced shows ONE calm card, with the same words and the same status (404), so nothing says which it was. Too many tries say how long
/// to wait (429). The page is never cached (SEC-01), and the token is never written to the log by the base (the route stands in the log, never the path; see <c>PagesErrorBoundary</c>).
/// </summary>
// Budget: the check of the link is an Execute service whose logic owns its connections (2 trips to look, 14 to take the password, create the person, the session and the audit line), PERF-02.
[Budget(Calls = 3, Trips = 14)]
[Page("/invite/{token}", PageAttribute.Public, MaxBody = 8192)]
internal sealed class InvitePage(CheckInvite check, BeginInvite begin, FinishInvite finish, FinishInvitePasskey finishPasskey, BaseAppOptions options, DoorBrand brand, AppInfo app, AppRoles roles, PasskeySite passkeys, TimeProvider clock) : Page
{
    /// <summary>The value of <c>step</c> that the passkey button's form posts (the same word as its mode).</summary>
    private const string PasskeyStep = "passkey";

    private InviteInfo? _info;
    private SetupStart? _started;
    private string[]? _codes;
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
        if (form.Get("step") == PasskeyStep)
        {
            // the passkey was made by the script of the page: the link finishes with it and the person is signed in; the recovery codes are the answer of this post, shown once
            var made = await c.Run(finishPasskey, new FinishInvitePasskeyInput(token, form.Get("credential")));
            if (!made.Ok) return Failed(made.Error!);
            _codes = made.Value.Recovery;
            return PageResult.RenderSignedIn(made.Value.Done.Token);
        }
        if (form.Get("step") != "2")
        {
            var started = await c.Run(begin, new BeginInviteInput(token, form.Get("password")));
            if (!started.Ok) return Failed(started.Error!);
            _started = started.Value;
            return PageResult.Render();
        }

        _retry = true;
        // the authenticator is left for later (only while the second factor is optional, decision 789): no code is asked, the person is signed in without one
        if (form.Get("later") == "1")
        {
            var left = await c.Run(finish, new FinishInviteInput(token, "", Later: true));
            return left.Ok ? PageResult.SignedIn("/", left.Value.Token) : Failed(left.Error!);
        }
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
    private sealed class Intro(string user, string appName, AppRoles roles, string? role, string key) : IComponent
    {
        public void Write(ref Html h) => h.T(key, ("user", user), ("app", appName), ("role", Words.Role(roles, role, h.Texts.Language)));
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
        if (_codes is not null)
        {
            // the invitation finished with a passkey: the person is signed in, the recovery codes are shown now and never again (AUTH-07)
            page.Door().Title("invite.passkey_title");
            page.Add(new AuthCard(brand.Mark, "invite.passkey_title", null, null, 0, 0,
                new Notice("ok", new T("invite.passkey_done")),
                new El(Tag.P, new T("invite.recovery_intro")).Class("field-hint"),
                new RecoveryCodesBox(brand.Name, RecoveryCodesBox.Today(clock), _codes),
                new El(Tag.Div, new LinkButton("/", "invite.go_on", ButtonKind.Primary) { Wide = true }).Class("auth-form")));
            return;
        }
        if (_started is null && !_retry)
        {
            var withPasskey = passkeys.Available;
            var introKey = withPasskey ? "invite.intro_passkey" : options.SecondFactorOptional ? "invite.intro_password" : "invite.intro";
            var body = new List<IComponent>();
            // the passkey is the first way where the app has an address for it (AUTH-17); its button is shown by script only, so without script the card is the password form (PAGE-01)
            if (withPasskey)
                body.Add(new Form(Address, new HiddenField("step", PasskeyStep), new HiddenField("credential", ""), new Passkey(PasskeyMode.Invite) { Token = _token, DividerKey = "auth.or" }) { Layout = "auth-form" });
            var goKey = withPasskey ? "invite.password_instead" : "common.next";
            body.Add(new Form(Address, new FormControl("password", "auth.password", Form, ControlKind.Password).LabelHidden("invite.password_placeholder").Hints("new-password").Reveal().Required().NoEcho().Autofocus(),
                new Button(goKey, withPasskey ? ButtonKind.Outline : ButtonKind.Primary) { Wide = true }) { Layout = "auth-form" });
            page.Add(new AuthCard(brand.Mark, "invite.title", new Intro(_info?.User ?? "", app.Name, roles, _info?.Role, introKey), Form.Problem, withPasskey ? 0 : 1, withPasskey ? 0 : 2, [.. body]));
            return;
        }
        if (options.SecondFactorOptional) SecondFactorSetup.AddLeavable(page, brand, clock, Form, Address, _started);
        else SecondFactorSetup.Add(page, brand, clock, Form, Address, _started);
    }

    /// <summary>The address the forms of this page post to: this page's own, with the token as it came (a token is URL-safe; the escape is for a link somebody mistyped).</summary>
    private string Address => "/invite/" + Uri.EscapeDataString(_token);
}
