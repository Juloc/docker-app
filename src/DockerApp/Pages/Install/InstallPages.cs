using System.Text.RegularExpressions;
using Base.Core;
using Base.Service;
using Base.Ui;
using DockerApp.Machine;
using DockerApp.Stacks;
using static DockerApp.Databases.Answers;

namespace DockerApp.Install;

/// <summary>
/// The apps of the catalog that can be installed (slice 5, decision 73): which version an install would take, what it needs, and what stops it now. A click goes on to the confirm page. The store in JulOS starts the same install through the door; the person's
/// way and the store's way are the same job.
/// </summary>
[Page("/install", "docker.read", MaxBody = 1024)]
public sealed class InstallListPage(ReadCatalogApps read, PublishCatalog publish) : Page
{
    private CatalogList _list = new([], "ok", false, false);
    private bool _canWrite, _admin;
    private PublishAnswer? _report;
    private bool _published;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _list = result.Value;
        _canWrite = c.Allows("docker.write");
        _admin = c.Allows(Base.Accounts.BasePermissions.Settings);
    }

    /// <summary>"Check for new versions" (the dry run: nothing changes) and "Publish catalog" (decision 171): the answer is shown on the page as the post left it. No confirm: nothing is deleted, the copy of the old file is the way back.</summary>
    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var go = form.Get("do");
        if (go is not ("check" or "publish")) return PageResult.Redirect("/install");
        var result = await c.Run(publish, new PublishCatalogInput(go == "check"));
        if (!result.Ok) return Failed(result.Error!);
        await Load(c);                                      // the list is read again: it may hold the new versions
        _report = result.Value;
        _published = go == "publish";
        return PageResult.Render();
    }

    public override void Define(PageBody page)
    {
        page.Title("install.heading").Sub("install.sub").Back("/stacks");
        if (_report is { } r)
        {
            var news = string.Join(", ", r.Added);
            page.Add(new Notice("ok", r.Added.Count == 0 ? new T(_published ? "install.pub.same" : "install.pub.none") : new Say(_published ? "install.pub.done" : "install.pub.new", ("list", news))));
            if (_published && r.Backup is { } copy) page.Add(new Notice("info", new Say("install.pub.copy", ("file", copy))));
            foreach (var w in r.Warnings) page.Add(new Notice("warn", new Text(w)));
        }
        page.Add(InstallBodies.Catalog(_list, _canWrite));
        if (_admin) page.Add(new ActionBar(null, null, new LinkButton("/install/sources", "install.src.manage", ButtonKind.Quiet) { IconName = "list" }) { Pill = true });
        if (_canWrite)
            page.Add(new ActionBar(null, null,
                new PostButton("/install", "install.pub.check") { Kind = ButtonKind.Quiet, Mini = false, IconName = "search", Fields = [("do", "check")] },
                new PostButton("/install", "install.pub.go") { Kind = ButtonKind.Tonal, Mini = false, IconName = "upload", Fields = [("do", "publish")] },
                new LinkButton("/foreign/add", "install.foreign", ButtonKind.Primary) { IconName = "plus" }) { Pill = true, InHeadWide = true });
    }
}

/// <summary>
/// The confirm page of one app: what it needs, the name of its address (Caddy's proposal; the label may be changed), whether it is reached from the home network or the internet, Caddy's sign-in (for the internet only: the server ignores it for the home network)
/// and the yes to the exceptions the entry names. Without a connection to Caddy there is no address and the page says so. The post starts the job and leads to its page. Works without script.
/// </summary>
[Page("/install/{app}", "docker.write", MaxBody = 4096)]
public sealed partial class InstallConfirmPage(ReadInstallPlan read, StartInstall start) : Page
{
    [GeneratedRegex(@"^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\z")] private static partial Regex Label();

    private InstallPlan? _plan;
    private string _app = "";

