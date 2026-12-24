using System.Globalization;
using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// The containers list as ONE explorer table (the owner's decisions 1, 2, 5 and 8 of 9 Dec 2026): every value stands under its head (name, image, state, health, uptime, restarts, CPU, RAM and its limit, network, disk, address, ports, stack) and
/// the nine row actions stand in fixed places (UI-19): Logs, Terminal, Files, View, Edit, Restart, Pause, Stop or Start, Delete. A row that lacks one writes a <see cref="RowAction.Gap"/>; the right-click menu has the same actions. A click on the name
/// leads to the whole page of the container (decision 9), a port is a link that opens the container on this machine in a new tab (decision 8). A value the app does not know yet is "–".
/// // TODO (owner's decision 2): "Files" (a file view of the container) does not exist yet; its place is a gap until it does. Pause and "Weiter" (decision 88) share the place of Pause.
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

    private static string Pair(string first, string second) => first + " " + second;

    private static LiveText Healthy(ref Html h, string health) => health switch
    {
        "healthy" => new(LiveText.Words(ref h, "health.healthy"), "ok", "check-circle"),
        "unhealthy" => new(LiveText.Words(ref h, "health.unhealthy"), "blocked", "alert"),
        "starting" => new(LiveText.Words(ref h, "health.starting"), "warn", "refresh"),
        _ => new(LiveText.Words(ref h, "health.none"), "hidden", Ic.Minus),
    };

    private static void Ports(ref Html h, ContainerRow c, string host)
    {
        var ports = ContainerCells.Published(c.Ports);
        if (ports.Count == 0) { h.Text("–"); return; }
        var first = ports[0];
        var text = first.HostPort.ToString(CultureInfo.InvariantCulture);
        h.Open(Tag.A); h.Set(Attr.Href, "http://" + host + ":" + text); h.NewTab(); h.Text(":" + text); h.Close(Tag.A);
        if (ports.Count > 1) { h.Open(Tag.Span); h.Class("cl-more"u8); h.Text(" +" + (ports.Count - 1).ToString(CultureInfo.InvariantCulture)); h.Close(Tag.Span); }
    }

    /// <summary>The values of a row that change while the page is open: the columns with a live key (the same ids the watcher publishes, <see cref="LiveKeys"/>); the others (name, image, address, ports, stack) never change under a person's eyes.</summary>
    public static readonly string[] LiveKeys = ["state", "health", "runtime", "restarts", "cpu", "ram", "net", "disk"];

    /// <summary>The id of a row in the live stream: what the table writes as <c>data-id</c> (the id of its menu and panel).</summary>
    public static string LiveId(ContainerLine l) => Id(l).ToString();

    /// <summary>
    /// The words of one live cell, made ONLY here: the table writes them into its row and the watcher (<see cref="DockerApp.CellWatcher"/>) publishes the same value, so the text of both is the same by construction (base decision 446).
    /// </summary>
    public static LiveText Cell(ref Html h, string col, ContainerLine l, HostLoad? host)
    {
        switch (col)
        {
            case "state": return LiveText.Tag(ref h, l.Tag);
            case "health": return Healthy(ref h, l.Row.Health);
            case "runtime": return ContainerCells.Uptime(l.Row.Running, l.Row.StartedAt, h.Context.Now) is { } up ? new(LiveText.Words(ref h, up.Key, up.N)) : LiveText.None;
            case "restarts": return new(Fmt.Number(ref h, l.Row.Restarts, 0));
            case "cpu": return l.Load is null ? LiveText.None : new(Fmt.Percent(ref h, StackMath.CpuShare(l.Load, host)));
            case "ram":
                if (l.Load is null) return LiveText.None;
                return new(ContainerCells.HasMemoryLimit(l.Row) ? Size(ref h, l.Load.MemUsed) + " / " + Size(ref h, l.Row.MemLimit) : Size(ref h, l.Load.MemUsed));
            case "net": return l.Load is null ? LiveText.None : new(Pair("↓ " + Size(ref h, l.Load.NetIn, true), "↑ " + Size(ref h, l.Load.NetOut, true)));
            case "disk": return l.Load is null ? LiveText.None : new(Pair("↓ " + Size(ref h, l.Load.DiskRead, true), "↑ " + Size(ref h, l.Load.DiskWrite, true)));
            default: throw new ArgumentOutOfRangeException(nameof(col), col, "not a live column");
        }
    }

    private static void Live(ref Html h, string col, ContainerLine l, HostLoad? host) => Cell(ref h, col, l, host).Write(ref h);

    private static Column<ContainerLine>[] Columns(HostLoad? host, string address) =>
    [
        new("col.name", static (ref Html h, ContainerLine l) => h.Text(l.Row.Name)) { Link = static (ref Html h, ContainerLine l) => h.Set(Attr.Href, "/containers/" + Uri.EscapeDataString(l.Row.Name)), SortKey = "name" },
        new("col.image", static (ref Html h, ContainerLine l) => ImageCell(ref h, l.Row)) { Hideable = true, PhoneHide = true, SortKey = "image" },
        new("col.state", (ref Html h, ContainerLine l) => Live(ref h, "state", l, host)) { LiveKey = "state", Hideable = true, State = true, SortKey = "state" },
        new("col.health", (ref Html h, ContainerLine l) => Live(ref h, "health", l, host)) { LiveKey = "health", Hideable = true, PhoneHide = true, SortKey = "health" },
        new("col.runtime", (ref Html h, ContainerLine l) => Live(ref h, "runtime", l, host)) { LiveKey = "runtime", Hideable = true, End = true, SortKey = "uptime" },
        new("col.restarts", (ref Html h, ContainerLine l) => Live(ref h, "restarts", l, host)) { LiveKey = "restarts", Hideable = true, End = true, PhoneHide = true, SortKey = "restarts" },
        new("col.cpu", (ref Html h, ContainerLine l) => Live(ref h, "cpu", l, host)) { LiveKey = "cpu", Hideable = true, End = true, PhoneHide = true, SortKey = "cpu" },
        new("col.ram_limit", (ref Html h, ContainerLine l) => Live(ref h, "ram", l, host)) { LiveKey = "ram", Hideable = true, End = true, PhoneHide = true, SortKey = "ram" },
        new("col.net", (ref Html h, ContainerLine l) => Live(ref h, "net", l, host)) { LiveKey = "net", Hideable = true, End = true, PhoneHide = true, SortKey = "net" },
        new("col.disk_io", (ref Html h, ContainerLine l) => Live(ref h, "disk", l, host)) { LiveKey = "disk", Hideable = true, End = true, PhoneHide = true },
        new("col.ip", static (ref Html h, ContainerLine l) => { if (l.Row.Ip is { } ip) h.Text(ip); else h.Text("–"); }) { Hideable = true, PhoneHide = true, SortKey = "ip" },
        new("col.ports", (ref Html h, ContainerLine l) => Ports(ref h, l.Row, address)) { Hideable = true, PhoneHide = true },
        new("col.stack", static (ref Html h, ContainerLine l) =>
        {
            h.Open(Tag.A); h.Set(Attr.Href, "/stacks/" + Uri.EscapeDataString(l.Stack)); h.Set(Attr.Title, l.Stack);
            if (l.Stack == StackMath.Apps) h.T("stack.apps"); else h.Text(l.Stack);
            h.Close(Tag.A);
        }) { Hideable = true, SortKey = "stack" },
    ];

    /// <summary>The nine places of a row in this order, whatever the row is (UI-19): the same icon stands exactly above the same icon.</summary>
    private static void Slots(ref Html h, ContainerLine l, bool canWrite, string here, Func<ContainerLine, (StackLine Line, StackKid Kid)?> kid)
    {
        var id = Id(l);
        // the actions come from the one rule of the stacks list (StackRules.KidActions, MUI-3): what it offers is a button, what it greys is shown greyed with its reason, what it lacks is an empty place.
        // Edit and Remove are not part of that rule and stay with the container's own gate (CanAct).
        var found = kid(l);
        var acts = found is { } f ? StackRules.KidActions(f.Line, f.Kid, canWrite) : [];
        ActionSlot? Of(params RowAct[] any) => acts.FirstOrDefault(a => any.Contains(a.Act));
        var canAct = canWrite && l.CanAct;
        RowAction.Link(ref h, "/go/", id, "/logs", "container.tab_logs", "list");
        if (Of(RowAct.Terminal) is not null) RowAction.Link(ref h, "/go/", id, "/terminal", "container.tab_terminal", "monitor"); else RowAction.Gap(ref h);
        RowAction.Gap(ref h);                                                                                  // Files: does not exist yet
        RowAction.Link(ref h, "/go/", id, "/page", "row.open", Ic.Eye);
        if (canAct && l.Adopted) RowAction.Link(ref h, "/go/", id, "/edit", "stack.tab_edit", "edit"); else RowAction.Gap(ref h);
        if (Of(RowAct.Restart) is { } restart) { if (restart.Mode == ActMode.Disabled) StacksMarkup.Off(ref h, restart, true); else RowAction.Post(ref h, "/go/", id, "/restart", "act.restart", Ic.SkipBack, RowKind.Quiet, "do", "restart", here); } else RowAction.Gap(ref h);
        // Pause: a running container is paused (or greyed with its reason), a paused one goes on with one click; the place is empty for a stopped one
        if (Of(RowAct.Pause) is { } pause) { if (pause.Mode == ActMode.Disabled) StacksMarkup.Off(ref h, pause, true); else RowAction.Post(ref h, "/go/", id, "/pause", "act.pause", "pause", RowKind.Quiet, "do", "pause", here); }
        else if (Of(RowAct.Resume) is not null) RowAction.Post(ref h, "/go/", id, "/unpause", "act.unpause", "play", RowKind.Quiet, "do", "unpause", here);
        else RowAction.Gap(ref h);
        if (Of(RowAct.Stop) is { } stop) { if (stop.Mode == ActMode.Disabled) StacksMarkup.Off(ref h, stop, true); else RowAction.Post(ref h, "/go/", id, "/stop", "act.stop", "power", RowKind.Quiet, "do", "stop", here); }
        else if (Of(RowAct.Start) is not null) RowAction.Post(ref h, "/go/", id, "/start", "act.start", "bolt", RowKind.Quiet, "do", "start", here);
        else RowAction.Gap(ref h);
        if (canAct) RowAction.Link(ref h, "/go/", id, "/remove", "act.remove", Ic.Trash, RowKind.Danger); else RowAction.Gap(ref h);
        // the "..." is the base's row menu with every action of the container, the same list as in the stacks list (C12): next to its button on a wide screen, a sheet from below on a phone (the base's own look inside its explorer table);
        // only removing a container asks (a dialog); the core's stop is the button too (decision 165).
        if (found is { } shown) StacksMarkup.RowMenu(ref h, shown.Line, shown.Kid, here, acts, "t-more row-more cl-sheet");
    }

    public static Table<ContainerLine> Build(ContainersView v, bool canWrite, IComponent empty, string host, IComponent head, IComponent foot, TableSort sort, string here, Func<ContainerLine, (StackLine Line, StackKid Kid)?> kid) =>
        new(v.Lines, Columns(v.Host, host), "containers.none")
        {
            LabelKey = "containers.label", Explorer = true, Pinned = true, Key = "containers-list", Head = head, Foot = foot, Sort = sort, Empty = empty,
            Live = new TableLive<ContainerLine>(LiveNames.StreamContainerCells, LiveId),
            Actions = (ref Html h, ContainerLine l) => Slots(ref h, l, canWrite, here, kid),
        };
}
