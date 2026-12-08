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

    /// <summary>The stacks as a dense table. <paramref name="canWrite"/> shows the buttons of a row (restart, stop or start) for a person who may write; they stay out of the core's and of the app's own stacks.</summary>
    public static IComponent StackTable(IReadOnlyList<StackLine> stacks, bool canWrite)
    {
        DenseCol[] columns =
        [
            new("col.kind"), new("col.state"), new("col.containers", Num: true), new("col.cpu", Num: true, PhoneHide: true), new("col.ram", Num: true, PhoneHide: true),
            new("col.update", PhoneHide: true), new("col.address", PhoneHide: true, Wide: true),
        ];
        return new DenseTable<StackLine>("stacks.label", "col.name", columns, stacks, l => Row(l, canWrite), actions: canWrite, tickForm: canWrite ? BulkBar.FormId("stacks") : null);
    }

    private static DenseRow Row(StackLine l, bool canWrite)
    {
        var count = new Text(l.Running + "/" + l.Total);
        IComponent address = l.Address is { } a ? new El(Tag.Span, new Text(a)).Class("mono") : new Text("");
        var mem = new Written((ref Html h) => Fmt.Bytes(ref h, l.Mem));
        var phoneTag = l.Tag.Kind == "ok" && l.Update is not null ? new UpdateHint(l.Update) : (IComponent)StackTags.Of(l.Tag);
        return new DenseRow("/stacks/" + l.Name, Name(l),
            [new El(Tag.Span, new T(KindKey(l.Kind))).Class("dk-kind"), StackTags.Of(l.Tag), count, new Written((ref Html h) => Fmt.Percent(ref h, l.Cpu)), mem, new UpdateHint(l.Update), address],
            l.CanAct && canWrite ? new RowActions("/stacks/" + l.Name, l.Running > 0) : null, phoneTag,
            Dots(new T(KindKey(l.Kind)), new Counted("machine.n_containers", l.Total), new Written((ref Html h) => h.Plain("col.ram") + " " + Fmt.Bytes(ref h, l.Mem))), Tick: l.CanAct && canWrite ? l.Name : null);
    }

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
            canWrite ? BulkBar.For("stacks") : new Text(""),
            StackTable(view.Stacks, canWrite), new EngineLine(view.At, view.Catalog)).Class("panel").Class("table-panel").Class("ov-list").Class("dk-bulk");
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

    /// <summary>The body of the list under its bar: the notices and the table, or the words that nothing fits.</summary>
    public static IComponent StackList(OverviewView view, bool canWrite)
    {
        var body = new Sequence();
        foreach (var p in Problems(view.Error, view.Stacks.Count > 0, view.Catalog)) body.Add(p);
        if (view.Stacks.Count == 0)
        {
            body.Add(view.Error is null ? new EmptyState(Ic.Search, "stacks.none", "stacks.none.text") : new Text(""));
            return body;
        }
        body.Add(StackTable(view.Stacks, canWrite));
        return body;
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

        DenseCol[] columns = [new("col.image"), new("col.state"), new("col.health", PhoneHide: true), new("col.cpu", Num: true, PhoneHide: true), new("col.ram", Num: true, PhoneHide: true)];
        var containers = new DenseTable<ContainerRow>("stack.containers", "col.name", columns, d.Stack.Containers, c => ContainerRowOf(c, d, canWrite), actions: canWrite);
        var main = new El(Tag.Div).Class("stack");
        // what needs a look in this stack, when anything does: the containers that are not in order and what Docker told (slice 7)
        var look = d.Stack.Containers.Select(c => (c, r: Attention.ReasonOf(c))).Where(x => x.r is not null).Select(x => new LookItem(d.Stack.Name, x.c, x.r!.Value)).ToList();
        if (look.Count > 0 || d.Needs.Count > 0) main.Add(new LookList(look, d.Needs, canWrite));
        main.Add(Panel("stack.containers", containers));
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

    private static DenseRow ContainerRowOf(ContainerRow c, StackDetail d, bool canWrite)
    {
        var load = d.Load.GetValueOrDefault(c.Name);
        var tag = Attention.TagOf(c);
        IComponent image = new El(Tag.Span, new Text(Display.ShortImage(c.Image) + (c.Fingerprints.Count > 0 ? "@" + c.Fingerprints[0].Replace("sha256:", "")[..Math.Min(8, c.Fingerprints[0].Replace("sha256:", "").Length)] : ""))).Class("mono");
        IComponent cpu = load is null ? new Text("–") : new Written((ref Html h) => Fmt.Percent(ref h, StackMath.CpuShare(load, d.Host)));
        IComponent mem = load is null ? new Text("–") : new Written((ref Html h) => Fmt.Bytes(ref h, load.MemUsed));
        return new DenseRow("/containers/" + c.Name, new Text(c.Name), [image, StackTags.Of(tag), new T(Display.HealthKey(c.Health)), cpu, mem],
            canWrite && !d.Line.Protected && d.Stack.Name != StackMath.Apps ? new RowActions("/containers/" + c.Name, c.Running, removable: true) : null, StackTags.Of(tag), new Text(Display.ShortImage(c.Image)));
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
