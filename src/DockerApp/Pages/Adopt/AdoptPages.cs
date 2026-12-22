using Base.Core;
using Base.Service;
using Base.Ui;
using DockerApp.Machine;
using DockerApp.Stacks;
using static DockerApp.Databases.Answers;

namespace DockerApp.Adopt;

/// <summary>The bodies of the take-over pages (written from the same data as the pages; classes of the kit and of <c>Assets/app.css</c> only).</summary>
internal static class AdoptBodies
{
    public static string KindKey(string kind) => kind switch { "family" => "kind.family", "core" => "kind.core", _ => "kind.foreign" };

    /// <summary>Where the file was found, or that it was rebuilt: a path in words of the host for a file, a tag for the rest.</summary>
    public static IComponent Where(AdoptSource s) =>
        s.Rebuilt ? new Base.Ui.StateTag("warn") { TextKey = "adopt.rebuilt", Icon = "alert" }
            : new El(Tag.Span, new Text(s.Root!.TrimEnd('/') + (s.Relative is { Length: > 0 } r ? "/" + r : ""))).Class("mono");

    /// <summary>What the check said, as one tag: it passes, it has things to look at, a rule refuses, or it could not be checked.</summary>
    public static StackTag Verdict(AdoptRow r) =>
        r.Refusals > 0 ? new("danger", "adopt.check.refused", "alert", r.Refusals)
        : r.Blocked ? new("danger", "adopt.check.blocked", "alert")
        : r.Warnings > 0 ? new("warn", "adopt.check.warnings", "alert", r.Warnings)
        : new("ok", "adopt.check.ok", "check-circle");

    private static readonly Column<AdoptRow>[] Columns =
    [
        new("col.name", static (ref Html h, AdoptRow r) => h.Text(r.Name)) { Link = static (ref Html h, AdoptRow r) => h.Set(Attr.Href, "/adopt/" + r.Name), Width = ColumnWidth.Medium },
        new("col.containers", static (ref Html h, AdoptRow r) => new Counted("machine.n_containers", r.Containers).Write(ref h)) { End = true, Width = ColumnWidth.Narrow },
        new("col.state", static (ref Html h, AdoptRow r) => StackTags.Write(ref h, r.Tag)) { State = true },
        new("adopt.col.found", static (ref Html h, AdoptRow r) => Where(r.Source).Write(ref h)) { OwnLine = true },
        new("adopt.col.check", static (ref Html h, AdoptRow r) => StackTags.Write(ref h, Verdict(r))) { State = true, PhoneHide = true },
        new("table.actions", static (ref Html h, AdoptRow r) => new LinkButton("/adopt/" + r.Name, "adopt.see", ButtonKind.Tonal) { IconName = "right", Mini = true }.Write(ref h)) { End = true, PhoneHide = true, Width = ColumnWidth.Medium },
    ];

