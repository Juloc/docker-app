using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Pages;

/// <summary>
/// "Confirm it is you" (AUTH-15, decision 418), the page a step with a step-up leads to (the pipeline sends the person here with <c>purpose</c> and <c>next</c>): it says what is to be confirmed (the words of the purpose, when it has some) and has ONE button, "Confirm".
/// The button is a form post of this page (the form token and the origin are checked like any post, SEC-04) and asks for no password, no code and no passkey: the owner chose that a button is enough, knowing that a stolen session can then confirm. The press makes the
/// confirmation stand for this session for five minutes, is written to the history (<c>stepup.confirmed</c>, with the purpose) and the person goes back to where they came from. <c>next</c> is only ever a path of this server; anything else is dropped and the person goes to the start.
/// The AI cannot press it: the page needs the session of a person and is no tool (TOOL-03, TOOL-04). While a confirmation of the last five minutes stands, the page leads on at once.
/// A post that was refused for want of a confirmation comes here with <c>resume</c>, the id of the post the server kept for this session (AUTH-15): after the press the pipeline runs that post again (<see cref="PageResult.ResumePost"/>) and the person ends where one press
/// would have taken them. When nothing is kept any more the page says so ("press again") and the way back stays; it never shows nothing.
/// </summary>
// Budget: the state and the press are Execute services whose logic owns its connections (the caller, the person, the session, the history line: a few trips), PERF-02.
[Budget(Calls = 3, Trips = 7)]
[Page(StepUpRule.ConfirmPath, Permissions.Session, MaxBody = 4096)]
internal sealed class ConfirmPage(ReadStepUp read, ConfirmIdentity confirm) : Page
{
    private string _next = "/", _purpose = "";
    private string _resume = "";            // the id of the kept post, only while it is kept
    private bool _resumeGone, _fresh;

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
        if (state.Value.Fresh && asked.Length == 0) { c.Redirect(_next); return; }
        // confirmed already (in another tab, or the back button) but a post was kept, or was asked for and is gone: the page says which, it does not just move on
        _fresh = state.Value.Fresh;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var next = NextOf(form.Get("next"));
        var resume = form.Get("resume");
        // Cancel: the kept post is dropped, so the back button cannot bring it back (a Cancel is a post, a GET changes nothing)
        if (form.Get("cancel") == "1") { c.ResumeDrop(resume); return PageResult.Redirect(next); }
        // a person who is confirmed already (another tab) only continues: nothing is pressed again, and nothing is written again
        var fresh = await c.Run(read, default) is { Ok: true, Value.Fresh: true };
        if (!fresh)
        {
            var result = await c.Run(confirm, new ConfirmInput(form.Get("purpose")));
            if (!result.Ok) return PageResult.Again(result.Error!);
        }
        return resume.Length > 0 ? PageResult.ResumePost(resume, next) : fresh ? PageResult.Redirect(next) : PageResult.Redirect(next, "stepup.done");
    }

    /// <summary>What is to be confirmed, in words, when the purpose has a text of its own (<c>stepup.for.&lt;purpose&gt;</c>); nothing for a purpose that has none.</summary>
    private sealed class PurposeLine(string purpose) : IComponent
    {
        public void Write(ref Html h)
        {
            var key = "stepup.for." + purpose;
            if (purpose.Length is > 0 and <= 60 && h.Texts.Has(key)) new Muted(key).Write(ref h);
        }
    }

    /// <summary>The id of the kept post travels with the press (the page's own form gives it back); nothing when there is none.</summary>
    private IComponent ResumeField() => Form.Value("resume", _resume) is { Length: > 0 } id ? new HiddenField("resume", id) : new Nothing();

    public override void Define(PageBody page)
    {
        const string id = "confirm-form";
        var next = NextOf(Form.Value("next", _next));
        page.Title("stepup.title");
        IComponent gone = _resumeGone ? new Notice("warn", new T("stepup.resume_gone")) : new Nothing();
        if (_fresh)
        {
            // the confirmation stands already: only "continue" (a post is kept) or "go back" (it is gone)
            const string go = "confirm-continue-form";
            page.AddDialog(new DialogCard("stepup.title", next,
                [gone, CancelForm(next), _resume.Length > 0 ? new Form("/confirm", new Muted("stepup.resume_ready"), new HiddenField("next", next), new HiddenField("purpose", Form.Value("purpose", _purpose)), new HiddenField("resume", _resume)) { Id = go } : new Nothing()],
                [], _resume.Length > 0 ? [CancelButton(next), new Button("stepup.continue") { FormId = go, IconName = Ic.Shield }] : [new LinkButton(next, "common.back", ButtonKind.Primary) { IconName = Ic.Left }], size: 's'));
            return;
        }
        page.AddDialog(new DialogCard("stepup.title", next,
            [
                new ProblemNotice(Form.Problem),
                gone,
                new Form("/confirm",
                    new PurposeLine(Form.Value("purpose", _purpose)),
                    new Muted("stepup.press"),
                    new HiddenField("next", next), new HiddenField("purpose", Form.Value("purpose", _purpose)), ResumeField()) { Id = id },
                CancelForm(next),
            ],
            [], [CancelButton(next), new Button("stepup.confirm") { FormId = id, IconName = Ic.Shield }], size: 's'));
    }

    /// <summary>Cancel: a plain link when nothing is kept; when a post is kept it is a button of a small form of its own that drops the post and then goes back.</summary>
    private IComponent CancelButton(string next) =>
        CurrentResume.Length == 0 ? new LinkButton(next, "common.cancel", ButtonKind.Quiet) { IconName = Ic.X } : new Button("common.cancel", ButtonKind.Quiet) { FormId = "confirm-cancel-form", IconName = Ic.X };

    /// <summary>The kept post this page shows: the one the address named, or (after a failed press) the one the posted form carries.</summary>
    private string CurrentResume => Form.Value("resume", _resume);

    private IComponent CancelForm(string next) =>
        CurrentResume.Length == 0 ? new Nothing() : new Form("/confirm", new HiddenField("next", next), new HiddenField("resume", CurrentResume), new HiddenField("cancel", "1")) { Id = "confirm-cancel-form" };
}
