using System.Globalization;
using Base.Ui;
using DockerApp.Actions;
using DockerApp.History;
using DockerApp.Machine;

namespace DockerApp.Updates;

/// <summary>What the pages of the updates are made of: the table of candidates, the list of what was done, the side cards, and the body of a run. Words only through texts (I18N-01); a note of the catalog and a name are plain text, never markup (SEC-05).</summary>
public static class UpdatesBodies
{
    private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static StackTag TagOf(UpdateRow r) => r.State switch
    {
        "ready" => new("ok", "upd.state.ready", "clock"),
        "waiting" => new("warn", "upd.state.waiting", "clock"),
        "major" => new("warn", "upd.state.major", "alert"),
        "manual" => new("warn", "upd.state.manual", "alert"),
        "core" => new("ok", "upd.state.core", "shield"),
        "failed" => new("danger", "upd.state.failed", "alert"),
        "runs_other" => new("warn", "upd.state.runs_other", "alert"),
        "side_file_missing" => new("warn", "upd.state.side_file_missing", "alert"),
        "runs_unlike_stored" => new("warn", "upd.state.runs_unlike_stored", "alert"),
        _ => new("off", "upd.state.held", "pause"),
    };

    /// <summary>The line under a row's state: why it waits, why it failed, what the core program said.</summary>
    private static IComponent Note(UpdateRow r)
    {
        var parts = new Sequence();
        if (r.State == "waiting" && r.Candidate.MayRunFrom is { } from) parts.Add(new SayAt("upd.from_date", "when", from));
        else if (r.State == "failed" && r.Code is { } code) parts.Add(new T("upd.err." + (HasText(code) ? code : "other")));
        else if (r.Core is { } ask) parts.Add(new SayAt(ask.State is null ? "upd.core.asked" : "upd.core.state." + ask.State, "when", ask.AskedAt));
        else if (r.State == "core") parts.Add(new T("upd.core.by_night"));
        else if (r.State == "manual") parts.Add(new T(r.Code is { } why ? "upd.err." + why : "upd.manual_text"));
        else if (r.State == "major") parts.Add(new T("upd.major_text"));
        else if (r.State == "held") parts.Add(new T("upd.held_text"));
        else if (NeedsHand(r))
        {
            // the way out is the stack's own file
            parts.Add(r.State == "runs_other" ? r.Candidate.IsUpdate ? Why(r) : new Say("upd.runs_other_text", ("stored", r.Candidate.Image), ("runs", r.Candidate.Runs ?? ""))
                : r.State == "side_file_missing" ? new Say("upd.side_file_text", ("file", r.Candidate.Runs ?? "")) : new Say("upd.unlike_text", ("what", r.Candidate.Runs ?? "")));
            parts.Add(new Text(" "));
            parts.Add(EditLink(r));
        }
        return parts;
    }

    /// <summary>A row that no update is offered for (decisions 219, 246, 248): it says why and leads to the stack's own file.</summary>
    public static bool NeedsHand(UpdateRow r) => r.State is "runs_other" or "side_file_missing" or "runs_unlike_stored";

    /// <summary>The short reason of a row no update is offered for (decision 251): the missing file, what runs beside the file, or what runs instead.</summary>
    private static Say Why(UpdateRow r) => new(r.State == "side_file_missing" ? "upd.why.side_file_missing" : r.State == "runs_unlike_stored" ? "upd.why.runs_unlike_stored" : "upd.why.runs_other", ("what", r.Candidate.Runs ?? ""));

    // the way out of such a row: the stack's own file
    private static El EditLink(UpdateRow r) => new El(Tag.A, new T("upd.edit_link")).Set(Attr.Href, "/stacks/" + Uri.EscapeDataString(r.Candidate.Stack) + "/edit");

    // the head line a second table says what it is with
    private static El Head(string key) => new El(Tag.Div, new El(Tag.B, new T(key))).Class("table-bar-head");

    public static bool HasText(string code) => Known.Contains(code);

