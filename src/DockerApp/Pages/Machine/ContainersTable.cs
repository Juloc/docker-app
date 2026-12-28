using System.Globalization;
using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// The containers as base's explorer table, for the list of all of them and for the overview of one stack: name, badge of the state, stack, CPU, memory, port, image, how long it runs. A row leads to the container's page; the keys stand in
/// fixed places (logs, terminal, restart, stop or start); "⋯" holds the same acts, pause and remove.
/// </summary>
public static class ContainersTable
{
    public static readonly IReadOnlyDictionary<string, Func<ContainerLine, IComparable>> Sorts = new Dictionary<string, Func<ContainerLine, IComparable>>
    {
        ["name"] = l => l.Row.Name, ["state"] = l => l.Tag.TextKey, ["stack"] = l => l.Stack, ["cpu"] = l => l.Load?.Cpu ?? -1, ["ram"] = l => l.Load?.MemUsed ?? -1,
        ["uptime"] = l => l.Row.Running ? l.Row.StartedAt ?? DateTimeOffset.MaxValue : DateTimeOffset.MaxValue,
    };

    public static readonly IReadOnlyDictionary<string, string> SortKeys = Sorts.Keys.ToDictionary(k => k, k => k);

    private static Guid Id(ContainerLine l) => RowIds.Of(ListPanels.ContainerPath(l.Row.Name));

    /// <summary>The values of a row that change while the page is open (the same ids the watcher publishes, <see cref="LiveKeys"/>).</summary>
    public static readonly string[] LiveKeys = ["state", "cpu", "ram", "runtime"];

    /// <summary>The id of a row in the live stream: what the table writes as <c>data-id</c>.</summary>
    public static string LiveId(ContainerLine l) => Id(l).ToString();

    // a cell with nothing to say stays empty (no dash), in the first paint and in the stream
    private static readonly LiveText Empty = new("");

    /// <summary>The words of one live cell, made ONLY here: the table writes them into its row and the watcher publishes the same value (base decision 446).</summary>
    public static LiveText Cell(ref Html h, string col, ContainerLine l, HostLoad? host) => col switch
    {
        "state" => LiveText.Tag(ref h, l.Tag),
        "cpu" => l.Load is null ? Empty : new(Fmt.Percent(ref h, StackMath.CpuShare(l.Load, host))),
        "ram" => l.Load is null ? Empty : new(Fmt.Bytes(ref h, l.Load.MemUsed)),
        "runtime" => ContainerCells.Uptime(l.Row.Running, l.Row.StartedAt, h.Context.Now) is { } up ? new(LiveText.Words(ref h, up.Key, up.N)) : Empty,
        _ => throw new ArgumentOutOfRangeException(nameof(col), col, "not a live column"),
    };

