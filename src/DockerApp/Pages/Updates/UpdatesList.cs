using System.Globalization;
using System.Net;
using System.Text;
using Base.Ui;
using DockerApp.Actions;

namespace DockerApp.Updates;

/// <summary>
/// The updates as base's <see cref="UpdateList"/> of <see cref="UpdateRow"/>s (decision 245): one row for each stack, because a run updates all services of a stack together. A row says where its update is (ready, running, done, failed) from the
/// candidates of the last check and the run that goes on; a stack that no update is offered for says why in its second line and has the key to its file.
/// </summary>
public sealed class UpdatesList(UpdatesView view, bool canWrite, bool canSet, SearchProgress? searching = null) : IComponent
{
    /// <summary>The failures after which the old version runs again, so a row may say "put back".</summary>
    public static bool PutBack(string code) => code is "rolled_back" or "not_running" or "tool_failed" or "no_address_range";

    /// <summary>Where a run of one stack is, on the five marks of the row (backup, download, install, restart, check), and the word for it.</summary>
    public static (int Mark, string Word) Step(UpdateItem item)
    {
        var now = item.Steps.FirstOrDefault(s => s.State is StepState.Run or StepState.Failed)?.Key ?? item.Steps.LastOrDefault(s => s.State == StepState.Done)?.Key;
        return now switch { "copy" => (0, "copy"), "check" => (4, "check"), "back" => (3, "back"), "update" => (2, "update"), _ => (0, "queued") };
    }

    /// <summary>The version of an image reference, its tag and nothing else: never the registry, the repository or a fingerprint. Null for a reference without a tag. A held stack names it as <c>service: reference</c>.</summary>
    public static string? Version(string? reference)
    {
        if (string.IsNullOrEmpty(reference)) return null;
        var at = reference.LastIndexOf(": ", StringComparison.Ordinal);
        return ImageRef.Parse(at < 0 ? reference : reference[(at + 2)..])?.Tag;
    }

    /// <summary>Why a stack that runs another image than stored is kept back, as a text and what it names.</summary>
    public static (string Key, (string, string)[] Values) RunsOther(string? stored, string? runs) => (Version(stored), Version(runs)) switch
    {
        (_, null) => ("upd.why.runs_other_unknown", []),
        (null, { } now) => ("upd.why.runs_only", [("runs", now)]),
        ({ } was, { } now) when was == now => ("upd.why.runs_same", [("tag", now)]),
        ({ } was, { } now) => ("upd.why.runs_other", [("stored", was), ("runs", now)]),
    };

    /// <summary>The tag of a tag that moved: the check names it with a piece of a fingerprint (<c>18 64c8b0d31e4a</c>), a row names the tag alone.</summary>
    public static string MovedTag(string from) => from.Split(' ')[0];

    /// <summary>
    /// The stacks "Update all" takes: those whose row has the key "Update" and offers no new major version. A failed one that was put back is left to its own key, and while a run goes nothing is taken.
    /// </summary>
    public static IReadOnlyList<string> ForAll(UpdatesView view)
    {
        if (view.Running is not null) return [];
        return [.. view.Rows.GroupBy(r => r.Candidate.Stack, StringComparer.Ordinal).Where(stack =>
        {
            if (stack.Any(r => UpdatesBodies.NeedsHand(r) || r.State == "manual")) return false;
            var offered = stack.Where(UpdatesBodies.May).ToList();
            if (offered.Count == 0 || offered.Any(r => r.Candidate.Major)) return false;
            if (stack.Any(r => r.State == "failed" && PutBack(r.Code ?? ""))) return false;
            return view.Run?.Items.Any(i => i.Stack == stack.Key && i.State is StepState.Done or StepState.Failed) != true;
        }).Select(stack => stack.Key)];
    }