    public override async ValueTask Load(PageContext c)
    {
        _app = c.Route("app") ?? "";
        var result = await c.Run(read, new AppName(_app));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _plan = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await Load(c);                                      // a post is answered without a load: the plan the form was made from is read again
        if (_plan is null) return Failed(Error.NotFound());
        string? host = null;
        if (_plan.Domain is { } domain)
        {
            var label = form.Get("label").Trim().ToLowerInvariant();
            if (!Label().IsMatch(label)) { var v = new Validator(); v.Fail("label", Validator.NotValid); return Failed(v.Error!); }
            host = label + "." + domain;
        }
        var given = _plan.Asked?.Where(v => form.Get("var_" + v.Key) is { Length: > 0 }).ToDictionary(v => v.Key, v => form.Get("var_" + v.Key), StringComparer.Ordinal);
        var result = await c.Run(start, new InstallInput(_app, host, InstallRules.Asked(form.Get("reach")), form.Get("guard") == "1", form.Get("allow") == "1", Variables: given is { Count: > 0 } ? given : null));
        return result.Ok ? PageResult.Redirect("/installs/" + result.Value.Id, "install.started") : Failed(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var p = _plan!;
        page.TitleOf(p.App.Label).Sub("install.confirm_sub").Back("/install");
        page.Add(new ProblemNotice(Form.Problem));
        if (p.App.Leftover == true) page.Add(new Notice("info", new T("install.leftover")));
        var sourced = p.App.Foreign == true;
        var facts = sourced
            ? new ValuesBox(new ValueLine(new T("install.src.col_source"), new Text(p.App.Source ?? "")), new ValueLine(new T("install.col.reach"), new T("install.reach." + p.App.Reach)))
            : new ValuesBox(
                new ValueLine(new T("install.col.version"), InstallBodies.Version(p.App)),
                new ValueLine(new T("install.col.needs"), new T(p.App.Database ? "install.needs.db" : "install.needs.none")),
                new ValueLine(new T("install.col.reach"), new T("install.reach." + p.App.Reach)));
        var fields = new List<IComponent>();
        if (p.Domain is not null)
        {
            fields.Add(new FormControl("label", "install.label_field", Form, maxLength: 63, start: p.ProposedLabel ?? _app).Required().Hint("install.label_hint").Hints("off").Raw());
            fields.Add(new El(Tag.P, new TWith("install.under", "domain", p.Domain)).Class("quiet"));
            fields.Add(new FormSegmented("reach", "install.reach", Form, [new("home", "install.reach.home"), new("internet", "install.reach.internet")], p.App.Reach));
            fields.Add(new FormCheck("guard", "install.guard", Form, p.App.Protected));
            fields.Add(new El(Tag.P, new T("install.guard_hint")).Class("quiet"));
        }
        else fields.Add(new Notice("info", new T(p.CaddyCode is null or "caddy_not_connected" ? "install.no_address" : "install.no_proposal"), new Text(" "), p.CaddyCode is { } code && code != "caddy_not_connected" ? new T(InstallRules.ErrKey(code)) : new Text("")));
        foreach (var v in p.Asked ?? [])
        {
            fields.Add(new El(Tag.P, new Text(v.Label ?? v.Key)).Class("quiet"));
            if (v.Help is { } help) fields.Add(new El(Tag.P, new Text(help)).Class("quiet"));
            fields.Add(new FormControl("var_" + v.Key, "install.src.input", Form, v.Secret ? ControlKind.Password : ControlKind.Text, maxLength: StoreEntryRules.MaxValue).Required().LabelHidden().Hints("off"));
        }
        if (p.Exceptions.Count > 0)
        {
            fields.Add(new Notice("warn", new T("install.exceptions")));
            fields.Add(new El(Tag.Ul, [.. p.Exceptions.Select(x => (IComponent)new El(Tag.Li, new Text(x.Short)).Class("mono"))]).Class("mini-list"));
            fields.Add(new FormCheck("allow", "install.allow", Form));
        }
        page.Add(new El(Tag.Div,
            new El(Tag.Section, new El(Tag.Div, new El(Tag.Span, new T("install.what"))).Class("dk-dpanel-h"), new El(Tag.Div, sourced ? new Sequence().Add(facts).Add(new Notice("warn", new T("install.src.warn"))).Add(p.NeedsHub ? new Notice("info", new T("install.src.hub_note")) : new Text("")) : facts).Class("dk-pad")).Class("panel"),
            new El(Tag.Section, new El(Tag.Div, new El(Tag.Span, new T("install.decide"))).Class("dk-dpanel-h"), new El(Tag.Div, new Form("/install/" + _app, [.. fields]) { Id = "install-go" }).Class("dk-pad")).Class("panel")).Class("dk-grid"));
        page.Add(new ActionBar(null, null, new LinkButton("/install", "common.cancel", ButtonKind.Quiet) { IconName = "x" }, new Button("install.start", ButtonKind.Primary) { FormId = "install-go", IconName = "download" }) { Pill = true });
    }
}

/// <summary>The page of a job: its steps, the question it waits for, its result. A live region redraws it at every step (the way of the page of an action); without script a reload shows the next one.</summary>
[Page("/installs/{id}", "docker.read")]
public sealed class InstallPage(ReadInstall read) : Page
{
    private InstallView _job = null!;
    private bool _canWrite;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, new InstallId(c.Route("id") ?? ""));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _job = result.Value;
        _canWrite = c.Allows("docker.write");
    }

    public override void Define(PageBody page)
    {
        page.WithoutHead().Layout("narrow stack");
        page.Add(new LiveRegion(LiveNames.RegionInstall, InstallPart.Address(_job.Id), LiveNames.InstallStream(_job.Id), InstallBodies.Job(_job, _canWrite)));
    }
}

