using System.Globalization;
using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// The containers list as ONE explorer table (the owner's decisions 1, 2, 5 and 8 of 9 Dec 2026): every value stands under its head (name, image, state, health, uptime, restarts, CPU, RAM and its limit, network, disk, address, ports, stack) and
/// the nine row actions stand in fixed places (UI-19): Logs, Terminal, Files, View, Edit, Restart, Pause, Stop or Start, Delete. A row that lacks one writes a <see cref="RowAction.Gap"/>; the right-click menu has the same actions. A click on the name
/// leads to the whole page of the container (decision 9), a port is a link that opens the container on this machine in a new tab (decision 8). A value the app does not know yet is "–".
/// // TODO (owner's decision 2): "Files" (a file view of the container) and "Pause" (the engine's pause and unpause) do not exist yet; their places are gaps until they do.
/// // TODO (owner's decision 1): the columns cannot be hidden by a right click on the head, the base's table has no such thing yet (reported to the base chief, docs/STATE.md).
/// </summary>
public static class ContainersTable
{
    public static readonly IReadOnlyDictionary<string, Func<ContainerLine, IComparable>> Sorts = new Dictionary<string, Func<ContainerLine, IComparable>>
    {
        ["name"] = l => l.Row.Name, ["image"] = l => l.Row.Image ?? "", ["state"] = l => l.Tag.TextKey, ["health"] = l => l.Row.Health, ["uptime"] = l => l.Row.Running ? l.Row.StartedAt ?? DateTimeOffset.MaxValue : DateTimeOffset.MaxValue,
        ["restarts"] = l => l.Row.Restarts, ["cpu"] = l => l.Load?.Cpu ?? -1, ["ram"] = l => l.Load?.MemUsed ?? -1, ["net"] = l => l.Load is { } v ? v.NetIn + v.NetOut : -1, ["disk"] = l => l.Load is { } v ? v.DiskRead + v.DiskWrite : -1,
        ["ip"] = l => l.Row.Ip ?? "", ["stack"] = l => l.Stack,
    };

    public static readonly IReadOnlyDictionary<string, string> SortKeys = Sorts.Keys.ToDictionary(k => k, k => k);

    private static Guid Id(ContainerLine l) => RowIds.Of(ListPanels.ContainerPath(l.Row.Name));

    /// <summary>The image as <c>name:tag</c> without registry and folder; a long one ends in an ellipsis (never cut at the front) and the whole reference is its title.</summary>
    private static void ImageCell(ref Html h, ContainerRow c)
    {
        if (c.Image is null) { h.Text("–"); return; }
        var shown = Display.ShortImage(c.Image);
        var name = shown.Contains('/') ? shown[(shown.LastIndexOf('/') + 1)..] : shown;
        h.Open(Tag.Span); h.Class("cl-img"u8); h.Set(Attr.Title, c.Image); h.Text(name); h.Close(Tag.Span);
    }

    /// <summary>A size in words a person reads: <c>410 MB</c>, <c>4,2 kB/s</c> (the person's decimal sign, the unit after a space).</summary>
    private static string Size(ref Html h, double bytes, bool perSecond = false)
    {
        var (value, unit) = ContainerCells.Scale(bytes);
        return Fmt.Number(ref h, value, unit != "B" && value < 10 ? 1 : 0) + " " + unit + (perSecond ? "/s" : "");
    }

    private static void Pair(ref Html h, string first, string second) { h.Open(Tag.Span); h.Class("cl-pair"u8); h.Text(first); h.Text(" "); h.Text(second); h.Close(Tag.Span); }

    private static void Healthy(ref Html h, string health)
    {
        switch (health)
        {
            case "healthy": StateTag.Write(ref h, "ok", "health.healthy", null, "check-circle"); break;
            case "unhealthy": StateTag.Write(ref h, "blocked", "health.unhealthy", null, "alert"); break;
            case "starting": StateTag.Write(ref h, "warn", "health.starting", null, "refresh"); break;
            default: StateTag.Write(ref h, "hidden", "health.none", null, Ic.Minus); break;
        }
    }

    private static void Ports(ref Html h, ContainerRow c, string host)
    {
        var ports = ContainerCells.Published(c.Ports);
        if (ports.Count == 0) { h.Text("–"); return; }
        var first = ports[0];
        var text = first.HostPort.ToString(CultureInfo.InvariantCulture);
        h.Open(Tag.A); h.Set(Attr.Href, "http://" + host + ":" + text); h.NewTab(); h.Text(":" + text); h.Close(Tag.A);
        if (ports.Count > 1) { h.Open(Tag.Span); h.Class("cl-more"u8); h.Text(" +" + (ports.Count - 1).ToString(CultureInfo.InvariantCulture)); h.Close(Tag.Span); }
    }

