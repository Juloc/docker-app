using Base.Core;
using Base.Ui;
using DockerApp.Actions;
using DockerApp.Databases;
using DockerApp.Deploy;
using DockerApp.Docker;
using DockerApp.Exceptions;
using DockerApp.History;
using DockerApp.Stacks;
using DockerApp.Versions;

namespace DockerApp.Machine;

/// <summary>
/// One stack (owner's decision of 11 Dec 2026): a head with the stack's name, state and actions, and four tabs: Compose (the editor, <see cref="DockerApp.Versions.StackEditPage"/>), Env (its tab), Versions (with the way back) and History. The
/// containers are not repeated here: the link "Containers" leads to the stacks list with this stack open. Compose and Env are the editor's pages, so a person who may write who comes here without a tab goes there; one who may only read sees
/// the versions. A post is a button of the head: start, stop and restart go straight to the action; a core stack's stop and taking down go to the question page once (base decisions 465, 466).
/// </summary>
[Page("/stacks/{name}", "docker.read", MaxBody = 4096)]
public sealed class StackPage(StackHeads heads, ReadHistory readHistory, ReadStackVersions readVersions, StartAction start, PullStack pull, UpdateStackByPerson update, ActionRunner runner, TimeProvider time) : Page
{
    private StackLine? _head;
    private HistoryPageView? _history;
    private VersionList? _versions;
    private string _tab = "overview";
    private ListCtx _ctx = null!;
    private (string Verb, bool Ok, string? Job, string Name)? _ran;
    private bool _canWrite, _forgettable;
    private string _name = "";

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        _canWrite = c.Allows("docker.write");
        var asked = c.Query("tab");
        // Compose and Env are the editor's pages; the old tabs "overview" (the file) and "exceptions" lead there for a person who may write
        if (_canWrite && asked is "compose" or "exceptions") { c.Redirect("/stacks/" + Uri.EscapeDataString(_name) + "/edit" + (asked == "exceptions" ? "#exceptions" : "")); return; }
        if (_canWrite && asked == "env") { c.Redirect("/stacks/" + Uri.EscapeDataString(_name) + "/edit?tab=env"); return; }
        _tab = asked is "history" or "versions" ? asked : "overview";
        _ran = StacksPage.ReadNote(c);
        _ctx = StacksPage.Ctx(c, "/stacks/" + Uri.EscapeDataString(_name), new HashSet<string>());
        if (_tab == "versions")
        {
            var listed = await c.Run(readVersions, new StackName(_name));
            if (!listed.Ok)
            {
                // a live stack that is not kept has no versions (F32): the page is there, the list says so
                if (listed.Error!.Code == "not_found" && heads.Of(_name, null, null) is { } live) { _versions = new VersionList(_name, null, "", [], false); _head = live; return; }
                c.Fail(listed.Error!); return;
            }
            _versions = listed.Value;
            _head = heads.Of(_name, _versions.Kind, _versions.Current);
            return;
        }
        if (!EngineNames.IsPlain(_name)) { c.Fail(Error.NotFound()); return; }
        // the kind and the version come from the same row as on the list, so the tag is the same word (StackRules)
        var kept = await c.Run(readVersions, new StackName(_name));
        _head = kept.Ok ? heads.Of(_name, kept.Value.Kind, kept.Value.Current) : heads.Of(_name, null, null);
        if (_tab == "overview")
        {
            // a kept stack has a page even when nothing of it runs; a stack that is neither kept nor shown is not found
            if (!kept.Ok && _head is null) { c.Fail(kept.Error!); return; }
            // kept, and no container of its project is left: only then the page offers to forget it (the guard of the service says the same)
            _forgettable = kept.Ok && _canWrite && !heads.Runs(_name) && _name != StackMath.Apps;
            return;
        }
        var lines = await c.Run(readHistory, new HistoryIn(null, _name, c.Query("c"), 20));
        if (!lines.Ok) { c.Fail(lines.Error!); return; }
        _history = lines.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var name = c.Route("name") ?? "";
        var verb = form.Get("do");
        var back = "/stacks?open=" + Uri.EscapeDataString(name);
        // the button is the confirmation: these start at once; the guard asks only for a core stack's stop, remove and forget and any Down (the question page, then the same call with the yes)
        if (verb is "start" or "stop" or "restart")
        {
            var result = await c.Run(start, new StartActionInput("project", verb, name));
            if (!result.Ok && Guard.IsQuestion(result.Error!.Code)) return PageResult.Redirect("/stacks/" + Uri.EscapeDataString(name) + "/confirm/" + verb);
            return result.Ok ? await Came(c, form, verb, name, result.Value.Id) : Answers.Failed(result.Error!);
        }
        if (verb == "pull")
        {
            var result = await c.Run(pull, new StackCallInput(name));
            return result.Ok ? PageResult.Redirect(Noted(form.Get("h").Length > 0 ? StacksPage.SafeHere(form.Get("h")) : back, "pull", null, true, name)) : Answers.Failed(result.Error!);
        }
        if (verb == "update")
        {
            var result = await c.Run(update, new StackCallInput(name));
            if (!result.Ok && Guard.IsQuestion(result.Error!.Code)) return PageResult.Redirect("/stacks/" + Uri.EscapeDataString(name) + "/confirm/update");
            return result.Ok ? await Came(c, form, verb, name, result.Value.Job) : Answers.Failed(result.Error!);
        }
        return Answers.Failed(Error.NotFound());
    }

    /// <summary>
    /// A stack's action that was clicked in the list (the form carries the list's address as <c>h</c>) comes back to that list with a short note, unless the job is still running after 3 seconds: then the job's page, as before (F9, F15).
    /// Without <c>h</c> (the buttons in a stack's own head) the job's page, as before.
    /// </summary>
    private async Task<PageResult> Came(PageContext c, FormData form, string verb, string name, string job)
    {
        if (form.Get("h").Length == 0) return PageResult.Redirect("/actions/" + job);
        var until = time.GetUtcNow() + Wait;
        while (runner.Find(job) is { Done: false } && time.GetUtcNow() < until) await Task.Delay(150, c.Ct);
        return runner.Find(job) is { Done: true } done
            ? PageResult.Redirect(Noted(StacksPage.SafeHere(form.Get("h")), verb, job, done.Succeeded, name))
            : PageResult.Redirect("/actions/" + job);
    }

    /// <summary>The danger link of a kept stack with no container left: the question opens as the base's dialog, and is its own page without script.</summary>
    private static void ForgetLink(ref Html h, string name)
    {
        h.Open(Tag.P); h.Class("forget-absent");
        h.Open(Tag.A); h.Class("btn"); h.Class("danger"); h.Set(Attr.Href, "/stacks/" + Uri.EscapeDataString(name) + "/confirm/forget");
        h.Use("c/DialogHost.js"); h.Flag(Attr.DataDialog);
        h.T("sk.act.forget");
        h.Close(Tag.A); h.Close(Tag.P);
    }

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(3);

    /// <summary>The list's address with the words of the note (<c>ran</c>: the verb, <c>res</c>: ok or failed, <c>job</c>, <c>stack</c>); the list writes the note and the script takes the words out of the address again.</summary>
    public static string Noted(string here, string verb, string? job, bool ok, string name) =>
        Explorer.Address(here, ("ran", verb), ("res", ok ? "ok" : "failed"), ("job", job), ("stack", name));

    public override void Define(PageBody page)
    {
        page.TitleOf(_name == StackMath.Apps ? "Apps" : _name).WithoutHead();
        page.Add(new ProblemNotice(Form.Problem));
        if (_ran is { } ran) page.Add(StacksPage.NoteView(ran));
        page.Add(new Raw((ref Html h) => StacksMarkup.Header(ref h, _name, _head, _canWrite, _tab)));
        if (_tab == "overview")
        {
            if (_head is null || _head.Total == 0)
            {
                page.Add(new EmptyState(Ic.Search, "stack.overview.none", "stack.overview.none.text"));
                if (_forgettable) page.Add(new Raw((ref Html h) => ForgetLink(ref h, _name)));
                return;
            }
            page.Add(new Raw((ref Html h) => StacksMarkup.Overview(ref h, _head, _ctx)));
            return;
        }
        if (_tab == "versions")
        {
            if (_versions!.Rows.Count == 0) { page.Add(new EmptyState(Ic.Clock, "versions.none", _canWrite ? "versions.none.text_write" : "versions.none.text")); return; }
            page.Add(VersionBodies.List(_versions!, _canWrite));
            return;
        }
        var head = new El(Tag.Div, new El(Tag.B, new T("stack.tab_history")), new El(Tag.A, new T("history.all")).Set(Attr.Href, HistoryBodies.Address(null, _name))).Class("table-bar-head");
        page.Add(HistoryBodies.Body(_history!, time.GetUtcNow(), _canWrite, head, cursor => "/stacks/" + _name + "?tab=history&c=" + Uri.EscapeDataString(cursor)));
    }
}

