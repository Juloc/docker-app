using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Pages;

namespace Base.Web.Door;

/// <summary>
/// A stranger registers (decision 401, AUTH-11), in the two steps of <see cref="FirstAdminPage"/> but without the code of a log: name and password, then the key of the authenticator, the recovery codes (shown once, AUTH-07) and the first code. It is public and is
/// there only while the mode of the installation lets a stranger ask (3 or 4) and the app takes people in by itself; otherwise a visit and a post are a plain 404. In mode 4 the person is signed in; in mode 3 the page says they wait for an administrator (and no cookie is set).
/// The app's hint travels as <c>?for=&lt;word&gt;</c> and as a hidden field, so the app's hook knows what the person came for (the base gives it no meaning). When the hook says no, its own words stand in the card.
/// Every step is limited per address with a key of its own (AUTH-05).
/// </summary>
// Budget: like the setup, the new account (hash of the password, the person, the codes, the transaction with the app's hook, the session, the audit line) is Execute logic on its own connections, PERF-02; the hook's rows are the app's own trips inside the transaction.
[Budget(Calls = 3, Trips = 20)]
[Page("/register", PageAttribute.Public, MaxBody = DoorPage.MaxBody)]
internal sealed class RegisterPage(ReadRegistration read, BeginRegistration begin, FinishRegistration finish, DoorBrand brand, TimeProvider clock) : Page
{
    private SetupStart? _started;
    private string _user = "", _hint = "";
    private bool _retry, _waiting;

