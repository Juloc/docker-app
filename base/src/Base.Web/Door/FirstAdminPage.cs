using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Pages;

namespace Base.Web.Door;

/// <summary>
/// The two pages that make an administrator from a code of the server's log, the first setup (AUTH-09) and the emergency access (AUTH-16): they differ in the gate (when the page exists), the texts and the two services, and are one page otherwise.
/// Step 1 asks for the code of the server log, a name and a password. Its answer is step 2 (never a redirect, so what must be shown once is not kept anywhere): the secret of the authenticator as text and as a QR code, the recovery
/// codes (AUTH-07) and the form for the first code; it sends the code and the name again as hidden fields, as the 0.x page did. Success signs the person in.
/// A wrong first code shows step 2 again without the codes (they were shown once and are not kept): the scanned key is still valid.
/// </summary>
internal abstract class FirstAdminPage(DoorBrand brand, TimeProvider clock) : Page
{
    private SetupStart? _started;
    private string _code = "", _user = "";
    private bool _retry;

    /// <summary>The address of the page (the forms post back to it).</summary>
    protected abstract string Address { get; }
    protected abstract string TitleKey { get; }
    protected abstract string CodeKey { get; }
    protected abstract string CodePlaceholderKey { get; }
    protected abstract IComponent Intro(Func<string, string> appName);
    /// <summary>What a post gets while the gate is closed.</summary>
    protected abstract Error ClosedError { get; }
    /// <summary>Is the gate open: asks the page's service.</summary>
    protected abstract ValueTask<Result<bool>> IsOpen(PageContext c);
    /// <summary>What a visit gets while the gate is closed (the setup leads on to the sign-in, the emergency access is not there).</summary>
    protected abstract void ClosedVisit(PageContext c);
    protected abstract ValueTask<Result<SetupStart>> Begin(PageContext c, BeginSetupInput input);
    protected abstract ValueTask<Result<SignedIn>> Finish(PageContext c, FinishSetupInput input);

    public override async ValueTask Load(PageContext c)
    {
        var open = await IsOpen(c);
        if (!open.Ok) { c.Fail(open.Error!); return; }
        if (!open.Value) ClosedVisit(c);
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        // a closed gate refuses the post before anything else is looked at
        var open = await IsOpen(c);
        if (!open.Ok) return PageResult.Fail(open.Error!);
        if (!open.Value) return PageResult.Fail(ClosedError);

        if (form.Get("step") != "2")
        {
            var started = await Begin(c, new BeginSetupInput(form.Get("code"), form.Get("user"), form.Get("password")));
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

        var done = await Finish(c, new FinishSetupInput(_code, _user, form.Get("totp")));
        if (done.Ok) return PageResult.SignedIn("/", done.Value.Token);
        var error = done.Error!;
        // the wrong code stands at the code's own field, as the 0.x page showed it
        if (error.Code == "totp.wrong")
            error = new Error(error.Kind, error.Code, error.Message, new Dictionary<string, string> { ["totp"] = "totp.wrong" }, error.RetryAfter);
        return PageResult.Again(error);
    }

    public override void Define(PageBody page)
    {
        page.Door().Title(TitleKey);
        if (_started is null && !_retry)
        {
            page.Add(new AuthCard(brand.Mark, TitleKey, Intro(brand.NameFor), Form.Problem, 1, 2,
                new Form(Address,
                    new FormControl("code", CodeKey, Form, maxLength: 64).LabelHidden(CodePlaceholderKey).Hints("off").Raw("characters").Required().Autofocus(),
                    new FormControl("user", "auth.user", Form, maxLength: 100).LabelHidden("setup.user_placeholder").Hints("username").Raw().Required(),
                    new FormControl("password", "auth.password", Form, ControlKind.Password).LabelHidden("setup.password_placeholder").Hints("new-password").Reveal().Required().NoEcho(),
                    new Button("setup.next", ButtonKind.Primary) { Wide = true }) { Layout = "auth-form" }));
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
                new RecoveryCodesBox(brand.NameFor, RecoveryCodesBox.Today(clock), s.Recovery)).Class("stack").Class("s"));
        }
        else parts.Add(new El(Tag.P, new T("setup.totp_retry")).Class("field-hint"));
        parts.Add(new FormControl("totp", "setup.totp_code", Form).LabelHidden().Code().Required().NoEcho().Autofocus());
        if (_started is not null || !saved) parts.Add(new SavedBox(Form.Error("saved") is not null));
        else parts.Add(new HiddenField("saved", "1"));
        parts.Add(new El(Tag.Div, new LinkButton(Address, "common.back") { IconName = Ic.Left }, Button.Primary("setup.finish", Ic.Check)).Class("form-actions"));

        page.Add(new AuthCard(brand.Mark, "setup.totp_title", new T("setup.totp_intro"), Form.Problem, 2, 2, new Form(Address, [.. parts]) { Layout = "auth-form" }));
    }
}

