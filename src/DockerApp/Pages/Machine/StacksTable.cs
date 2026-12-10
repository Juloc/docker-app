using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// The stacks list as ONE explorer table (the owner's decisions S1 to S3): a row per stack and, under a stack that is folded open, a row per container in the SAME columns (the image in the Kind column, the health word in the Containers column,
/// the port as the address). The seven row actions stand in fixed places (UI-19): Logs, Terminal, Edit, Restart, Update, Stop or Start, Delete; a row that lacks one writes a <see cref="RowAction.Gap"/>. A stack folds open by <c>?open=</c> (a chevron
/// that is a link, so it works without script and the list stays a plain page).
/// // stopgap: belongs in base (CODE-07): a table row that folds open to rows in the same columns. The base's <see cref="TableGroup{TRow}"/> has a head of one title only (no values under the columns) and <c>Children</c> are always shown, so the fold is the
/// page's: the open stacks come in the address and only they have children. Told to the base chief (docs/STATE.md).
/// </summary>
public static class StacksTable
{
    public static readonly IReadOnlyDictionary<string, Func<StackEntry, IComparable>> Sorts = new Dictionary<string, Func<StackEntry, IComparable>>
    {
        ["name"] = e => e.Stack.Name, ["state"] = e => e.Stack.Tag.TextKey, ["kind"] = e => e.Stack.Kind, ["containers"] = e => e.Stack.Running, ["cpu"] = e => e.Stack.Cpu, ["ram"] = e => e.Stack.Mem,
    };

    public static readonly IReadOnlyDictionary<string, string> SortKeys = Sorts.Keys.ToDictionary(k => k, k => k);

    private static string KindKey(string kind) => kind switch { "family" => "kind.family", "core" => "kind.core", _ => "kind.foreign" };

    private static string Path(StackEntry e) => e.Kid is { } k ? ListPanels.ContainerPath(k.Row.Name) : ListPanels.StackPath(e.Stack.Name);

    private static Guid Id(StackEntry e) => RowIds.Of(Path(e));

    /// <summary>The image as <c>name:tag</c>, without registry and folder: what a person recognises.</summary>
    private static string NameTag(string? image) => Display.ShortImage(image) is var s && s.LastIndexOf('/') is var i ? s[(i + 1)..] : "–";

    private static void Mono(ref Html h, string text) { h.Open(Tag.Span); h.Class("mono"u8); h.Text(text); h.Close(Tag.Span); }

    /// <summary>The first published port of a container as a link that leads to it on this machine (a new tab); empty when it publishes none.</summary>
    private static void PortLink(ref Html h, ContainerRow c, string host)
    {
        if (c.Ports?.FirstOrDefault(p => p.HostPort > 0) is not { } port) return;
        h.Open(Tag.A); h.Set(Attr.Href, "http://" + host + ":" + port.HostPort.ToString(System.Globalization.CultureInfo.InvariantCulture)); h.NewTab();
        h.Class("mono"u8); h.Text(":" + port.HostPort.ToString(System.Globalization.CultureInfo.InvariantCulture)); h.Close(Tag.A);
    }

    private static void Hint(ref Html h, string? key) { if (key is not null) { h.Open(Tag.Span); h.Class("stk-hint"u8); h.T(key); h.Close(Tag.Span); } }

    /// <summary>The values of a row that change while the page is open (the ids of <c>data-live</c>).</summary>
    public static readonly string[] LiveColumns = ["state", "containers", "cpu", "ram", "hint"];

    /// <summary>The row key in <c>data-live</c>: a stack or, under it, one of its containers (a stack may be named like a container).</summary>
    public static string LiveKey(StackEntry e) => e.Kid is { } k ? "c/" + k.Row.Name : "s/" + e.Stack.Name;