    public override async ValueTask Load(PageContext c)
    {
        _hint = RegistrationService.CleanHint(c.Query("for")) ?? "";
        var state = await c.Run(read, default);
        if (!state.Ok) { c.Fail(state.Error!); return; }
        if (!state.Value.Open) c.Fail(Error.NotFound());
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var state = await c.Run(read, default);
        if (!state.Ok) return PageResult.Fail(state.Error!);
        if (!state.Value.Open) return PageResult.Fail(Error.NotFound());
        _hint = RegistrationService.CleanHint(form.Get("for")) ?? "";

        if (form.Get("step") != "2")
        {
            var started = await c.Run(begin, new BeginRegistrationInput(form.Get("user"), form.Get("password"), _hint));
            if (!started.Ok) return RegistrationAnswer.Of(started.Error!);
            _started = started.Value;
            _user = form.Get("user").Trim();
            return PageResult.Render();
        }

        _retry = true;
        _user = form.Get("user");
        // the recovery codes were shown once: the person says they have kept them before the account is confirmed
        if (form.Get("saved") != "1") return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "Some fields are not valid.", new Dictionary<string, string> { ["saved"] = Validator.Required }));

        var done = await c.Run(finish, new FinishRegistrationInput(_user, form.Get("totp"), _hint));
        if (done.Ok)
        {
            if (done.Value.Token is { } token) return PageResult.SignedIn("/", token);
            _waiting = true;                                  // mode 3: no session, the person waits for an administrator
            return PageResult.Render();
        }
        var error = done.Error!;
        // the wrong code stands at the code's own field, as the setup shows it
        if (error.Code == "totp.wrong") error = new Error(error.Kind, error.Code, error.Message, new Dictionary<string, string> { ["totp"] = "totp.wrong" }, error.RetryAfter);
        return RegistrationAnswer.Of(error);
    }

    public override void Define(PageBody page)
    {
        page.Door().Title(_waiting ? "register.waiting_title" : "register.title");
        if (_waiting)
        {
            page.Add(new AuthCard(brand.Mark, "register.waiting_title", new T("register.waiting_text"), null, 0, 0,
                new El(Tag.Div, new LinkButton("/sign-in", "register.to_sign_in", ButtonKind.Primary) { Wide = true }).Class("form-actions")));
            return;
        }
        var hint = _hint.Length > 0 ? new IComponent[] { new HiddenField("for", _hint) } : [];

        if (_started is null && !_retry)
        {
            page.Add(new AuthCard(brand.Mark, "register.title", new RegisterIntro(brand.Name), null, 1, 2,
                new RegisterProblem(Form.Problem),
                new Form("/register", [.. hint,
                    new FormControl("user", "auth.user", Form, maxLength: 100).LabelHidden("setup.user_placeholder").Hints("username").Raw().Required().Autofocus(),
                    new FormControl("password", "auth.password", Form, ControlKind.Password).LabelHidden("setup.password_placeholder").Hints("new-password").Reveal().Required().NoEcho(),
                    new Button("setup.next", ButtonKind.Primary) { Wide = true }]) { Layout = "auth-form" }));
            return;
        }

        var saved = Form.Value("saved") == "1";
        List<IComponent> parts = [new HiddenField("step", "2"), new HiddenField("user", _user), .. hint];
        if (_started is { } s)
        {
            parts.Add(new El(Tag.Div,
                new QrCode(s.Uri, "setup.qr_label"),
                new El(Tag.P, new T("setup.secret_hint")).Class("field-hint").Class("center"),
                new El(Tag.Div, new El(Tag.Code, new Text(Groups.OfFour(s.Secret))).Class("secret").Class("grow")).Class("line")).Class("stack").Class("s"));
            parts.Add(new El(Tag.Div,
                new El(Tag.H2, new T("setup.recovery_title")).Class("section-title"),
                new El(Tag.P, new T("setup.recovery_intro")).Class("field-hint"),
                new RecoveryCodesBox(brand.Name, RecoveryCodesBox.Today(clock), s.Recovery)).Class("stack").Class("s"));
        }
        else parts.Add(new El(Tag.P, new T("setup.totp_retry")).Class("field-hint"));
        parts.Add(new FormControl("totp", "setup.totp_code", Form).LabelHidden().Code().Required().NoEcho().Autofocus());
        if (_started is not null || !saved) parts.Add(new SavedBox(Form.Error("saved") is not null));
        else parts.Add(new HiddenField("saved", "1"));
        parts.Add(new El(Tag.Div, new LinkButton("/register" + (_hint.Length > 0 ? "?for=" + Uri.EscapeDataString(_hint) : ""), "common.back") { IconName = Ic.Left }, Button.Primary("setup.finish", Ic.Check)).Class("form-actions"));

        page.Add(new AuthCard(brand.Mark, "setup.totp_title", new T("setup.totp_intro"), null, 2, 2, new RegisterProblem(Form.Problem), new Form("/register", [.. parts]) { Layout = "auth-form" }));
    }
}

/// <summary>What the answer to a post is for an error of the registration: a page that is not there stays a 404, anything else shows the form again (a lockout says how long to wait).</summary>
internal static class RegistrationAnswer
{
    public static PageResult Of(Error error) => error.Kind == ErrorKind.NotFound && error.Fields is null ? PageResult.Fail(error) : PageResult.Again(error);
}

/// <summary>The line under the title of the first step: what this page makes.</summary>
internal sealed class RegisterIntro(string appName) : IComponent
{
    public void Write(ref Html h) => h.T("register.intro", "name", appName);
}

/// <summary>
/// The problem of a step, as a notice above the form. An error whose code has a text says it in the person's language; an error that has none comes from the app's hook (<see cref="IRegistrationHook"/>), which says in its own words why a person may not come in
/// (no place left, not for this part), so its message stands as it is. The base's own errors on this page all have a text.
/// </summary>
internal sealed class RegisterProblem(Error? problem) : IComponent
{
    public void Write(ref Html h)
    {
        if (problem is null) return;
        var known = h.Texts.Has("err." + problem.Code) || problem.Kind == ErrorKind.TooMany;
        h.Open(Tag.Div); h.Class("auth-note"u8);
        Notice.Danger(known || problem.Message.Length == 0 ? new ProblemText(problem) : new Text(problem.Message)).Write(ref h);
        h.Close(Tag.Div);
    }
}
