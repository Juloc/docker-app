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

    /// <summary>The body of the page of a stack, under its tabs: the line of its state, its containers and volumes, and at the side its address, its database and its version. The log comes after it, as a deferred part of the page.</summary>
    public static IComponent StackBody(StackDetail d, bool canWrite)
    {
        var body = new Sequence();
        foreach (var p in Problems(d.Error, true, CatalogState.Ok)) body.Add(p);
        var line = d.Line;
        var sum = new El(Tag.Div, new El(Tag.Span, new T(KindKey(line.Kind))).Class("dk-kind"), StackTags.Of(line.Tag), new El(Tag.Span, new Counted("machine.n_containers", line.Total)).Class("rm"));
        if (line.Update is not null) sum.Add(new UpdateHint(line.Update));
        body.Add(sum.Class("dk-sum"));

        var canAct = canWrite && !d.Line.Protected && d.Stack.Name != StackMath.Apps;
        var lines = d.Stack.Containers.Select(c => new ContainerLine(c, d.Stack.Name, Attention.TagOf(c), d.Load.GetValueOrDefault(c.Name), canAct)).ToList();
        var containers = ContainerBodies.Explorer(lines, d.Host, canWrite && canAct, new EmptyState(Ic.Search, "containers.none", "containers.none.text"), null,
            new El(Tag.Div, new El(Tag.B, new T("stack.containers"))).Class("table-bar-head"), null, null, null, false, "stack-containers");
        var main = new El(Tag.Div).Class("stack");
        // what needs a look in this stack, when anything does: the containers that are not in order and what Docker told (slice 7)
        var look = d.Stack.Containers.Select(c => (c, r: Attention.ReasonOf(c))).Where(x => x.r is not null).Select(x => new LookItem(d.Stack.Name, x.c, x.r!.Value)).ToList();
        if (look.Count > 0 || d.Needs.Count > 0) main.Add(new LookList(look, d.Needs, canWrite));
        main.Add(containers);
        if (d.Volumes.Count > 0)
        {
            DenseCol[] vcols = [new("col.size", Num: true), new("col.used_by", Num: true)];
            main.Add(Panel("stack.volumes", new DenseTable<VolumeSummary>("stack.volumes", "col.name", vcols, d.Volumes, v => new DenseRow(null, new Text(v.Name),
                [new Written((ref Html h) => v.Size >= 0 ? Fmt.Bytes(ref h, v.Size) : "–"), new Text(v.UseCount >= 0 ? v.UseCount.ToString(System.Globalization.CultureInfo.InvariantCulture) : "–")], null, null,
                new Written((ref Html h) => v.Size >= 0 ? Fmt.Bytes(ref h, v.Size) : "–")), actions: false)));
        }
        var side = new El(Tag.Div,
            Panel("stack.address", d.Row?.Address is { } a ? KitParts.Values(Kv("stack.address", new El(Tag.Span, new Text(a)).Class("mono"))) : new El(Tag.P, new T("stack.no_address")).Class("quiet")),
            Panel("stack.database", d.Row?.Database is { } db ? KitParts.Values(Kv("stack.database", new Text(db))) : new El(Tag.P, new T("stack.no_database")).Class("quiet")),
            Panel("stack.version", d.Row is { CurrentVersion: { } v } ? KitParts.Values(Kv("stack.version", new Say("stack.version_n", ("n", v.ToString(System.Globalization.CultureInfo.InvariantCulture)))))
                : d.Row is null && d.Stack.Name != StackMath.Apps ? new El(Tag.P, new Icon("alert"), new T("stack.not_adopted"), new Text(" · "), new El(Tag.A, new T("stack.take_over")).Set(Attr.Href, "/adopt/" + d.Stack.Name)).Class("quiet")
                : new El(Tag.P, new T("stack.not_adopted")).Class("quiet"))).Class("stack");
        body.Add(new El(Tag.Div, main, side).Class("dk-grid"));
        return body;
    }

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
