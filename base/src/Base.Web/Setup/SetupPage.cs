using System.Globalization;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Pages;

/// <summary>
/// The guided setup of the app (decision 796, modelled on the first setup of the family's finance app): a step bar, the step at hand as one card (title, text, "Öffnen", "Erledigt, weiter", and "Überspringen" when the step allows it) and, when every step is done or put off,
/// an end card that lists the steps that were put off. Only for whoever may change the settings of the installation (the role admin always); the page exists only for an app that declares <see cref="BaseAppOptions.Setup"/>. Every press is a form post with the token (SEC-04)
/// that the server checks again as the administrator. The address is <c>/setup/steps</c>: <c>/setup</c> belongs to the first account.
/// </summary>
[Page(SetupFrame.Address, BasePermissions.Settings, MaxBody = 4096)]
internal sealed class GuidedSetupPage(SetupFrame frame) : Page
{
    private IReadOnlyList<SetupStep> _steps = [];
    private IReadOnlySet<string> _done = new HashSet<string>();
    private SetupState _state = SetupState.None;
    private SetupStep? _current;
    private bool _end;

    public override async ValueTask Load(PageContext c)
    {
        _steps = frame.Steps;
        _state = await frame.ReadAsync(c.Ct);
        _done = await frame.DoneAsync(c.Ct);
        if (c.Query("step") is { Length: > 0 } key)
        {
            _current = _steps.FirstOrDefault(s => s.Key == key);
            if (_current is null) { c.Fail(Error.NotFound()); return; }
            return;
        }
        _current = SetupPlan.Next(_steps, _done, _state);
        _end = _current is null;
        // opening the page is beginning the setup: the banner and "Weiter" work from here on
        if (!_state.Started) await frame.UpdateAsync(st => st with { Started = true }, c.Ct);
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var steps = frame.Steps;
        var key = form.Get("key");
        switch (form.Get("do"))
        {
            case "done":
            {
                if (steps.All(s => s.Key != key)) return PageResult.Fail(Error.NotFound());
                // the check is asked again here: a press that came before the work was done (a stale page) moves nothing
                var done = await frame.DoneAsync(c.Ct, key);
                if (!done.Contains(key)) return PageResult.Redirect($"{SetupFrame.Address}?step={key}", "guide.not_done");
                await frame.UpdateAsync(st => st with { Started = true }, c.Ct);
                return PageResult.Redirect(SetupFrame.Address);
            }
            case "skip":
            {
                var next = await frame.UpdateAsync(st => SetupPlan.Skip(steps, st, key), c.Ct);
                if (next is null) return PageResult.Fail(Error.Invalid("guide.no_skip", "This step cannot be skipped."));
                return PageResult.Redirect(SetupFrame.Address);
            }
            case "dismiss":
            {
                await frame.UpdateAsync(st => st.Hide(steps), c.Ct);
                return PageResult.Redirect(RequestChecks.LocalOrNull(form.Get("back")) ?? "/", "guide.hidden");
            }
            default:
                return PageResult.Redirect(SetupFrame.Address);
        }
    }

    private sealed class Words(Func<string, string> pick) : IComponent
    {
        public void Write(ref Html h) => h.Text(pick(h.Texts.Language));
    }

    private static IComponent Of(Localized text) => new Words(text.For);

    public override void Define(PageBody page)
    {
        page.Title("guide.title").Layout("narrow stack");
        var total = _steps.Count;
        var at = _end ? total : Math.Max(1, _steps.ToList().IndexOf(_current!) + 1);
        page.Add(new El(Tag.P, new Say("guide.step_of", ("n", at.ToString(CultureInfo.InvariantCulture)), ("m", total.ToString(CultureInfo.InvariantCulture)))).Class("rn"));
        page.Add(new Steps(at, total));
        page.Add(_end ? EndCard() : StepCard(_current!));
    }

    private IComponent StepCard(SetupStep step)
    {
        var isDone = _done.Contains(step.Key);
        var skipped = !isDone && _state.Skipped.Contains(step.Key);
        List<IComponent> body = [new El(Tag.H2, Of(step.Title)).Class("ct")];
        if (isDone) body.Add(new Badge("guide.state.done", "ok"));
        else if (skipped) body.Add(new Badge("guide.state.skipped", "accent"));
        if (step.Text is { } text) body.Add(new El(Tag.P, Of(text)));
        List<IComponent> actions = [new HiddenField("key", step.Key), new LinkButton(step.Link, "guide.open", ButtonKind.Primary) { IconName = Ic.Right }, new Button("guide.done_next", ButtonKind.Tonal) { Name = "do", Value = "done", IconName = Ic.Check }];
        if (step.MaySkip) actions.Add(new Button("guide.skip", ButtonKind.Quiet) { Name = "do", Value = "skip", IconName = Ic.Clock });
        body.Add(new Form(SetupFrame.Address, [.. actions]) { Layout = "cluster" });
        return new Card(null, new El(Tag.Div, [.. body]).Class("stack"));
    }

    private IComponent EndCard()
    {
        var open = SetupPlan.SkippedOpen(_steps, _done, _state);
        List<IComponent> body = [new El(Tag.H2, new T("guide.end.title")).Class("ct")];
        if (open.Count == 0) { body.Add(new El(Tag.P, new T("guide.end.all"))); body.Add(new LinkButton("/", "guide.end.home", ButtonKind.Primary) { IconName = Ic.Right }); return new Card(null, new El(Tag.Div, [.. body]).Class("stack")); }
        body.Add(new El(Tag.P, new T("guide.end.skipped")));
        var rows = open.Select(s => (IComponent)new ListRow(new Lead(Ic.Clock), Of(s.Title), s.Text is { } t ? Of(t) : null,
            new QuietLink($"{SetupFrame.Address}?step={s.Key}", "guide.review"), new QuietLink(s.Link, "guide.open")));
        body.Add(new RowList(rows));
        body.Add(new LinkButton("/", "guide.end.home", ButtonKind.Quiet) { IconName = Ic.Right });
        return new Card(null, new El(Tag.Div, [.. body]).Class("stack"));
    }
}