/// <summary>The line of a stack for the head of its page, from the last look at the machine (memory only: no call, no trip). Null when the stack has no container shown (it is down or unknown): the head then shows only its name and the tabs.</summary>
public sealed class StackHeads(MachineSnapshot machine, LoadSnapshot load, DockerAccess docker, CatalogFile catalog)
{
    /// <summary>True when the last look at the machine shows a container of this project.</summary>
    public bool Runs(string name) => StackMath.Find(machine.Current, name) is { } s && s.Containers.Any();

    public StackLine? Of(string name, string? kind, int? version)
    {
        var view = machine.Current;
        if (StackMath.Find(view, name) is not { } stack) return null;
        // a stack that is not in the table of kept stacks is a family one when its containers say so (the label of the family's apps)
        kind ??= stack.Containers.Any(c => c.App is not null) ? "family" : null;
        StackRow[] rows = kind is null ? [] : [new(Guid.Empty, name, kind, default, version, false, null, null)];
        return OverviewBuild.Line(stack, load.Current, rows, docker.Shielded(view), docker.OwnOf(view), view.Storage, catalog.Read().InstallNames());
    }
}

/// <summary>
/// The page that asks before a core stack is stopped or any stack is taken down (base decisions 465, 466: the button is the confirmation, only these two ask). The question and the post are this address; the answer starts the job with
/// <c>Confirmed</c> and leads to its page. Restart is asked too when the address is opened by hand (the page is also the way of the old links).
/// </summary>
[Page("/stacks/{name}/confirm/{verb}", "docker.write", MaxBody = 4096)]
public sealed class StackConfirmPage(ReadStackDetail read, ReadStackVersions readKept, StartAction start, UpdateStackByPerson update, DownStack down, ForgetStack forget) : Page
{
    private string _name = "", _verb = "";

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        _verb = c.Route("verb") ?? "";
        if (_verb is not ("stop" or "restart" or "down" or "update" or "forget")) { c.Fail(Error.NotFound()); return; }
        // a kept stack with no container left is not in the machine view: its question reads the kept row first (the service refuses it while a container is left); a present stack still gets the question
        if (_verb == "forget" && (await c.Run(readKept, new StackName(_name))).Ok) return;
        var result = await c.Run(read, new StackName(_name));
        if (!result.Ok) c.Fail(result.Error!);
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var verb = c.Route("verb");
        var name = c.Route("name") ?? "";
        switch (verb)
        {
            case "stop" or "restart":
            {
                var result = await c.Run(start, new StartActionInput("project", verb, name, Confirmed: true));
                return result.Ok ? PageResult.Redirect("/actions/" + result.Value.Id) : Answers.Failed(result.Error!);
            }
            case "update":
            {
                var result = await c.Run(update, new StackCallInput(name, true));
                return result.Ok ? PageResult.Redirect("/actions/" + result.Value.Job) : Answers.Failed(result.Error!);
            }
            case "down":
            {
                var result = await c.Run(down, new StackCallInput(name, true));
                return result.Ok ? PageResult.Redirect(StackPage.Noted("/stacks?open=" + Uri.EscapeDataString(name), "down", null, true, name)) : Answers.Failed(result.Error!);
            }
            case "forget":
            {
                var result = await c.Run(forget, new StackCallInput(name, true));
                return result.Ok ? PageResult.Redirect("/stacks") : Answers.Failed(result.Error!);
            }
            default: return Answers.Failed(Error.NotFound());
        }
    }

    public override void Define(PageBody page) =>
        page.TitleOf(_name).Back("/stacks").AddDialog(new ConfirmDialog("confirm." + _verb + ".title", [new Muted(new TWith("confirm." + _verb + ".stack", "name", _name))], _verb == "down" ? "sk.act.down" : _verb == "forget" ? "sk.act.forget" : _verb == "update" ? "sk.act.update" : "act." + _verb, "/stacks/" + _name + "/confirm/" + _verb, "/stacks", danger: _verb is "stop" or "down" or "forget", icon: _verb == "stop" ? "power" : _verb is "down" or "forget" ? Ic.Trash : _verb == "update" ? "download" : Ic.Refresh) { TitleValues = [("name", _name)] });
}
