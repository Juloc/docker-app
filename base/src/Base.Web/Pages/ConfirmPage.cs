using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Pages;

/// <summary>
/// "Confirm it is you" (AUTH-15), the page a step with a step-up leads to (the pipeline sends the person here with <c>purpose</c> and <c>next</c>): the current password, or for a person of the hub with an authenticator here a code, proves it;
/// the proof then stands for this session for five minutes and the person goes back to where they came from. <c>next</c> is only ever a path of this server; anything else is dropped and the person goes to the start. A wrong proof counts
/// like a wrong sign-in (AUTH-05) and stands at its field. While a proof of the last five minutes stands, the page leads on at once. A person of the hub without an authenticator here confirms with a fresh sign-in at the hub (AUTH-15): the
/// button posts to the hub's confirm door (<see cref="HubPaths.Confirm"/>), which sends them there with <c>prompt=login</c> and <c>max_age=0</c>; the callback checks the same person and a fresh <c>auth_time</c>, replaces the old session and leads back to
/// <c>next</c>. A flow that failed comes back here with <c>?hub_error=&lt;code&gt;</c> and the person is still signed in as before. A person of this app with a passkey may confirm with it instead (the part "Confirm with a passkey instead", AUTH-17).
/// A post that was refused for want of a proof comes here with <c>resume</c>, the id of the post the server kept for this session (AUTH-15): after the proof the pipeline runs that post again (<see cref="PageResult.ResumePost"/>) and the person ends where one press
/// would have taken them. When nothing is kept any more the page says so ("press again") and the way back stays; it never shows nothing. The way of the hub replaces the session, so there the person comes back to <c>next</c> and presses again.
/// </summary>
// Budget: the proof, the hub offer and the post of the confirmation are Execute services whose logic owns its connections (7 trips with the caller, seen in the post that checks the password and the code), PERF-02.
[Budget(Calls = 3, Trips = 7)]
[Page(StepUpRule.ConfirmPath, Permissions.Session, MaxBody = 4096)]
internal sealed class ConfirmPage(ReadStepUp read, ConfirmIdentity confirm, ReadHubOffer hubOffer) : Page
{
    private string _way = StepUpWays.Password;
    private string _next = "/", _purpose = "";
    private string _hub = "";
    private string? _hubError;
    private string _resume = "";            // the id of the kept post, only while it is kept
    private bool _resumeGone, _fresh, _passkeys;

    private static string NextOf(string? value) => RequestChecks.LocalOrNull(value) ?? "/";

    public override async ValueTask Load(PageContext c)
    {
        _next = NextOf(c.Query("next"));
        _purpose = c.Query("purpose") ?? "";
        var asked = c.Query("resume") ?? "";
        if (c.ResumeKept(asked)) _resume = asked;
        _resumeGone = asked.Length > 0 && _resume.Length == 0;
        var state = await c.Run(read, default);
        if (!state.Ok) { c.Fail(state.Error!); return; }
        _way = state.Value.Way;
        _passkeys = state.Value.Passkeys;
        if (state.Value.Fresh && asked.Length == 0) { c.Redirect(_next); return; }
        // confirmed already (in another tab, or the back button) but a post was kept, or was asked for and is gone: the page says which, it does not just move on
        if (state.Value.Fresh) { _fresh = true; return; }
        if (_way != StepUpWays.Hub) return;
        // the hub's name for the button, and why a flow that came back did not work; no name means the sign-in through the hub is switched off
        var offer = await c.Run(hubOffer, default);
        if (offer.Ok) _hub = offer.Value;
        _hubError = c.Query("hub_error") is { } code && HubSignIn.IsShown(code) ? code : null;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var next = NextOf(form.Get("next"));
        var resume = form.Get("resume");
        // Cancel: the kept post is dropped, so the back button cannot bring it back (a Cancel is a post, a GET changes nothing)
        if (form.Get("cancel") == "1") { c.ResumeDrop(resume); return PageResult.Redirect(next); }
        // a person who is confirmed already (another tab) only continues: no proof is typed, and none is asked for
        if (resume.Length > 0 && form.Get("proof").Length == 0 && await c.Run(read, default) is { Ok: true, Value.Fresh: true }) return PageResult.ResumePost(resume, next);
        var result = await c.Run(confirm, new ConfirmInput(form.Get("proof"), form.Get("purpose")));
        if (!result.Ok) return PageResult.Again(result.Error!);
        return resume.Length > 0 ? PageResult.ResumePost(resume, next) : PageResult.Redirect(next, "stepup.done");
    }

    /// <summary>What the proof is for, in words, when the purpose has a text of its own (<c>stepup.for.&lt;purpose&gt;</c>); nothing for a purpose that has none.</summary>
    private sealed class PurposeLine(string purpose) : IComponent
    {
        public void Write(ref Html h)
        {
            var key = "stepup.for." + purpose;
            if (purpose.Length is > 0 and <= 60 && h.Texts.Has(key)) new Muted(key).Write(ref h);
        }
    }

