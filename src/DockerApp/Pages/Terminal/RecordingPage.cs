using Base.Core;
using Base.Ui;
using DockerApp.Databases;
using DockerApp.Machine;

namespace DockerApp.Terminal;

/// <summary>
/// The recording of one terminal session, read only (slice 9, decision 77): who opened it (a person, or an AI with its client), when and for how long, how it ended, how much was typed and shown, and what the screen showed as text without the
/// escape sequences. What was typed is not in it, only how much (migration 007). A session that is still open says so and has a button that ends it (a person in the browser may end an AI's). Linked from the history's lines.
/// </summary>
[Page("/terminals/{id}", "docker.write", MaxBody = 4096)]
public sealed class RecordingPage(ReadRecording read, CloseTerminal close) : Page
{
    private RecordingView? _view;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, new TerminalRef(c.Route("id") ?? ""));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = c.Route("id") ?? "";
        var result = await c.Run(close, new TerminalRef(id));
        return result.Ok || result.Error!.Code == "not_found" ? PageResult.Redirect("/terminals/" + id) : Answers.Failed(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var v = _view!;
        var r = v.Record;
        page.TitleOf(r.Container).Back("/history");
        page.Sub("term.rec.sub");
        page.Add(new ProblemNotice(Form.Problem));
        if (v.Open)
        {
            page.Add(new Notice("warn", new T("term.rec.open")));
            page.Action(new PostButton("/terminals/" + r.Id.ToString("N"), "term.close") { Kind = ButtonKind.Tonal, Mini = false, IconName = "power" });
        }
        var who = r.WhoKind == "ai" ? new El(Tag.Span, new T("history.who.ai"), new Text(r.Chat is { Length: > 0 } chat ? ": " + chat : "")) : (IComponent)new Text(r.WhoId);
        page.Add(new ValuesBox(
            new ValueLine(new T("term.rec.container"), new El(Tag.A, new Text(r.Container)).Set(Attr.Href, "/containers/" + r.Container)),
            new ValueLine(new T("term.rec.who"), who),
            new ValueLine(new T("term.rec.started"), new Moment(r.StartedAt)),
            new ValueLine(new T("term.rec.ended"), r.EndedAt is { } end ? new El(Tag.Span, new Moment(end), new Text(" · "), new T("term.reason." + (r.EndReason ?? "lost"))) : new T("term.rec.still")),
            new ValueLine(new T("term.rec.typed"), new Text(Bytes(r.InputBytes))),
            new ValueLine(new T("term.rec.shown"), new Text(Bytes(r.OutputBytes))),
            new ValueLine(new T("term.rec.kept_until"), new Moment(r.ExpiresAt))));
        if (v.Cut) page.Add(new Notice("warn", new T("term.rec.cut")));
        page.Add(v.Text.Length == 0 ? new EmptyState(Ic.Search, "term.rec.none", "term.rec.none_text") : new CodeBox(v.Text, "term.rec.label"));
    }

    private static string Bytes(long n) => n < 1024 ? n + " B" : n < 1024 * 1024 ? (n / 1024) + " KiB" : (n / (1024 * 1024)) + " MiB";
}
