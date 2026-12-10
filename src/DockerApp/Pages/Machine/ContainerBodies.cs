using System.Globalization;
using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// The bodies of the list of the containers and of the page of one container, each ONE component made from the same data twice: by the page at load and by the part that its live region asks for again (DECISIONS 36). Dense on a wide
/// screen, the kit's two-line rows on a phone; words from the texts, values encoded, classes of the kit and of <c>Assets/app.css</c> only. Nothing here can write an environment value: the records carry names only (<see cref="ContainerDetails"/>).
/// </summary>
public static class ContainerBodies
{
    private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static IComponent Mono(string text) => new El(Tag.Span, new Text(text)).Class("mono");

    /// <summary>The image as a short name and the start of its fingerprint: <c>todo:1.3.1@3fa9c1d2</c>.</summary>
    public static string ImageText(ContainerRow c)
    {
        var digest = c.Fingerprints.Count > 0 ? c.Fingerprints[0].Replace("sha256:", "") : null;
        return Display.ShortImage(c.Image) + (digest is { Length: > 0 } ? "@" + digest[..Math.Min(8, digest.Length)] : "");
    }

    /// <summary>The ports a container publishes as <c>8080→80</c>, the first few and a count of the rest.</summary>
    public static string PortsText(IReadOnlyList<PortMap>? ports, int show = 3)
    {
        if (ports is not { Count: > 0 }) return "";
        var shown = ports.Take(show).Select(p => (p.HostIp is null ? "" : p.HostIp + ":") + N(p.HostPort) + "→" + N(p.Port) + (p.Proto == "tcp" ? "" : "/" + p.Proto));
        return string.Join(", ", shown) + (ports.Count > show ? " +" + N(ports.Count - show) : "");
    }

    // ------------------------------------------------------------------ the list

    public static IComponent StateChips(ContainersView v, string? state, string? query)
    {
        string Href(string? s) => Chips.Pick("/containers", "f", s) + (string.IsNullOrWhiteSpace(query) ? "" : (s is null ? "?" : "&") + "q=" + Uri.EscapeDataString(query.Trim()));
        return new FilterChips("containers.filter",
            new CountChip(Href(null), "chip.all", v.Counts.All, state is null),
            new CountChip(Href("running"), "chip.running", v.Counts.Running, state == "running"),
            new CountChip(Href("stopped"), "chip.stopped", v.Counts.Stopped, state == "stopped"),
            new CountChip(Href("look"), "chip.look", v.Counts.Look, state == "look"));
    }

    // the columns of the containers (UI-17, UI-18, the owner's C2: more information, in words): the name leads to the container's page; the stack is plain text; the state and the health are tags in words; the widths are in app.css
    // (a column of a table written for this key); the name, the stack, the state, the health and the load stay beside an open panel, the image and the memory from 800 px, the ports from 1000 px, the start from 1200 px
    /// <summary>A container opened from its stack's page says so, so that the way back on its page leads to the stack and not to the list of containers.</summary>
    public const string FromStack = "?from=stack";

    private static Column<ContainerLine>[] Columns(HostLoad? host, bool withStack)
    {
        var columns = new List<Column<ContainerLine>>
        {
            new("col.name", static (ref Html h, ContainerLine l) => h.Text(l.Row.Name)) { Link = (ref Html h, ContainerLine l) => h.Set(Attr.Href, "/containers/" + Uri.EscapeDataString(l.Row.Name) + (withStack ? "" : FromStack)), SortKey = "name" },
        };
        if (withStack) columns.Add(new("col.stack", static (ref Html h, ContainerLine l) => { if (l.Stack == StackMath.Apps) h.T("stack.apps"); else h.Text(l.Stack); }) { SortKey = "stack" });
        columns.Add(new("col.state", static (ref Html h, ContainerLine l) => StackTags.Write(ref h, l.Tag)) { SortKey = "state" });
        columns.Add(new("col.health", static (ref Html h, ContainerLine l) => HealthCell(ref h, l.Row.Health)) { PhoneHide = true });
        columns.Add(new("col.image", static (ref Html h, ContainerLine l) => { h.Open(Tag.Span); h.Class("mono"u8); h.Text(ImageText(l.Row)); h.Close(Tag.Span); }) { From = ColumnFrom.M, PhoneHide = true });
        columns.Add(new("col.ports", static (ref Html h, ContainerLine l) => { if (PortsText(l.Row.Ports, 2) is { Length: > 0 } t) { h.Open(Tag.Span); h.Class("mono"u8); h.Text(t); h.Close(Tag.Span); } else h.Text("–"); }) { From = ColumnFrom.L, PhoneHide = true });
        columns.Add(new("col.cpu", (ref Html h, ContainerLine l) => { if (l.Load is null) h.Text("–"); else h.Text(Fmt.Percent(ref h, StackMath.CpuShare(l.Load, host))); }) { End = true, PhoneHide = true });
        columns.Add(new("col.ram", (ref Html h, ContainerLine l) => { if (l.Load is null) h.Text("–"); else h.Text(Fmt.Bytes(ref h, l.Load.MemUsed)); }) { End = true, From = ColumnFrom.M, PhoneHide = true });
        columns.Add(new("col.uptime", static (ref Html h, ContainerLine l) => { if (l.Row.Running) h.Ago(l.Row.StartedAt ?? default); else h.Text("–"); }) { From = ColumnFrom.Xl, PhoneHide = true });
        return [.. columns];
    }

