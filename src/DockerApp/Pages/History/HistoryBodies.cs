using Base.Ui;
using DockerApp.Machine;

namespace DockerApp.History;

/// <summary>
/// The body of the history, made from the same page of lines by the page and by the tab of a stack: the dense table (the time first; on a phone the kit's two-line row with what was done on top), the filter chips and the link to the lines after these.
/// Every text is a key; names (a stack, a container, a person) are data and encoded. A copy that can still be used offers "Undo" as a link to the question page (no script needed).
/// </summary>
public static class HistoryBodies
{
    public static string Address(string? filter, string? stack, string? cursor = null)
    {
        var pairs = new List<string>();
        if (filter is "actions" or "errors") pairs.Add("f=" + filter);
        if (stack is not null) pairs.Add("stack=" + Uri.EscapeDataString(stack));
        if (cursor is not null) pairs.Add("c=" + Uri.EscapeDataString(cursor));
        return pairs.Count == 0 ? "/history" : "/history?" + string.Join('&', pairs);
    }

    public static IComponent FilterChips(string filter, string? stack) => new Chips("history.filter",
        new Chip(Address(null, stack), "chip.all", filter == "all"),
        new Chip(Address("actions", stack), "history.chip.actions", filter == "actions"),
        new Chip(Address("errors", stack), "history.chip.errors", filter == "errors"));

    private static string DoerKey(HistoryLine l) => l.WhoKind switch { "ai" => "history.who.ai", "window" => "history.who.window", "docker" => "history.who.docker", "schedule" => "history.who.schedule", _ => "history.who.person" };

    private static void WhoText(ref Html h, HistoryLine l)
    {
        switch (l.WhoKind)
        {
            case "ai": h.T("history.who.ai"); if (l.Chat is { Length: > 0 } chat) h.Text(": " + chat); else if (l.WhoId.Length > 0) h.Text(": " + l.WhoId); break;
            case "person": h.Text(l.WhoId); break;
            case "schedule": h.T("history.who.schedule"); h.Text(": " + DockerApp.Schedules.ScheduleDesk.NameOf(l.WhoId)); break;
            default: h.T(DoerKey(l)); break;
        }
    }

    private static void WhatText(ref Html h, HistoryLine l)
    {
        if (HistoryRules.HasText(l.Action)) h.T("history.action." + l.Action); else { new MonoText(l.Action).Write(ref h); }
        // an event of Docker that came again inside the repeat window is one line that counts (slice 7)
        if (l.Times > 1) { h.Text(" ×"); h.Num(l.Times); }
        foreach (var subject in HistoryRules.Subjects(l.Action, l.Stack, l.Target)) { h.Text(" "); new MonoText(subject).Write(ref h); }
    }

    private static void ResultTag(ref Html h, HistoryLine l, DateTimeOffset now)
    {
        switch (HistoryRules.State(l.Result, l.At, now))
        {
            case "danger": StateTag.Write(ref h, "blocked", "history.result." + HistoryRules.Word(l.Result, l.At, now), null, "x-circle"); break;
            case "warn": StateTag.Write(ref h, "waiting", "history.result.running", null, "refresh"); break;
            default: StateTag.Write(ref h, "ok", "history.result.ok"); break;
        }
    }

    /// <summary>What the copy of a line says, in words (the action itself, undo or the recording, is in the line's panel).</summary>
    private static string CopyKey(HistoryLine l)
    {
        if (l.Action is "terminal.open" or "terminal.close") return l.TerminalId is not null ? "history.recording" : "history.recording_gone";
        if (l.CopyId is null) return "";
        if (l.CanUndo) return "history.copy.kept";
        return l.UndoState switch { "done" => "history.copy.done", "expired" => "history.copy.expired", _ => l.CopyUsable ? "history.copy.kept" : "history.copy.gone" };
    }