    /// <summary>
    /// One live cell, written ONLY here: the table writes it into its row and <see cref="StacksLivePart"/> writes it again for the live update, so the text of both is the same by construction.
    /// // stopgap: belongs in base (CODE-07): the base has no live explorer table; see <see cref="LiveCells"/>.
    /// </summary>
    public static void LiveCell(ref Html h, string col, StackEntry e)
    {
        switch (col)
        {
            case "state": StackTags.Write(ref h, e.Kid?.Tag ?? e.Stack.Tag); break;
            case "containers":
                if (e.Kid is { } k) h.T(Display.HealthKey(k.Row.Health));
                else { h.Num(e.Stack.Running); h.Text("/"); h.Num(e.Stack.Total); }
                break;
            case "cpu": if (e.Kid is { } c) { if (c.Load is null) h.Text("–"); else h.Text(Fmt.Percent(ref h, c.Cpu)); } else h.Text(Fmt.Percent(ref h, e.Stack.Cpu)); break;
            case "ram": if (e.Kid is { } r) { if (r.Load is null) h.Text("–"); else h.Text(Fmt.Bytes(ref h, r.Load.MemUsed)); } else h.Text(Fmt.Bytes(ref h, e.Stack.Mem)); break;
            case "hint": Hint(ref h, e.Kid is { } q ? q.Hint : e.Stack.Hint); break;
            default: throw new ArgumentOutOfRangeException(nameof(col), col, "not a live column");
        }
    }

    private static void Live(ref Html h, string col, StackEntry e)
    {
        LiveCells.Open(ref h, LiveKey(e), col);
        LiveCell(ref h, col, e);
        LiveCells.Close(ref h);
    }

    /// <summary>The columns. <paramref name="foldHref"/> is the address a chevron leads to (the list with this stack opened or closed), <paramref name="isOpen"/> says which are open.</summary>
    private static Column<StackEntry>[] Columns(Func<string, string> foldHref, Func<string, bool> isOpen, string host) =>
    [
        new("col.name", (ref Html h, StackEntry e) =>
        {
            if (e.Kid is { } k) { h.Open(Tag.Span); h.Class("stk-kid"u8); h.Close(Tag.Span); h.Open(Tag.A); h.Set(Attr.Href, "/containers/" + Uri.EscapeDataString(k.Row.Name) + ContainerBodies.FromStack); h.Text(k.Row.Name); h.Close(Tag.A); return; }
            var open = isOpen(e.Stack.Name);
            h.Open(Tag.A); h.Class("stk-fold"u8); h.Set(Attr.Href, foldHref(e.Stack.Name)); h.AttrT(Attr.AriaLabel, "stacks.fold");
            Icon.Write(ref h, open ? Ic.Down : "right"); h.Close(Tag.A);
            h.Open(Tag.A); h.Set(Attr.Href, "/stacks/" + Uri.EscapeDataString(e.Stack.Name));
            if (e.Stack.Name == StackMath.Apps) h.T("stack.apps"); else h.Text(e.Stack.Name);
            h.Close(Tag.A);
        }) { SortKey = "name" },
        new("col.state", static (ref Html h, StackEntry e) => Live(ref h, "state", e)) { Hideable = true, State = true, SortKey = "state" },
        new("col.kind", static (ref Html h, StackEntry e) => { if (e.Kid is { } k) Mono(ref h, NameTag(k.Row.Image)); else h.T(KindKey(e.Stack.Kind)); }) { Hideable = true, From = ColumnFrom.M, SortKey = "kind" },
        new("col.containers", static (ref Html h, StackEntry e) => Live(ref h, "containers", e)) { Hideable = true, SortKey = "containers" },
        new("col.cpu", static (ref Html h, StackEntry e) => Live(ref h, "cpu", e)) { Hideable = true, End = true, From = ColumnFrom.Xl, PhoneHide = true, SortKey = "cpu" },
        new("col.ram", static (ref Html h, StackEntry e) => Live(ref h, "ram", e)) { Hideable = true, End = true, From = ColumnFrom.Xl, PhoneHide = true, SortKey = "ram" },
        new("col.update", static (ref Html h, StackEntry e) => { if (e.Kid is null) new UpdateHint(e.Stack.Update).Write(ref h); }) { Hideable = true, From = ColumnFrom.L, PhoneHide = true },
        new("col.hint", static (ref Html h, StackEntry e) => Live(ref h, "hint", e)) { Hideable = true, From = ColumnFrom.L },
        new("col.address", (ref Html h, StackEntry e) =>
        {
            if (e.Kid is { } k) { PortLink(ref h, k.Row, host); return; }
            if (e.Stack.Address is { } a) { h.Open(Tag.A); h.Set(Attr.Href, "https://" + a); h.NewTab(); h.Class("mono"u8); h.Text(a); h.Close(Tag.A); }
        }) { Hideable = true, From = ColumnFrom.Xl, PhoneHide = true },
    ];