    /// <summary>The health as a tag in words; a container without a check says so in plain words.</summary>
    private static void HealthCell(ref Html h, string health)
    {
        switch (health)
        {
            case "healthy": StateTag.Write(ref h, "ok", "health.healthy", null, "check-circle"); break;
            case "unhealthy": StateTag.Write(ref h, "blocked", "health.unhealthy", null, "alert"); break;
            case "starting": StateTag.Write(ref h, "warn", "health.starting", null, "refresh"); break;
            default: h.T("health.none"); break;
        }
    }

    public static readonly IReadOnlyDictionary<string, Func<ContainerLine, IComparable>> Sorts = new Dictionary<string, Func<ContainerLine, IComparable>>
    {
        ["name"] = l => l.Row.Name, ["stack"] = l => l.Stack, ["state"] = l => l.Row.State,
    };

    public static readonly IReadOnlyDictionary<string, string> SortKeys = Sorts.Keys.ToDictionary(k => k, k => k);

    private static string Go(string what) => "/go/" + TableMenu<ContainerLine>.IdMark + "/" + what;

    private static readonly TableMenu<ContainerLine> MenuRead = new(static l => RowIds.Of(ListPanels.ContainerPath(l.Row.Name)), MenuItem.Link("row.open", Go("page"), Ic.Eye), MenuItem.Link("container.tab_logs", Go("logs"), "list"));

    private static readonly TableMenu<ContainerLine> MenuWrite = new(static l => RowIds.Of(ListPanels.ContainerPath(l.Row.Name)),
        MenuItem.Link("row.open", Go("page"), Ic.Eye), MenuItem.Link("container.tab_logs", Go("logs"), "list"),
        MenuItem.Separator(),
        MenuItem.Link("act.restart", Go("restart"), Ic.Refresh), MenuItem.Link("act.stop", Go("stop"), "power"), MenuItem.Post("act.start", Go("start"), "bolt"),
        MenuItem.Separator(),
        MenuItem.Link("act.remove", Go("remove"), Ic.Trash, danger: true));

    public static TableSelection<ContainerLine> Selection() => new("/bulk/containers/ask", "t", static (ref Html h, ContainerLine l) => h.Set(Attr.Value, l.Row.Name),
        new BulkAction("act.restart", "restart", Ic.Refresh), new BulkAction("act.stop", "stop", "power"), new BulkAction("act.start", "start", "bolt")) { Choosable = static l => l.CanAct };

    /// <summary>The containers as the base's explorer table (decision 424).</summary>
    public static IComponent Explorer(ContainersView v, bool canWrite, IComponent empty, Guid? open, IComponent head, IComponent foot, TableSort sort, TableSelection<ContainerLine>? selection) =>
        Explorer(v.Lines, v.Host, canWrite, empty, open, head, foot, sort, selection, true, "containers");

    /// <summary>The same table for the containers of one stack (no stack column), under its own key.</summary>
    public static IComponent Explorer(IReadOnlyList<ContainerLine> lines, HostLoad? host, bool canWrite, IComponent empty, Guid? open, IComponent? head, IComponent? foot, TableSort? sort, TableSelection<ContainerLine>? selection, bool withStack, string key)
    {
        return new Table<ContainerLine>(lines, Columns(host, withStack), "containers.none")
        {
            LabelKey = "containers.label", Explorer = true, Key = key, Head = head, Foot = foot, Sort = sort, Selection = selection, Empty = empty,
            Panel = new TablePanel<ContainerLine>("/panels/containers/", "", static l => RowIds.Of(ListPanels.ContainerPath(l.Row.Name))) { IsOpen = l => RowIds.Of(ListPanels.ContainerPath(l.Row.Name)) == open },
            RowMenu = canWrite ? MenuWrite : MenuRead,
        };
    }

