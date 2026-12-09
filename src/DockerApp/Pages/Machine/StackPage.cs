using Base.Core;
using Base.Ui;
using DockerApp.Actions;
using DockerApp.Databases;
using DockerApp.Exceptions;
using DockerApp.History;
using DockerApp.Stacks;
using DockerApp.Versions;

namespace DockerApp.Machine;

/// <summary>
/// One stack: its state, its containers with their load and their buttons, its volumes, and at the side its address, its database and its version; the last lines of a log arrive after the page as a deferred part. The three actions for the
/// whole stack (restart, start, stop): start is one click, a stop and a restart are asked once on a page of their own (<see cref="StackConfirmPage"/>, DECISIONS 52, 53, 67; no step-up). A post starts the action as a background job and leads
/// to its page. The tab "History" (slice 3a, <c>?tab=history</c>) lists what was done to the stack, the tab "Exceptions" (slice 3c, <c>?tab=exceptions</c>) what the owner allowed it beyond the rules; the tab "Versions" (slice 4, <c>?tab=versions</c>) lists the versions of its file, and "Edit" leads to the edit page.
/// </summary>
[Page("/stacks/{name}", "docker.read", MaxBody = 4096)]
public sealed class StackPage(ReadStackDetail read, ReadHistory readHistory, ReadExceptions readExceptions, ReadStackVersions readVersions, StartAction start, TimeProvider time) : Page
{
    private StackDetail? _detail;
    private HistoryPageView? _history;
    private ExceptionList? _exceptions;
    private VersionList? _versions;
    private string _tab = "overview";
    private bool _canWrite;
    private string _name = "";
    private Guid? _openVersion;

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        _canWrite = c.Allows("docker.write");
        _tab = c.Query("tab") is "history" or "exceptions" or "versions" ? c.Query("tab")! : "overview";
        var result = await c.Run(read, new StackName(_name, _tab == "overview"));            // only the overview tab shows what needs a look: the other tabs keep their trips
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _detail = result.Value;
        if (_tab == "versions")
        {
            var listed = await c.Run(readVersions, new StackName(_name));
            if (!listed.Ok) { c.Fail(listed.Error!); return; }
            _versions = listed.Value;
            if (Guid.TryParse(c.Query(TablePanel<VersionRow>.Query), out var panelId)) _openVersion = panelId;
            return;
        }
        if (_tab == "exceptions")
        {
            var held = await c.Run(readExceptions, new StackName(_name));
            if (!held.Ok) { c.Fail(held.Error!); return; }
            _exceptions = held.Value;
            return;
        }
        if (_tab != "history") return;
        var lines = await c.Run(readHistory, new HistoryIn(null, _name, c.Query("c"), 20));
        if (!lines.Ok) { c.Fail(lines.Error!); return; }
        _history = lines.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var name = c.Route("name") ?? "";
        if (form.Get("do") is "stop" or "restart") return PageResult.Redirect("/stacks/" + name + "/confirm/" + form.Get("do"));
        var result = await c.Run(start, new StartActionInput("project", form.Get("do"), name));
        return result.Ok ? PageResult.Redirect("/actions/" + result.Value.Id) : Answers.Failed(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var apps = _name == StackMath.Apps;
        if (apps) page.Title("stack.apps"); else page.TitleOf(_name);
        page.Sub(apps ? "stack.sub_apps" : "stack.sub").Back("/stacks");
        page.Add(new ProblemNotice(Form.Problem));
        var tabs = new List<NavLink> { new("/stacks/" + _name, "stack.tab_overview", Current: _tab == "overview") };
        if (_canWrite) tabs.Add(new("/stacks/" + _name + "/edit", "stack.tab_edit"));
        tabs.Add(new("/stacks/" + _name + "?tab=versions", "stack.tab_versions", Current: _tab == "versions"));
        tabs.Add(new("/stacks/" + _name + "?tab=history", "stack.tab_history", Current: _tab == "history"));
        tabs.Add(new("/stacks/" + _name + "?tab=exceptions", "stack.tab_exceptions", Current: _tab == "exceptions"));
        page.Add(new Tabs("stack.tabs", [.. tabs]) { Small = true });
        if (_tab == "versions")
        {
            page.Add(VersionBodies.List(_versions!, _canWrite, _openVersion));
            if (_openVersion is { } openId && _versions!.Rows.FirstOrDefault(r => RowIds.Of(VersionBodies.Address(_name, r.Version)) == openId) is { } version) page.Add(VersionBodies.Panel(_name, version, _canWrite, "/stacks/" + _name + "?tab=versions"));
            return;
        }
        if (_tab == "exceptions") { page.Add(DockerApp.Exceptions.ExceptionBodies.List(_exceptions!, _canWrite)); return; }
        if (_tab == "history")
        {
            var head = new El(Tag.Div, new El(Tag.B, new T("stack.tab_history")), new El(Tag.A, new T("history.all")).Set(Attr.Href, HistoryBodies.Address(null, _name))).Class("table-bar-head");
            page.Add(HistoryBodies.Body(_history!, time.GetUtcNow(), _canWrite, head, cursor => "/stacks/" + _name + "?tab=history&c=" + Uri.EscapeDataString(cursor)));
            return;
        }
        page.Add(new LiveRegion(LiveNames.RegionStack, StackPart.Address(_name), LiveNames.StreamMachine, OverviewBodies.StackBody(_detail!, _canWrite)));
        if (_detail!.Stack.Containers.Count > 0) page.Add(new Deferred(StackLogsPart.Address(_name), 320));
        if (_canWrite && _detail.Line.CanAct) page.Add(ActionButtons.Pill("/stacks/" + _name, _detail.Line.Running, _detail.Line.Total, _detail.Row is { Kind: "family" or "foreign" }));
    }
}