[Part("/parts/installs/{id}", "docker.read")]
public sealed class InstallPart(ReadInstall read) : Part
{
    private InstallView _job = null!;
    private bool _canWrite;

    public static string Address(string id) => "/parts/installs/" + id;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, new InstallId(c.Route("id") ?? ""));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _job = result.Value;
        _canWrite = c.Allows("docker.write");
    }

    public override IComponent Define() => InstallBodies.Job(_job, _canWrite);
}

/// <summary>
/// What an install asks and waits for, on a page of its own (a live region would wipe what is typed): the exceptions the entry names (a yes or a no) or the name of the address (Caddy's proposal, the way it is reached, Caddy's sign-in, or no address). Only a person
/// in the browser answers (the service says so). Works without script.
/// </summary>
[Page("/installs/{id}/answer", "docker.write", MaxBody = 4096)]
public sealed class InstallAnswerPage(ReadInstall read, AnswerInstallByPerson answer) : Page
{
    private InstallView _job = null!;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, new InstallId(c.Route("id") ?? ""));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _job = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = c.Route("id") ?? "";
        var no = form.Get("do") is "no" or "none";
        var result = await c.Run(answer, new InstallAnswer(id, no ? null : form.Get("host").Trim().ToLowerInvariant(), form.Get("do") == "none" ? "none" : InstallRules.Asked(form.Get("reach")), form.Get("guard") == "1", form.Get("do") == "yes"));
        return result.Ok ? PageResult.Redirect("/installs/" + id, "install.answered") : Failed(result.Error!);
    }

    public override void Define(PageBody page)
    {
        page.Title("install.answer_title").Back("/installs/" + _job.Id).Layout("narrow stack");
        page.Add(new ProblemNotice(Form.Problem));
        if (_job.Question is not { } q) { page.Add(new Notice("info", new T("install.no_question"))); return; }
        var back = new LinkButton("/installs/" + _job.Id, "common.cancel", ButtonKind.Quiet) { IconName = "x" };
        if (q.Key == "exceptions")
        {
            page.Add(new Card("install.exceptions_title",
                new Notice("warn", new TWith("install.exceptions_text", "app", _job.App)),
                new El(Tag.Ul, [.. q.Exceptions.Select(x => (IComponent)new El(Tag.Li, new Text(x.Short)).Class("mono"))]).Class("mini-list"),
                new Form("/installs/" + _job.Id + "/answer") { Id = "install-answer" }));
            page.Add(new ActionBar(null, null, back, new Button("install.deny", ButtonKind.Quiet) { FormId = "install-answer", Name = "do", Value = "no" }, new Button("install.allow_go", ButtonKind.Primary) { FormId = "install-answer", IconName = "check", Name = "do", Value = "yes" }) { Pill = true });
            return;
        }
        page.Add(new Card("install.address_title",
            new TWith("install.address_text", "app", _job.App),
            new Form("/installs/" + _job.Id + "/answer",
                new FormControl("host", "install.host_field", Form, maxLength: 253, start: q.Host ?? "").Required().Hints("off").Raw(),
                new FormSegmented("reach", "install.reach", Form, [new("home", "install.reach.home"), new("internet", "install.reach.internet")], "home"),
                new FormCheck("guard", "install.guard", Form)) { Id = "install-answer" }));
        page.Add(new ActionBar(null, null, back, new Button("install.no_address_button", ButtonKind.Quiet) { FormId = "install-answer", Name = "do", Value = "none" }, new Button("install.fits", ButtonKind.Primary) { FormId = "install-answer", IconName = "check", Name = "do", Value = "address" }) { Pill = true });
    }
}

