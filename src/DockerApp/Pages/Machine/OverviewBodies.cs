using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// The bodies of the first page, the list of the stacks and the page of one stack, each ONE component made from the same data twice: by the page at load and by the part that its live region asks for again (DECISIONS 36). The look is the
/// agreed one: dense on a wide screen, the kit's two-line rows on a phone (docs/V1-BUILD.md). Words from the texts, values encoded, classes of the kit and of <c>Assets/app.css</c> only.
/// </summary>
public static class OverviewBodies
{
    // ------------------------------------------------------------------ shared

    /// <summary>The notices of a failed look at Docker or at the catalog.</summary>
    public static IEnumerable<IComponent> Problems(string? error, bool haveStacks, CatalogState catalog)
    {
        if (error is { } e && e != "not_read" || error == "not_read" && !haveStacks)
            yield return new Notice(haveStacks ? "warn" : "danger", new T(Display.ErrorKey(error!)), new Text(" "), new T(haveStacks ? "engine.err.stale" : "engine.err.none_yet"));
        if (catalog == CatalogState.Refused) yield return new Notice("warn", new T("machine.catalog_refused"));
    }

    private static string KindKey(string kind) => kind switch { "family" => "kind.family", "core" => "kind.core", _ => "kind.foreign" };

    // ------------------------------------------------------------------ the first page

    /// <summary>
    /// The first page (the owner's words: "an overview of how it runs and what runs badly and where something must be done"): the machine's facts, the counters, two lists side by side (must be done, risky; stacked on a phone), then the load of
    /// the day, the disk by kind and the biggest users (the last things that happened follow as a part of their own). The stacks have their own page.
    /// </summary>
    public static IComponent Overview(OverviewView view, bool canWrite)
    {
        var body = new Sequence();
        foreach (var p in Problems(view.Error, view.Stacks.Count > 0, view.Catalog)) body.Add(p);
        if (view.Stacks.Count == 0)
        {
            if (view.Error is null) body.Add(new EmptyState(Ic.Monitor, "machine.empty", "machine.empty.text"));
            return body;
        }
        var brief = view.Brief ?? Briefing.Empty;
        var dash = new El(Tag.Div).Class("dash");
        dash.Add(new StatusStrip(view.Strip));
        dash.Add(new El(Tag.Div, new EngineLine(view.At, view.Catalog)).Class("table-foot-row"));
        dash.Add(new BriefCounters(brief.Counts));
        dash.Add(new El(Tag.Div, new BriefList("brief.todo.title", "brief.todo.none", brief.Todo, canWrite), new BriefList("brief.risk.title", "brief.risk.none", brief.Risks, canWrite)).Class("dash-two"));
        dash.Add(new El(Tag.H2, new T("brief.load.title")).Class("brief-h"));
        dash.Add(new El(Tag.Div,
            new LoadPanel("load.cpu", LoadUnit.Percent, view.History.GetValueOrDefault(LoadSeries.Cpu)),
            new LoadPanel("load.memory", LoadUnit.Size, view.History.GetValueOrDefault(LoadSeries.Memory)),
            new LoadPanel("load.disk_io", LoadUnit.Rate, view.History.GetValueOrDefault(LoadSeries.DiskIo)),
            new LoadPanel("load.network", LoadUnit.Rate, view.History.GetValueOrDefault(LoadSeries.Network))).Class("dash-low"));
        dash.Add(new El(Tag.Div, new DiskSplitPanel(brief.Disk), new TopPanel("brief.top.cpu", brief.TopCpu, true), new TopPanel("brief.top.ram", brief.TopRam, false)).Class("dash-three"));
        body.Add(dash);
        return body;
    }

    /// <summary>How many stacks run that the app does not keep yet (the family's loose containers are no stack).</summary>
    public static int NotAdopted(IReadOnlyList<StackLine> stacks) => stacks.Count(s => !s.Adopted && s.Name != StackMath.Apps);

    // ------------------------------------------------------------------ one stack

    private static IComponent Panel(string titleKey, params IComponent[] inner) =>
        new El(Tag.Section, [new El(Tag.Div, new El(Tag.Span, new T(titleKey))).Class("dk-dpanel-h"), .. inner]).Class("panel");

    private static El Kv(string keyKey, IComponent value) => KitParts.Kv(new T(keyKey), value);

    private static IComponent Unknown() => new El(Tag.Span, new T("stack.unknown")).Class("rm");