/// <summary>
/// The actions of a stack in the action pill (UI-25): the one that fits what runs now first and as the main one (a stack that runs: restart; one that does not: start), then the others. Start posts to the page it stands on; restart and stop
/// lead to the page that asks first (no loose line of words: the question page says what they do).
/// </summary>
public static class ActionButtons
{
    public static IComponent Pill(string action, int running, int total, bool uninstall)
    {
        var restart = new LinkButton(action + "/confirm/restart", "act.restart", running > 0 ? ButtonKind.Primary : ButtonKind.Quiet) { IconName = "refresh" };
        var start = new PostButton(action, "act.start") { Kind = running == 0 ? ButtonKind.Primary : ButtonKind.Quiet, Mini = false, IconName = "bolt", Fields = [("do", "start")] };
        var stop = new LinkButton(action + "/confirm/stop", "act.stop", ButtonKind.Quiet) { IconName = "power" };
        List<IComponent> row = running == 0 ? [start] : running < total ? [restart, start, stop] : [restart, stop];
        if (uninstall) row.Add(new LinkButton(action + "/uninstall", "install.uninstall", ButtonKind.QuietDanger) { IconName = "trash", IconOnly = true });
        return new ActionBar(null, null, [.. row]) { Pill = true };
    }
}

/// <summary>The page that asks before a stack is stopped or restarted (DECISIONS 52, 53, 67: one click and one question, no step-up). The question and the post are this address; the answer starts the job and leads to its page.</summary>
[Page("/stacks/{name}/confirm/{verb}", "docker.write", MaxBody = 4096)]
public sealed class StackConfirmPage(ReadStackDetail read, StartAction start) : Page
{
    private string _name = "", _verb = "";

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        _verb = c.Route("verb") ?? "";
        if (_verb is not ("stop" or "restart")) { c.Fail(Error.NotFound()); return; }
        var result = await c.Run(read, new StackName(_name));
        if (!result.Ok) c.Fail(result.Error!);
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var verb = c.Route("verb");
        if (verb is not ("stop" or "restart")) return Answers.Failed(Error.NotFound());
        var result = await c.Run(start, new StartActionInput("project", verb, c.Route("name") ?? ""));
        return result.Ok ? PageResult.Redirect("/actions/" + result.Value.Id) : Answers.Failed(result.Error!);
    }

    public override void Define(PageBody page) =>
        page.Title("confirm." + _verb + ".title").AddDialog(new ConfirmDialog("confirm." + _verb + ".title", [new Muted(new TWith("confirm." + _verb + ".stack", "name", _name))], "act." + _verb,
            "/stacks/" + _name + "/confirm/" + _verb, "/stacks/" + _name, danger: _verb == "stop", icon: _verb == "stop" ? "power" : Ic.Refresh));
}

/// <summary>The body of a stack's page on its own address.</summary>
[Part("/parts/stacks/{name}", "docker.read")]
public sealed class StackPart(ReadStackDetail read) : Part
{
    private StackDetail? _detail;
    private bool _canWrite;

    public static string Address(string name) => "/parts/stacks/" + name;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        var result = await c.Run(read, new StackName(c.Route("name") ?? "", true));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _detail = result.Value;
    }

    public override IComponent Define() => OverviewBodies.StackBody(_detail!, _canWrite);
}

/// <summary>
/// The last lines of the log of the stack's container that most needs a look (else its first): a part that arrives after the page, in a box of a fixed height (SHELL-02). A protected stack's log is for those who may write, as everywhere.
/// </summary>
[Part("/parts/stacks/{name}/logs", "docker.read")]
public sealed class StackLogsPart(ReadStackDetail read, ReadLogs readLogs) : Part
{
    private string _container = "";
    private LogsView _logs = LogsView.None;

    public static string Address(string name) => "/parts/stacks/" + name + "/logs";

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, new StackName(c.Route("name") ?? ""));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        var containers = result.Value.Stack.Containers;
        var worst = containers.Where(x => !x.Fine).OrderBy(x => x.Name, StringComparer.Ordinal).FirstOrDefault() ?? containers.FirstOrDefault(x => x.Running) ?? containers.FirstOrDefault();
        if (worst is null) { c.Fail(Error.NotFound()); return; }
        _container = worst.Name;
        var logs = await c.Run(readLogs, new LogsIn(_container, c.Allows("docker.write")));
        if (logs.Ok) _logs = logs.Value;
    }

    public override IComponent Define() => OverviewBodies.LogBox(_container, _logs);
}

/// <summary>The panel of a version of a stack's file as the answer to a click on a row (script); the same service and permission as the tab.</summary>
[Part("/panels/versions/{stack}/{id}", "docker.read")]
public sealed class VersionPanelPart(ReadStackVersions read) : Part
{
    private string _stack = "";
    private VersionRow? _row;
    private bool _canWrite;

    public override string? TitleKey => "versions.title";

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        _stack = c.Route("stack") ?? "";
        var result = await c.Run(read, new StackName(_stack));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        if (!Guid.TryParse(c.Route("id"), out var id) || result.Value.Rows.FirstOrDefault(r => RowIds.Of(DockerApp.Versions.VersionBodies.Address(_stack, r.Version)) == id) is not { } row) { c.Fail(Base.Core.Error.NotFound()); return; }
        _row = row;
    }

    public override IComponent Define() => DockerApp.Versions.VersionBodies.Panel(_stack, _row!, _canWrite, "/stacks/" + _stack + "?tab=versions");
}
