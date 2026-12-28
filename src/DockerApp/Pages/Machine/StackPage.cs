using Base.Core;
using Base.Ui;
using DockerApp.Actions;
using DockerApp.Databases;
using DockerApp.Deploy;
using DockerApp.Docker;
using DockerApp.Exceptions;
using DockerApp.History;
using DockerApp.Install;
using DockerApp.Stacks;
using DockerApp.Versions;

namespace DockerApp.Machine;

/// <summary>
/// One stack (owner's decision of 11 Dec 2026): a head with the stack's name, state and actions, and four tabs: Compose (the editor, <see cref="DockerApp.Versions.StackEditPage"/>), Env (its tab), Versions (with the way back) and History. The
/// containers are not repeated here: the link "Containers" leads to the stacks list with this stack open. Compose and Env are the editor's pages, so a person who may write who comes here without a tab goes there; one who may only read sees
/// the versions. A post is a button of the head and does its action at once, the core's too: start, stop, restart, pull, update, take down and forget (decision 165: the button is the confirmation; only deleting data asks).
/// </summary>
[Page("/stacks/{name}", "docker.read", MaxBody = 4096)]
public sealed class StackPage(StackHeads heads, ReadHistory readHistory, ReadStackVersions readVersions, StartAction start, PullStackByPerson pull, UpdateStackByPerson update, DownStackByPerson down, ForgetStackByPerson forget, SetStackAddressByPerson setAddress, SetStackReachByPerson setReach, InstallDesk install, ActionRunner runner, TimeProvider time) : Page
{
    private StackLine? _head;
    private HistoryPageView? _history;
    private VersionList? _versions;
    private string _tab = "overview";
    private string _host = "localhost";
    private Guid? _openRow;
    private (string Verb, bool Ok, string? Job, string Name)? _ran;
    private bool _canWrite, _forgettable;
    private string _name = "";
    private string? _address, _proposal, _reach;

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        _canWrite = c.Allows("docker.write");
        var asked = c.Query("tab");
        // the old tabs "Compose", "Env" and "exceptions" are the settings now (decision 264)
        if (_canWrite && asked is "compose" or "env" or "exceptions") { c.Redirect("/stacks/" + Uri.EscapeDataString(_name) + "/settings" + (asked == "exceptions" ? "#exceptions" : "")); return; }
        _tab = asked is "history" or "versions" ? asked : "overview";
        _ran = StacksPage.ReadNote(c);
        if (Guid.TryParse(c.Query("panel"), out var panel)) _openRow = panel;
        if (Uri.TryCreate(c.Origin, UriKind.Absolute, out var origin)) _host = origin.Host;
        if (_tab == "versions")
        {
            var listed = await c.Run(readVersions, new StackName(_name));
            if (!listed.Ok)
            {
                // a live stack that is not kept has no versions (F32): the page is there, the list says so
                if (listed.Error!.Code == "not_found" && heads.Of(_name, null, null, null) is { } live) { _versions = new VersionList(_name, null, "", [], false); _head = live; return; }
                c.Fail(listed.Error!); return;
            }
            _versions = listed.Value;
            _head = heads.Of(_name, _versions.Kind, _versions.Current, _versions.Address);
            return;
        }
        if (!EngineNames.IsPlain(_name)) { c.Fail(Error.NotFound()); return; }
        // the kind and the version come from the same row as on the list, so the tag is the same word (StackRules)
        var kept = await c.Run(readVersions, new StackName(_name));
        _head = kept.Ok ? heads.Of(_name, kept.Value.Kind, kept.Value.Current, kept.Value.Address) : heads.Of(_name, null, null, null);
        _address = kept.Ok ? kept.Value.Address : null;
        _reach = kept.Ok ? kept.Value.Reach : null;
        if (_tab == "overview")
        {
            // a kept stack has a page even when nothing of it runs; a stack that is neither kept nor shown is not found
            if (!kept.Ok && _head is null) { c.Fail(kept.Error!); return; }
            // kept, and no container of its project is left: only then the page offers to forget it (the guard of the service says the same)
            // the plain name that Caddy proposes is the host field's start (decision 175); no answer, an empty field
            if (_head is { Catalog: true } && _canWrite) _proposal = await ProposalAsync(c);
            if (_address is not null && _head is { Catalog: true }) _reach ??= await install.EntryReachAsync(_name, c.Ct);
            _forgettable = kept.Ok && _canWrite && !heads.Runs(_name) && _name != StackMath.Apps;
            return;
        }
        var lines = await c.Run(readHistory, new HistoryIn(null, _name, c.Query("c"), 20));
        if (!lines.Ok) { c.Fail(lines.Error!); return; }
        _history = lines.Value;
    }

    private async Task<string?> ProposalAsync(PageContext c)
    {
        try { return await install.ProposalAsync(_name, c.Ct) is { Ok: true } p && !string.Equals(p.Value.Host, _address, StringComparison.OrdinalIgnoreCase) ? p.Value.Host : null; }
        catch (Exception e) when (e is not OperationCanceledException) { return null; }
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var name = c.Route("name") ?? "";
        var verb = form.Get("do");
        var back = "/stacks/" + Uri.EscapeDataString(name);
        // the button is the confirmation (decision 165): every action starts at once, a core stack's too; only deleting data asks, and that is not here
        var here = form.Get("h").Length > 0 ? StacksPage.SafeHere(form.Get("h")) : null;
        if (verb is "start" or "stop" or "restart")
        {
            var result = await c.Run(start, new StartActionInput("project", verb, name));
            return result.Ok ? await Came(c, form, verb, name, result.Value.Id) : Answers.Failed(result.Error!);
        }
        if (verb == "pull")
        {
            var result = await c.Run(pull, new StackCallInput(name));
            return !result.Ok ? Answers.Failed(result.Error!) : result.Value.Reach == "behind" ? PageResult.Redirect(here ?? back, "stack.pull.behind") : PageResult.Redirect(Noted(here ?? back, "pull", null, true, name));
        }
        if (verb == "update")
        {
            var result = await c.Run(update, new StackCallInput(name, SkipBackup: form.Get("skip") == "1"));
            return result.Ok ? await Came(c, form, verb, name, result.Value.Job) : result.Error!.Code == "backup_space" ? PageResult.Again(result.Error) : Answers.Failed(result.Error!);
        }
        if (verb == "down")
        {
            var result = await c.Run(down, new StackCallInput(name));
            return !result.Ok ? Answers.Failed(result.Error!) : result.Value.Reach == "behind" ? PageResult.Redirect(here ?? back, "stack.down.behind") : PageResult.Redirect(Noted(here ?? back, "down", null, true, name));
        }
        if (verb == "address")
        {
            // "Set address" (the stack has none) and "Move address" (it has one) are one form: the same desk as the tool set_stack_address, with move when a route is stored (decision 173, 175)
            var kept = await c.Run(readVersions, new StackName(name));
            var move = kept.Ok && kept.Value.Address is not null;
            var result = await c.Run(setAddress, new StackAddressInput(name, form.Get("host").Trim().ToLowerInvariant(), move));
            return result.Ok ? PageResult.Redirect("/installs/" + result.Value.Id, "stack.address.started") : Answers.Failed(result.Error!);
        }
        if (verb == "reach")
        {
            var result = await c.Run(setReach, new StackReachInput(name, form.Get("reach")));
            return result.Ok ? PageResult.Redirect("/installs/" + result.Value.Id, "stack.reach.started") : Answers.Failed(result.Error!);
        }
        if (verb == "forget")
        {
            var result = await c.Run(forget, new StackCallInput(name));
            return result.Ok ? PageResult.Redirect(Noted(here is { } h && !h.StartsWith("/stacks/", StringComparison.Ordinal) ? h : "/stacks", "forget", null, true, name)) : Answers.Failed(result.Error!);
        }
        return Answers.Failed(Error.NotFound());
    }

    /// <summary>
    /// A stack's action that was clicked in the list (the form carries the list's address as <c>h</c>) comes back to that list with a short note, unless the job is still running after 3 seconds: then the job's page, as before (F9, F15).
    /// Without <c>h</c> (the buttons in a stack's own head) the job's page, as before.
    /// </summary>
    private async Task<PageResult> Came(PageContext c, FormData form, string verb, string name, string job)
    {
        var here = form.Get("h").Length > 0 ? StacksPage.SafeHere(form.Get("h")) : "/stacks/" + Uri.EscapeDataString(name);       // the page that was clicked on
        var until = time.GetUtcNow() + Wait;
        while (runner.Find(job) is { Done: false } && time.GetUtcNow() < until) await Task.Delay(150, c.Ct);
        return runner.Find(job) is { Done: true } done
            ? PageResult.Redirect(Noted(here, verb, job, done.Succeeded, name))
            : PageResult.Redirect("/actions/" + job);
    }

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(3);

    /// <summary>The list's address with the words of the note (<c>ran</c>: the verb, <c>res</c>: ok or failed, <c>job</c>, <c>stack</c>); the list writes the note and the script takes the words out of the address again.</summary>
    public static string Noted(string here, string verb, string? job, bool ok, string name) =>
        Explorer.Address(here, ("ran", verb), ("res", ok ? "ok" : "failed"), ("job", job), ("stack", name));

    /// <summary>What the list's row says about a stack and what stands behind it: its load, address and ports, the version of its file and its volumes.</summary>
    private static Card StackFacts(StackLine s)
    {
        var ports = ContainerCells.Published([.. (s.Kids ?? []).SelectMany(k => k.Row.Ports ?? [])]).Select(p => p.HostPort).Distinct().ToList();
        // a fact with nothing to say is left out
        List<(string, IComponent)> facts = [];
        if (s.Running > 0)
        {
            facts.Add(("col.cpu", new Written((ref Html h) => StackCells.Cell(ref h, "cpu", s).Text)));
            facts.Add(("col.memory", new Written((ref Html h) => StackCells.Cell(ref h, "ram", s).Text)));
        }
        if (ports.Count > 0) facts.Add(("col.ports", new Text(string.Join(", ", ports))));
        if (s.Address is { Length: > 0 } host) facts.Add(("col.address", new El(Tag.A, new Text(host)).Set(Attr.Href, "https://" + host)));
        if (s.Foot is { Version: { } version }) facts.Add(("sk.foot.version", new Text(version.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        if (s.Foot is { Volumes: > 0 } foot) facts.Add(("sk.foot.volumes", new Written((ref Html h) => foot.Volumes.ToString(System.Globalization.CultureInfo.InvariantCulture) + (foot.VolumeBytes > 0 ? " · " + Fmt.Bytes(ref h, foot.VolumeBytes) : ""))));
        return new Card("stack.facts", new Base.Ui.Facts([.. facts]) { Cells = true });
    }

    public override void Define(PageBody page)
    {
        StackHead.Apply(page, _name, _head, _canWrite, _tab);
        if (Form.Problem is { Code: "backup_space" }) page.AddDialog(NoRoomDialog.Of("/stacks/" + Uri.EscapeDataString(_name), "/stacks/" + Uri.EscapeDataString(_name), "backup.nospace.yes_update", ("do", "update")));
        else page.Add(new ProblemNotice(Form.Problem));
        if (_ran is { } ran) page.Add(StacksPage.NoteView(ran));
        foreach (var part in StacksMarkup.PageActions(_head, _canWrite)) page.Add(part);
        if (_tab == "overview")
        {
            if (_head is null || _head.Total == 0 && _head.Kids is not { Count: > 0 })
            {
                page.Add(new EmptyState(Ic.Search, "stack.overview.none", "stack.overview.none.text"));
                if (_forgettable) page.Add(new PostButton("/stacks/" + Uri.EscapeDataString(_name), "sk.act.forget") { Kind = ButtonKind.Danger, Mini = false, IconName = "trash", Fields = [("do", "forget")] });
                return;
            }
            // the stack's containers in the same table as the list of all containers (rule 24), then its facts
            var shownStack = _head;
            var kids = (shownStack.Kids ?? []).GroupBy(k => k.Row.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            List<ContainerLine> lines = [.. (shownStack.Kids ?? []).Select(k => new ContainerLine(k.Row, shownStack.Name, k.Tag, k.Load, shownStack.CanAct && !k.Own, shownStack.Adopted))];
            var here = "/stacks/" + Uri.EscapeDataString(_name);
            if (_canWrite) page.Add(RowKeys.Form(here));
            page.Add(ContainersTable.Build(lines, heads.Host, _canWrite, new EmptyState(Ic.Search, "stack.overview.none", "stack.overview.none.text"), _host,
                l => (shownStack, kids[l.Row.Name]), withStack: false, page: here, open: _openRow));
            page.Add(StackFacts(shownStack));
            if (_head.Catalog && _canWrite)
                page.Add(new Card(_address is null ? "stack.address.set" : "stack.address.move",
                    new Muted(new T(_address is null ? "stack.address.set_text" : "stack.address.move_text")),
                    new Form("/stacks/" + Uri.EscapeDataString(_name),
                        new FormControl("host", "stack.address.host", Form, maxLength: 253, start: _proposal ?? "").Hints("off").Raw(),
                        new Button(_address is null ? "stack.address.set" : "stack.address.move", ButtonKind.Primary) { Name = "do", Value = "address", IconName = "check" }) { Id = "stack-address" }));
            if (_head.Catalog && _canWrite && _address is not null && _reach is not null)
                page.Add(new Card("stack.reach.title",
                    new Muted(new T("stack.reach.text")),
                    new Form("/stacks/" + Uri.EscapeDataString(_name),
                        new FormSegmented("reach", "stack.reach.title", Form, [new("home", "install.reach.home"), new("internet", "install.reach.internet")], _reach),
                        new Button("stack.reach.save", ButtonKind.Primary) { Name = "do", Value = "reach", IconName = "check" }) { Id = "stack-reach" }));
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

/// <summary>
/// The head of a stack's pages (decision 264): base's own head with one way back and the name once, the tabs beside it, and its state as one badge.
/// </summary>
internal static class StackHead
{
    public static void Apply(PageBody page, string name, StackLine? line, bool canWrite, string tab)
    {
        var here = "/stacks/" + Uri.EscapeDataString(name);
        var tabs = new List<NavLink> { new(here, "sk.tab.overview", tab == "overview") };
        if (canWrite) tabs.Add(new(here + "/settings", "sk.tab.settings", tab == "settings"));
        tabs.Add(new(here + "?tab=versions", "sk.tab.versions", tab == "versions"));
        tabs.Add(new(here + "?tab=history", "sk.tab.history", tab == "history"));
        page.TitleOf(name == StackMath.Apps ? "Apps" : name).Back("/stacks");
        // the state as one badge right under the name, then the tabs, both at the left
        page.Add(new Raw((ref Html h) =>
        {
            h.Open(Tag.P); h.Open(Tag.Span);
            if (line is null) { StackTags.Badge(ref h, "hidden"); h.T("stack.not_running"); }
            else
            {
                var state = StackCells.Cell(ref h, "state", line);
                StackTags.Badge(ref h, state.State ?? "hidden"); h.Text(state.Text + " · " + StackRules.Ready(line) + " "); h.T("sk.ready");
            }
            h.Close(Tag.Span);
            if (line is not null) { h.Text(" "); StacksMarkup.TagsOf(ref h, line); }      // whose stack it is (app, core, foreign): not a state
            h.Close(Tag.P);
        }));
        page.Add(new Tabs("stack.tabs", [.. tabs]));
    }
}

/// <summary>The line of a stack for the head of its page, from the last look at the machine (memory only: no call, no trip). Null when the stack has no container shown (it is down or unknown): the head then shows only its name and the tabs.</summary>
public sealed class StackHeads(MachineSnapshot machine, LoadSnapshot load, DockerAccess docker, CatalogFile catalog, DockerApp.Updates.UpdateScanner updates)
{
    /// <summary>The machine's own numbers of the last look at the load.</summary>
    public HostLoad? Host => load.Current.Host;

    /// <summary>True when the last look at the machine shows a container of this project.</summary>
    public bool Runs(string name) => StackMath.Find(machine.Current, name) is { } s && s.Containers.Any();

    public StackLine? Of(string name, string? kind, int? version, string? address = null)
    {
        var view = machine.Current;
        if (StackMath.Find(view, name) is not { } stack) return null;
        // a stack that is not in the table of kept stacks is a family one when its containers say so (the label of the family's apps)
        kind ??= stack.Containers.Any(c => c.App is not null) ? "family" : null;
        StackRow[] rows = kind is null ? [] : [new(Guid.Empty, name, kind, default, version, false, address, null)];
        var line = OverviewBuild.Line(stack, load.Current, rows, docker.Shielded(view), docker.OwnOf(view), view.Storage, null, catalog.Read()) with { Held = updates.Current.Stopped(name) };
        return updates.Current.OnlySkipped(name) ? line with { Update = null } : line;       // a skipped update is not offered (decision 260)
    }
}