    /// <summary>The facts of a stack in one card, label and value in a row each (zebra, one edge): what kind it is, its state, how many containers, what update waits, its address, its database and its version.</summary>
    private static IComponent StackFacts(StackDetail d)
    {
        var line = d.Line;
        List<El> rows =
        [
            Kv("col.kind", new T(KindKey(line.Kind))),
            Kv("col.state", StackTags.Of(line.Tag)),
            Kv("col.containers", new Written((ref Html h) => { h.Num(line.Running); h.Text(" / "); h.Num(line.Total); return ""; })),
        ];
        if (line.Update is not null) rows.Add(Kv("col.update", new UpdateHint(line.Update)));
        rows.Add(Kv("stack.address", d.Row?.Address is { } a ? new El(Tag.Span, new Text(a)).Class("mono") : Unknown()));
        rows.Add(Kv("stack.database", d.Row?.Database is { } db ? new Text(db) : Unknown()));
        IComponent version = d.Row is { CurrentVersion: { } v } ? new Say("stack.version_n", ("n", v.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            : d.Row is null && d.Stack.Name != StackMath.Apps ? new El(Tag.Span, new T("stack.not_adopted"), new Text(" · "), new El(Tag.A, new T("stack.take_over")).Set(Attr.Href, "/adopt/" + d.Stack.Name))
            : Unknown();
        rows.Add(Kv("stack.version", version));
        return new El(Tag.Section, KitParts.Title(new T("stack.facts")), new El(Tag.Div, [.. rows]).Class("dk-kvs")).Class("card").Class("pad").Class("stack").Class("s");
    }

    /// <summary>The body of the page of a stack, under its tabs: the facts of the stack (and what needs a look, beside them when anything does), its containers with all their columns, and its volumes. The log comes after it, as a deferred part of the page.</summary>
    public static IComponent StackBody(StackDetail d, bool canWrite)
    {
        var body = new Sequence();
        foreach (var p in Problems(d.Error, true, CatalogState.Ok)) body.Add(p);

        var canAct = canWrite && !d.Line.Protected && d.Stack.Name != StackMath.Apps;
        var lines = d.Stack.Containers.Select(c => new ContainerLine(c, d.Stack.Name, Attention.TagOf(c), d.Load.GetValueOrDefault(c.Name), canAct)).ToList();
        var containers = ContainerBodies.Explorer(lines, d.Host, canWrite && canAct, new EmptyState(Ic.Search, "containers.none", "containers.none.text"), null,
            new El(Tag.Div, new El(Tag.B, new T("stack.containers"))).Class("table-bar-head"), null, null, null, false, "stack-containers");
        // what needs a look in this stack, when anything does: the containers that are not in order and what Docker told (slice 7)
        var look = d.Stack.Containers.Select(c => (c, r: Attention.ReasonOf(c))).Where(x => x.r is not null).Select(x => new LookItem(d.Stack.Name, x.c, x.r!.Value)).ToList();
        var hasLook = look.Count > 0 || d.Needs.Count > 0;
        var top = new El(Tag.Div, StackFacts(d)).Class("dk-head-row");
        if (hasLook) top.Add(new LookList(look, d.Needs, canWrite)); else top.Class("solo");
        body.Add(top);
        body.Add(containers);
        if (d.Volumes.Count > 0)
            body.Add(new Table<VolumeSummary>(d.Volumes, VolumeColumns, "stack.volumes")
            {
                LabelKey = "stack.volumes", Explorer = true, Key = "stack-volumes", Head = new El(Tag.Div, new El(Tag.B, new T("stack.volumes"))).Class("table-bar-head"),
            });
        return body;
    }

    // the volumes of a stack: the name leads to the volume's panel on the list of the volumes, the size and the number of its users stand to the right
    private static readonly Column<VolumeSummary>[] VolumeColumns =
    [
        new("col.name", static (ref Html h, VolumeSummary v) => h.Text(v.Name)) { Link = static (ref Html h, VolumeSummary v) => h.Set(Attr.Href, "/volumes?" + TablePanel<VolumeSummary>.Query + "=" + RowIds.Of(ListPanels.VolumePath(v.Name))) },
        new("col.state", static (ref Html h, VolumeSummary v) => { if (v.UseCount == 0) StateTag.Write(ref h, "hidden", "store.unused", null, "pause"); else StateTag.Write(ref h, "ok", "store.in_use"); }),
        new("col.size", static (ref Html h, VolumeSummary v) => { if (v.Size >= 0) h.Text(Fmt.Bytes(ref h, v.Size)); else h.Text("–"); }) { End = true },
        new("col.used_by", static (ref Html h, VolumeSummary v) => { if (v.UseCount >= 0) h.Num(v.UseCount); else h.Text("–"); }) { End = true, PhoneHide = true },
    ];

    /// <summary>The last lines of one container's log, as the part of the page that arrives after it.</summary>
    public static IComponent LogBox(string name, LogsView logs)
    {
        var head = new El(Tag.Div, new El(Tag.Span, new T("stack.logs_of"), new Text(" "), new Text(name))).Class("dk-dpanel-h");
        if (logs.Error is { } error) return new El(Tag.Section, head, new El(Tag.P, new T(Display.ErrorKey(error))).Class("quiet")).Class("panel");
        if (logs.Lines.Count == 0) return new El(Tag.Section, head, new El(Tag.P, new T("container.logs_empty")).Class("quiet")).Class("panel");
        var box = new El(Tag.Div).Class("dk-log");
        foreach (var l in logs.Lines.TakeLast(12)) box.Add(ContainerBodies.Line(l));
        return new El(Tag.Section, head, box).Class("panel");
    }
}