    /// <summary>The id of the kept post travels with the proof (the page's own form after a wrong proof gives it back); nothing when there is none.</summary>
    private IComponent ResumeField() => Form.Value("resume", _resume) is { Length: > 0 } id ? new HiddenField("resume", id) : new Nothing();

    public override void Define(PageBody page)
    {
        const string id = "confirm-form";
        var next = NextOf(Form.Value("next", _next));
        page.Title("stepup.title");
        IComponent gone = _resumeGone ? new Notice("warn", new T("stepup.resume_gone")) : new Nothing();
        if (_fresh)
        {
            // the proof stands already: only "continue" (a post is kept) or "go back" (it is gone)
            const string go = "confirm-continue-form";
            page.AddDialog(new DialogCard("stepup.title", next,
                [gone, CancelForm(next), _resume.Length > 0 ? new Form("/confirm", new Muted("stepup.resume_ready"), new HiddenField("next", next), new HiddenField("purpose", Form.Value("purpose", _purpose)), new HiddenField("resume", _resume)) { Id = go } : new Nothing()],
                [], _resume.Length > 0 ? [CancelButton(next), new Button("stepup.continue") { FormId = go, IconName = Ic.Shield }] : [new LinkButton(next, "common.back", ButtonKind.Primary) { IconName = Ic.Left }], size: 's'));
            return;
        }
        if (_way == StepUpWays.Hub)
        {
            if (_hub.Length == 0)
            {
                page.AddDialog(new DialogCard("stepup.title", next, [new Muted("stepup.hub_off")], [], [new LinkButton(next, "common.back", ButtonKind.Quiet) { IconName = Ic.Left }], size: 's'));
                return;
            }
            const string hubForm = "confirm-hub-form";
            page.AddDialog(new DialogCard("stepup.title", next,
                [
                    new ProblemNotice(_hubError is null ? null : new Error(ErrorKind.Invalid, _hubError, "")),
                    gone,
                    new Form(HubPaths.Confirm, new Muted(new Say("stepup.hub", ("hub", _hub))), new HiddenField("next", next), new HiddenField("purpose", _purpose)) { Id = hubForm },
                ],
                [], [new LinkButton(next, "common.cancel", ButtonKind.Quiet) { IconName = Ic.X }, new Button("stepup.hub_go") { FormId = hubForm, IconName = Ic.Globe, Words = [("hub", _hub)] }], size: 's'));
            return;
        }
        var totp = _way == StepUpWays.Totp;
        var field = totp
            ? new FormControl("proof", "stepup.code", Form).Code().Required().NoEcho().Autofocus()
            : new FormControl("proof", "account.current", Form, ControlKind.Password).Hints("current-password").Reveal().Required().NoEcho().Autofocus();
        page.AddDialog(new DialogCard("stepup.title", next,
            [
                new ProblemNotice(Form.Problem),
                gone,
                new Form("/confirm",
                    new PurposeLine(Form.Value("purpose", _purpose)),
                    new Muted(totp ? "stepup.totp" : "stepup.password"),
                    field,
                    new HiddenField("next", next), new HiddenField("purpose", Form.Value("purpose", _purpose)), ResumeField()) { Id = id },
                // a person with a passkey may confirm with it instead (AUTH-17): shown by script only; a kept post goes on through this very form with an empty proof, else the person goes back to next
                _passkeys ? new Passkey(PasskeyMode.Confirm) { Next = next, FormId = CurrentResume.Length > 0 ? id : null } : new Nothing(),
                CancelForm(next),
            ],
            [], [CancelButton(next), new Button("stepup.confirm") { FormId = id, IconName = Ic.Shield }], size: 's'));
    }

    /// <summary>Cancel: a plain link when nothing is kept; when a post is kept it is a button of a small form of its own that drops the post and then goes back.</summary>
    private IComponent CancelButton(string next) =>
        CurrentResume.Length == 0 ? new LinkButton(next, "common.cancel", ButtonKind.Quiet) { IconName = Ic.X } : new Button("common.cancel", ButtonKind.Quiet) { FormId = "confirm-cancel-form", IconName = Ic.X };

    /// <summary>The kept post this page shows: the one the address named, or (after a wrong proof) the one the posted form carries.</summary>
    private string CurrentResume => Form.Value("resume", _resume);

    private IComponent CancelForm(string next) =>
        CurrentResume.Length == 0 ? new Nothing() : new Form("/confirm", new HiddenField("next", next), new HiddenField("resume", CurrentResume), new HiddenField("cancel", "1")) { Id = "confirm-cancel-form" };
}