    public static readonly string[] Known =
    [
        "copy_failed", "disk_full", "no_backup_dir", "rolled_back", "rollback_failed", "guard_error", "not_running", "stop_failed", "text_only", "unsafe_compose", "needs_dump", "not_healthy", "unpinned", "nothing_to_do", "busy", "update_busy",
        "registry_unreachable", "registry_not_found", "registry_denied", "registry_rate_limited", "registry_bad_answer", "tool_failed", "compose_unavailable", "compose_unreadable", "too_many", "deploy_busy", "stale_base", "failed", "cancelled", "not_found",
        "no_space", "julos_in_use", "no_request_folder", "running_newer", "database_major", "cold_copy_failed", "network_lost", "side_file_missing", "runs_unlike_stored", "docker_unavailable", "not_released", "no_address_range", "other",
    ];

    private static IComponent NotesCell(UpdateCandidate c)
    {
        var all = new Sequence();
        if (!string.IsNullOrEmpty(c.Notes)) all.Add(new El(Tag.Span, new Text(c.Notes)).Class("dk-note").Set(Attr.Title, c.Notes));
        if (c.NotesUrl is { } url) all.Add(new El(Tag.A, new T("upd.notes_link")).Set(Attr.Href, url).Set(Attr.Rel, "noopener noreferrer").Set(Attr.Target, "_blank"));
        return all;
    }

    private static IComponent Change(UpdateCandidate c) => new T("upd.change." + c.Change);

    // a row that is no update does not show a way from one to the other
    private static string FromTo(UpdateRow r) => r.Candidate.From + (r.State == "runs_other" && !r.Candidate.IsUpdate ? " ≠ " : " → ") + r.Candidate.To;

    private static string Path(UpdateRow r) => "/stacks/" + r.Candidate.Stack;

    private static string Name(UpdateCandidate c) => c.Stack + (c.Service == c.Stack ? "" : " · " + c.Service);

    /// <summary>Whether a person may start this update from here: it is ready (or held, failed, major), the app may rewrite it and it waits for nothing.</summary>
    public static bool May(UpdateRow r) => r.State is "ready" or "major" or "held" or "failed" && !r.Candidate.Core && r.Candidate.Rewritable && r.Candidate.MayRunFrom is null;

    // the columns of the updates (UI-17, UI-18): the stack leads to its page, the state is a tag with the line that says why under it, the notes stand last
    private static readonly Column<UpdateRow>[] Columns =
    [
        new("col.stack", static (ref Html h, UpdateRow r) => h.Text(Name(r.Candidate))) { Link = static (ref Html h, UpdateRow r) => h.Set(Attr.Href, "/stacks/" + Uri.EscapeDataString(r.Candidate.Stack)) },
        new("col.state", static (ref Html h, UpdateRow r) => { StackTags.Write(ref h, TagOf(r)); }),
        new("col.from_to", static (ref Html h, UpdateRow r) => { new MonoText(FromTo(r)).Write(ref h); }) { OwnLine = false },
        new("col.change", static (ref Html h, UpdateRow r) => { if (r.Candidate.Change.Length > 0) h.T("upd.change." + r.Candidate.Change); }) { From = ColumnFrom.M, PhoneHide = true },
        new("col.kind", static (ref Html h, UpdateRow r) => h.T("kind." + r.Candidate.Kind)) { From = ColumnFrom.L, PhoneHide = true },
        new("col.notes", static (ref Html h, UpdateRow r) => Note(r).Write(ref h)) { From = ColumnFrom.L, PhoneHide = true },
    ];

    // the rows no update is offered for: the reason stands in a line of its own that wraps, on a phone too (no hover needed)
    private static readonly Column<UpdateRow>[] HandColumns =
    [
        new("col.stack", static (ref Html h, UpdateRow r) => h.Text(Name(r.Candidate))) { Link = static (ref Html h, UpdateRow r) => h.Set(Attr.Href, "/stacks/" + Uri.EscapeDataString(r.Candidate.Stack)) },
        new("col.state", static (ref Html h, UpdateRow r) => { StackTags.Write(ref h, TagOf(r)); }),
        new("col.reason", static (ref Html h, UpdateRow r) => new Sequence().Add(Why(r)).Add(new Text(" ")).Add(EditLink(r)).Write(ref h)) { OwnLine = true, Wrap = true },
    ];