    public static IComponent List(AdoptList list)
    {
        var body = new Sequence();
        if (list.Error is { } e) body.Add(new Notice("danger", new T(Display.ErrorKey(e))));
        if (list.Rows.Count == 0)
        {
            if (list.Error is null) body.Add(new EmptyState(Ic.Check, "adopt.none", "adopt.none.text"));
            return body;
        }
        body.Add(new Table<AdoptRow>(list.Rows, Columns, "adopt.none")
        {
            LabelKey = "adopt.label", Explorer = true, Key = "adopt-list",
            Head = new El(Tag.B, new Say("adopt.found", ("n", list.Rows.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)))),
        });
        return body;
    }

    /// <summary>One finding of the check. A refusal that an exception could allow carries the button "Allow as an exception" when <paramref name="grantFor"/> names the stack (slice 3c, DECISIONS 71); one that an exception already allows says so.</summary>
    internal static IComponent Finding(Finding f, string kind, string? grantFor, string from = "adopt")
    {
        IComponent detail = f.Needs is { } n ? new El(Tag.Div, new Text(n.WithImage)).Class("mono").Class("quiet") : new Text("");
        IComponent? allow = kind == "d" && f.Needs is { } need && grantFor is not null ? new LinkButton(DockerApp.Exceptions.ExceptionBodies.AskAddress(grantFor, need, from), "exceptions.allow", ButtonKind.Tonal) { IconName = "check" } : null;
        var text = new El(Tag.Div, new El(Tag.B, new Text(f.Where.Replace(':', ' '))), new Text(" "), new T(kind == "a" ? "adopt.allowed_by" : "compose." + f.Family), detail).Class("t");
        return new El(Tag.Li, new Icon(kind == "d" ? "alert" : kind == "a" ? "check-circle" : "info"), allow is not null ? new El(Tag.Div, text, allow).Class("exc-find") : text).Class(kind);
    }

    public static IComponent Check(AdoptDetail d, string? grantFor = null)
    {
        var panel = new El(Tag.Section, new El(Tag.Div, new El(Tag.Span, new T("adopt.check"))).Class("dk-dpanel-h")).Class("panel");
        foreach (var b in d.Blockers) panel.Add(new El(Tag.P, new Icon("alert"), new T("adopt.blocker." + b)).Class("quiet").Class("dk-bad"));
        if (d.Refusals.Count + d.Warnings.Count + d.Allowed.Count == 0 && d.Blockers.Count == 0) panel.Add(new QuietLine("check-circle", new T("adopt.check.none")));
        if (d.Refusals.Count + d.Warnings.Count + d.Allowed.Count > 0)
            panel.Add(new El(Tag.Ul, [.. d.Refusals.Select(f => Finding(f, "d", grantFor)), .. d.Allowed.Select(f => Finding(f, "a", null)), .. d.Warnings.Select(f => Finding(f, "w", null))]).Class("mini-list").Class("ml-find"));
        foreach (var n in d.Notes) panel.Add(new QuietLine("info", n.Where is { } w ? new TWith("adopt.note." + n.Code, "service", w) : new T("adopt.note." + n.Code)));
        if (d.NeedValues.Count > 0) panel.Add(new QuietLine("info", new TWith(d.Row.Source.Rebuilt ? "adopt.need_values_rebuilt" : "adopt.need_values", "names", string.Join(", ", d.NeedValues))));
        if (d.EnvCount > 0) panel.Add(new QuietLine("lock", new Say("adopt.env_found", ("n", d.EnvCount.ToString(System.Globalization.CultureInfo.InvariantCulture)))));
        return panel;
    }
}

/// <summary>
/// The stacks that run on the machine but are not the app's yet (slice 2, DECISIONS 59, 68): where each one's file was found (a folder the machine mounts read only, or "rebuilt" from what runs), its state and what the check says. A link to look
/// at each one and take it over. One service reads the page. Nothing is taken over from here.
/// </summary>
[Page("/adopt", "docker.read")]
public sealed class AdoptPage(ListAdoptable read) : Page
{
    private AdoptList _list = new(null, []);
    private bool _canWrite;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _list = result.Value;
    }

    public override void Define(PageBody page)
    {
        page.Title("adopt.title").Sub("adopt.sub").Back("/stacks");
        page.Add(new Notice("info", new T("adopt.intro")));
        if (_canWrite && _list.Rows.Count > 0) page.Add(new ActionBar(null, null, new LinkButton("/adopt/all", "adopt.all", ButtonKind.Primary) { IconName = "check" }) { Pill = true, InHeadWide = true });
        page.Add(AdoptBodies.List(_list));
    }
}

/// <summary>
/// One stack that runs and is not the app's yet: the file as it was found (read only, with line numbers) or as it was rebuilt, what the check says, the kind (with a proposal) and a note, and the button that takes it over. A refusal of the check or a
/// blocker takes the button away. The post takes over what was shown (its fingerprint travels with the form) and leads to the stack's page; no script is needed. Nothing is started, stopped or redeployed.
/// </summary>
// a file shown whole is up to 700 lines: more than the default 100 kB of HTML
[Page("/adopt/{name}", "docker.read", MaxBody = 4096), Budget(Kb = 250)]
public sealed class AdoptOnePage(ReadAdoptable read, AdoptStackByPerson adopt) : Page
{
    private AdoptDetail? _detail;
    private bool _canWrite;
    private string _name = "";