    /// <summary>The words for what runs beside the file (decision 248's names, <c>web cap_add, web env TZ</c>), never a word of the Compose format: a key for each kind, the name of a setting as it is.</summary>
    public static IReadOnlyList<(string Key, string Name)> UnlikeWords(string detail)
    {
        var words = new List<(string, string)>();
        foreach (var item in detail.Split(", ", StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = item.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var what = parts.Length > 1 ? parts[1] : "";
            var word = what switch
            {
                "env" when parts.Length > 2 => ("upd.what.setting", parts[2]),
                "ports" or "expose" => ("upd.what.port", ""),
                "volumes" or "tmpfs" or "subpath" => ("upd.what.folder", ""),
                "networks" or "aliases" or "fixed_address" or "network_mode" or "extra_hosts" or "dns" => ("upd.what.network", ""),
                "cap_add" or "cap_drop" or "privileged" or "devices" or "device_cgroup_rules" or "gpus" or "group_add" or "security_opt" or "read_only" or "userns_mode" or "user" or "pid" or "ipc" => ("upd.what.rights", ""),
                "mem_limit" or "memswap_limit" or "mem_reservation" or "shm_size" => ("upd.what.memory", ""),
                _ => ("upd.what.other", ""),
            };
            if (!words.Contains(word)) words.Add(word);
        }
        if (words.Count == 0) words.Add(("upd.what.other", ""));
        return words;
    }

    /// <summary>The version an update ended at, from the history's words (<c>1.3.0 -> 1.4.0</c>): the last one, a tag without a piece of a fingerprint.</summary>
    public static string? DoneVersion(string? words) => words?.Split(" -> ") is [.., var to] && to.Length > 0 ? MovedTag(to.Split(", ")[0]) : null;

    public void Write(ref Html h)
    {
        var rows = new List<Base.Ui.UpdateRow>();
        var byStack = view.Rows.GroupBy(r => r.Candidate.Stack, StringComparer.Ordinal).ToList();
        foreach (var stack in byStack) rows.Add(Row(ref h, stack.Key, [.. stack]));
        // a stack the run has brought up to date is no candidate any more: its row stays for as long as the run is shown
        foreach (var item in view.Run?.Items ?? [])
            if (byStack.All(s => s.Key != item.Stack)) rows.Add(Row(ref h, item.Stack, []));

        // how the machine updates by itself, and for who may set it the way there; it stands before the first check too
        var auto = view.Window.On ? "upd.auto_on" : "upd.auto_off";
        if (view.CheckedAt is null && searching is not null) new EmptyState(Ic.Search, "upd.busy", "upd.busy.text").Write(ref h);
        else if (view.CheckedAt is not { } checkedAt)
        {
            if (canSet) new QuietLink("/settings/updates", auto).Write(ref h);
            new EmptyState(Ic.CheckCircle, "upd.never", "upd.never.text").Write(ref h);
        }
        else
        {
            var waiting = rows.Count(r => r.State != UpdateRowState.Done && r.Key is null);
            var putBack = rows.Count(r => r.State == UpdateRowState.Failed && r.PutBack);
            var kept = rows.Count(r => r.Key is not null);
            new UpdateFacts { PutBack = putBack, Done = waiting == 0 && kept == 0, Checked = Word(ref h, "upd.checked_at", ("when", Time(checkedAt))) }.Write(ref h);
            // the design's line at the right of the facts (the base's facts have no place for a link yet)
            if (canSet) new QuietLink("/settings/updates", auto).Write(ref h);
            new UpdateList(rows) { Title = Word(ref h, "upd.list_title"), Subtitle = "Docker", Current = rows.Count == 0 }.Write(ref h);
            Skipped(ref h);
            new UpdateNote(Word(ref h, "upd.copy_note")).Write(ref h);
        }
        History(ref h);
    }

    /// <summary>What a person skipped (decision 260), as the design's block of its own, with the way back.</summary>
    private void Skipped(ref Html h)
    {
        var rows = new List<Base.Ui.UpdateRow>();
        foreach (var stack in view.Skipped.GroupBy(c => c.Stack, StringComparer.Ordinal))
            rows.Add(new Base.Ui.UpdateRow(stack.Key, "/stacks/" + Uri.EscapeDataString(stack.Key))
            {
                Id = stack.Key, Undo = true, To = MovedTag(stack.First().To), Symbol = Sign(stack.Key), ImageHref = view.Pictures.GetValueOrDefault(stack.Key),
                SkipAddress = canWrite ? "/updates/skip" : null, SkipFields = canWrite ? [("t", stack.Key), ("undo", "1")] : [],
            });
        if (rows.Count > 0) new UpdateList(rows) { Title = Word(ref h, "upd.skipped"), Subtitle = Word(ref h, "upd.skipped_sub"), Symbol = "x" }.Write(ref h);
    }

    /// <summary>What was updated or put back lately (base's "Recently"), the newest five; a failure that changed nothing stands on its row, not here.</summary>
    private void History(ref Html h)
    {
        var past = view.Done.Where(d => d.Result == "ok" || PutBack(d.Result)).Take(5)
            .Select(d => new UpdatePast(d.Stack, DoneVersion(d.Target), Time(d.At), d.Result != "ok") { Symbol = Sign(d.Stack), ImageHref = view.Pictures.GetValueOrDefault(d.Stack) }).ToList();
        new UpdateHistory(past).Write(ref h);
    }

    /// <summary>The sign of a row's tile when there is no picture: the one the catalog names for the app, else the box.</summary>
    private string Sign(string stack) => view.Symbols.GetValueOrDefault(stack) ?? "package";

    private string Time(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, view.Zone).ToString("dd.MM. · HH:mm", CultureInfo.InvariantCulture);

    private static string Word(ref Html h, string key, params (string Name, string Value)[] values)
    {
        var text = WebUtility.HtmlDecode(Encoding.UTF8.GetString(h.Texts.Get(key)));
        foreach (var (name, value) in values) text = text.Replace("{" + name + "}", value, StringComparison.Ordinal);
        return text;
    }

    private static string Why(ref Html h, (string Key, (string, string)[] Values) why) => Word(ref h, why.Key, why.Values);

    private static string What(ref Html h, string detail)
    {
        var words = new List<string>();
        foreach (var (key, name) in UnlikeWords(detail)) words.Add(Word(ref h, key, ("name", name)));
        return string.Join(", ", words);
    }

    private Base.Ui.UpdateRow Row(ref Html h, string stack, IReadOnlyList<UpdateRow> found)
    {
        var path = "/stacks/" + Uri.EscapeDataString(stack);
        var item = view.Run?.Items.FirstOrDefault(i => i.Stack == stack);
        var hand = found.FirstOrDefault(r => UpdatesBodies.NeedsHand(r) || r.State == "manual");
        var offered = found.Where(UpdatesBodies.May).ToList();
        var shown = hand ?? offered.FirstOrDefault() ?? found.FirstOrDefault();
        // the row that says what runs, when there is one; else what the held stack says of it
        var other = found.FirstOrDefault(r => r.State == "runs_other" && !r.Candidate.IsUpdate) ?? hand;
        var services = found.Select(r => r.Candidate.Service).Distinct(StringComparer.Ordinal).ToList();
        var running = view.Running is not null && item is { State: StepState.Wait or StepState.Run };
        var detail = running ? "/updates/runs/" + view.Running!.Id : hand is not null ? path + "/settings" : path;

        string? from = shown?.Candidate.From, to = shown?.Candidate.To, brief = null, now = null, done = null;
        var state = UpdateRowState.Ready;
        var mark = 0;
        var percent = 0;
        var putBack = false;
        var start = canWrite && offered.Count > 0 && hand is null;
        UpdateRowKey? key = null;

        var failed = item is { State: StepState.Failed } ? item.Code ?? "other" : hand is null ? found.FirstOrDefault(r => r.State == "failed")?.Code : null;
        if (running)
        {
            state = UpdateRowState.Running;
            var (at, word) = item!.State == StepState.Wait ? (0, "queued") : Step(item);
            mark = at;
            percent = ActionPlan.Percent(item.Steps, false);
            brief = Word(ref h, "upd.doing." + word);
            now = brief + " · " + percent.ToString(CultureInfo.InvariantCulture) + " %";
            start = false;
        }
        else if (item is { State: StepState.Done })
        {
            state = UpdateRowState.Done;
            if (to is null) done = Word(ref h, "upd.done_note");
            start = false;
        }
        else if (hand is not null)
        {
            (from, brief) = hand.State switch
            {
                "runs_other" => (Why(ref h, RunsOther(other!.Candidate.Image, other.Candidate.Runs)), Word(ref h, "upd.state.runs_other")),
                "side_file_missing" => (Word(ref h, "upd.why.side_file_missing", ("what", hand.Candidate.Runs ?? "")), Word(ref h, "upd.state.side_file_missing")),
                "runs_unlike_stored" => (Word(ref h, "upd.why.runs_unlike_stored", ("what", What(ref h, hand.Candidate.Runs ?? ""))), Word(ref h, "upd.state.runs_unlike_stored")),
                _ => (Word(ref h, hand.Code is { } why && UpdatesBodies.HasText(why) ? "upd.err." + why : "upd.manual_text"), Word(ref h, "upd.state.manual")),
            };
            to = null;
            key = new UpdateRowKey("upd.open", "file", canWrite ? path + "/settings" : null);      // without a question and an action no key is drawn, and the head still does not count the row
        }
        else if (failed is not null)
        {
            var reason = Word(ref h, "upd.err." + (UpdatesBodies.HasText(failed) ? failed : "other"));
            var shortKey = "upd.short." + failed;
            var few = Word(ref h, h.Texts.Has(shortKey) ? shortKey : "upd.state.failed");
            if (PutBack(failed))
            {
                state = UpdateRowState.Failed;
                putBack = true;
                mark = item is null ? 2 : Step(item).Mark;
                now = reason;
                brief = few;
            }
            else
            {
                // nothing was changed, so there is nothing to call "put back": the reason is the second line and the key starts it again
                (from, to, brief) = (reason, null, few);
            }
        }
        else if (shown is { State: "waiting", Candidate.MayRunFrom: { } day }) to += " · " + Word(ref h, "upd.short_from", ("day", day.ToString("dd.MM.", CultureInfo.InvariantCulture)));
        else if (shown is { Core: { } ask })
        {
            var at = Time(ask.AskedAt);
            (from, to) = (Word(ref h, ask.State is null ? "upd.core.asked" : "upd.core.state." + ask.State, ("when", at)), null);
        }
        else if (shown is { State: "core" }) to += " · " + Word(ref h, view.JulosInUse && view.JulosKnown ? "upd.short_core_julos" : "upd.short_core");
        else if (shown is { Candidate.Major: true })
        {
            brief = Word(ref h, "upd.short_major");          // a phone has no room for the versions and the word
            to += " · " + brief;
        }

        if (hand is null && state == UpdateRowState.Ready && failed is null && shown is { Candidate.Change: "moved" })
            (from, to) = (Word(ref h, "upd.moved", ("tag", MovedTag(shown.Candidate.From))), null);
        if (services.Count > 1 && hand is null && state == UpdateRowState.Ready && failed is null && from is not null) from = string.Join(", ", services) + " · " + from;
        var notes = found.Select(r => r.Candidate.Notes).FirstOrDefault(n => !string.IsNullOrEmpty(n));
        return new Base.Ui.UpdateRow(stack, detail)
        {
            Id = stack, State = state, From = from, To = to, Symbol = Sign(stack), ImageHref = view.Pictures.GetValueOrDefault(stack),
            // the design's second key: a row that waits for this person's yes can be told no
            SkipAddress = canWrite && offered.Count > 0 && hand is null && state is UpdateRowState.Ready or UpdateRowState.Failed ? "/updates/skip" : null, SkipFields = [("t", stack)], NowShort = brief, Now = now, Note = done, Step = mark, StepPercent = 50, Percent = percent, PutBack = putBack, Key = key,
            ActionAddress = start ? "/updates/run" : null, ActionFields = [("t", stack)],
            Notes = notes is null ? null : new UpdateNotes(stack, [new UpdateNoteLine(UpdateNoteKind.Plain, notes.Length > 300 ? notes[..300] : notes, null)]),
        };
    }
}