/// <summary>
/// Takes an installed app away (decision 165: no question; its address and containers go, its data stays, so nothing is deleted for good). The post starts the job and leads to its page. A get leads to the stack, except with <c>data=1</c>: the one
/// question of "uninstall and delete the data" (decision 189), which names the volumes that go and says a copy is made first and kept 7 days; its yes is the post with <c>do=data</c>.
/// </summary>
[Page("/stacks/{name}/uninstall", "docker.write", MaxBody = 4096)]
public sealed class UninstallPage(UninstallAppByPerson uninstall, UninstallAppDataByPerson uninstallData, MachineSnapshot machine) : Page
{
    private string _name = "";
    private bool _question;
    private IReadOnlyList<string> _volumes = [];

    public override ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        _question = c.Request.Method == "GET" && c.Query("data") == "1";
        if (_question) _volumes = [.. DockerApp.Machine.OverviewBuild.VolumesOf(_name, machine.Current.Storage).Select(v => v.Name)];
        if (c.Request.Method == "GET" && (!_question || _volumes.Count == 0)) c.Redirect("/stacks/" + Uri.EscapeDataString(_name));
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var name = c.Route("name") ?? "";
        var result = form.Get("do") == "data" ? await c.Run(uninstallData, new AppName(name)) : await c.Run(uninstall, new AppName(name));
        return result.Ok ? PageResult.Redirect("/installs/" + result.Value.Id, "install.started") : Failed(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var back = "/stacks/" + Uri.EscapeDataString(_name);
        if (!_question) { ActionFailed.Define(page, _name, back, Form.Problem); return; }
        page.Title("sk.act.uninstall_data").Back(back).Layout("narrow stack");
        page.Add(new ProblemNotice(Form.Problem));
        page.Add(new Card("uninstall_data.what",
            new El(Tag.P, new Say("uninstall_data.text", ("name", _name))),
            new El(Tag.Ul, [.. _volumes.Select(v => (IComponent)new El(Tag.Li, new Text(v)).Class("mono"))]).Class("mini-list"),
            new El(Tag.P, new T("uninstall_data.copy")).Class("quiet"),
            new Form(back + "/uninstall", new HiddenField("do", "data")) { Id = "uninstall-data" }));
        page.Add(new ActionBar(null, null, new LinkButton(back, "common.cancel", ButtonKind.Quiet) { IconName = "x" }, new Button("uninstall_data.go", ButtonKind.Primary) { FormId = "uninstall-data", IconName = "trash" }) { Pill = true });
    }
}

/// <summary>Renews an installed app from the catalog (decision 79, 165: no question; the next version of its stack is made and rolled out, the database and the volumes stay). The post starts the job and leads to its page. A get leads to the catalog.</summary>
[Page("/install/{app}/replace", "docker.write", MaxBody = 4096)]
public sealed class ReinstallPage(StartInstall start) : Page
{
    private string _app = "";

    public override ValueTask Load(PageContext c)
    {
        _app = c.Route("app") ?? "";
        if (c.Request.Method == "GET") c.Redirect("/install");
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(start, new InstallInput(c.Route("app") ?? "", null, null, null, false, Replace: true));
        return result.Ok ? PageResult.Redirect("/installs/" + result.Value.Id, "install.started") : Failed(result.Error!);
    }

    public override void Define(PageBody page) => ActionFailed.Define(page, _app, "/install", Form.Problem);
}