    private static IComponent StackLink(string stack) =>
        new El(Tag.A, stack == StackMath.Apps ? new T("stack.apps") : new Text(stack)).Set(Attr.Href, "/stacks/" + stack);

    // ------------------------------------------------------------------ the page of one container

    private static El Kv(string keyKey, IComponent value) => KitParts.Kv(new T(keyKey), value);

    /// <summary>Lines of values in a panel: label at the left, value at the right, every second one tinted (no box of their own).</summary>
    private static IComponent Rows(IEnumerable<El> lines) => new El(Tag.Div, [.. lines]).Class("dk-kvs");

    private static IComponent Dash() => new Text("–");

    /// <summary>The facts at the side: state, health, stack, image, fingerprint, start, restarts, and the load of the moment as two meters. Follows the machine live.</summary>
    public static IComponent Facts(ContainerPageView p)
    {
        var c = p.Row;
        var lines = new List<El>
        {
            Kv("container.state", StackTags.Of(p.Tag)),
            Kv("container.health", c.Health == "none" ? new T("health.none") : StackTags.Of(c.Health == "healthy" ? new StackTag("ok", "health.healthy", "check-circle") : c.Health == "unhealthy" ? new StackTag("danger", "health.unhealthy", "alert") : new StackTag("warn", "health.starting", "refresh"))),
            Kv("container.stack", StackLink(p.Stack)),
            Kv("container.image", Mono(Display.ShortImage(c.Image))),
            Kv("container.fingerprint", c.Fingerprints.Count > 0 ? Mono(Display.ShortFingerprint(c.Fingerprints[0])) : new T("machine.no_fingerprint")),
            Kv("container.catalog", new T(Display.CatalogKey(c.Catalog.Kind))),
        };
        if (c.StartedAt is { } at && c.Running) lines.Add(Kv("container.started", new AgoText(at)));
        if (p.Details?.CreatedAt is { } created && MachineBuild.Time(created) is { } madeAt) lines.Add(Kv("container.created", new AgoText(madeAt)));
        lines.Add(Kv("container.restarts", new Text(N(c.Restarts))));
        if (!c.Running && c.State == "exited") lines.Add(Kv("container.exit", new Text(N(c.ExitCode))));
        if (PortsText(c.Ports) is { Length: > 0 } ports) lines.Add(Kv("container.ports", Mono(ports)));
        foreach (var v in p.Volumes)
            lines.Add(Kv("container.volume", new El(Tag.Span, new Text(v.Name), new Text(" · "), new Written((ref Html h) => v.Size >= 0 ? Fmt.Bytes(ref h, v.Size) : "–"))));
        var card = new List<IComponent> { KitParts.Title(new T("container.facts")) };
        card.Add(Rows(lines));
        if (p.Load is { } load && c.Running)
        {
            var limit = load.MemLimit > 0 ? load.MemLimit : Math.Max(p.Host?.MemTotal ?? 0, load.MemUsed);
            card.Add(LoadMeter.Percent("load.cpu", StackMath.CpuShare(load, p.Host)));
            card.Add(LoadMeter.AmountOf("load.memory", load.MemUsed, limit));
        }
        return new El(Tag.Section, [.. card]).Class("card").Class("pad").Class("stack").Class("s");
    }

    /// <summary>The tab Load: the four numbers of the moment and the last ten minutes of the processor. The history lives in memory and starts again with the app (see the text under it).</summary>
    public static IComponent LoadTab(ContainerPageView p)
    {
        var body = new Sequence();
        var card = new List<IComponent> { KitParts.Title(new T("container.load")) };
        if (p.Load is not { } mine || !p.Row.Running)
            card.Add(new El(Tag.P, new T(p.Row.Running ? p.LoadError is null or "not_read" ? "load.none" : Display.ErrorKey(p.LoadError) : "container.not_running")).Class("muted"));
        else
        {
            var limit = mine.MemLimit > 0 ? mine.MemLimit : Math.Max(p.Host?.MemTotal ?? 0, mine.MemUsed);
            card.Add(LoadMeter.Percent("load.cpu", StackMath.CpuShare(mine, p.Host)));
            card.Add(LoadMeter.AmountOf("load.memory", mine.MemUsed, limit));
            card.Add(LoadMeter.Traffic("load.network", mine.NetIn, mine.NetOut));
            card.Add(LoadMeter.Disk("load.disk_io", mine.DiskRead, mine.DiskWrite));
            card.Add(KitParts.Title(new T("container.cpu_history")));
            card.Add(new Bars([.. mine.CpuMinutes.Select(v => p.Host is { Cpus: > 0 } x ? Math.Min(100, v / x.Cpus) : v)], "container.cpu_history"));
            card.Add(new El(Tag.P, new T("container.history_note")).Class("muted"));
        }
        body.Add(new El(Tag.Section, [.. card]).Class("card").Class("pad").Class("stack").Class("s"));
        return body;
    }

