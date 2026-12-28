using System.Globalization;
using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// The stacks as base's explorer table: one line per stack on a computer (picture, name, one badge of its state, CPU, memory, port, address, the sign of an offered update, the keys), two lines and "⋯" on a phone. A row leads to the stack's page,
/// where its containers and every other act are.
/// </summary>
public static class StacksTable
{
    public static readonly IReadOnlyDictionary<string, Func<StackLine, IComparable>> Sorts = new Dictionary<string, Func<StackLine, IComparable>>
    {
        ["name"] = s => s.Name, ["state"] = s => StackRules.IsRunning(s) ? 2 : StackRules.IsStopped(s) ? 1 : 0, ["cpu"] = s => s.Running == 0 ? -1 : s.Cpu, ["ram"] = s => s.Running == 0 ? -1L : s.Mem,
    };

    public static readonly IReadOnlyDictionary<string, string> SortKeys = Sorts.Keys.ToDictionary(k => k, k => k);

    private static Guid Id(StackLine s) => RowIds.Of(ListPanels.StackPath(s.Name));

    private static string Go(string what) => "/go/" + TableMenu<StackLine>.IdMark + "/" + what;

    private static (string, string)[] Back(string verb) => [("do", verb), ("next", TableMenu<StackLine>.HereMark)];

    /// <summary>The menu of a phone has the same keys as the row has on a computer; every other act stands on the stack's page.</summary>
    private static readonly TableMenu<StackLine> Menu = new(Id,
        MenuItem.Post("sk.act.update", Go("update"), Signs.Update, false, Back("update")).Only("update"),
        MenuItem.Link("sk.act.logs", Go("logs"), Signs.Logs),
        MenuItem.Post("act.restart", Go("restart"), Signs.Restart, false, Back("restart")).Only("restart"),
        MenuItem.Post("act.stop", Go("stop"), Signs.Stop, false, Back("stop")).Only("stop"),
        MenuItem.Post("act.start", Go("start"), Signs.Start, false, Back("start")).Only("start"))
    { PhoneOnly = true };

    /// <summary>A person who may only read gets the logs alone: the menu is one template for every row, so it holds no act they may not do.</summary>
    private static readonly TableMenu<StackLine> ReadMenu = new(Id, MenuItem.Link("sk.act.logs", Go("logs"), Signs.Logs)) { PhoneOnly = true };

    private static string Flags(StackLine s, bool canWrite)
    {
        var acts = StackRules.StackActions(s, canWrite);
        bool Has(RowAct a, ActMode? mode = null) => acts.Any(x => x.Act == a && x.Mode != ActMode.Disabled && (mode is null || x.Mode == mode));
        List<string> flags = [];
        if (Has(RowAct.Update, ActMode.Post)) flags.Add("update");
        if (Has(RowAct.Restart)) flags.Add("restart");
        if (Has(RowAct.Stop)) flags.Add("stop");
        if (Has(RowAct.Start)) flags.Add("start");
        return string.Join(' ', flags);
    }

    /// <summary>The fixed places of a row (update, logs, restart, stop or start): what a row lacks is an empty place.</summary>
    private static void Keys(ref Html h, StackLine s, bool canWrite, string here, bool updates)
    {
        var id = Id(s);
        var acts = StackRules.StackActions(s, canWrite);
        ActionSlot? Of(params RowAct[] any) => acts.FirstOrDefault(a => any.Contains(a.Act));
        if (Of(RowAct.Update) is { Mode: ActMode.Post }) RowAction.Post(ref h, "/go/", id, "/update", "sk.act.update", Signs.Update, RowKind.Quiet, "do", "update", here); else if (updates) RowAction.Gap(ref h);
        RowAction.Link(ref h, "/go/", id, "/logs", "sk.act.logs", Signs.Logs);
        if (Of(RowAct.Restart) is not null) RowAction.Post(ref h, "/go/", id, "/restart", "act.restart", Signs.Restart, RowKind.Quiet, "do", "restart", here); else RowAction.Gap(ref h);
        if (Of(RowAct.Stop) is { } stop) { if (stop.Mode == ActMode.Disabled) StacksMarkup.Off(ref h, stop, true); else RowAction.Post(ref h, "/go/", id, "/stop", "act.stop", Signs.Stop, RowKind.Quiet, "do", "stop", here); }
        else if (Of(RowAct.Start) is not null) RowAction.Post(ref h, "/go/", id, "/start", "act.start", Signs.Start, RowKind.Quiet, "do", "start", here);
        else RowAction.Gap(ref h);
    }

    private static IReadOnlyList<PortMap> Published(StackLine s) => [.. ContainerCells.Published([.. (s.Kids ?? []).SelectMany(k => k.Row.Ports ?? [])]).DistinctBy(p => p.HostPort)];