    private static string Go(string what) => "/go/" + TableMenu<UpdateRow>.IdMark + "/" + what;

    private static readonly TableMenu<UpdateRow> MenuRead = new(static r => RowIds.Of(Path(r)), MenuItem.Link("row.open", Go("page"), Ic.Eye), MenuItem.Link("versions.title", Go("versions"), "left"));

    private static readonly TableMenu<UpdateRow> MenuWrite = new(static r => RowIds.Of(Path(r)),
        MenuItem.Link("row.open", Go("page"), Ic.Eye), MenuItem.Link("versions.title", Go("versions"), "left"),
        MenuItem.Separator(),
        MenuItem.Post("upd.now_one", Go("run"), "upload"));

    // (decision 248) a row no update is offered for has no "update now": its menu leads to the stack's file instead
    private static readonly TableMenu<UpdateRow> MenuHand = new(static r => RowIds.Of(Path(r)),
        MenuItem.Link("row.open", Go("page"), Ic.Eye), MenuItem.Link("versions.title", Go("versions"), "left"), MenuItem.Link("sk.act.compose", Go("edit"), "file"));

    /// <summary>The panel of an update: the facts and the way to update it now.</summary>
    public static SidePanel Panel(UpdateRow r, bool canWrite)
    {
        var c = r.Candidate;
        var facts = new List<(string, IComponent)>
        {
            ("col.state", new Sequence().Add(StackTags.Of(TagOf(r))).Add(new Text(" ")).Add(Note(r))),
            ("col.from_to", new MonoText(FromTo(r))),
            ("col.kind", new T("kind." + c.Kind)),
        };
        if (c.Change.Length > 0) facts.Insert(2, ("col.change", Change(c)));
        if (!string.IsNullOrEmpty(c.Notes) || c.NotesUrl is not null) facts.Add(("col.notes", NotesCell(c)));
        var buttons = new List<IComponent> { new LinkButton("/stacks/" + c.Stack, "row.open", ButtonKind.Quiet) { IconName = Ic.Eye } };
        if (canWrite && May(r)) buttons.Insert(0, new PostButton("/updates/run", "upd.now_one") { Kind = ButtonKind.Primary, Mini = false, IconName = "upload", Fields = [("t", c.Stack)] });
        return new SidePanel("/updates", new FactList(facts)) { Title = Name(c), Foot = Explorer.PanelFoot([.. buttons]) };
    }

    public static IComponent Table(UpdatesView v, bool canWrite, Guid? open, TableSelection<UpdateRow>? selection)
    {
        if (v.Rows.Count == 0)
            return new EmptyState(Ic.CheckCircle, v.CheckedAt is null ? "upd.never" : "upd.none", v.CheckedAt is null ? "upd.never.text" : "upd.none.text");
        // one table has one menu for all its rows: the rows no update is offered for stand in a table of their own
        var ready = v.Rows.Where(r => !NeedsHand(r)).ToList();
        var hand = v.Rows.Where(NeedsHand).ToList();
        var all = new El(Tag.Div).Class("stack");
        if (ready.Count > 0) all.Add(Rows(ready, "updates", canWrite ? MenuWrite : MenuRead, open, selection, new Say("upd.count", ("n", N(Count(v))))));
        if (hand.Count > 0) all.Add(Rows(hand, "updates-hand", canWrite ? MenuHand : MenuRead, open, null, new Counted("upd.n_stacks", hand.Select(r => r.Candidate.Stack).Distinct().Count())));
        return all;
    }

