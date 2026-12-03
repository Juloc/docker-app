using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// The pieces of the pages "what runs", "a stack" and "a container" that follow the machine live. Each is ONE component made from the same data twice: by the page at load, and by the part that the live region asks for again when the
/// numbers or states change (DECISIONS 36). Words from the texts, values encoded, classes of the kit only.
/// </summary>
public static class MachineBodies
{
    private static IComponent Words(string key) => new T(key);

    /// <summary>The share of the machine's CPU of a load, and its memory against the machine's: the two bars of a row.</summary>
    private static IComponent[] RowBars(ContainerLoad load, HostLoad? host) =>
        [LoadMeter.Percent("load.cpu", StackMath.CpuShare(load, host)), LoadMeter.Amount("load.memory", load.MemUsed, host?.MemTotal ?? Math.Max(load.MemLimit, load.MemUsed))];

    private static IEnumerable<IComponent> Problems(MachineView view)
    {
        if (view.Error is { } error)
            yield return new Notice(view.Stacks.Count == 0 ? "danger" : "warn", new T(Display.ErrorKey(error)), new Text(" "), new T(view.Stacks.Count == 0 ? "filter.err.none_yet" : "filter.err.stale"));
        if (view.Catalog == CatalogState.Refused) yield return new Notice("warn", new T("machine.catalog_refused"));
    }

    // ------------------------------------------------------------------ what runs

    /// <summary>The whole body of the first page: the trio of numbers, the chips, the stacks with their load, the load of the machine and what needs a look.</summary>
    public static IComponent Overview(MachineView view, LoadView load, Show show)
    {
        var body = new El(Tag.Div).Class("stack");
        foreach (var p in Problems(view)) body.Add(p);
        if (view.Stacks.Count == 0)
        {
            if (view.Error is null) body.Add(new EmptyState(Ic.Monitor, "machine.empty", "machine.empty.text"));
            return body;
        }
        var counts = StackMath.Counts(view.Stacks.SelectMany(s => s.Containers));
        body.Add(KitParts.Hero(new T("machine.hero"), new NumberStrip("machine.numbers", new NumberBox(Ic.Monitor, counts.All, "machine.n.all"), new NumberBox(Ic.CheckCircle, counts.All - counts.Look, "machine.n.fine"), new NumberBox(Ic.Alert, counts.Look, "machine.n.look"))));
        body.Add(Chips("/", counts, show));
        var rows = view.Stacks.Where(s => s.Containers.Any(c => StackMath.Matches(c, show))).Select(s => StackRow(s, load)).ToList();
        body.Add(rows.Count == 0 ? new Card(null, new El(Tag.P, new T("machine.none_here")).Class("muted")) : new Card(null, KitParts.List(rows)));
        body.Add(MachineLoad(load));
        var attention = StackMath.NeedAttention(view);
        if (attention.Count > 0)
            body.Add(new Card(null, KitParts.Title(Words("machine.attention")), KitParts.List(attention.Select(c => AttentionRow(c, view)))));
        return body;
    }

    private static FilterChips Chips(string path, (int All, int Running, int Stopped, int Look) counts, Show show) =>
        new("machine.filter", Chip(path, "chip.all", counts.All, show, Show.All), Chip(path, "chip.running", counts.Running, show, Show.Running), Chip(path, "chip.stopped", counts.Stopped, show, Show.Stopped), Chip(path, "chip.look", counts.Look, show, Show.Look));

    private static CountChip Chip(string path, string key, int count, Show current, Show of) => new(Base.Ui.Chips.Pick(path, "f", of == Show.All ? null : StackMath.Word(of)), key, count, current == of);

    private static El StackRow(StackView stack, LoadView load)
    {
        var state = StackMath.StateOf(stack);
        var sum = load.Sum(stack.Name, stack.Containers.Select(c => c.Name));
        var unhealthy = stack.Containers.Count(c => c.Health == "unhealthy");
        var stopped = stack.Containers.Count(c => !c.Running);
        IComponent detail = unhealthy > 0 ? new Counted("machine.n_unhealthy", unhealthy) : StackMath.CatalogOf(stack.Containers) switch
        {
            CatalogKind.Newer => new T("machine.newer_known"),
            CatalogKind.Current when stopped == 0 => new T("machine.image_newest"),
            _ => stopped > 0 ? new Counted("machine.n_stopped", stopped) : new T("machine.running_all"),
        };
        IComponent title = stack.Name == StackMath.Apps ? new T("stack.apps") : new Text(stack.Name);
        var icon = stack.Containers.Count == 1 && StackMath.IconOf(stack.Containers[0]) == "database" ? "database" : "grid";
        return KitParts.Row(icon, state == StackState.Newer ? "f" : state == StackState.Look ? "d" : "", title,
            new El(Tag.Span, new Counted("machine.n_containers", stack.Containers.Count), new Text(" · "), detail), "/stacks/" + stack.Name, false,
            RowBars(sum, load.Host), [new Badge(Display.StackKey(state), Display.StackKind(state))]);
    }