    private static readonly Attr Letter = Attr.Data("letter");

    /// <summary>The app's picture or sign; else its first letter in a calm tile. The letter is drawn by the stylesheet, so the words of the row's title stay the name alone (the phone's menu says them).</summary>
    private static void Picture(ref Html h, string name, OverviewView view)
    {
        var picture = view.Pictures.GetValueOrDefault(name);
        var symbol = view.Symbols.GetValueOrDefault(name);
        if (picture is not null || symbol is not null) { new AppIcon("/", name, symbol, picture).Write(ref h); return; }
        h.Open(Tag.Span); h.Class("ico"u8); h.Class("themed"u8); h.Class("dk-letter"u8); h.Set(Attr.AriaHidden, "true");
        h.Set(Letter, name.FirstOrDefault(char.IsLetterOrDigit) is var c && c != default ? char.ToUpperInvariant(c).ToString() : "·");
        h.Close(Tag.Span);
    }

    private static void Name(ref Html h, StackLine s, OverviewView view)
    {
        h.Open(Tag.Span); h.Class("dk-name"u8);
        h.Open(Tag.Span); h.Class("app-lead"u8); Picture(ref h, s.Name, view); h.Close(Tag.Span);
        if (s.Name == StackMath.Apps) { h.Open(Tag.Span); h.T("stack.apps"); h.Close(Tag.Span); } else Lists.Name(ref h, s.Name);
        h.Close(Tag.Span);
    }

    private static Column<StackLine>[] Columns(OverviewView view, string host, bool updates)
    {
        Column<StackLine>[] columns =
        [
        new("col.name", (ref Html h, StackLine s) => Name(ref h, s, view)) { Link = static (ref Html h, StackLine s) => h.Set(Attr.Href, "/stacks/" + Uri.EscapeDataString(s.Name)), SortKey = "name" },
        new("col.state", static (ref Html h, StackLine s) => StackCells.Cell(ref h, "status", s).Write(ref h)) { LiveKey = "status", State = true, SortKey = "state" },
        new("col.cpu", static (ref Html h, StackLine s) => StackCells.Cell(ref h, "cpu", s).Write(ref h)) { LiveKey = "cpu", End = true, SortKey = "cpu", Width = ColumnWidth.Small, Priority = ColumnPriority.Medium },
        new("col.memory", static (ref Html h, StackLine s) => StackCells.Cell(ref h, "ram", s).Write(ref h)) { LiveKey = "ram", End = true, SortKey = "ram", Width = ColumnWidth.Small },
        new("col.port", (ref Html h, StackLine s) =>
        {
            var ports = Published(s);
            if (ports.Count == 0) return;
            var port = ports[0].HostPort.ToString(CultureInfo.InvariantCulture);
            h.Open(Tag.A); h.Set(Attr.Href, "http://" + host + ":" + port); h.NewTab(); h.Text(port); h.Close(Tag.A);
            if (ports.Count > 1) h.Text(" +" + (ports.Count - 1).ToString(CultureInfo.InvariantCulture));
        }) { End = true, PhoneHide = true, Width = ColumnWidth.Small, Priority = ColumnPriority.Medium },
        new("col.address", static (ref Html h, StackLine s) =>
        {
            if (s.Address is not { Length: > 0 } address) return;
            h.Open(Tag.A); h.Set(Attr.Href, "https://" + address); h.NewTab(); h.Text(address); h.Close(Tag.A);
        }) { PhoneHide = true, Width = ColumnWidth.Narrow, Priority = ColumnPriority.Medium },
        new("col.update", static (ref Html h, StackLine s) => { if (s.Update is not null) StateTag.Write(ref h, "warn", "stk.update.offered", null, Signs.Update); }) { Width = ColumnWidth.Small },
        ];
        // the column of the offered updates is there only when a stack has one
        return updates ? columns : columns[..^1];
    }

    public static Table<StackLine> Build(IReadOnlyList<StackLine> lines, OverviewView view, bool canWrite, string host, string here, IComponent empty, IComponent head, IComponent foot, TableSort sort)
    {
        var updates = view.Stacks.Any(s => s.Update is not null);
        return new(lines, Columns(view, host, updates), "stacks.none")
        {
            LabelKey = "stacks.label", Explorer = true, Key = "stacks", Head = head, Foot = foot, Sort = sort, Empty = empty,
            Live = new TableLive<StackLine>(LiveNames.StreamStackCells, StackCells.LiveId),
            RowMenu = canWrite ? Menu with { Flags = s => Flags(s, true) } : ReadMenu,
            Actions = (ref Html h, StackLine s) => Keys(ref h, s, canWrite, here, updates),
        };
    }
}