    /// <summary>The values of a row that change while the page is open (the ids of <c>data-live</c>); the others (name, image, address, ports, stack) never change under a person's eyes.</summary>
    public static readonly string[] LiveColumns = ["state", "health", "runtime", "restarts", "cpu", "ram", "net", "disk"];

    /// <summary>The row key of a container in <c>data-live</c> (the list of the stacks has container rows too, and a stack may be named like a container).</summary>
    public static string LiveKey(ContainerRow c) => "c/" + c.Name;

    /// <summary>
    /// One live cell, written ONLY here: the table writes it into its row and <see cref="ContainersLivePart"/> writes it again for the live update, so the text of both is the same by construction.
    /// // stopgap: belongs in base (CODE-07): the base has no live explorer table; see <see cref="LiveCells"/>.
    /// </summary>
    public static void LiveCell(ref Html h, string col, ContainerLine l, HostLoad? host)
    {
        switch (col)
        {
            case "state": StackTags.Write(ref h, l.Tag); break;
            case "health": Healthy(ref h, l.Row.Health); break;
            case "runtime":
                if (ContainerCells.Uptime(l.Row.Running, l.Row.StartedAt, h.Context.Now) is { } up) h.T(up.Key, "n", up.N.ToString(CultureInfo.InvariantCulture)); else h.Text("–");
                break;
            case "restarts": h.Num(l.Row.Restarts); break;
            case "cpu": if (l.Load is null) h.Text("–"); else h.Text(Fmt.Percent(ref h, StackMath.CpuShare(l.Load, host))); break;
            case "ram":
                if (l.Load is null) { h.Text("–"); break; }
                h.Text(Size(ref h, l.Load.MemUsed));
                if (ContainerCells.HasMemoryLimit(l.Row)) { h.Open(Tag.Span); h.Class("cl-more"u8); h.Text(" / " + Size(ref h, l.Row.MemLimit)); h.Close(Tag.Span); }
                break;
            case "net": if (l.Load is null) h.Text("–"); else Pair(ref h, "↓ " + Size(ref h, l.Load.NetIn, true), "↑ " + Size(ref h, l.Load.NetOut, true)); break;
            case "disk": if (l.Load is null) h.Text("–"); else Pair(ref h, "↓ " + Size(ref h, l.Load.DiskRead, true), "↑ " + Size(ref h, l.Load.DiskWrite, true)); break;
            default: throw new ArgumentOutOfRangeException(nameof(col), col, "not a live column");
        }
    }

    private static void Live(ref Html h, string col, ContainerLine l, HostLoad? host)
    {
        LiveCells.Open(ref h, LiveKey(l.Row), col);
        LiveCell(ref h, col, l, host);
        LiveCells.Close(ref h);
    }

    private static Column<ContainerLine>[] Columns(HostLoad? host, string address) =>
    [
        new("col.name", static (ref Html h, ContainerLine l) => h.Text(l.Row.Name)) { Link = static (ref Html h, ContainerLine l) => h.Set(Attr.Href, "/containers/" + Uri.EscapeDataString(l.Row.Name)), SortKey = "name" },
        new("col.image", static (ref Html h, ContainerLine l) => ImageCell(ref h, l.Row)) { Hideable = true, PhoneHide = true, SortKey = "image" },
        new("col.state", (ref Html h, ContainerLine l) => Live(ref h, "state", l, host)) { Hideable = true, State = true, SortKey = "state" },
        new("col.health", (ref Html h, ContainerLine l) => Live(ref h, "health", l, host)) { Hideable = true, PhoneHide = true, SortKey = "health" },
        new("col.runtime", (ref Html h, ContainerLine l) => Live(ref h, "runtime", l, host)) { Hideable = true, End = true, SortKey = "uptime" },
        new("col.restarts", (ref Html h, ContainerLine l) => Live(ref h, "restarts", l, host)) { Hideable = true, End = true, PhoneHide = true, SortKey = "restarts" },
        new("col.cpu", (ref Html h, ContainerLine l) => Live(ref h, "cpu", l, host)) { Hideable = true, End = true, PhoneHide = true, SortKey = "cpu" },
        new("col.ram_limit", (ref Html h, ContainerLine l) => Live(ref h, "ram", l, host)) { Hideable = true, End = true, PhoneHide = true, SortKey = "ram" },
        new("col.net", (ref Html h, ContainerLine l) => Live(ref h, "net", l, host)) { Hideable = true, End = true, PhoneHide = true, SortKey = "net" },
        new("col.disk_io", (ref Html h, ContainerLine l) => Live(ref h, "disk", l, host)) { Hideable = true, End = true, PhoneHide = true },
        new("col.ip", static (ref Html h, ContainerLine l) => { if (l.Row.Ip is { } ip) h.Text(ip); else h.Text("–"); }) { Hideable = true, PhoneHide = true, SortKey = "ip" },
        new("col.ports", (ref Html h, ContainerLine l) => Ports(ref h, l.Row, address)) { Hideable = true, PhoneHide = true },
        new("col.stack", static (ref Html h, ContainerLine l) =>
        {
            h.Open(Tag.A); h.Set(Attr.Href, "/stacks/" + Uri.EscapeDataString(l.Stack)); h.Set(Attr.Title, l.Stack);
            if (l.Stack == StackMath.Apps) h.T("stack.apps"); else h.Text(l.Stack);
            h.Close(Tag.A);
        }) { Hideable = true, SortKey = "stack" },
    ];