    private static El AttentionRow(ContainerRow c, MachineView view)
    {
        var (key, kind) = Display.Verdict(c);
        var stack = StackMath.FindContainer(view, c.Name)?.Stack.Name ?? "";
        IComponent where = stack == StackMath.Apps ? new T("stack.apps") : new Text(stack);
        return KitParts.Row(c.Fine ? "refresh" : "alert", c.Fine ? "f" : "d", new Text(c.Name),
            new El(Tag.Span, where, new Text(" · "), new T(c.Fine ? "machine.newer_image" : c.Health == "unhealthy" ? "health.unhealthy" : Display.StateKey(c.State))), "/containers/" + c.Name, false, null, [new Badge(key, kind)]);
    }

    /// <summary>The load of the whole machine: processor, memory and the disk Docker lives on, and how often it is looked at.</summary>
    public static IComponent MachineLoad(LoadView load)
    {
        if (load.Host is not { } host) return new Card(null, KitParts.Title(Words("machine.load")), new El(Tag.P, new T(load.Error is null ? "load.none" : Display.ErrorKey(load.Error))).Class("muted"));
        var used = load.Containers.Values.Sum(c => c.MemUsed);
        var children = new List<IComponent> { KitParts.Title(Words("machine.load")), LoadMeter.Percent("load.cpu", load.MachineCpu), LoadMeter.AmountOf("load.memory", used, host.MemTotal) };
        if (host.DiskTotal > 0) children.Add(LoadMeter.Percent("load.disk", host.DiskPercent));
        children.Add(KitParts.Quiet(Ic.Clock, new T("load.refresh")));
        return new Card(null, [.. children]);
    }

    // ------------------------------------------------------------------ a stack

    /// <summary>The body of the page of a stack: the chips, its containers, what the stack takes and its images.</summary>
    public static IComponent Stack(StackView stack, LoadView load, MachineView view, Show show)
    {
        var body = new El(Tag.Div).Class("stack");
        foreach (var p in Problems(view)) body.Add(p);
        body.Add(Chips("/stacks/" + stack.Name, StackMath.Counts(stack.Containers), show));
        var shown = stack.Containers.Where(c => StackMath.Matches(c, show)).ToList();
        body.Add(shown.Count == 0 ? new Card(null, new El(Tag.P, new T("machine.none_here")).Class("muted")) : new Card(null, KitParts.List(shown.Select(c => ContainerLine(c, load)))));
        var sum = load.Sum(stack.Name, stack.Containers.Select(c => c.Name));
        body.Add(new Card(null, KitParts.Title(Words("stack.load")),
            LoadMeter.Percent("load.cpu", StackMath.CpuShare(sum, load.Host)),
            LoadMeter.Amount("load.memory", sum.MemUsed, load.Host?.MemTotal ?? Math.Max(sum.MemUsed, 1)),
            LoadMeter.Rate("load.network", sum.NetIn + sum.NetOut),
            KitParts.Values(KitParts.Kv(Words("stack.catalog"), new T(Display.CatalogKey(StackMath.CatalogOf(stack.Containers))))),
            KitParts.Quiet(Ic.Info, new T("stack.sum_note"))));
        body.Add(new Card(null, KitParts.Title(Words("stack.images")), KitParts.List(stack.Containers.Select(ImageRow))));
        return body;
    }

    private static El ContainerLine(ContainerRow c, LoadView load)
    {
        var mine = load.Of(c.Name);
        var tags = new List<IComponent> { new Badge(Display.StateKey(c.State), Display.StateKind(c)) };
        if (c.Health != "none") tags.Add(new Badge(Display.HealthKey(c.Health), Display.HealthKind(c.Health)));
        return KitParts.Row(StackMath.IconOf(c), c.Fine ? "" : "d", new Text(c.Name),
            new El(Tag.Span, new Text(Display.ShortImage(c.Image)), new Text(" · "), new StartedText(c.Running, c.StartedAt)), "/containers/" + c.Name, false,
            mine is null ? null : [LoadMeter.Percent("load.cpu", StackMath.CpuShare(mine, load.Host))], tags);
    }