    private static IComponent Panel(string titleKey, params IComponent[] inner) =>
        new El(Tag.Section, [new El(Tag.Div, new El(Tag.Span, new T(titleKey))).Class("dk-dpanel-h"), .. inner]).Class("panel");

    private static IComponent Quiet(string key) => new El(Tag.P, new T(key)).Class("quiet");

    private static IComponent Fail(string code) => new Notice("warn", new T(Display.ErrorKey(code)));

    private static IComponent MountTable(IReadOnlyList<MountInfo> mounts)
    {
        DenseCol[] columns = [new("col.type"), new("col.source"), new("col.mode")];
        return new DenseTable<MountInfo>("container.mounts", "col.target", columns, mounts, m => new DenseRow(null, Mono(m.Target),
            [new T(m.Kind switch { "volume" => "mount.volume", "bind" => "mount.bind", _ => "mount.tmpfs" }), m.Source is null ? Dash() : Mono(m.Source), new T(m.ReadWrite ? "mount.rw" : "mount.ro")], null,
            new T(m.ReadWrite ? "mount.rw" : "mount.ro"), new Text(m.Source ?? m.Kind)), actions: false);
    }

    private static IComponent NamesTable(string headerKey, string valueKey, IEnumerable<(string Name, string Value)> rows)
    {
        var list = rows.ToList();
        return new DenseTable<(string Name, string Value)>(headerKey, valueKey, [new("col.value")], list, r => new DenseRow(null, Mono(r.Name), [Mono(r.Value)], null, null, Mono(r.Value)), actions: false);
    }

    /// <summary>The tab Overview: where the container is reachable and what it is attached to (ports, networks, mounts, the labels of Compose).</summary>
    public static IComponent OverviewTab(ContainerPageView p)
    {
        var body = new Sequence();
        if (p.DetailsError is { } error) { body.Add(Fail(error)); return body; }
        if (p.Details is not { } d) return body;
        var stack = new El(Tag.Div).Class("stack");
        stack.Add(Panel("container.ports", d.Ports.Count == 0 ? Quiet("container.no_ports")
            : NamesTable("container.ports", "col.host_port", d.Ports.Select(x => ((x.HostIp is null ? "" : x.HostIp + ":") + N(x.HostPort), N(x.Port) + "/" + x.Proto)))));
        stack.Add(Panel("container.networks", d.Networks.Count == 0 ? Quiet("container.no_networks") : NamesTable("container.networks", "col.name", d.Networks.Select(n => (n.Name, n.Address ?? "")))));
        stack.Add(Panel("container.mounts", d.Mounts.Count == 0 ? Quiet("container.no_mounts") : MountTable(d.Mounts)));
        if (d.ComposeLabels.Count > 0) stack.Add(Panel("container.labels", NamesTable("container.labels", "col.name", d.ComposeLabels.Select(l => (l.Key.Replace("com.docker.compose.", ""), l.Value)))));
        body.Add(stack);
        return body;
    }

