using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Pages;

namespace Base.Web.Door;

/// <summary>
/// The sign-in of an imported person, the end (decision 757, AUTH-06): the first code of the authenticator that <see cref="SignInPage"/> set up when the old password was right. The form is the one of the invitation (<see cref="SecondFactorSetup"/>: the field for the code and the box
/// "I have kept the codes"), posted here with the token of the pending step in its cookie (purpose "setup", 15 minutes, five codes, then it is gone). A right code makes the person a normal one and the session. The key and the recovery codes were shown once by the page that began
/// the setup and are never shown again: a visit here shows the field only (a person who lost them begins again at the sign-in). Without that cookie, or when the step ran out, was used or had its tries used up, the page leads back to the first step.
/// </summary>
// Budget: the check of the step and the post (the step, the person, the code, the step used up, the confirmation, the session, the audit line and its trim) are Execute services whose logic owns its connections, PERF-02.
[Budget(Calls = 3, Trips = 8)]
[Page(Path, PageAttribute.Public, MaxBody = DoorPage.MaxBody)]
internal sealed class SignInSetupPage(SignInSetup setup, ReadSignInSetupStep readStep, DoorBrand brand, TimeProvider clock) : Page
{
    public const string Path = "/sign-in/setup";

    private string? _next;

    private static string Back(string? next) => "/sign-in" + (next is null ? "" : "?next=" + Uri.EscapeDataString(next));

    public override async ValueTask Load(PageContext c)
    {
        if (c.Caller is not null) { c.Redirect("/"); return; }
        _next = RequestChecks.LocalOrNull(c.Query("next"));
        var open = await c.Run(readStep, c.StepToken ?? "");
        if (!open.Ok || !open.Value) c.Redirect(Back(_next));
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var next = RequestChecks.LocalOrNull(form.Get("next"));
        _next = next;
        // the recovery codes were shown once: the person says they have kept them before the account is confirmed
        if (form.Get("saved") != "1") return PageResult.ShowAgain(new Error(ErrorKind.Invalid, "invalid", "Some fields are not valid.", new Dictionary<string, string> { ["saved"] = Validator.Required }));
        var result = await c.Run(setup, new SignInSetupInput(c.StepToken ?? "", form.Get("totp")));
        if (result.Ok)
        {
            var signedIn = result.Value;
            return PageResult.SignedIn(next ?? "/", signedIn.Token, signedIn.RecoveryLeft <= 3 ? "auth.recovery_few" : null);
        }
        var error = result.Error!;
        // the step is gone (ran out, used, the fifth code was wrong): the person begins again, and is told so
        if (error.Code == AccountService.StepGone.Code || await c.Run(readStep, c.StepToken ?? "") is not { Ok: true, Value: true })
            return PageResult.StepEnded(Back(next), "auth.step_gone");
        // the wrong code stands at the code's own field, as the setup of an invitation shows it
        if (error.Code == "totp.wrong") error = new Error(error.Kind, error.Code, error.Message, new Dictionary<string, string> { ["totp"] = "totp.wrong" }, error.RetryAfter);
        return PageResult.Again(error);
    }

    public override void Define(PageBody page)
    {
        var next = RequestChecks.LocalOrNull(Form.Value("next", _next ?? ""));
        page.Door().Title("setup.totp_title");
        SecondFactorSetup.Add(page, brand, clock, Form, Path, null, next is null ? [] : [new HiddenField("next", next)]);
    }
}