    private static El ImageRow(ContainerRow c)
    {
        var fingerprint = c.Fingerprints.Count > 0 ? Display.ShortFingerprint(c.Fingerprints[0]) : null;
        IComponent tag = c.Catalog.Kind switch
        {
            CatalogKind.Newer => new Say("catalog.newer_version", ("version", c.Catalog.Latest ?? "")),
            CatalogKind.Current => new T("catalog.newest"),
            _ => new T("catalog.unknown"),
        };
        var kind = c.Catalog.Kind switch { CatalogKind.Newer => "wait", CatalogKind.Current => "ok", _ => "no" };
        IComponent[]? tags = c.Catalog.Kind is CatalogKind.None ? null : [new El(Tag.Span, tag).Class("badge").Class(kind)];
        return KitParts.Row(null, "", new Text(Display.ShortImage(c.Image)), fingerprint is null ? new T("machine.no_fingerprint") : new Text(fingerprint), null, false, null, tags);
    }

    // ------------------------------------------------------------------ a container

    /// <summary>The live load of one container (four bars and the last ten minutes of its CPU) and its details.</summary>
    public static IComponent Container(ContainerRow c, LoadView load, MachineView view)
    {
        var body = new El(Tag.Div).Class("stack");
        foreach (var p in Problems(view)) body.Add(p);
        var mine = load.Of(c.Name);
        var card = new List<IComponent> { KitParts.Title(Words("container.load")) };
        if (mine is null || !c.Running) card.Add(new El(Tag.P, new T(c.Running ? load.Error is null ? "load.none" : Display.ErrorKey(load.Error) : "container.not_running")).Class("muted"));
        else
        {
            var limit = mine.MemLimit > 0 ? mine.MemLimit : Math.Max(load.Host?.MemTotal ?? 0, mine.MemUsed);
            card.Add(LoadMeter.Percent("load.cpu", StackMath.CpuShare(mine, load.Host)));
            card.Add(LoadMeter.AmountOf("load.memory", mine.MemUsed, limit));
            card.Add(LoadMeter.Traffic("load.network", mine.NetIn, mine.NetOut));
            card.Add(LoadMeter.Disk("load.disk_io", mine.DiskRead, mine.DiskWrite));
            card.Add(KitParts.Title(Words("container.cpu_history")));
            card.Add(new Bars([.. mine.CpuMinutes.Select(v => load.Host is { Cpus: > 0 } x ? Math.Min(100, v / x.Cpus) : v)], "container.cpu_history"));
        }
        body.Add(new Card(null, [.. card]));
        var values = new List<El>
        {
            KitParts.Kv(Words("container.state"), new T(Display.StateKey(c.State))),
            KitParts.Kv(Words("container.health"), new T(Display.HealthKey(c.Health))),
            KitParts.Kv(Words("container.image"), new Text(Display.ShortImage(c.Image))),
            KitParts.Kv(Words("container.fingerprint"), c.Fingerprints.Count > 0 ? new Text(Display.ShortFingerprint(c.Fingerprints[0])) : new T("machine.no_fingerprint")),
            KitParts.Kv(Words("container.catalog"), new T(Display.CatalogKey(c.Catalog.Kind))),
        };
        if (c.StartedAt is { } at) values.Add(KitParts.Kv(Words("container.started"), new Moment(at)));
        if (c.Restarts > 0) values.Add(KitParts.Kv(Words("container.restarts"), new Text(c.Restarts.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        if (!c.Running && c.State == "exited") values.Add(KitParts.Kv(Words("container.exit"), new Text(c.ExitCode.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        body.Add(new Card(null, KitParts.Title(Words("container.details")), KitParts.Values([.. values])));
        return body;
    }

    /// <summary>The log of a container: the last lines, newest at the bottom, and whether they follow live.</summary>
    public static IComponent Logs(LogsView logs)
    {
        var head = new El(Tag.H2, new T("container.logs"), new Text(" "), logs.Live ? new Badge("container.live", "ok") : new Text("")).Class("ct");
        if (logs.Error is { } error) return new Card(null, head, new El(Tag.P, new T(Display.ErrorKey(error))).Class("muted"));
        if (logs.Lines.Count == 0) return new Card(null, head, new El(Tag.P, new T("container.logs_empty")).Class("muted"));
        return new Card(null, head, KitParts.Values([.. logs.Lines.TakeLast(60).Select(l => KitParts.Kv(new Text(Clock(l.Time)), l.Err ? new El(Tag.Strong, new Text(l.Text)) : new Text(l.Text)))]));
    }

    /// <summary>The time of day of a log line ("12:31:44"), cut from Docker's time stamp; a stamp that is not one shows nothing.</summary>
    public static string Clock(string stamp) => stamp.Length >= 19 && stamp[10] == 'T' ? stamp.Substring(11, 8) : "";
}