    private static string Go(string what) => "/go/" + TableMenu<ContainerLine>.IdMark + "/" + what;

    private static TableMenu<ContainerLine> Menu(bool canWrite) => canWrite
        ? new(Id, MenuItem.Link("container.tab_logs", Go("logs"), "list"), MenuItem.Link("container.tab_terminal", Go("terminal"), "monitor"), MenuItem.Link("row.open", Go("page"), Ic.Eye), MenuItem.Link("stack.tab_edit", Go("edit"), "edit"),
            MenuItem.Separator(), MenuItem.Link("act.restart", Go("restart"), Ic.Refresh), MenuItem.Link("act.stop", Go("stop"), "power"), MenuItem.Post("act.start", Go("start"), "bolt"),
            MenuItem.Separator(), MenuItem.Link("act.remove", Go("remove"), Ic.Trash, danger: true))
        : new(Id, MenuItem.Link("container.tab_logs", Go("logs"), "list"), MenuItem.Link("row.open", Go("page"), Ic.Eye));

    /// <summary>The nine places of a row in this order, whatever the row is (UI-19): the same icon stands exactly above the same icon.</summary>
    private static void Slots(ref Html h, ContainerLine l, bool canWrite, string here)
    {
        var id = Id(l);
        var canAct = canWrite && l.CanAct;
        var running = l.Row.Running;
        RowAction.Link(ref h, "/go/", id, "/logs", "container.tab_logs", "list");
        if (canAct && running) RowAction.Link(ref h, "/go/", id, "/terminal", "container.tab_terminal", "monitor"); else RowAction.Gap(ref h);
        RowAction.Gap(ref h);                                                                                  // Files: does not exist yet
        RowAction.Link(ref h, "/go/", id, "/page", "row.open", Ic.Eye);
        if (canAct && l.Adopted) RowAction.Link(ref h, "/go/", id, "/edit", "stack.tab_edit", "edit"); else RowAction.Gap(ref h);
        if (canAct && running) RowAction.Link(ref h, "/go/", id, "/restart", "act.restart", Ic.Refresh); else RowAction.Gap(ref h);
        RowAction.Gap(ref h);                                                                                  // Pause: no engine call yet
        if (!canAct) RowAction.Gap(ref h);
        else if (running) RowAction.Link(ref h, "/go/", id, "/stop", "act.stop", "power", RowKind.Quiet);
        else RowAction.Post(ref h, "/go/", id, "/start", "act.start", "bolt", RowKind.Quiet, "do", "start", here);
        if (canAct) RowAction.Link(ref h, "/go/", id, "/remove", "act.remove", Ic.Trash, RowKind.Danger); else RowAction.Gap(ref h);
    }

    public static Table<ContainerLine> Build(ContainersView v, bool canWrite, IComponent empty, string host, IComponent head, IComponent foot, TableSort sort, string here) =>
        new(v.Lines, Columns(v.Host, host), "containers.none")
        {
            LabelKey = "containers.label", Explorer = true, Key = "containers-list", Head = head, Foot = foot, Sort = sort, Empty = empty,
            RowMenu = Menu(canWrite),
            Actions = (ref Html h, ContainerLine l) => Slots(ref h, l, canWrite, here),
        };
}