    private static void Port(ref Html h, ContainerRow c, string host)
    {
        var ports = ContainerCells.Published(c.Ports);
        if (ports.Count == 0) return;
        var text = ports[0].HostPort.ToString(CultureInfo.InvariantCulture);
        h.Open(Tag.A); h.Set(Attr.Href, "http://" + host + ":" + text); h.NewTab(); h.Text(text); h.Close(Tag.A);
        if (ports.Count > 1) h.Text(" +" + (ports.Count - 1).ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>The image as <c>name:tag</c> without registry and folder; the whole reference is its title.</summary>
    private static void ImageCell(ref Html h, ContainerRow c)
    {
        if (c.Image is null) return;
        var shown = Display.ShortImage(c.Image);
        h.Open(Tag.Span); h.Set(Attr.Title, c.Image); h.Text(shown[(shown.LastIndexOf('/') + 1)..]); h.Close(Tag.Span);
    }

    private static Column<ContainerLine>[] Columns(HostLoad? host, string address, bool withStack)
    {
        List<Column<ContainerLine>> columns =
        [
            new("col.name", static (ref Html h, ContainerLine l) => Lists.Name(ref h, l.Row.Name)) { Link = (ref Html h, ContainerLine l) => h.Set(Attr.Href, "/containers/" + Uri.EscapeDataString(l.Row.Name) + (withStack ? "" : ContainerBodies.FromStack)), SortKey = "name" },
            new("col.state", (ref Html h, ContainerLine l) => Cell(ref h, "state", l, host).Write(ref h)) { LiveKey = "state", State = true, SortKey = "state" },
        ];
        if (withStack)
            columns.Add(new("col.stack", static (ref Html h, ContainerLine l) =>
            {
                h.Open(Tag.A); h.Set(Attr.Href, "/stacks/" + Uri.EscapeDataString(l.Stack));
                if (l.Stack == StackMath.Apps) h.T("stack.apps"); else h.Text(l.Stack);
                h.Close(Tag.A);
            }) { SortKey = "stack", Width = ColumnWidth.Narrow, Priority = ColumnPriority.Medium });
        columns.AddRange(
        [
            new("col.cpu", (ref Html h, ContainerLine l) => Cell(ref h, "cpu", l, host).Write(ref h)) { LiveKey = "cpu", End = true, PhoneHide = true, SortKey = "cpu", Width = ColumnWidth.Small, Priority = ColumnPriority.Medium },
            new("col.memory", (ref Html h, ContainerLine l) => Cell(ref h, "ram", l, host).Write(ref h)) { LiveKey = "ram", End = true, SortKey = "ram", Width = ColumnWidth.Small },
            new("col.port", (ref Html h, ContainerLine l) => Port(ref h, l.Row, address)) { End = true, PhoneHide = true, Width = ColumnWidth.Small, Priority = ColumnPriority.Medium },
            new("col.image", static (ref Html h, ContainerLine l) => ImageCell(ref h, l.Row)) { PhoneHide = true, Width = ColumnWidth.Narrow, Priority = ColumnPriority.Low },
            new("col.uptime", (ref Html h, ContainerLine l) => Cell(ref h, "runtime", l, host).Write(ref h)) { LiveKey = "runtime", End = true, PhoneHide = true, SortKey = "uptime", Width = ColumnWidth.Small, Priority = ColumnPriority.Low },
        ]);
        return [.. columns];
    }

    private static string Go(string what) => "/go/" + TableMenu<ContainerLine>.IdMark + "/" + what;

    private static (string, string)[] Back(string verb) => [("do", verb), ("next", TableMenu<ContainerLine>.HereMark)];

    private static MenuItem Post(string verb, string label, string icon) => MenuItem.Post(label, Go(verb), icon, false, Back(verb)).Only(verb);

    /// <summary>ONE menu for the page (base's <c>TableMenu</c>): its entries stand as keys in every row where the table is wide enough (pause and remove only behind "⋯"), so a row carries no form of its own.</summary>
    private static readonly TableMenu<ContainerLine> Menu = new(Id,
        MenuItem.Link("container.tab_logs", Go("logs"), Signs.Logs),
        MenuItem.Link("container.tab_terminal", Go("terminal"), Signs.Terminal).Only("terminal"),
        Post("restart", "act.restart", Signs.Restart), Post("pause", "act.pause", Signs.Pause), Post("unpause", "act.unpause", Signs.Resume), Post("stop", "act.stop", Signs.Stop), Post("start", "act.start", Signs.Start),
        MenuItem.Separator(), MenuItem.Link("row.open", Go("page"), Ic.Eye), MenuItem.Link("act.remove", Go("remove"), Signs.Remove, danger: true, dialog: true).Only("remove"));

    private static readonly TableMenu<ContainerLine> ReadMenu = new(Id, MenuItem.Link("container.tab_logs", Go("logs"), Signs.Logs), MenuItem.Link("row.open", Go("page"), Ic.Eye)) { PhoneOnly = true };

    private static IReadOnlyList<ActionSlot> Acts(ContainerLine l, bool canWrite, Func<ContainerLine, (StackLine Line, StackKid Kid)?> kid) =>
        kid(l) is { } f ? StackRules.KidActions(f.Line, f.Kid, canWrite) : [];

    private static string Flags(ContainerLine l, bool canWrite, Func<ContainerLine, (StackLine Line, StackKid Kid)?> kid)
    {
        var flags = Acts(l, canWrite, kid).Where(a => a.Mode != ActMode.Disabled).Select(a => a.Act switch
        {
            RowAct.Terminal => "terminal", RowAct.Restart => "restart", RowAct.Pause => "pause", RowAct.Resume => "unpause", RowAct.Stop => "stop", RowAct.Start => "start", _ => null,
        }).OfType<string>().ToList();
        if (canWrite && l.CanAct) flags.Add("remove");
        return string.Join(' ', flags);
    }

    /// <summary>The fixed places of a row: logs, terminal, restart, and one place for stop, start or "go on"; what a row lacks leaves its place empty. Pause and remove stand in "⋯".</summary>
    private static void Keys(ref Html h, ContainerLine l, bool canWrite, Func<ContainerLine, (StackLine Line, StackKid Kid)?> kid)
    {
        var id = Id(l);
        var acts = Acts(l, canWrite, kid);
        ActionSlot? Of(RowAct act) => acts.FirstOrDefault(a => a.Act == act);
        RowAction.Link(ref h, "/go/", id, "/logs", "container.tab_logs", Signs.Logs);
        if (!canWrite) return;
        if (Of(RowAct.Terminal) is not null) RowAction.Link(ref h, "/go/", id, "/terminal", "container.tab_terminal", Signs.Terminal); else RowAction.Gap(ref h);
        void Press(ref Html h, ActionSlot? act, string verb, string label, string icon)
        {
            if (act is null) RowAction.Gap(ref h);
            else if (act.Mode == ActMode.Disabled) StacksMarkup.Off(ref h, act, true);
            else RowKeys.Post(ref h, id, verb, label, icon);
        }
        Press(ref h, Of(RowAct.Restart), "restart", "act.restart", Signs.Restart);
        if (Of(RowAct.Resume) is { } resume) Press(ref h, resume, "unpause", "act.unpause", Signs.Resume);
        else if (Of(RowAct.Stop) is { } stop) Press(ref h, stop, "stop", "act.stop", Signs.Stop);
        else Press(ref h, Of(RowAct.Start), "start", "act.start", Signs.Start);
    }

    /// <summary>What a row folds open to: the health and the restarts, the traffic, the address, the image; and the way to the container's page.</summary>
    private static IComponent Details(ContainerLine l, string page)
    {
        var c = l.Row;
        List<(string, IComponent)> facts =
        [
            ("col.health", new T(Display.HealthKey(c.Health))),
            ("col.restarts", new Text(c.Restarts.ToString(CultureInfo.InvariantCulture))),
        ];
        if (l.Load is { } load)
        {
            facts.Add(("col.net", new Written((ref Html h) => "↓ " + Fmt.Bytes(ref h, (long)load.NetIn) + "/s ↑ " + Fmt.Bytes(ref h, (long)load.NetOut) + "/s")));
            facts.Add(("col.disk_io", new Written((ref Html h) => "↓ " + Fmt.Bytes(ref h, (long)load.DiskRead) + "/s ↑ " + Fmt.Bytes(ref h, (long)load.DiskWrite) + "/s")));
        }
        if (c.Ip is { } ip) facts.Add(("col.ip", new MonoText(ip)));
        if (c.Image is { } image) facts.Add(("col.image", new MonoText(image)));
        return new Sequence().Add(new FactList(facts)).Add(Explorer.PanelFoot(new LinkButton(page, "row.open", ButtonKind.Quiet) { IconName = Ic.Eye }));
    }

    public static Table<ContainerLine> Build(IReadOnlyList<ContainerLine> lines, HostLoad? hostLoad, bool canWrite, IComponent empty, string host, Func<ContainerLine, (StackLine Line, StackKid Kid)?> kid,
        IComponent? head = null, IComponent? foot = null, TableSort? sort = null, bool withStack = true, string page = "/containers", Guid? open = null) =>
        new(lines, Columns(hostLoad, host, withStack), "containers.none")
        {
            LabelKey = "containers.label", Explorer = true, Key = withStack ? "containers" : "stack-containers", Head = head, Foot = foot, Sort = sort, Empty = empty,
            Live = new TableLive<ContainerLine>(LiveNames.StreamContainerCells, LiveId),
            RowMenu = canWrite ? Menu with { Flags = l => Flags(l, true, kid) } : ReadMenu,
            Actions = (ref Html h, ContainerLine l) => Keys(ref h, l, canWrite, kid),
            Panel = new TablePanel<ContainerLine>("", "", Id)
            {
                IsOpen = l => Id(l) == open,
                Under = new TableUnder<ContainerLine>(page, (ref Html h, ContainerLine l) => Details(l, "/containers/" + Uri.EscapeDataString(l.Row.Name) + (withStack ? "" : ContainerBodies.FromStack)).Write(ref h)),
            },
        };
}
