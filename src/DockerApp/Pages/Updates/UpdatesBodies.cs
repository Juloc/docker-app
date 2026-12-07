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
        _ => new("off", "upd.state.held", "pause"),
    };

    private static IComponent Mono(string text) => new El(Tag.Span, new Text(text)).Class("mono");

    /// <summary>The line under a row's state: why it waits, why it failed, what the core program said.</summary>
    private static IComponent Note(UpdateRow r)
    {
        var parts = new Sequence();
        if (r.State == "waiting" && r.Candidate.MayRunFrom is { } from) parts.Add(new SayAt("upd.from_date", "when", from));
        else if (r.State == "failed" && r.Code is { } code) parts.Add(new T("upd.err." + (HasText(code) ? code : "other")));
        else if (r.Core is { } ask) parts.Add(new SayAt(ask.State is null ? "upd.core.asked" : "upd.core.state." + ask.State, "when", ask.AskedAt));
        else if (r.State == "core") parts.Add(new T("upd.core.by_night"));
        else if (r.State == "manual") parts.Add(new T("upd.manual_text"));
        else if (r.State == "major") parts.Add(new T("upd.major_text"));
        else if (r.State == "held") parts.Add(new T("upd.held_text"));
        return parts;
    }

    public static bool HasText(string code) => Known.Contains(code);

    public static readonly string[] Known =
    [
        "copy_failed", "disk_full", "no_backup_dir", "rolled_back", "rollback_failed", "guard_error", "not_running", "stop_failed", "text_only", "unsafe_compose", "needs_dump", "not_healthy", "unpinned", "nothing_to_do", "busy", "update_busy",
        "registry_unreachable", "registry_not_found", "registry_denied", "registry_rate_limited", "registry_bad_answer", "tool_failed", "compose_unavailable", "compose_unreadable", "too_many", "deploy_busy", "stale_base", "failed", "cancelled", "not_found",
        "no_space", "julos_in_use", "no_request_folder", "other",
    ];

    private static IComponent NotesCell(UpdateCandidate c)
    {
        var all = new Sequence();
        if (!string.IsNullOrEmpty(c.Notes)) all.Add(new El(Tag.Span, new Text(c.Notes)).Class("dk-note").Set(Attr.Title, c.Notes));
        if (c.NotesUrl is { } url) all.Add(new El(Tag.A, new T("upd.notes_link")).Set(Attr.Href, url).Set(Attr.Rel, "noopener noreferrer").Set(Attr.Target, "_blank"));
        return all;
    }

    private static IComponent Change(UpdateCandidate c) => new T("upd.change." + c.Change);

    public static IComponent Table(UpdatesView v, bool canWrite)
    {
        if (v.Rows.Count == 0)
            return new EmptyState(Ic.CheckCircle, v.CheckedAt is null ? "upd.never" : "upd.none", v.CheckedAt is null ? "upd.never.text" : "upd.none.text");
        DenseCol[] columns = [new("col.kind", PhoneHide: true), new("col.change", PhoneHide: true), new("col.from_to"), new("col.state"), new("col.notes", PhoneHide: true, Wide: true)];
        var ticked = new HashSet<string>(StringComparer.Ordinal);
        var rows = v.Rows;
        return new DenseTable<UpdateRow>("upd.label", "col.stack", columns, rows, r => Row(r, canWrite, ticked), actions: canWrite, tickForm: canWrite ? BulkBar.FormId("updates") : null);
    }

    private static DenseRow Row(UpdateRow r, bool canWrite, HashSet<string> ticked)
    {
        var c = r.Candidate;
        var may = canWrite && r.State is "ready" or "major" or "held" or "failed" && !c.Core && c.Rewritable && c.MayRunFrom is null;
        var tick = may && ticked.Add(c.Stack) ? c.Stack : null;
        var fromTo = Mono(c.From + " → " + c.To);
        IComponent name = new Text(c.Stack + (c.Service == c.Stack ? "" : " · " + c.Service));
        var note = Note(r);
        return new DenseRow("/stacks/" + c.Stack, name,
            [new El(Tag.Span, new T("kind." + c.Kind)).Class("dk-kind"), Change(c), fromTo, new Sequence().Add(StackTags.Of(TagOf(r))).Add(note), NotesCell(c)],
            may ? new El(Tag.Span, new LinkButton("/updates/run?t=" + Uri.EscapeDataString(c.Stack), "upd.now_one", ButtonKind.Quiet) { IconName = "upload" }).Class("dk-acts") : null,
            StackTags.Of(TagOf(r)), Mono(c.From + " → " + c.To), Tick: tick);
    }

    public static IComponent Done(UpdatesView v)
    {
        var panel = new El(Tag.Section).Class("panel").Class("table-panel");
        panel.Add(new El(Tag.Div, new El(Tag.Span, new T("upd.done_title"))).Class("dk-dpanel-h"));
        if (v.Done.Count == 0) { panel.Add(new El(Tag.P, new T("upd.done_none")).Class("muted")); return panel; }
        DenseCol[] columns = [new("col.stack"), new("col.from_to", PhoneHide: true), new("col.state"), new("col.who", PhoneHide: true)];
        panel.Add(new DenseTable<UpdateDone>("upd.done_label", "col.time", columns, v.Done, d =>
        {
            var ok = !HistoryRules.Failures.Contains(d.Result) && d.Result != "running";
            var tag = StackTags.Of(d.Result == "running" ? new StackTag("warn", "act.state.run", "refresh") : ok ? new StackTag("ok", "act.state.done", "check-circle") : new StackTag("danger", "upd.state.failed", "alert"));
            return new DenseRow("/stacks/" + d.Stack, new AgoText(d.At), [new Text(d.Stack), Mono(d.Target ?? ""), new Sequence().Add(tag).Add(ok || d.Result == "running" ? new Text("") : new El(Tag.Span, new T("upd.err." + (HasText(d.Result) ? d.Result : "other"))).Class("rm")), new T("history.who." + d.WhoKind)],
                ok ? new LinkButton("/stacks/" + d.Stack + "?tab=versions", "upd.back", ButtonKind.Quiet) { IconName = "left" } : null, tag, new Written((ref Html h) => h.Plain("col.stack") + " " + d.Stack), PhoneTitle: new Text(d.Stack));
        }));
        return panel;
    }

    public static IComponent Side(UpdatesView v)
    {
        var w = v.Window;
        var window = new El(Tag.Section, KitParts.Title(new T("upd.window")), new Sequence().Add(
            KitParts.Kv(new T("upd.k.window"), new T(w.On ? "upd.on" : "upd.off")))).Class("card").Class("pad").Class("stack").Class("s");
        if (w.On)
        {
            window.Add(KitParts.Kv(new T("upd.k.days"), new T("upd.day." + DayWord(w))));
            window.Add(KitParts.Kv(new T("upd.k.time"), new Text(w.StartHour.ToString("00", CultureInfo.InvariantCulture) + ":00 – " + ((w.StartHour + w.Hours) % 24).ToString("00", CultureInfo.InvariantCulture) + ":00")));
            if (v.NextStart is { } next) window.Add(KitParts.Kv(new T("upd.k.next"), new Text(next.ToString("ddd HH:mm", CultureInfo.InvariantCulture))));
        }
        window.Add(KitParts.Kv(new T("upd.k.checked"), v.CheckedAt is { } at ? new AgoText(at) : new T("upd.never_checked")));
        window.Add(KitParts.Kv(new T("upd.k.before"), new T("upd.always_copy")));
        window.Add(KitParts.Kv(new T("upd.k.after"), new T("upd.way_back")));
        window.Add(new El(Tag.P, new T(w.On ? "upd.window_on_text" : "upd.window_off_text")).Class("field-hint"));
        window.Add(new LinkButton("/settings/updates", "upd.change", ButtonKind.Tonal));
        var core = new El(Tag.Section, KitParts.Title(new T("upd.core")),
            KitParts.Kv(new T("upd.k.julos"), new T(!v.JulosKnown ? "upd.julos.unknown" : v.JulosInUse ? "upd.julos.in_use" : "upd.julos.free")),
            new El(Tag.P, new T("upd.core_text")).Class("field-hint")).Class("card").Class("pad").Class("stack").Class("s");
        return new El(Tag.Div, window, core).Class("stack");
    }

    private static string DayWord(WindowSettings w) => UpdateRules.DayWords.FirstOrDefault(word => word != "all" && UpdateRules.DaysOf(word).SetEquals(w.Days)) ?? "all";

    // ------------------------------------------------------------------ a run

    private static string StepKind(StepState s) => s switch { StepState.Done => "ok", StepState.Run => "wait", StepState.Failed => "danger", _ => "no" };

    public static IComponent Run(UpdateRunView r)
    {
        var body = new Sequence();
        body.Add(new El(Tag.H1, new T("upd.run_title"), new Text(" · "), new Counted("upd.n_stacks", r.Items.Count)).Class("page-title"));
        body.Add(new El(Tag.P, r.Done ? new Say("upd.run_done_text", ("ok", N(r.Worked)), ("failed", N(r.Failed))) : new Say("upd.run_progress", ("done", N(r.Ended)), ("n", N(r.Items.Count)))).Class("page-sub"));
        body.Add(new Card(null, KitParts.List(r.Items.Select(Item))));
        if (!r.Done) body.Add(new Meter(r.Percent, 100) { LabelKey = "act.progress" });
        body.Add(KitParts.Quiet(Ic.Lock, new SayAt("act.audited", "when", r.Started, ("person", r.Person))));
        body.Add(new LinkButton("/updates", "act.done_button", r.Done ? ButtonKind.Primary : ButtonKind.Tonal) { Wide = true });
        return body;
    }

    private static El Item(UpdateItem i)
    {
        var (icon, tone) = i.State switch { StepState.Done => ("check-circle", ""), StepState.Run => ("refresh", "f"), StepState.Failed => ("alert", "d"), _ => ("clock", "") };
        IComponent sub = i.Code is { } code ? new T("upd.err." + (HasText(code) ? code : "other")) : new Text("");
        var steps = i.Steps.Where(s => s.State != StepState.Wait || i.State != StepState.Failed).Select(s => (IComponent)new Badge("upd.step." + s.Key, StepKind(s.State)));
        return KitParts.Row(icon, tone, new Text(i.Label), sub, "/stacks/" + i.Stack, i.State == StepState.Failed, null, steps);
    }
}