    private static string Go(string what) => "/go/" + TableMenu<StackEntry>.IdMark + "/" + what;

    private static TableMenu<StackEntry> Menu(bool canWrite) => canWrite
        ? new(Id, MenuItem.Link("row.open", Go("page"), Ic.Eye), MenuItem.Link("container.tab_logs", Go("logs"), "list"), MenuItem.Link("container.tab_terminal", Go("terminal"), "monitor"), MenuItem.Link("stack.tab_edit", Go("edit"), "edit"),
            MenuItem.Separator(), MenuItem.Link("act.restart", Go("restart"), Ic.Refresh), MenuItem.Link("upd.now", Go("run"), "up"), MenuItem.Link("act.stop", Go("stop"), "power"), MenuItem.Post("act.start", Go("start"), "bolt"),
            MenuItem.Separator(), MenuItem.Link("act.remove", Go("remove"), Ic.Trash, danger: true))
        : new(Id, MenuItem.Link("row.open", Go("page"), Ic.Eye), MenuItem.Link("container.tab_logs", Go("logs"), "list"));

    /// <summary>The seven places of a row, in this order, whatever the row is (UI-19): the same icon stands exactly above the same icon.</summary>
    private static void Slots(ref Html h, StackEntry e, bool canWrite, string here)
    {
        var id = Id(e);
        var kid = e.Kid;
        var canAct = canWrite && e.Stack.CanAct;
        var running = kid is { } k ? k.Row.Running : e.Stack.Running > 0;
        // Logs and Terminal: a container's
        if (kid is not null) RowAction.Link(ref h, "/go/", id, "/logs", "container.tab_logs", "list"); else RowAction.Gap(ref h);
        if (kid is not null && canAct && running) RowAction.Link(ref h, "/go/", id, "/terminal", "container.tab_terminal", "monitor"); else RowAction.Gap(ref h);
        // Edit and Update: a stack's
        if (kid is null && canAct && e.Stack.Adopted) RowAction.Link(ref h, "/go/", id, "/edit", "stack.tab_edit", "edit"); else RowAction.Gap(ref h);
        if (canAct && running) RowAction.Link(ref h, "/go/", id, "/restart", "act.restart", Ic.Refresh); else RowAction.Gap(ref h);
        if (kid is null && canAct && e.Stack.Update is not null) RowAction.Link(ref h, "/go/", id, "/run", "upd.now", "up"); else RowAction.Gap(ref h);
        if (!canAct) RowAction.Gap(ref h);
        else if (running) RowAction.Link(ref h, "/go/", id, "/stop", "act.stop", "power", RowKind.Quiet);
        else RowAction.Post(ref h, "/go/", id, "/start", "act.start", "bolt", RowKind.Quiet, "do", "start", here);
        if (canAct && (kid is not null || e.Stack.Adopted)) RowAction.Link(ref h, "/go/", id, "/remove", "act.remove", Ic.Trash, RowKind.Danger); else RowAction.Gap(ref h);
    }

    public static Table<StackEntry> Build(IReadOnlyList<StackEntry> rows, bool canWrite, IComponent empty, IReadOnlySet<string> open, Func<string, string> foldHref, string host, Guid? panel, IComponent? head, IComponent? foot, TableSort? sort, string here) =>
        new(rows, Columns(foldHref, open.Contains, host), "stacks.none")
        {
            LabelKey = "stacks.label", Explorer = true, Key = "stacks-list", Head = head, Foot = foot, Sort = sort, Empty = empty,
            Children = e => e.Kid is null && open.Contains(e.Stack.Name) && e.Stack.Kids is { Count: > 0 } kids ? [.. kids.Select(k => new StackEntry(e.Stack, k))] : null,
            Panel = new TablePanel<StackEntry>("/panels/stacks/", "", Id) { IsOpen = e => Id(e) == panel, Has = static e => e.Kid is null },
            RowMenu = Menu(canWrite),
            Actions = (ref Html h, StackEntry e) => Slots(ref h, e, canWrite, here),
        };
}
