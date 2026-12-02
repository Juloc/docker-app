using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Door;

/// <summary>
/// The first setup, open only while no account exists (AUTH-09): else a visit leads to the sign-in and a post is refused. Step 1 asks for the setup code of the server log, a name
/// and a password. Its answer is step 2 (never a redirect, so what must be shown once is not kept anywhere): the secret of the authenticator as text and as a QR code, the recovery
/// codes (AUTH-07) and the form for the first code; it sends the setup code and the name again as hidden fields, as the 0.x page did. Success signs the person in.
/// A wrong first code shows step 2 again without the codes (they were shown once and are not kept): the scanned key is still valid.
/// </summary>
// Budget: the first account (hash of the password, the person, the codes, the session, the audit line) is Execute logic on its own connections (14 trips, once per installation), PERF-02.
[Budget(Calls = 3, Trips = 14)]
[Page("/setup", PageAttribute.Public, MaxBody = DoorPage.MaxBody)]
internal sealed class SetupPage(ReadSetupState setupState, BeginSetup begin, FinishSetup finish, DoorBrand brand) : Page
{
    private SetupStart? _started;
    private string _code = "", _user = "";
    private bool _retry;

    public override async ValueTask Load(PageContext c)
    {
        var open = await c.Run(setupState, default);
        if (!open.Ok) { c.Fail(open.Error!); return; }
        if (!open.Value) c.Redirect("/sign-in");
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        // a closed setup refuses the post before anything else is looked at
        var open = await c.Run(setupState, default);
        if (!open.Ok) return PageResult.Fail(open.Error!);
        if (!open.Value) return PageResult.Fail(Error.Conflict("setup.done", "The setup is already finished."));

        if (form.Get("step") != "2")
        {
            var started = await c.Run(begin, new BeginSetupInput(form.Get("code"), form.Get("user"), form.Get("password")));
            if (!started.Ok) return PageResult.Again(started.Error!);
            _started = started.Value;
            _code = form.Get("code").Trim();
            _user = form.Get("user").Trim();
            return PageResult.Render();
        }

        _retry = true;
        _code = form.Get("code");
        _user = form.Get("user");
        // the recovery codes were shown once: the person says they have kept them before the account is confirmed
        if (form.Get("saved") != "1") return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "Some fields are not valid.", new Dictionary<string, string> { ["saved"] = Validator.Required }));

        var done = await c.Run(finish, new FinishSetupInput(_code, _user, form.Get("totp")));
        if (done.Ok) return PageResult.SignedIn("/", done.Value.Token);
        var error = done.Error!;
        // the wrong code stands at the code's own field, as the 0.x page showed it
        if (error.Code == "totp.wrong")
            error = new Error(error.Kind, error.Code, error.Message, new Dictionary<string, string> { ["totp"] = "totp.wrong" }, error.RetryAfter);
        return PageResult.Again(error);
    }

    public override void Define(PageBody page)
    {
        page.Door().Title("setup.title");
        if (_started is null && !_retry)
        {
            page.Add(new AuthCard(brand.Mark, "setup.title", new SetupIntro(brand.Name), Form.Problem, 1, 2,
                new Form("/setup",
                    new FormControl("code", "setup.code", Form, maxLength: 64).LabelHidden("setup.code_placeholder").Hints("off").Raw("characters").Required().Autofocus(),
                    new FormControl("user", "auth.user", Form, maxLength: 100).LabelHidden("setup.user_placeholder").Hints("username").Raw().Required(),
                    new FormControl("password", "auth.password", Form, ControlKind.Password).LabelHidden("setup.password_placeholder").Hints("new-password").Required().NoEcho(),
                    new Button("setup.next") { Wide = true }) { Layout = "auth-form" }));
            return;
        }

        var saved = Form.Value("saved") == "1";
        var parts = new List<IComponent> { new HiddenField("step", "2"), new HiddenField("code", _code), new HiddenField("user", _user) };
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
        parts.Add(new El(Tag.Div, new LinkButton("/setup", "common.back"), new Button("setup.finish")).Class("form-actions"));

        page.Add(new AuthCard(brand.Mark, "setup.totp_title", new T("setup.totp_intro"), Form.Problem, 2, 2, new Form("/setup", [.. parts]) { Layout = "auth-form" }));
    }
}

/// <summary>The line under the title of the first step: whose account this is.</summary>
internal sealed class SetupIntro(string appName) : IComponent
{
    public void Write(ref Html h) => h.T("setup.intro", "name", appName);
}

/// <summary>"I have saved the codes": a box that must be ticked before the form is sent (the 0.x page held the button back until then; the browser holds the form, the server checks it).</summary>
internal sealed class SavedBox(bool missing) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Label); h.Class("check"u8);
        h.Open(Tag.Input); h.Set(Attr.Type, "checkbox"); h.Set(Attr.NameOf, "saved"); h.Set(Attr.Value, "1"); h.Flag(Attr.Required);
        if (missing) { h.Set(Attr.AriaInvalid, "true"); }
        h.Open(Tag.Span); h.T("setup.recovery_saved"); h.Close(Tag.Span);
        h.Close(Tag.Label);
    }
}