    /// <summary>The tab Settings: what the container was started with. Every value of the environment is dots; the names only are known to the app, a value never reaches this page.</summary>
    public static IComponent SettingsTab(ContainerPageView p)
    {
        var body = new Sequence();
        if (p.DetailsError is { } error) { body.Add(Fail(error)); return body; }
        if (p.Details is not { } d) return body;
        var stack = new El(Tag.Div).Class("stack");

        var env = new El(Tag.Div).Class("dk-kvs");
        foreach (var name in d.EnvNames) env.Add(KitParts.Kv(Mono(name), new Text("••••••••")));
        stack.Add(Panel("container.env", d.EnvNames.Count == 0 ? Quiet("container.no_env") : env, new El(Tag.P, new T("container.env_hint")).Class("field-hint")));

        var run = new List<El>
        {
            Kv("container.restart_policy", d.RestartPolicy is { Length: > 0 } rp && rp != "no" ? new Text(rp) : new T("container.restart_none")),
            Kv("container.network_mode", d.NetworkMode is { } nm ? Mono(nm) : Dash()),
            Kv("container.user", d.User is { Length: > 0 } u ? Mono(u) : new T("container.user_default")),
            Kv("container.privileged", new T(d.Privileged ? "container.yes" : "container.no")),
            Kv("container.cap_add", d.CapAdd.Count > 0 ? Mono(string.Join(", ", d.CapAdd)) : Dash()),
            Kv("container.cap_drop", d.CapDrop.Count > 0 ? Mono(string.Join(", ", d.CapDrop)) : Dash()),
        };
        stack.Add(Panel("container.run", Rows(run)));

        if (d.Health is { } hc)
        {
            var lines = new List<El>();
            if (hc.Command is { } cmd) lines.Add(Kv("container.hc_command", Mono(cmd)));
            if (hc.Interval is { } iv) lines.Add(Kv("container.hc_interval", new Text(iv)));
            if (hc.Timeout is { } to) lines.Add(Kv("container.hc_timeout", new Text(to)));
            if (hc.Retries > 0) lines.Add(Kv("container.hc_retries", new Text(N(hc.Retries))));
            stack.Add(Panel("container.healthcheck", lines.Count > 0 ? Rows(lines) : Quiet("container.no_healthcheck")));
        }
        else stack.Add(Panel("container.healthcheck", Quiet("container.no_healthcheck")));

        stack.Add(Panel("container.mounts", d.Mounts.Count == 0 ? Quiet("container.no_mounts") : MountTable(d.Mounts)));
        body.Add(stack);
        return body;
    }

    // ------------------------------------------------------------------ the log

    /// <summary>The level of a log line as a short word and a class: the error stream is an error; else a word of the line ("ERROR", "WARN") says it; else none.</summary>
    public static (string Class, string Word) Level(LogLine l)
    {
        // a word that programs write for a level (upper case, or level=error, or in brackets); a plain word in a request line ("/errors") is no level
        var t = l.Text;
        if (l.Err || t.Contains("ERROR", StringComparison.Ordinal) || t.Contains("FATAL", StringComparison.Ordinal) || t.Contains("FEHLER", StringComparison.Ordinal) || t.Contains("PANIC", StringComparison.Ordinal)
            || t.Contains("level=error", StringComparison.OrdinalIgnoreCase) || t.Contains("[error]", StringComparison.OrdinalIgnoreCase) || t.Contains("[err]", StringComparison.OrdinalIgnoreCase)) return ("e", "ERROR");
        if (t.Contains("WARN", StringComparison.Ordinal) || t.Contains("level=warn", StringComparison.OrdinalIgnoreCase) || t.Contains("[warn", StringComparison.OrdinalIgnoreCase)) return ("w", "WARN");
        return ("x", "");
    }

    /// <summary>The last lines of a log, the newest on top, in a box of a fixed height (nothing moves when it fills, SHELL-02). Text is encoded; a line is never markup.</summary>
    public static IComponent Log(string name, LogsView logs, string? query)
    {
        var box = new El(Tag.Div).Class("dk-log").Class("mono").Set(Attr.Role, "log");
        if (logs.Error is { } error) { box.Add(new El(Tag.P, new T(Display.ErrorKey(error))).Class("quiet")); return box; }
        if (logs.Lines.Count == 0) { box.Add(new El(Tag.P, new T(string.IsNullOrWhiteSpace(query) ? "container.logs_empty" : "container.logs_no_match")).Class("quiet")); return box; }
        foreach (var l in logs.Lines.Reverse()) box.Add(Line(l));
        return box.Class("tall");
    }

    /// <summary>One line of a log: the time, the level (when the line says one) and the text, which is encoded and never markup.</summary>
    public static IComponent Line(LogLine l)
    {
        var (cls, word) = Level(l);
        return new El(Tag.Div, new El(Tag.Span, new Text(MachineBodies.Clock(l.Time))).Class("dk-lt"), new El(Tag.Span, new Text(word)).Class("dk-lv"), new El(Tag.Span, new Text(l.Text)).Class("dk-lm")).Class("dk-ll").Class(cls);
    }
}
