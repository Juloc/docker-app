using System.Globalization;
using Base.Ui;
using DockerApp.Actions;
using DockerApp.History;
using DockerApp.Machine;

namespace DockerApp.Updates;

/// <summary>What the pages of the updates are made of: the list of what was done, the side cards, and the body of a run. Words only through texts (I18N-01); a note of the catalog and a name are plain text, never markup (SEC-05).</summary>
public static class UpdatesBodies
{
    private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);

    /// <summary>A row that no update is offered for (decisions 219, 246, 248): it says why and leads to the stack's own file.</summary>
    public static bool NeedsHand(UpdateRow r) => r.State is "runs_other" or "side_file_missing" or "runs_unlike_stored";

    public static bool HasText(string code) => Known.Contains(code);

    public static readonly string[] Known =
    [
        "copy_failed", "disk_full", "no_backup_dir", "rolled_back", "rollback_failed", "guard_error", "not_running", "stop_failed", "text_only", "unsafe_compose", "needs_dump", "not_healthy", "unpinned", "nothing_to_do", "busy", "update_busy",
        "registry_unreachable", "registry_not_found", "registry_denied", "registry_rate_limited", "registry_bad_answer", "tool_failed", "compose_unavailable", "compose_unreadable", "too_many", "deploy_busy", "stale_base", "failed", "cancelled", "not_found",
        "no_space", "julos_in_use", "no_request_folder", "running_newer", "database_major", "cold_copy_failed", "network_lost", "side_file_missing", "runs_unlike_stored", "docker_unavailable", "no_address_range", "other",
    ];

    /// <summary>Whether a person may start this update from here: it is ready (or held, failed, major), the app may rewrite it and it waits for nothing.</summary>
    public static bool May(UpdateRow r) => r.State is "ready" or "major" or "held" or "failed" && !r.Candidate.Core && r.Candidate.Rewritable && r.Candidate.MayRunFrom is null;

    private static void State(ref Html h, UpdateRow r)
    {
        var tag = TagOf(r);
        h.Open(Tag.Span); StackTags.Badge(ref h, tag.Kind == "danger" ? "blocked" : tag.Kind);
        // a short word that fits a phone; the whole sentence is its title
        if (r.State == "runs_other") h.AttrT(Attr.Title, "upd.state.runs_other_full");
        h.T(tag.TextKey); h.Close(Tag.Span);
    }

    /// <summary>The stacks the registries could not be asked for, as one card: their names, and the reasons when it is opened.</summary>
    public static IComponent NotChecked(IReadOnlyList<UpdateProblem> problems)
    {
        var reasons = new Sequence();
        foreach (var p in problems) reasons.Add(new El(Tag.P, new Text(p.Stack + " (" + p.Image + "): "), new T("upd.err." + p.Code)));
        return new FoldCard("upd.problem", reasons) { SubText = string.Join(", ", problems.Select(p => p.Stack).Distinct(StringComparer.Ordinal)), Lead = new Icon("alert") };
    }

    /// <summary>How many updates there are: a row that only says why there is none is not one.</summary>
    public static int Count(UpdatesView v) => v.Rows.Count(r => r.Candidate.IsUpdate && !NeedsHand(r));

    public static IComponent Side(UpdatesView v, IComponent? editor = null, bool canEdit = false)
    {
        var w = v.Window;
        // the card of the window opens in place to edit (owner's C5): the form takes its place, with a way back
        if (editor is not null) return new El(Tag.Div, new El(Tag.Div, editor, new LinkButton("/updates", "common.cancel", ButtonKind.Quiet) { IconName = "x" }).Class("stack"), Core(v)).Class("stack");      // the core is said with the window's settings only
        var window = new El(Tag.Section, new BlockTitle(new T("upd.window")), new Sequence().Add(
            new ValueLine(new T("upd.k.window"), new T(w.On ? "upd.on" : "upd.off")))).Class("card").Class("pad").Class("stack").Class("s");
        if (w.On)
        {
            window.Add(new ValueLine(new T("upd.k.days"), new T("upd.day." + DayWord(w))));
            window.Add(new ValueLine(new T("upd.k.time"), new Text(w.StartHour.ToString("00", CultureInfo.InvariantCulture) + ":00 – " + ((w.StartHour + w.Hours) % 24).ToString("00", CultureInfo.InvariantCulture) + ":00")));
            if (v.NextStart is { } next) window.Add(new ValueLine(new T("upd.k.next"), new Moment(new DateTimeOffset(next, v.Zone.GetUtcOffset(next)))));
        }
        window.Add(new ValueLine(new T("upd.k.checked"), v.CheckedAt is { } at ? new AgoText(at) : new T("upd.never_checked")));
        if (canEdit) window.Add(new LinkButton("/updates?edit=window", "upd.change", ButtonKind.Tonal));
        return new El(Tag.Div, window).Class("stack");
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
