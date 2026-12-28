using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Door;

namespace Base.Web.Pages;

/// <summary>
/// A new authenticator, step by step (AUTH-07, AUTH-10). Step 1 asks for the current password and makes a new key; its answer is step 2, never a redirect: the key as text and as a QR code drawn by the server, and the form for the first
/// code. Step 2 sends the code; its answer is the NEW recovery codes, shown once and never after a redirect or a reload (the old codes are dead, the other devices are signed out). A wrong code shows step 2 again without the key (it was shown
/// once and is not kept; the key the person scanned stays valid for ten minutes). A person of the hub has no authenticator here and goes back to the account.
/// In an app that signs in with a password alone (<c>BaseAppOptions.SecondFactor</c>, decision 769) the same address with <c>?remove=1</c> takes the authenticator away: one form with the current password (AUTH-10); the same page adds one for a person who has none.
/// </summary>
// Budget: the proof and the new secret with its recovery codes are Execute logic on its own connections (16 trips), PERF-02.
[Budget(Calls = 3, Trips = 16)]
[Page("/account/authenticator", Permissions.Session, MaxBody = 4096)]
internal sealed class AuthenticatorPage(BeginAuthenticator begin, FinishAuthenticator finish, RemoveAuthenticator remove, BaseAppOptions options, DoorBrand brand, TimeProvider clock, TokenScopes scopes) : Page
{
    private TotpStart? _started;
    private string[]? _codes;
    private bool _stepTwo, _remove;
    private string? _next;

    /// <summary>Where the dialogs lead back to: the page that sent the person here (<c>?next=</c>, a path of this server, the first start's offer of an authenticator), else the account.</summary>
    private string Back => _next ?? "/account";

    private IEnumerable<IComponent> Carry() => _next is null ? [] : [new HiddenField("next", _next)];

    public override ValueTask Load(PageContext c)
    {
        _next = RequestChecks.LocalOrNull(c.Query("next"));
        if (c.Caller!.ViaHub || c.Caller.ViaOidc) c.Redirect("/account");
        _remove = options.SecondFactorOptional && c.Query("remove") == "1";
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        _next = RequestChecks.LocalOrNull(form.Get("next"));
        if (form.Get("remove") == "1")
        {
            _remove = true;
            var removed = await c.Run(remove, new BeginAuthenticatorInput(form.Get("current")));
            return removed.Ok ? PageResult.Redirect("/account", "account.totp_removed") : PageResult.Again(removed.Error!);
        }
        if (form.Get("step") != "2")
        {
            var started = await c.Run(begin, new BeginAuthenticatorInput(form.Get("current")));
            if (!started.Ok) return PageResult.Again(started.Error!);
            _started = started.Value;
            _stepTwo = true;
            return PageResult.Render();
        }
        var done = await c.Run(finish, new FinishAuthenticatorInput(form.Get("code")));
        if (done.Ok)
        {
            _codes = done.Value;
            return PageResult.Render();
        }
        var error = done.Error!;
        // the wrong code stands at the code's own field, as the 0.x dialog showed it
        if (error.Code == "totp.wrong") error = new Error(error.Kind, error.Code, error.Message, new Dictionary<string, string> { ["code"] = "totp.wrong" }, error.RetryAfter);
        return PageResult.Again(error);
    }

    /// <summary>The keys of the app's own doors end with the other devices (decision 1088); said only by an app that has such keys.</summary>
    private IComponent[] KeysEnd() => scopes.Any ? [new Muted("account.keys_end")] : [];

    public override void Define(PageBody page)
    {
        page.Title("account.totp");
        const string id = "totp-form";
        if (_remove || options.SecondFactorOptional && Form.Value("remove") == "1")
        {
            page.AddDialog(new DialogCard("account.totp", "/account",
                [
                    new ProblemNotice(Form.Problem),
                    new Form("/account/authenticator",
                        [new HiddenField("remove", "1"),
                        new Muted("account.totp_remove_intro"),
                        .. KeysEnd(),
                        new FormControl("current", "account.current", Form, ControlKind.Password).Hints("current-password").Reveal().Required().NoEcho().Autofocus()]) { Id = id },
                ],
                [], [new LinkButton("/account", "common.cancel", ButtonKind.Quiet) { IconName = Ic.X }, new Button("account.totp_remove", ButtonKind.Primary) { FormId = id, IconName = Ic.X }]));
            return;
        }
        if (_codes is not null)
        {
            page.AddDialog(new DialogCard("setup.recovery_title", Back,
                [
                    Notice.Ok("account.totp_done"),
                    new Muted("setup.recovery_intro"),
                    new RecoveryCodesBox(brand.NameFor, RecoveryCodesBox.Today(clock), _codes),
                ],
                [], [new LinkButton(Back, "account.codes_saved", ButtonKind.Primary) { IconName = Ic.Check }]));
            return;
        }
        if (!_stepTwo && Form.Value("step") != "2")
        {
            page.AddDialog(new DialogCard("account.totp", Back,
                [
                    new ProblemNotice(Form.Problem),
                    new Form("/account/authenticator", [.. Carry(),
                        new Muted("account.totp_intro"),
                        .. KeysEnd(),
                        new FormControl("current", "account.current", Form, ControlKind.Password).Hints("current-password").Reveal().Required().NoEcho().Autofocus()]) { Id = id },
                ],
                [], [new LinkButton(Back, "common.cancel", ButtonKind.Quiet) { IconName = Ic.X }, new Button("common.next", ButtonKind.Primary) { FormId = id, IconName = Ic.Right }]));
            return;
        }
        var parts = new List<IComponent> { new ProblemNotice(Form.Problem), new HiddenField("step", "2") };
        parts.AddRange(Carry());
        if (_started is { } s)
        {
            parts.Add(new El(Tag.Div,
                new QrCode(s.Uri, "setup.qr_label"),
                new El(Tag.P, new T("setup.secret_hint")).Class("field-hint").Class("center"),
                new El(Tag.Div, new El(Tag.Code, new Text(Web.Door.Groups.OfFour(s.Secret))).Class("secret").Class("grow")).Class("line")).Class("stack").Class("s"));
        }
        else parts.Add(new Muted("setup.totp_retry"));
        parts.Add(new FormControl("code", "setup.totp_code", Form).LabelHidden().Code().Required().NoEcho().Autofocus());
        page.AddDialog(new DialogCard("account.totp", Back,
            [new Form("/account/authenticator", [.. parts]) { Id = id }],
            [], [new LinkButton("/account/authenticator" + (_next is null ? "" : "?next=" + Uri.EscapeDataString(_next)), "common.back", ButtonKind.Quiet) { IconName = Ic.Left }, new Button("account.totp_confirm", ButtonKind.Primary) { FormId = id, IconName = Ic.Check }]));
    }
}
