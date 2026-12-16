using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Pages;

/// <summary>
/// The guided setup of the app (decisions 796 and 797, modelled on the first setup of the family's finance app): a step bar, the step at hand as one card (title, text, "Öffnen", "Erledigt, weiter", and "Überspringen" when the step allows it) and, when every step is done or put off,
/// an end page that lists the steps that are done and those that were put off. Everyone sees their own list: whoever holds the permission of a Person step gets it, an administrator (<c>base.settings</c>) sees the App steps first and then their own Person steps; a person with no step gets "Forbidden".
/// The page exists only for an app that declares <see cref="BaseAppOptions.Setup"/>. Every press is a form post with the token (SEC-04) that the server checks again for the same viewer. The address is <c>/setup/steps</c>: <c>/setup</c> belongs to the first account.
/// </summary>
[Page(SetupFrame.Address, Permissions.Session, MaxBody = 4096)]
internal sealed class GuidedSetupPage(SetupService frame) : Page
{
    private SetupView _view = new([], new HashSet<string>(), []);
    private SetupStep? _current;
    private bool _end;

    private IReadOnlyList<SetupStep> Steps => _view.Steps;

    public override async ValueTask Load(PageContext c)
    {
        if (c.Query("after") is not null) frame.Forget(c.Caller!.UserId);       // SetupFrame.AfterStep: the checks are asked again
        _view = await frame.ViewAsync(c.Allows, c.Caller!, c.Ct);
        if (_view.Steps.Count == 0) { c.Fail(Error.Forbidden()); return; }
        if (c.Query("step") is { Length: > 0 } key)
        {
            _current = Steps.FirstOrDefault(s => s.Key == key);
            if (_current is null) { c.Fail(Error.NotFound()); return; }
            return;
        }
        _current = SetupPlan.Next(Steps, _view.Done, _view.Merged);
        _end = _current is null;
        // opening the page is beginning the setup: the banner and "Weiter" work from here on
        await frame.StartAsync(_view, c.Caller!, c.Ct);
        // one tap per step (decision 803): the open step's own page, with the same head as the door steps; the card stays at ?overview=1 and ?step=
        if (_current is not null && c.Query(SetupFrame.Overview) is null) c.Redirect(SetupFrame.OpenLink(_current));
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var caller = c.Caller!;
        var key = form.Get("key");
        if (form.Get("do") == "dismiss")
        {
            var all = await frame.ViewAsync(c.Allows, caller, c.Ct);
            if (all.Steps.Count == 0) return PageResult.Fail(Error.Forbidden());
            await frame.HideAsync(all, caller, c.Ct);
            return PageResult.Redirect(RequestChecks.LocalOrNull(form.Get("back")) ?? "/", "guided.hidden");
        }
        var view = await frame.ViewAsync(c.Allows, caller, c.Ct, only: key ?? "");
        if (view.Steps.Count == 0) return PageResult.Fail(Error.Forbidden());
        switch (form.Get("do"))
        {
            case "done":
            {
                var step = view.Steps.FirstOrDefault(s => s.Key == key);
                if (step is null) return PageResult.Fail(Error.NotFound());
                if (step.Done is null) await frame.ConfirmAsync(step, caller, c.Ct);        // the press is the work
                else
                {
                    // the check is asked again here: a press that came before the work was done (a stale page) moves nothing
                    if (!view.Done.Contains(key!)) return PageResult.Redirect($"{SetupFrame.Address}?step={Uri.EscapeDataString(key!)}", "guided.not_done");
                    await frame.UpdateAsync(step.Scope, caller, st => st with { Started = true }, c.Ct);
                }
                return PageResult.Redirect(SetupFrame.Address);
            }
            case "skip":
            {
                var next = await frame.SkipAsync(view, caller, key, c.Ct);
                if (next is null) return PageResult.Fail(view.Steps.All(s => s.Key != key) ? Error.NotFound() : Error.Invalid("guided.no_skip", "This step cannot be skipped."));
                return PageResult.Redirect(SetupFrame.Address);
            }
            default:
                return PageResult.Redirect(SetupFrame.Address);
        }
    }

    private static IComponent Of(Localized text) => new SetupWords(text);