    private static Table<UpdateRow> Rows(IReadOnlyList<UpdateRow> rows, string key, TableMenu<UpdateRow> menu, Guid? open, TableSelection<UpdateRow>? selection, IComponent status) => new(rows, key == "updates" ? Columns : HandColumns, "upd.none")
    {
        LabelKey = key == "updates" ? "upd.label" : "upd.hand_label", Explorer = true, Key = key,
        // the second table says what it is (decision 251)
        Head = key == "updates" ? null : Head("upd.hand_title"), Selection = selection, Status = new TableStatus(status),
        Panel = new TablePanel<UpdateRow>("/panels/updates/", "", static r => RowIds.Of(Path(r))) { IsOpen = r => RowIds.Of(Path(r)) == open },
        RowMenu = menu,
    };

    /// <summary>How many updates there are: a row that only says why there is none is not one.</summary>
    public static int Count(UpdatesView v) => v.Rows.Count(r => r.Candidate.IsUpdate);

    /// <summary>The ticks of the updates: only an update that may be started from here, and one per stack; none of a stack that runs another version than stored (nothing of it would roll out).</summary>
    public static TableSelection<UpdateRow> Selection(UpdatesView v)
    {
        var chosen = new HashSet<UpdateRow>();
        var stacks = v.Rows.Where(r => r.State == "runs_other").Select(r => r.Candidate.Stack).ToHashSet(StringComparer.Ordinal);
        foreach (var r in v.Rows) if (May(r) && stacks.Add(r.Candidate.Stack)) chosen.Add(r);
        return new("/bulk/updates/ask", "t", static (ref Html h, UpdateRow r) => h.Set(Attr.Value, r.Candidate.Stack), new BulkAction("upd.now", "update", "upload")) { Choosable = r => chosen.Contains(r) };
    }

    private static readonly Column<UpdateDone>[] DoneColumns =
    [
        new("col.time", static (ref Html h, UpdateDone d) => h.Ago(d.At)) { Link = static (ref Html h, UpdateDone d) => h.Set(Attr.Href, "/stacks/" + Uri.EscapeDataString(d.Stack)) },
        new("col.stack", static (ref Html h, UpdateDone d) => h.Text(d.Stack)),
        new("col.state", static (ref Html h, UpdateDone d) =>
        {
            if (d.Result == "running") StateTag.Write(ref h, "waiting", "act.state.run", null, "refresh");
            else if (HistoryRules.Failures.Contains(d.Result)) StateTag.Write(ref h, "warn", "upd.state.failed");
            else StateTag.Write(ref h, "ok", "act.state.done");
        }),
        new("col.from_to", static (ref Html h, UpdateDone d) => { new MonoText(d.Target ?? "").Write(ref h); }) { From = ColumnFrom.M, PhoneHide = true },
        new("col.who", static (ref Html h, UpdateDone d) => h.T("history.who." + d.WhoKind)) { From = ColumnFrom.L, PhoneHide = true },
    ];

    private static readonly TableMenu<UpdateDone> DoneMenu = new(static d => RowIds.Of("/stacks/" + d.Stack), MenuItem.Link("row.open", "/go/" + TableMenu<UpdateDone>.IdMark + "/page", Ic.Eye), MenuItem.Link("upd.back", "/go/" + TableMenu<UpdateDone>.IdMark + "/versions", "left"));

    public static IComponent Done(UpdatesView v) => new Table<UpdateDone>(v.Done, DoneColumns, "upd.done_none")
    {
        LabelKey = "upd.done_label", Explorer = true, Key = "updates-done", RowMenu = DoneMenu,
        Head = Head("upd.done_title"),
        Empty = new Card(null, new Muted("upd.done_none")),
    };