    public override async ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        _canWrite = c.Allows("docker.write");
        var result = await c.Run(read, new AdoptName(_name));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _detail = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(adopt, new AdoptInput(c.Route("name") ?? "", form.Get("kind"), form.Get("note"), form.Get("seen"), form.Get("with") == "1"));
        return result.Ok ? PageResult.Redirect("/stacks/" + result.Value.Name, "adopt.done") : Failed(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var d = _detail!;
        page.TitleOf(_name).Sub("adopt.one_sub").Back("/adopt");
        page.Add(new ProblemNotice(Form.Problem));
        var head = new El(Tag.Div, new El(Tag.Span, new TWith("adopt.file_of", "name", _name), new Text(" · "), AdoptBodies.Where(d.Row.Source)), new El(Tag.Span).Class("grow"), StackTags.Of(d.Row.Tag)).Class("dk-dpanel-h");
        var file = d.Compose.Length == 0
            ? new El(Tag.P, new T("adopt.no_file")).Class("quiet")
            : (IComponent)new CodeBox(d.Compose, "adopt.file_label");
        var main = new El(Tag.Div, new El(Tag.Section, head, file).Class("panel")).Class("stack");

        var side = new El(Tag.Div, AdoptBodies.Check(d, _canWrite ? _name : null)).Class("stack").Class("dk-first");
        // decision 80: when every refusal can be allowed by an exception (and nothing else blocks), one click grants them all and takes the stack over; the sentences say what the stack may do then
        var needs = d.Refusals.Select(f => f.Needs).ToList();
        var oneClick = d.Blockers.Count == 0 && needs.Count > 0 && needs.All(n => n is not null);
        if (_canWrite && (!d.Row.Blocked || oneClick))
        {
            var grants = oneClick ? needs.Select(n => n!).DistinctBy(n => n.Short).ToList() : [];
            var take = oneClick ? "adopt.take_with" : "adopt.take";
            side.Add(new El(Tag.Section,
                new El(Tag.Div, new El(Tag.Span, new T("adopt.decide"))).Class("dk-dpanel-h"),
                new El(Tag.Div,
                    new Form("/adopt/" + _name, [
                        new HiddenField("seen", d.Seen),
                        .. oneClick ? new IComponent[] { new HiddenField("with", "1"), new El(Tag.P, new T("adopt.with_intro")), new El(Tag.Ul, [.. grants.Select(g => (IComponent)new El(Tag.Li, DockerApp.Exceptions.ExceptionBodies.Sentence(g)))]) } : [],
                        new FormSelect("kind", "adopt.kind", Form, [new("foreign", "kind.foreign"), new("family", "kind.family"), new("core", "kind.core")], d.Row.Kind).Hint("adopt.kind_hint"),
                        new FormControl("note", "adopt.note", Form, maxLength: 500).Hint("adopt.note_hint")]) { Id = "adopt-one" },
                    new El(Tag.P, new T("adopt.way_back")).Class("field-hint")).Class("dk-pad")).Class("panel").Class("dk-decide"));
        }
        else if (d.Row.Blocked) side.Add(new Notice("danger", new T("adopt.cannot")));
        page.Add(new El(Tag.Div, main, side).Class("dk-grid"));
        if (_canWrite && (!d.Row.Blocked || oneClick)) page.Add(new ActionBar(null, null, new Button(oneClick ? "adopt.take_with" : "adopt.take", ButtonKind.Primary) { FormId = "adopt-one", IconName = "check" }) { Pill = true });
    }
}