    private static string Path(HistoryLine l) => "/history/" + l.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The panel of a line: who did what to which stack, how it ended, and the way to undo it or to look at the recording (UI-22).</summary>
    public static SidePanel Panel(HistoryLine l, DateTimeOffset now, bool canWrite, string closeHref)
    {
        var facts = new List<(string, IComponent)>
        {
            ("col.time", new Moment(l.At)),
            ("col.who", new Written((ref Html h) => { WhoText(ref h, l); return ""; })),
            ("col.what", new Written((ref Html h) => { WhatText(ref h, l); return ""; })),
            ("col.result", new Written((ref Html h) => { ResultTag(ref h, l, now); return ""; })),
        };
        if (l.Stack is { } s) facts.Insert(3, ("col.stack", new El(Tag.A, new Text(s)).Set(Attr.Href, "/stacks/" + s)));
        if (CopyKey(l) is { Length: > 0 } copy) facts.Add(("col.copy", new T(copy)));
        var buttons = new List<IComponent>();
        if (canWrite && l.Action is "terminal.open" or "terminal.close" && l.TerminalId is { } id) buttons.Add(new LinkButton("/terminals/" + id.ToString("N"), "history.recording", ButtonKind.Primary) { IconName = "play" });
        else if (canWrite && l.CopyId is { } copyId && l.CanUndo) buttons.Add(new PostButton("/copies/" + copyId.ToString("N") + "/restore", "history.undo") { Kind = ButtonKind.Primary, Mini = false, IconName = "left" });
        return new SidePanel(closeHref, new FactList(facts)) { TitleKey = "actlog.title", Foot = buttons.Count > 0 ? Explorer.PanelFoot([.. buttons]) : null };
    }

    /// <summary>The lines as the base's explorer table (decision 424): what was done leads to the line's panel (on the history page), the who, what and result are words, the copy is a word and its action stands in the panel. <paramref name="head"/> is the one bar (the chips).</summary>
    public static IComponent Body(HistoryPageView v, DateTimeOffset now, bool canWrite, IComponent? head, Func<string, string>? nextAddress = null, bool panel = false, Guid? open = null)
    {
        if (v.Lines.Count == 0)
        {
            var empty = new EmptyState(Ic.Search, "history.none", v.Filter == "errors" ? "history.none.errors" : "history.none.text");
            return head is null ? empty : new Sequence().Add(new El(Tag.Div, head).Class("stack")).Add(empty);
        }
        var listAddress = Address(v.Filter, v.Stack, null);
        // the first column is the title of a phone row: what was done leads to the line's panel; the time and the result stand in its second line
        Column<HistoryLine>[] columns =
        [
            panel ? new("col.what", static (ref Html h, HistoryLine l) => WhatText(ref h, l)) { Link = (ref Html h, HistoryLine l) => h.Set(Attr.Href, listAddress + (listAddress.Contains('?') ? "&" : "?") + TablePanel<HistoryLine>.Query + "=" + RowIds.Of(Path(l))), Wrap = true }
                  : new("col.what", static (ref Html h, HistoryLine l) => WhatText(ref h, l)) { Wrap = true },      // the line of a release carries its reason: never cut
            new("col.result", (ref Html h, HistoryLine l) => ResultTag(ref h, l, now)) { State = true },
            new("col.time", static (ref Html h, HistoryLine l) => h.At(l.At)) { Wrap = true },
            new("col.who", static (ref Html h, HistoryLine l) => WhoText(ref h, l)) { From = ColumnFrom.M, PhoneHide = true, Wrap = true },
            new("col.stack", static (ref Html h, HistoryLine l) => h.Text(l.Stack ?? "–")) { From = ColumnFrom.M, PhoneHide = true },
            new("col.copy", static (ref Html h, HistoryLine l) => { if (CopyKey(l) is { Length: > 0 } k) h.T(k); else h.Text("–"); }) { From = ColumnFrom.L, PhoneHide = true },
        ];
        var next = v.Next is null ? null : nextAddress is null ? Address(v.Filter, v.Stack, v.Next) : nextAddress(v.Next);
        return new Table<HistoryLine>(v.Lines, columns, "history.none")
        {
            LabelKey = "history.label", Explorer = true, Key = panel ? "history" : "history-stack", Head = head, Foot = Explorer.Foot(v.Lines.Count, next),
            Panel = panel ? new TablePanel<HistoryLine>("/panels/history/", "", static l => RowIds.Of(Path(l))) { IsOpen = l => RowIds.Of(Path(l)) == open } : null,
        };
    }
}