    public static IComponent Side(UpdatesView v, IComponent? editor = null, bool canEdit = false)
    {
        var w = v.Window;
        // the card of the window opens in place to edit (owner's C5): the form takes its place, with a way back
        if (editor is not null) return new El(Tag.Div, new El(Tag.Div, editor, new LinkButton("/updates", "common.cancel", ButtonKind.Quiet) { IconName = "x" }).Class("stack"), Core(v)).Class("stack");
        var window = new El(Tag.Section, new BlockTitle(new T("upd.window")), new Sequence().Add(
            new ValueLine(new T("upd.k.window"), new T(w.On ? "upd.on" : "upd.off")))).Class("card").Class("pad").Class("stack").Class("s");
        if (w.On)
        {
            window.Add(new ValueLine(new T("upd.k.days"), new T("upd.day." + DayWord(w))));
            window.Add(new ValueLine(new T("upd.k.time"), new Text(w.StartHour.ToString("00", CultureInfo.InvariantCulture) + ":00 – " + ((w.StartHour + w.Hours) % 24).ToString("00", CultureInfo.InvariantCulture) + ":00")));
            if (v.NextStart is { } next) window.Add(new ValueLine(new T("upd.k.next"), new Moment(new DateTimeOffset(next, v.Zone.GetUtcOffset(next)))));
        }
        window.Add(new ValueLine(new T("upd.k.checked"), v.CheckedAt is { } at ? new AgoText(at) : new T("upd.never_checked")));
        window.Add(new ValueLine(new T("upd.k.before"), new T("upd.always_copy")));
        window.Add(new ValueLine(new T("upd.k.after"), new T("upd.way_back")));
        window.Add(new El(Tag.P, new T(w.On ? "upd.window_on_text" : "upd.window_off_text")).Class("field-hint"));
        if (canEdit) window.Add(new LinkButton("/updates?edit=window", "upd.change", ButtonKind.Tonal));
        return new El(Tag.Div, window, Core(v)).Class("stack");
    }

    private static IComponent Core(UpdatesView v) => new El(Tag.Section, new BlockTitle(new T("upd.core")),
        new ValueLine(new T("upd.k.julos"), new T(!v.JulosKnown ? "upd.julos.unknown" : v.JulosInUse ? "upd.julos.in_use" : "upd.julos.free")),
        new El(Tag.P, new T("upd.core_text")).Class("field-hint")).Class("card").Class("pad").Class("stack").Class("s");

    private static string DayWord(WindowSettings w) => UpdateRules.DayWords.FirstOrDefault(word => word != "all" && UpdateRules.DaysOf(word).SetEquals(w.Days)) ?? "all";

    // ------------------------------------------------------------------ a run

    private static string StepKind(StepState s) => s switch { StepState.Done => "ok", StepState.Run => "wait", StepState.Failed => "danger", _ => "no" };

    public static IComponent Run(UpdateRunView r)
    {
        var body = new Sequence();
        body.Add(new El(Tag.H1, new T("upd.run_title"), new Text(" · "), new Counted("upd.n_stacks", r.Items.Count)).Class("page-title"));
        body.Add(new El(Tag.P, r.Done ? new Say("upd.run_done_text", ("ok", N(r.Worked)), ("failed", N(r.Failed))) : new Say("upd.run_progress", ("done", N(r.Ended)), ("n", N(r.Items.Count)))).Class("page-sub"));
        body.Add(new Card(null, new RowList(r.Items.Select(Item))));
        if (!r.Done) body.Add(new Meter(r.Percent, 100) { LabelKey = "act.progress" });
        body.Add(new QuietLine(Ic.Lock, new SayAt("act.audited", "when", r.Started, ("person", r.Person))));
        body.Add(new LinkButton("/updates", "act.done_button", r.Done ? ButtonKind.Primary : ButtonKind.Tonal) { Wide = true });
        return body;
    }

    private static ListRow Item(UpdateItem i)
    {
        var (icon, tone) = i.State switch { StepState.Done => ("check-circle", ""), StepState.Run => ("refresh", "f"), StepState.Failed => ("alert", "d"), _ => ("clock", "") };
        IComponent sub = i.Code is { } code ? new T("upd.err." + (HasText(code) ? code : "other")) : new Text("");
        var steps = i.Steps.Where(s => s.State != StepState.Wait || i.State != StepState.Failed).Select(s => (IComponent)new Badge("upd.step." + s.Key, StepKind(s.State)));
        return ListRow.Of(icon, tone, new Text(i.Label), sub, "/stacks/" + i.Stack, i.State == StepState.Failed, null, steps);
    }
}
