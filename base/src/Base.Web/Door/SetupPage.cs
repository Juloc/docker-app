using System.Text;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Pages;

namespace Base.Web.Door;

/// <summary>
/// The first start, open only while no account exists (AUTH-09): else a visit leads to the sign-in and a post is refused. It reads as the owner's approved wizard (decision 802) and is the first two steps of the guided setup (decision 796), so the app's own guided steps go on as "Step 3 of N":
/// before step 1 the setup code of the server log; step 1 Welcome (the language and the time zone, the browser's zone found by script); step 2 Account (a name, and a passkey or a password). Every answer is the page itself, never a redirect, because what must be shown once (the recovery codes) would be lost with it;
/// nothing is kept between the steps on the server: the code, the choices and the name travel as hidden fields of the next form, and the code is checked again where the account is made.
/// <list type="bullet">
/// <item>The passkey (the default where the app has an address for passkeys, AUTH-17): the script makes it after the setup code and the name (<see cref="PasskeyPaths.SetupBegin"/>), the form's own post brings the answer, the ceremony is bound to the code and to the person who began (like the invitation's of decision 788) and works once; the account is signed in with it and the recovery codes are shown once.</item>
/// <item>The password: one field. While the second factor is optional (decision 789) the account is made and signed in at once and a small card offers the authenticator, never forced ("Later" or "Set up now", which is the account's own authenticator page and leads back here). An app that requires the second factor gets the older step after it: the key, the codes and the first code.</item>
/// <item>Without script both ways stay usable as far as a browser can: the choice posts (<c>do=way</c>) and the server shows the fields of the chosen way; a passkey needs script, so a post for it without the answer says so at the choice.</item>
/// </list>
/// </summary>
// Budget: the first account (hash of the password, the person, the codes, the session, the audit line) is Execute logic on its own connections (14 trips, once per installation), PERF-02.
[Budget(Calls = 3, Trips = 14)]
[Page("/setup", PageAttribute.Public, MaxBody = DoorPage.MaxBody)]
internal sealed class SetupPage(ReadSetupState setupState, CheckSetupCode check, CreateFirstAdmin create, BeginSetup begin, FinishSetup finish, FinishFirstPasskey finishPasskey,
    BaseAppOptions options, PasskeySite passkeys, TextCatalog texts, Zones zones, DoorBrand brand, TimeProvider clock) : Page
{
    private const string Address = "/setup", AccountForm = "account", BackForm = "back";

    private enum Stage { Code, Welcome, Account, Totp, Created, Codes }

    private Stage _stage = Stage.Code;
    private SetupStart? _started;
    private string[] _recovery = [];
    private string _code = "", _user = "", _lang = "", _zone = "", _way = "";
    private bool _zoneKept;

    private bool Optional => options.SecondFactorOptional;
    private int Total => SetupPlan.DoorTotal(options.Setup ?? []);

    public override async ValueTask Load(PageContext c)
    {
        var open = await c.Run(setupState, default);
        if (!open.Ok) { c.Fail(open.Error!); return; }
        if (!open.Value) c.Redirect("/sign-in");
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        // a closed gate refuses the post before anything else is looked at
        var open = await c.Run(setupState, default);
        if (!open.Ok) return PageResult.Fail(open.Error!);
        if (!open.Value) return PageResult.Fail(Error.Conflict("setup.done", "The setup is already finished."));

        _code = form.Get("code").Trim();
        _user = form.Get("user").Trim();
        if (texts.Offers(form.Get("lang"))) { _lang = form.Get("lang"); c.SpeakIn(_lang); }
        if (Zones.IsKnown(form.Get("zone").Trim())) { _zone = form.Get("zone").Trim(); _zoneKept = true; }
        _way = passkeys.Available && form.Get("way") != "password" ? "passkey" : "password";

        switch (form.Get("step"))
        {
            case "welcome":
            {
                // the code is asked at every step that leaves the first page, so a later step cannot be shown to somebody who has not got it
                var known = await c.Run(check, new SetupCodeInput(form.Get("code")));
                if (!known.Ok) return PageResult.Again(known.Error!);
                _stage = Stage.Account;
                return PageResult.Render();
            }
            case "account":
                return await AccountAsync(c, form);
            case "totp":
                return await TotpAsync(c, form);
            default:
            {
                // the first page: the setup code, before anything else (wrong ones count per address and lock, AUTH-05)
                var right = await c.Run(check, new SetupCodeInput(form.Get("code")));
                if (!right.Ok) return PageResult.Again(right.Error!);
                _stage = Stage.Welcome;
                return PageResult.Render();
            }
        }
    }

    private async ValueTask<PageResult> AccountAsync(PageContext c, FormData form)
    {
        _stage = Stage.Account;
        if (form.Get("do") == "back") { _stage = Stage.Welcome; return PageResult.Render(); }
        if (form.Get("do") == "way") return PageResult.Render();        // the choice of a browser without script: the fields of the chosen way

        if (_way == "passkey")
        {
            var credential = form.Get("credential");
            // a passkey is made by script: a post for it without the answer is a browser without script, and says so at the choice
            if (credential.Length == 0) return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "Some fields are not valid.", new Dictionary<string, string> { ["way"] = "first.needs_script" }));
            var made = await c.Run(finishPasskey, new FinishFirstPasskeyInput(_code, _user, credential, _lang, _zone));
            if (!made.Ok) return Failed(made.Error!);
            _recovery = made.Value.Recovery;
            _stage = Stage.Codes;
            return PageResult.RenderSignedIn(made.Value.Done.Token);
        }

        if (Optional)
        {
            var done = await c.Run(create, new FirstAdminInput(_code, _user, form.Get("password"), _lang, _zone));
            if (!done.Ok) return Failed(done.Error!);
            _stage = Stage.Created;
            return PageResult.RenderSignedIn(done.Value.Token);
        }

        // an app that requires the second factor: the account is begun (not confirmed) and the key and the codes follow, as before
        var started = await c.Run(begin, new BeginSetupInput(_code, _user, form.Get("password")));
        if (!started.Ok) return Failed(started.Error!);
        _started = started.Value;
        _stage = Stage.Totp;
        return PageResult.Render();
    }

    private async ValueTask<PageResult> TotpAsync(PageContext c, FormData form)
    {
        _stage = Stage.Totp;
        if (form.Get("do") == "back") { _stage = Stage.Account; return PageResult.Render(); }
        // the recovery codes were shown once: the person says they have kept them before the account is confirmed
        if (form.Get("saved") != "1") return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "Some fields are not valid.", new Dictionary<string, string> { ["saved"] = Validator.Required }));
        var done = await c.Run(finish, new FinishSetupInput(_code, _user, form.Get("totp"), _lang, _zone));
        if (done.Ok) return PageResult.SignedIn("/", done.Value.Token);
        var error = done.Error!;
        // the wrong code stands at the code's own field
        if (error.Code == "totp.wrong")
            error = new Error(error.Kind, error.Code, error.Message, new Dictionary<string, string> { ["totp"] = "totp.wrong" }, error.RetryAfter);
        return PageResult.Again(error);
    }

    /// <summary>A refusal of the account step: a wrong code (it travels hidden) leads back to the first page, the rest stands in the form.</summary>
    private PageResult Failed(Error error)
    {
        if (error.Fields?.ContainsKey("code") == true) _stage = Stage.Code;
        return PageResult.Again(error);
    }

    // ---- the page ----

    public override void Define(PageBody page)
    {
        page.Door().Title("first.title_page");
        switch (_stage)
        {
            case Stage.Code: page.Add(CodeCard()); break;
            case Stage.Welcome: page.Add(WelcomeCard()); break;
            case Stage.Account: page.Add(AccountCard()); break;
            case Stage.Totp: page.Add(TotpCard()); break;
            case Stage.Created: page.Add(CreatedCard()); break;
            default: page.Add(CodesCard()); break;
        }
    }

    private IComponent CodeCard() =>
        new AuthCard(brand.Mark, "first.title", new Intro(brand.Name, Total), Form.Problem, 0, 0,
            new Form(Address,
                new FormControl("code", "first.code", Form, maxLength: 64).Placeholder("setup.code_placeholder").Hints("off").Raw("characters").Hint("first.code_hint").Required().Autofocus(),
                new Button("common.next") { Wide = true, IconName = Ic.Right }) { Layout = "auth-form" })
        { Title = new WelcomeTitle(brand.Name) };

    /// <summary>A hidden field with a fixed word (the step, the way back): not <c>HiddenField(name, "word")</c> in the page, which the scan of error codes reads as a code.</summary>
    private static HiddenField Fixed(string name, string value) => new(name, value);

    /// <summary>The fields every step after the first page carries on: the code and what was chosen so far.</summary>
    private List<IComponent> Carry(bool withName)
    {
        List<IComponent> fields = [new HiddenField("code", _code)];
        if (_lang.Length > 0) fields.Add(new HiddenField("lang", _lang));
        if (_zoneKept) fields.Add(new HiddenField("zone", _zone));
        if (withName && _user.Length > 0) fields.Add(new HiddenField("user", _user));
        return fields;
    }

    private IComponent WelcomeCard() =>
        new StepCard(new StepHeader(1, Total, "first.welcome"), "first.welcome", Form.Problem,
            new Form(Address, [Fixed("step", "welcome"), .. Carry(withName: true),
                new LanguageSelect(texts, _lang, Form),
                new ZonePick("zone", Form, _zone.Length > 0 ? _zone : zones.Default.Id) { Kept = _zoneKept },
                new StepEnd(new Button("common.next") { IconName = Ic.Right })]) { Layout = "auth-form" });

    private IComponent AccountCard()
    {
        var withPasskey = passkeys.Available;
        var way = withPasskey && _way != "password" ? "passkey" : "password";
        List<IComponent> parts = [new DefaultSubmit(), Fixed("step", "account"), .. Carry(withName: false), new HiddenField("credential", ""),
            new FormControl("user", "first.name", Form, maxLength: 100, start: _user).Hints("username").Raw().Required().Autofocus()];
        if (withPasskey)
        {
            parts.Add(new ChoiceTiles("way", "first.way", Form, [new("passkey", "first.way.passkey", "first.way.passkey_line"), new("password", "first.way.password", "first.way.password_line")], way));
            // the choice of a browser without script posts the form with this button; with script the fields change at once and the button is not there
            parts.Add(new El(Tag.Div, new Button("first.choose", ButtonKind.Quiet) { Name = "do", Value = "way", NoValidate = true }).Class("way-apply"));
            parts.Add(Group("passkey", way != "passkey", new Passkey(PasskeyMode.Setup) { HintKey = "first.passkey_hint" }));
        }
        parts.Add(Group("password", withPasskey && way != "password", new FormControl("password", "first.password", Form, ControlKind.Password).Placeholder("first.password_placeholder").Hints("new-password").Reveal().NoEcho()));
        parts.Add(new StepEnd(new Button("common.back", ButtonKind.Quiet) { FormId = BackForm, IconName = Ic.Left }, new Button("first.create") { IconName = Ic.Check }));
        return new El(Tag.Div,
            new StepCard(new StepHeader(2, Total, "first.account"), "first.account_title", Form.Problem, new Form(Address, [.. parts]) { Layout = "auth-form", Id = AccountForm }),
            // the way back is a form of its own (the button above names it), so Enter in a field sends "Create account", never "Back"
            new Form(Address, [Fixed("step", "account"), Fixed("do", "back"), .. Carry(withName: true)]) { Layout = "", Id = BackForm }).Class("auth-pair");
    }

    /// <summary>The fields of one way of signing in: shown for the chosen way (the script shows and hides them as the choice changes).</summary>
    private static El Group(string way, bool hidden, IComponent field)
    {
        var group = new El(Tag.Div, field).Class("way-fields").Set(Attr.Data("way"), way);
        return hidden ? group.Flag(Attr.Hidden) : group;
    }

    private IComponent TotpCard()
    {
        var saved = Form.Value("saved") == "1";
        List<IComponent> parts = [Fixed("step", "totp"), .. Carry(withName: true)];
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
        parts.Add(new StepEnd(new Button("common.back", ButtonKind.Quiet) { FormId = BackForm, IconName = Ic.Left }, new Button("setup.finish") { IconName = Ic.Check }));
        return new El(Tag.Div,
            new StepCard(new StepHeader(2, Total, "setup.totp_title"), "setup.totp_title", Form.Problem, new Form(Address, [.. parts]) { Layout = "auth-form" }),
            new Form(Address, [Fixed("step", "totp"), Fixed("do", "back"), .. Carry(withName: true)]) { Layout = "", Id = BackForm }).Class("auth-pair");
    }

    /// <summary>The account is made with a password and the person is signed in: the offer of an authenticator, never forced (decision 789). "Later" goes on; "Set up now" is the account's own page, which asks for the password once more (AUTH-10) and comes back here when it is done.</summary>
    private IComponent CreatedCard()
    {
        var next = options.Setup is { Count: > 0 } ? SetupFrame.Address : "/";
        return new StepCard(new StepHeader(2, Total, "first.created"), "first.created", null,
            new El(Tag.Div,
                new El(Tag.Div, new T("first.second_title")).Class("bt"),
                new Muted("first.second_text"),
                new StepEnd(new LinkButton(next, "first.later", ButtonKind.Quiet), new LinkButton("/account/authenticator?next=" + Uri.EscapeDataString(next), "first.second_now", ButtonKind.Primary) { IconName = Ic.Lock })).Class("block").Class("vals"));
    }

    /// <summary>The account is made with a passkey and the person is signed in: the recovery codes, shown now and never again (AUTH-07). They matter more with a passkey alone.</summary>
    private IComponent CodesCard()
    {
        var next = options.Setup is { Count: > 0 } ? SetupFrame.Address : "/";
        return new StepCard(new StepHeader(2, Total, "first.created"), "first.created", null,
            new Notice("ok", new T("first.passkey_done")),
            new El(Tag.P, new T("first.recovery_intro")).Class("field-hint"),
            new RecoveryCodesBox(brand.Name, RecoveryCodesBox.Today(clock), _recovery),
            new StepEnd(new LinkButton(next, "common.next", ButtonKind.Primary) { IconName = Ic.Right }));
    }

    // ---- parts of the page ----

    /// <summary>"Welcome to {app}": the name of the app is data and is written encoded.</summary>
    private sealed class WelcomeTitle(string appName) : IComponent
    {
        public void Write(ref Html h) => h.T("first.title", "name", appName);
    }

    /// <summary>"We set up {app} in seven small steps": the number as a word where the language has one, else as digits.</summary>
    private sealed class Intro(string appName, int steps) : IComponent
    {
        public void Write(ref Html h)
        {
            var word = h.Texts.TryGet("first.n." + steps, out var bytes) ? Encoding.UTF8.GetString(bytes) : steps.ToString(System.Globalization.CultureInfo.InvariantCulture);
            h.T("first.intro", ("name", appName), ("n", word));
        }
    }

    /// <summary>The language of the installation: the languages the app offers, each in its own name, starting at the one the person has chosen, else the one this page is written in.</summary>
    private sealed class LanguageSelect(TextCatalog texts, string chosen, FormState form) : IComponent
    {
        public void Write(ref Html h) =>
            new FormSelect("lang", "first.lang", form, [.. texts.Languages.Select(l => new Choice(l, "lang." + l))], chosen.Length > 0 ? chosen : h.Texts.Language).Write(ref h);
    }

    /// <summary>The first submit button of a form is the one Enter sends: a copy of "Create account" that nobody sees, so the choice button of a browser without script (which stands before the real one) is never the default.</summary>
    private sealed class DefaultSubmit : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.Button); h.Class("sr-only"u8); h.Set(Attr.Type, "submit"); h.Set(Attr.Tabindex, "-1"); h.Set(Attr.AriaHidden, "true");
            h.Close(Tag.Button);
        }
    }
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
