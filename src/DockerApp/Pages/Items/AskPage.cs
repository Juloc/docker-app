using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web;

namespace DockerApp.Items;

/// <summary>
/// The AI through the hub in one page (AI-01), as the 0.x start app showed it in one card: a form with a question; the app builds the prompt (the titles of the open entries and the question) and the base does the rest (<see cref="AskAi"/>: the person's switch,
/// the count before the call, the call, the fixed codes). The answer is shown on the page after the post: no redirect, because an answer is not kept anywhere. Every fixed code of the AI is its text; without a hub it says the AI is off, in words. A page that
/// calls another server is slow by nature and exempt from the 30 ms (PERF-01); the page itself reads one service.
/// </summary>
// Budget: the call through the hub is an Execute service (no connection of the framework); the key store, the usage count and the audit line it writes are its own connections (11 trips), PERF-02.
[Budget(Calls = 3, Trips = 11)]
[Page("/ask", "items.read", MaxBody = 4096)]
public sealed class AskPage(ReadAiState state, ReadOpenTitles titles, AskAi ask) : Page
{
    private const int MaxQuestion = 500;
    private AiState _ai = new(false, false, 0, 0);
    private string _question = "";
    private string? _answer;
    private Error? _problem;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(state, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _ai = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        _question = form.Get("question").Trim();
        var v = new Validator();
        v.Text("question", _question, MaxQuestion);
        if (v.Error is { } invalid) return PageResult.Again(invalid);

        // the answer page is not loaded again (a post keeps nothing of the visit), so what it says above the form is read here too
        await Load(c);
        if (c.Error is { } failed) return PageResult.Fail(failed);
        var open = await c.Run(titles, default);
        if (!open.Ok) return PageResult.Fail(open.Error!);
        const string system = "You help a person with a short list of things to remember. Answer in two or three sentences, in the language of the question.";
        var text = "My open entries:\n" + string.Join("\n", open.Value.Select(t => "- " + t)) + "\n\nQuestion: " + _question;
        var answered = await c.Run(ask, new AskInput("items-ask", system, text, 400));
        // the answer is on this page and nowhere else; a code of the AI is its words, on the same page, with the question still in the field
        if (answered.Ok) _answer = answered.Value; else _problem = answered.Error;
        return PageResult.Render();
    }

    public override void Define(PageBody page)
    {
        page.Title("ask.title").Layout("narrow stack");
        var body = new List<IComponent> { new El(Tag.P, new T("ask.intro")).Class("muted") };
        if (!_ai.Configured) body.Add(new Notice("", new T("ai.not_available")));
        else if (!_ai.Enabled) body.Add(new Notice("", new T("ask.switch_on"), new Text(" "), new El(Tag.A, new T("ask.switch_on_link")).Set(Attr.Href, "/settings")));
        if (_problem is not null) body.Add(new AiProblem(_problem));
        body.Add(new Form("/ask",
            new FormControl("question", "ask.question", Form, ControlKind.Multiline, MaxQuestion, _question).Placeholder("ask.example").Required(),
            new El(Tag.Div, new Button("ask.go") { IconName = "spark" }).Class("form-actions")));
        if (_answer is not null) body.Add(new El(Tag.Div, new El(Tag.P, new Text(_answer)).Class("pre")).Set(Attr.AriaLive, "polite"));
        page.Add(new Card("ask.title", [.. body]));
    }
}

/// <summary>What went wrong with the AI, in words: the text of the code (<c>err.ai_off</c>, <c>ai_limit</c>, <c>ai_used_up</c>, <c>ai_unavailable</c>, <c>ai_failed</c>), and for a budget that is used up when it comes back, in UTC.</summary>
internal sealed class AiProblem(Error error) : IComponent
{
    public void Write(ref Html h)
    {
        var key = "err." + error.Code;
        h.Open(Tag.Div); h.Class("notice"u8); h.Class("warn"u8); h.Set(Attr.Role, "note");
        Icon.Write(ref h, Ic.Alert);
        h.Open(Tag.Div); h.Class("notice-text"u8);
        h.T(h.Texts.Has(key) ? key : "err.failed");
        if (error.Fields is { } f && f.TryGetValue("resetsAt", out var at) && DateTimeOffset.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when))
        {
            h.Text(" ");
            h.T("ask.comes_back", ("when", h.When(when)));
        }
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }
}