    public override void Define(PageBody page)
    {
        page.Title("guided.title").Layout("narrow stack");
        // the head of the wizard: "Step N of M" on one line, as the first start's door pages draw it; an administrator's steps go on after the door's two (decision 802)
        int at, total;
        if (_end) at = total = SetupPlan.Numbering(Steps.Count, _view.Admin).Total;
        else (at, total) = _view.Number(_current!);
        page.Add(new StepHeader(at, total, _end ? new T("guided.end.title") : Of(_current!.Title)));
        if (_end) foreach (var part in EndParts()) page.Add(part); else page.Add(StepCard(_current!));
    }

    private IComponent StepCard(SetupStep step)
    {
        var isDone = _view.Done.Contains(step.Key);
        var skipped = !isDone && _view.Merged.Skipped.Contains(step.Key);
        List<IComponent> body = [new El(Tag.H2, Of(step.Title)).Class("ct")];
        List<IComponent> marks = [];
        if (_view.HasBothScopes) marks.Add(new Badge("guided.scope." + (step.Scope == SetupScope.App ? "app" : "person"), "info"));
        if (isDone) marks.Add(new Badge("guided.state.done", "ok"));
        else if (skipped) marks.Add(new Badge("guided.state.skipped", "accent"));
        if (marks.Count > 0) body.Add(new El(Tag.Div, [.. marks]).Class("cluster"));
        if (step.Text is { } text) body.Add(new El(Tag.P, Of(text)));
        List<IComponent> actions = [new HiddenField("key", step.Key), new LinkButton(SetupFrame.OpenLink(step), "guided.open", ButtonKind.Primary) { IconName = Ic.Right }];
        // a step with its own form is finished by that form's save; the frame's own press is only for a step without one
        if (!step.HasForm) actions.Add(new Button("guided.done_next", ButtonKind.Tonal) { Name = "do", Value = "done", IconName = Ic.Check });
        if (step.MaySkip) actions.Add(new Button("guided.skip", ButtonKind.Quiet) { Name = "do", Value = "skip", IconName = Ic.Clock });
        body.Add(new Form(SetupFrame.Address, [.. actions]) { Layout = "cluster" });
        return new Card(null, new El(Tag.Div, [.. body]).Class("stack"));
    }

    /// <summary>
    /// The end page (decision 803): "{app} is set up", the steps that are done (icon, title, text, "In Ordnung"), a warning with the titles of the steps that were put off, one row per such step with ONE small button "Jetzt einrichten" (the row wraps under the text on a phone) and the way on to the start page.
    /// The two door steps of the first start are not listed.
    /// </summary>
    private IEnumerable<IComponent> EndParts()
    {
        var open = SetupPlan.SkippedOpen(Steps, _view.Done, _view.Merged);
        var done = Steps.Where(s => _view.Done.Contains(s.Key)).ToList();
        yield return new El(Tag.H2, new T("guided.end.title"));
        yield return new Notice("ok", new Say("guided.end.ready", ("app", frame.AppName)));
        if (done.Count > 0)
            yield return new Card(null, new RowList(done.Select(s => (IComponent)new ListRow(new Lead(Ic.CheckCircle, "c"), Of(s.Title), s.Text is { } t ? Of(t) : null, new Badge("guided.end.fine", "ok")))));
        if (open.Count > 0)
        {
            yield return new Notice("warn", new SetupTitles("guided.end.skipped", open));
            yield return new Card(null, new RowList(open.Select(s => (IComponent)new ListRow(new Lead(Ic.Clock), Of(s.Title), s.Text is { } t ? Of(t) : new T("guided.end.later"),
                new LinkButton(SetupFrame.OpenLink(s), "guided.end.setup", ButtonKind.Tonal) { Mini = true }))));
        }
        yield return new LinkButton(frame.Start, "guided.end.home", ButtonKind.Primary) { IconName = Ic.Right, Wide = true };
    }
}

/// <summary>A text with the titles of some steps joined by comma ("Übersprungen: Apps, Backup"), each in the viewer's language.</summary>
internal sealed class SetupTitles(string key, IEnumerable<SetupStep> steps) : IComponent
{
    public void Write(ref Html h)
    {
        var language = h.Texts.Language;
        h.T(key, ("steps", string.Join(", ", steps.Select(s => s.Title.For(language)))));
    }
}
