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

    private static IComponent Dots(params IComponent[] parts)
    {
        var all = new Sequence();
        for (var i = 0; i < parts.Length; i++)
        {
            if (i > 0) all.Add(new Text(" · "));
            all.Add(parts[i]);
        }
        return all;
    }

    private static IComponent Name(StackLine l) => l.Name == StackMath.Apps ? new T("stack.apps") : new Text(l.Name);

    private static string Href(StackLine l) => "/stacks/" + Uri.EscapeDataString(l.Name);

    // the columns of the stacks (UI-17, UI-18): the name leads to the stack's page and is plain text, the state is a tag in words, the numbers stand to the right; on a phone the second line has the state and how many containers run
    private static readonly Column<StackLine>[] StackColumns =
    [
        new("col.name", static (ref Html h, StackLine l) => { if (l.Name == StackMath.Apps) h.T("stack.apps"); else h.Text(l.Name); }) { Link = static (ref Html h, StackLine l) => h.Set(Attr.Href, Href(l)), SortKey = "name" },
        new("col.kind", static (ref Html h, StackLine l) => h.T(KindKey(l.Kind))) { From = ColumnFrom.M, PhoneHide = true, SortKey = "kind" },
        new("col.state", static (ref Html h, StackLine l) => StackTags.Write(ref h, l.Tag)),
        new("col.containers", static (ref Html h, StackLine l) => { h.Num(l.Running); h.Text("/"); h.Num(l.Total); }) { End = true, SortKey = "containers" },
        new("col.cpu", static (ref Html h, StackLine l) => h.Text(Fmt.Percent(ref h, l.Cpu))) { End = true, From = ColumnFrom.M, PhoneHide = true, SortKey = "cpu" },
        new("col.ram", static (ref Html h, StackLine l) => h.Text(Fmt.Bytes(ref h, l.Mem))) { End = true, From = ColumnFrom.M, PhoneHide = true, SortKey = "ram" },
        new("col.update", static (ref Html h, StackLine l) => new UpdateHint(l.Update).Write(ref h)) { From = ColumnFrom.L, PhoneHide = true },
        new("col.address", static (ref Html h, StackLine l) => { if (l.Address is { } a) { h.Open(Tag.Span); h.Class("mono"u8); h.Text(a); h.Close(Tag.Span); } }) { From = ColumnFrom.Xl, PhoneHide = true },
    ];

    public static readonly IReadOnlyDictionary<string, Func<StackLine, IComparable>> StackSorts = new Dictionary<string, Func<StackLine, IComparable>>
    {
        ["name"] = l => l.Name, ["kind"] = l => l.Kind, ["containers"] = l => l.Running, ["cpu"] = l => l.Cpu, ["ram"] = l => l.Mem,
    };

    /// <summary>The names the sort keys of the stacks have.</summary>
    public static readonly IReadOnlyDictionary<string, string> StackSortKeys = StackSorts.Keys.ToDictionary(k => k, k => k);

    private static readonly TableMenu<StackLine> StackMenuRead = new(static l => RowIds.Of(ListPanels.StackPath(l.Name)), MenuItem.Link("row.open", "/go/" + TableMenu<StackLine>.IdMark + "/page", Ic.Eye));

    private static readonly TableMenu<StackLine> StackMenuWrite = new(static l => RowIds.Of(ListPanels.StackPath(l.Name)),
        MenuItem.Link("row.open", "/go/" + TableMenu<StackLine>.IdMark + "/page", Ic.Eye),
        MenuItem.Separator(),
        MenuItem.Link("act.restart", "/go/" + TableMenu<StackLine>.IdMark + "/restart", Ic.Refresh),
        MenuItem.Link("act.stop", "/go/" + TableMenu<StackLine>.IdMark + "/stop", "power"),
        MenuItem.Post("act.start", "/go/" + TableMenu<StackLine>.IdMark + "/start", "bolt"));

    /// <summary>The stacks as the base's explorer table (decision 424): the row's actions in the one "⋯", a click on a row opens its panel, the ticked rows are acted on from the pill. Choosing and the bar are the page's own (<paramref name="head"/>, <paramref name="selection"/>).</summary>
    public static Table<StackLine> StackExplorer(IReadOnlyList<StackLine> stacks, bool canWrite, IComponent empty, Guid? open = null, IComponent? head = null, IComponent? foot = null, TableSort? sort = null, TableSelection<StackLine>? selection = null) => new(stacks, StackColumns, "stacks.none")
    {
        LabelKey = "stacks.label", Explorer = true, Key = "stacks", Head = head, Foot = foot, Sort = sort, Selection = selection, Empty = empty,
        Panel = new TablePanel<StackLine>("/panels/stacks/", "", static l => RowIds.Of(ListPanels.StackPath(l.Name))) { IsOpen = l => RowIds.Of(ListPanels.StackPath(l.Name)) == open },
        RowMenu = canWrite ? StackMenuWrite : StackMenuRead,
    };

    public static TableSelection<StackLine> StackSelection() => new("/bulk/stacks/ask", "t", static (ref Html h, StackLine l) => h.Set(Attr.Value, l.Name),
        new BulkAction("act.restart", "restart", Ic.Refresh), new BulkAction("act.stop", "stop", "power"), new BulkAction("act.start", "start", "bolt")) { Choosable = static l => l.CanAct };

    // ------------------------------------------------------------------ the first page

    public static IComponent Overview(OverviewView view, bool canWrite)
    {
        var body = new Sequence();
        foreach (var p in Problems(view.Error, view.Stacks.Count > 0, view.Catalog)) body.Add(p);
        if (view.Stacks.Count == 0)
        {
            if (view.Error is null) body.Add(new EmptyState(Ic.Monitor, "machine.empty", "machine.empty.text"));
            return body;
        }
        var dash = new El(Tag.Div).Class("dash");
        if (NotAdopted(view.Stacks) is > 0 and var open) dash.Add(AdoptBanner(open));
        dash.Add(new StatusStrip(view.Strip));
        var table = new El(Tag.Section,
            new El(Tag.Div, new El(Tag.Span, new Say("overview.stacks", ("n", view.Stacks.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)))), new El(Tag.Span).Class("grow"), new El(Tag.A, new T("overview.all_stacks")).Set(Attr.Href, "/stacks")).Class("dk-dpanel-h"),
            StackExplorer(view.Stacks, canWrite, new EmptyState(Ic.Search, "stacks.none", "stacks.none.text"), foot: new El(Tag.Div, new EngineLine(view.At, view.Catalog)).Class("table-foot-row"))).Class("ov-list");
        dash.Add(new El(Tag.Div, table, new El(Tag.Div, new LookList(view.Look, view.Needs, canWrite)).Class("col")).Class("dash-main"));
        dash.Add(new El(Tag.Div,
            new LoadPanel("load.cpu", LoadUnit.Percent, view.History.GetValueOrDefault(LoadSeries.Cpu)),
            new LoadPanel("load.memory", LoadUnit.Size, view.History.GetValueOrDefault(LoadSeries.Memory)),
            new LoadPanel("load.disk_io", LoadUnit.Rate, view.History.GetValueOrDefault(LoadSeries.DiskIo)),
            new LoadPanel("load.network", LoadUnit.Rate, view.History.GetValueOrDefault(LoadSeries.Network))).Class("dash-low"));
        body.Add(dash);
        return body;
    }

    /// <summary>How many stacks run that the app does not keep yet (the family's loose containers are no stack).</summary>
    public static int NotAdopted(IReadOnlyList<StackLine> stacks) => stacks.Count(s => !s.Adopted && s.Name != StackMath.Apps);

    /// <summary>The slim banner of the first page: stacks were found that are not taken over, and where to take them over (slice 2, decision 59).</summary>
    private static IComponent AdoptBanner(int n) =>
        new El(Tag.Div, new Icon("alert"), new El(Tag.Div, new Say("adopt.banner", ("n", n.ToString(System.Globalization.CultureInfo.InvariantCulture)))).Class("notice-text"),
            new LinkButton("/adopt", "adopt.take", ButtonKind.Primary)).Class("notice").Class("warn").Class("slim").Set(Attr.Role, "note");

    // ------------------------------------------------------------------ the list of the stacks

    /// <summary>The chips of the kinds, with how many stacks each holds (for the word searched), and the one chosen.</summary>
    public static IComponent KindChips(OverviewView all, IReadOnlyList<StackLine> shown, string? kind, string? query)
    {
        string Href(string? k) => Chips.Pick("/stacks", "f", k) + (string.IsNullOrWhiteSpace(query) ? "" : (k is null ? "?" : "&") + "q=" + Uri.EscapeDataString(query.Trim()));
        var chips = new List<CountChip>
        {
            new(Href(null), "chip.all", all.Stacks.Count, kind is null),
            new(Href("family"), "kind.family", all.Stacks.Count(s => s.Kind == "family"), kind == "family"),
            new(Href("foreign"), "kind.foreign", all.Stacks.Count(s => s.Kind == "foreign"), kind == "foreign"),
            new(Href("core"), "kind.core", all.Stacks.Count(s => s.Kind == "core"), kind == "core"),
        };
        // the stacks that run but are not taken over: a chip that leads to the page that takes them over (slice 2)
        if (NotAdopted(all.Stacks) is > 0 and var open) chips.Add(new CountChip("/adopt", "chip.not_adopted", open, false));
        return new FilterChips("stacks.filter", [.. chips]);
    }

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
