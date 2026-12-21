using Base.Core;
using Base.Ui;
using DockerApp.Machine;

namespace DockerApp.Terminal;

/// <summary>
/// The terminal of one container (slice 9, decision 77): a workspace page (PAGE-01: a terminal is script by nature). Without script it is the notice that a terminal needs script and the links to the pages around it; with script
/// the base's <c>LiveTerminal</c> opens (or takes up again) a session through <c>/api/terminal/open</c>, follows its output on <c>/api/live/terminal/{id}</c> and sends keys to <c>/api/terminal/{id}/input</c>. A container that is protected or does not
/// run shows why and no terminal. When an AI has a terminal open in this container the page says so and links to its recording (decision 64: the owner is told).
/// </summary>
[Page("/containers/{name}/terminal", "docker.write", Workspace = Workspace.Terminal, MaxBody = 4096)]
public sealed class TerminalPage(ReadTerminalPage read) : Page
{
    private TerminalPageView? _view;
    private string _name = "";

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        var result = await c.Run(read, new TerminalPageIn(_name));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    public override void Define(PageBody page)
    {
        var v = _view!;
        var back = "/containers/" + _name;
        page.TitleOf(_name).Back(back);
        page.Sub("term.sub");
        foreach (var ai in v.Sessions.Where(s => s.Owner.Kind == "ai"))
            page.Add(new Notice("warn", new El(Tag.Span, new T("term.ai_open"), new Text(" "), new El(Tag.A, new T("term.watch")).Set(Attr.Href, "/terminals/" + ai.Id))));
        if (v.Refusal is { } refusal)
        {
            page.Add(new Notice("warn", new T("term.refused." + refusal)));
            page.Add(new WorkspaceLinks([new WorkspaceLink(back, new T("term.back"))]));
            return;
        }
        page.Add(new WorkspaceStart(Workspace.Terminal, links: [new WorkspaceLink(back, new T("term.back")), new WorkspaceLink("/logs?c=" + Uri.EscapeDataString(_name), new T("container.tab_logs")), new WorkspaceLink("/history", new T("nav.history"))]));
        page.Add(new LiveTerminal(_name, _name, "/api/terminal/open", "/api/terminal/", "/api/live/terminal/")
        {
            ErrorTexts = new Dictionary<string, string> { ["terminal_protected"] = "err.terminal_protected", ["terminal_not_running"] = "err.terminal_not_running", ["terminal_limit"] = "err.terminal_limit", ["terminal_audit"] = "err.terminal_audit" },
        });
    }
}