/// <summary>
/// "Take over all" (decision 81): the confirm page lists every stack that would be taken over with the exceptions it would be granted, and separately the ones left out with the reason. One button takes them over one by one through the one-click
/// take-over of decision 80 (each its own transaction, one failing does not stop the others, each with the fingerprint shown here) and the answer is the result list. Works without script; a person in the browser only.
/// </summary>
[Page("/adopt/all", "docker.write", MaxBody = 16384)]
public sealed class AdoptAllPage(ReadAdoptAll read, AdoptStackByPerson adopt) : Page
{
    private AdoptAllPlan _plan = new(null, [], []);
    private IReadOnlyList<AdoptAllOutcome>? _done;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _plan = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var plan = await c.Run(read, default);
        if (!plan.Ok) return Failed(plan.Error!);
        var outcomes = new List<AdoptAllOutcome>();
        foreach (var item in plan.Value.Items)
        {
            // only what the owner was shown (a stack that came later waits for the next look), and only with the fingerprint that was shown
            if (form.Get("seen_" + item.Name) is not { Length: 32 } seen) continue;
            var one = await c.Run(adopt, new AdoptInput(item.Name, item.Kind, "", seen, true, MachineFresh: true));
            outcomes.Add(new AdoptAllOutcome(item.Name, one.Ok ? null : one.Error!.Code));
        }
        _done = outcomes;
        return PageResult.Render();
    }

    public override void Define(PageBody page)
    {
        page.Title("adopt.all").Sub("adopt.all.sub").Back("/adopt");
        page.Add(new ProblemNotice(Form.Problem));
        if (_done is { } done)
        {
            var ok = done.Count(o => o.Code is null);
            page.Add(new Notice(ok == done.Count ? "ok" : "warn", new Say("adopt.all.result", ("ok", Num(ok)), ("n", Num(done.Count)))));
            page.Add(Panel("adopt.all.results", [.. done.Select(o => (IComponent)new El(Tag.Li, new Icon(o.Code is null ? "check-circle" : "alert"),
                new El(Tag.Div, new El(Tag.B, new Text(o.Name)), new Text(" "), o.Code is null ? new T("adopt.all.taken") : new T("err." + o.Code)).Class("t")).Class(o.Code is null ? "a" : "d"))]));
            page.Add(new ActionBar(null, null, new LinkButton("/stacks", "adopt.all.to_stacks", ButtonKind.Primary) { IconName = Ic.Right }) { Pill = true });
            return;
        }
        if (_plan.Error is { } e) page.Add(new Notice("danger", new T(Display.ErrorKey(e))));
        if (_plan.Items.Count == 0)
            page.Add(new EmptyState(Ic.Check, "adopt.all.none", "adopt.all.none.text"));
        else
        {
            page.Add(new Notice("info", new T("adopt.all.intro")));
            page.Add(Panel(null, [.. _plan.Items.Select(i => (IComponent)new El(Tag.Li, new Icon("check-circle"),
                new El(Tag.Div, new El(Tag.B, new Text(i.Name)), new Text(" "), new T(AdoptBodies.KindKey(i.Kind)),
                    i.Grants.Count == 0 ? new El(Tag.Div, new T("adopt.all.no_grants")).Class("quiet") : new El(Tag.Div, new Text(string.Join(", ", i.Grants))).Class("mono").Class("quiet")).Class("t")).Class("a"))],
                new Say("adopt.all.will", ("n", Num(_plan.Items.Count)))));
            page.Add(new Form("/adopt/all", [
                .. _plan.Items.Select(i => (IComponent)new HiddenField("seen_" + i.Name, i.Seen)),
                new El(Tag.P, new T("adopt.all.confirm_text"))]) { Id = "adopt-all" });
            page.Add(new ActionBar(null, null, new LinkButton("/adopt", "common.cancel", ButtonKind.Quiet) { IconName = "x" }, new Button("adopt.all.go", ButtonKind.Primary) { FormId = "adopt-all", IconName = "check" }) { Pill = true });
        }
        if (_plan.Left.Count > 0)
            page.Add(Panel(null, [.. _plan.Left.Select(l => (IComponent)new El(Tag.Li, new Icon("info"),
                new El(Tag.Div, new El(Tag.B, new Text(l.Name)), new Text(" "), new T("adopt.all.left." + l.Reason), new Text(" "), new LinkButton("/adopt/" + l.Name, "adopt.see", ButtonKind.Tonal)).Class("t")).Class("w"))],
                new Say("adopt.all.left_head", ("n", Num(_plan.Left.Count)))));
    }

    private static string Num(int n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static IComponent Panel(string? headKey, IComponent[] rows, IComponent? head = null) =>
        new El(Tag.Section, new El(Tag.Div, new El(Tag.Span, head ?? (headKey is null ? new Text("") : new T(headKey)))).Class("dk-dpanel-h"), new El(Tag.Ul, rows).Class("mini-list").Class("ml-find")).Class("panel");
}
