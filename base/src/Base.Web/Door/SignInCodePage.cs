using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Door;

/// <summary>
/// The sign-in, step 2 (AUTH-06, AUTH-07, AUTH-08, decision 417): the code of the authenticator app, asked only after the password was right. The page belongs to the pending step that <see cref="SignInPage"/> made: its token is in an HttpOnly cookie (limited to
/// the sign-in pages, five minutes), never in a field or an address, and the password is nowhere on this page. Without that cookie, or when the step ran out, was used or had its tries used up, the page leads back to the first step. A wrong code counts against the
/// address, the person and the step like a wrong password (AUTH-05; five codes, then the step is gone) and says the same words as every failed sign-in (AUTH-08). A recovery code goes in the same place: <c>?recovery=1</c> shows a plain text field instead of the number
/// keyboard (a link, no script). A box "Remember this device for 30 days" (off) belongs to the form: ticked, a right code also makes a remembered device and its cookie (AUTH-18, decision 419). Success makes the session exactly as the sign-in always did (the pipeline sets the cookie and clears the one of the step) and leads to <c>next</c> when that is a path of this server, else to the start.
/// </summary>
// Budget: the check of the step and the post (the step, the person, the code, the step used up, the session, the audit line and its trim, the count of the recovery codes) are Execute services whose logic owns its connections, PERF-02.
[Budget(Calls = 3, Trips = 8)]
[Page(Path, PageAttribute.Public, MaxBody = DoorPage.MaxBody)]
internal sealed class SignInCodePage(SignInCode signInCode, ReadSignInStep readStep, DoorBrand brand) : Page
{
    public const string Path = "/sign-in/code";

    private bool _recovery;
    private string? _next;

    private static string Back(string? next) => "/sign-in" + (next is null ? "" : "?next=" + Uri.EscapeDataString(next));

    public override async ValueTask Load(PageContext c)
    {
        if (c.Caller is not null) { c.Redirect("/"); return; }
        _recovery = c.Query("recovery") == "1";
        _next = RequestChecks.LocalOrNull(c.Query("next"));
        // no cookie, an old one, a used one: back to the first step
        var open = await c.Run(readStep, c.StepToken ?? "");
        if (!open.Ok || !open.Value) c.Redirect(Back(_next));
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var next = RequestChecks.LocalOrNull(form.Get("next"));
        var result = await c.Run(signInCode, new SignInCodeInput(c.StepToken ?? "", form.Get("code"), form.Get("remember") == "1"));
        if (result.Ok)
        {
            var signedIn = result.Value;
            return PageResult.SignedIn(next ?? "/", signedIn.Token, signedIn.RecoveryLeft <= 3 ? "auth.recovery_few" : null, signedIn.DeviceToken);
        }
        // the step is gone (ran out, used, the fifth code was wrong): the person begins again, and is told so
        if (result.Error!.Code == AccountService.StepGone.Code || await c.Run(readStep, c.StepToken ?? "") is not { Ok: true, Value: true })
            return PageResult.StepEnded(Back(next), "auth.step_gone");
        return PageResult.Again(result.Error!);
    }

    public override void Define(PageBody page)
    {
        // what was entered (a failed post) wins over what the address said: the mode and the next stop travel in hidden fields
        var recovery = Form.Value("recovery", _recovery ? "1" : "") == "1";
        var next = RequestChecks.LocalOrNull(Form.Value("next", _next ?? ""));
        var other = Path + "?" + string.Join('&', new[] { recovery ? null : "recovery=1", next is null ? null : "next=" + Uri.EscapeDataString(next) }.Where(p => p is not null));
        var code = recovery
            ? new FormControl("code", "auth.recovery_code", Form, maxLength: 40).LabelHidden("auth.recovery_placeholder").InputClass("code").Hints("one-time-code").Raw().Required().NoEcho().Autofocus()
            : new FormControl("code", "auth.code", Form).LabelHidden("auth.code_placeholder").Code().Required().NoEcho().Autofocus();

        var fields = new List<IComponent>
        {
            new Muted(recovery ? "auth.code_line_recovery" : "auth.code_line"),
            code,
            new FormCheck("remember", "auth.remember", Form),           // "Remember this device for 30 days", off unless ticked (AUTH-18)
            new El(Tag.Div, new QuietLink(other.TrimEnd('?'), recovery ? "auth.use_app" : "auth.use_recovery") { IconName = recovery ? Ic.Phone : Ic.Key }).Class("auth-aside"),
        };
        if (next is not null) fields.Add(new HiddenField("next", next));
        if (recovery) fields.Add(new HiddenField("recovery", "1"));
        fields.Add(new Button("auth.sign_in", ButtonKind.Primary) { Wide = true });
        fields.Add(new El(Tag.Div, new QuietLink(Back(next), "auth.start_again") { IconName = Ic.Left }).Class("auth-aside"));

        var card = new AuthCard(brand.Mark, "auth.code_title", new LocalizedText(brand.Line), Form.Problem, 0, 0, new Form(Path, [.. fields]) { Layout = "auth-form" });
        page.Door().Title("auth.code_title").Add(card);
    }
}
