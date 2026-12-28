using System.Globalization;
using System.Net;
using System.Text;
using Base.Ui;
using DockerApp.Actions;
using DockerApp.Machine;

namespace DockerApp.Updates;

/// <summary>
/// The updates as base's <see cref="UpdateList"/> of <see cref="UpdateRow"/>s (decision 245): one row for each stack, because a run updates all services of a stack together. A row says where its update is (ready, running, done, failed) from the
/// candidates of the last check and the run that goes on; a stack that no update is offered for says why in its second line and has the key to its file.
/// </summary>
public sealed partial class UpdatesList(UpdatesView view, bool canWrite, bool canSet, SearchProgress? searching = null, string? query = null, Guid? open = null) : IComponent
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

    /// <summary>One stack of the table: what it runs and what is offered, its state in one short word, the sentence that explains it (folded under the row), and which keys it has.</summary>
    public sealed record Line(string Stack, string? From, string? To, string Kind, string Word, string? Sentence, string? Notes, bool Start, bool Skip, bool Skipped = false, bool Hand = false);

    private static readonly Attr Letter = Attr.Data("letter");

    public void Write(ref Html h)
    {
        var lines = new List<Line>();
        var byStack = view.Rows.GroupBy(r => r.Candidate.Stack, StringComparer.Ordinal).ToList();
        foreach (var stack in byStack) lines.Add(Row(ref h, stack.Key, [.. stack]));
        // a stack the run has brought up to date is no candidate any more: its row stays for as long as the run is shown
        foreach (var item in view.Run?.Items ?? [])
            if (byStack.All(s => s.Key != item.Stack)) lines.Add(Row(ref h, item.Stack, []));
        foreach (var skipped in view.Skipped.GroupBy(r => r.Stack, StringComparer.Ordinal))
            lines.Add(new Line(skipped.Key, skipped.First().From, MovedTag(skipped.First().To), "hidden", Word(ref h, "upd.skipped"), Word(ref h, "upd.skipped_sub"), null, false, canWrite, true));

        // one line in the head: when it was looked, how the machine updates by itself, and the way to set that
        var auto = Word(ref h, view.Window.On ? "upd.auto_on" : "upd.auto_off");
        var when = view.CheckedAt is { } checkedAt ? Word(ref h, "upd.checked_at", ("when", Time(checkedAt))) : Word(ref h, "upd.never");
        var head = searching is { } p ? Word(ref h, "upd.busy") + " " + p.Done.ToString(CultureInfo.InvariantCulture) + "/" + p.Of.ToString(CultureInfo.InvariantCulture) : when + " · " + auto;
        if (view.CheckedAt is null && searching is not null) new EmptyState(Ic.Search, "upd.busy", "upd.busy.text").Write(ref h);
        else if (lines.Count == 0)
        {
            // nothing to list: the one line says when it was looked (the way to the settings is a key of the page then)
            if (view.CheckedAt is null) new EmptyState(Ic.CheckCircle, "upd.never", "upd.never.text").Write(ref h);
            else new UpdateFacts { Done = true, Checked = head }.Write(ref h);
        }
        else { if (canWrite) RowKeys.Form("/updates").Write(ref h); Table(lines, head).Write(ref h); }
        History(ref h);
    }

    private static Guid Id(Line l) => RowIds.Of(ListPanels.StackPath(l.Stack));

    private Table<Line> Table(IReadOnlyList<Line> all, string head)
    {
        IReadOnlyList<Line> shown = query is null ? all : [.. all.Where(l => l.Stack.Contains(query, StringComparison.OrdinalIgnoreCase))];
        static string Go(string what) => "/go/" + TableMenu<Line>.IdMark + "/" + what;
        var menu = new TableMenu<Line>(Id,
            MenuItem.Post("upd.row.update", Go("run"), Signs.Update).Only("start"),
            MenuItem.Post("upd.row.skip", Go("skip"), Ic.X).Only("skip"),
            MenuItem.Post("upd.row.back", Go("unskip"), "undo").Only("back"),
            MenuItem.Link("upd.open", Go("settings"), "sliders").Only("hand"),
            MenuItem.Link("row.open", Go("page"), Ic.Eye))
        { PhoneOnly = true, Flags = l => (l.Start ? "start " : "") + (l.Skipped ? "back" : l.Skip ? "skip" : "") + (l.Hand && canWrite ? " hand" : "") };
        Column<Line>[] columns =
        [
            new("col.name", (ref Html h, Line l) => Name(ref h, l.Stack)) { Link = static (ref Html h, Line l) => h.Set(Attr.Href, "/stacks/" + Uri.EscapeDataString(l.Stack)) },
            new("col.state", static (ref Html h, Line l) => StateTag.Write(ref h, l.Kind, null, l.Word, l.Kind switch { "ok" => "check-circle", "waiting" => "clock", "blocked" => "alert", "warn" => "alert", _ => Ic.Minus }, false)) { Width = ColumnWidth.Narrow },
            new("col.from", static (ref Html h, Line l) => { if (l.From is { } f) h.Text(f); }) { Width = ColumnWidth.Narrow, Wrap = true },
            new("col.to", static (ref Html h, Line l) => { if (l.To is { } t) h.Text(t); }) { Width = ColumnWidth.Narrow, Wrap = true },
        ];
        return new Table<Line>(shown, columns, "upd.current")
        {
            LabelKey = "upd.title", Explorer = true, Key = "updates",
            Head = new FilterBar("upd.search", "/updates", []) { SearchValue = query ?? "", SearchPlaceholderKey = "upd.search" },
            Status = canSet ? new TableStatus(new Text(head), "/settings/updates", "upd.settings") : new TableStatus(new Text(head)),
            RowMenu = canWrite ? menu : null,
            // fixed places: update, then skip, "offer again" or the way to the settings of a stack that needs a hand; a place a row lacks stays empty
            Actions = canWrite ? (ref Html h, Line l) =>
            {
                if (l.Start) RowKeys.Post(ref h, Id(l), "run", "upd.row.update", Signs.Update); else RowAction.Gap(ref h);
                if (l.Skipped) RowKeys.Post(ref h, Id(l), "unskip", "upd.row.back", "undo");
                else if (l.Skip) RowKeys.Post(ref h, Id(l), "skip", "upd.row.skip", Ic.X);
                else if (l.Hand) RowAction.Link(ref h, "/go/", Id(l), "/settings", "upd.open", "sliders");
                else RowAction.Gap(ref h);
            } : null,
            Panel = new TablePanel<Line>("", "", Id)
            {
                IsOpen = l => Id(l) == open, Has = static l => l.Sentence is not null || l.Notes is not null,
                Under = new TableUnder<Line>("/updates", static (ref Html h, Line l) =>
                {
                    if (l.Sentence is { } sentence) { h.Open(Tag.P); h.Text(sentence); h.Close(Tag.P); }
                    if (l.Notes is { } notes) { h.Open(Tag.P); h.Text(notes); h.Close(Tag.P); }
                }),
            },
        };
    }

    private void Name(ref Html h, string stack)
    {
        var picture = view.Pictures.GetValueOrDefault(stack);
        var symbol = view.Symbols.GetValueOrDefault(stack);
        if (picture is not null || symbol is not null)
        {
            h.Open(Tag.Span); h.Class("dk-name"u8);
            h.Open(Tag.Span); h.Class("app-lead"u8); new AppIcon("/", stack, symbol, picture).Write(ref h); h.Close(Tag.Span);
            Lists.Name(ref h, stack);
            h.Close(Tag.Span);
            return;
        }
        h.Open(Tag.Span); h.Class("dk-two"u8); h.Class("dk-lead"u8); h.Set(Attr.Title, stack);
        h.Set(Letter, stack.FirstOrDefault(char.IsLetterOrDigit) is var c && c != default ? char.ToUpperInvariant(c).ToString() : "·");
        h.Text(stack);
        h.Close(Tag.Span);
    }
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

    private Line Row(ref Html h, string stack, IReadOnlyList<UpdateRow> found)
    {
        var item = view.Run?.Items.FirstOrDefault(i => i.Stack == stack);
        var hand = found.FirstOrDefault(r => UpdatesBodies.NeedsHand(r) || r.State == "manual");
        var offered = found.Where(UpdatesBodies.May).ToList();
        var shown = hand ?? offered.FirstOrDefault() ?? found.FirstOrDefault();
        // the row that says what runs, when there is one; else what the held stack says of it
        var other = found.FirstOrDefault(r => r.State == "runs_other" && !r.Candidate.IsUpdate) ?? hand;
        var services = found.Select(r => r.Candidate.Service).Distinct(StringComparer.Ordinal).ToList();
        var running = view.Running is not null && item is { State: StepState.Wait or StepState.Run };

        string? from = shown?.Candidate.From, to = shown?.Candidate.To, brief = null;
        var state = "waiting";
        var word = Word(ref h, "upd.state.ready");
        string? sentence = null;
        var putBack = false;
        var start = canWrite && offered.Count > 0 && hand is null;

        var failed = item is { State: StepState.Failed } ? item.Code ?? "other" : hand is null ? found.FirstOrDefault(r => r.State == "failed")?.Code : null;
        if (running)
        {
            var (_, doing) = item!.State == StepState.Wait ? (0, "queued") : Step(item);
            word = Word(ref h, "upd.doing." + doing) + " " + ActionPlan.Percent(item.Steps, false).ToString(CultureInfo.InvariantCulture) + " %";
            start = false;
        }
        else if (item is { State: StepState.Done })
        {
            (state, word) = ("ok", Word(ref h, "upd.state.done"));
            if (to is null) sentence = Word(ref h, "upd.done_note");
            start = false;
        }
        else if (hand is not null)
        {
            (sentence, brief) = hand.State switch
            {
                "runs_other" => (Why(ref h, RunsOther(other!.Candidate.Image, other.Candidate.Runs)), Word(ref h, "upd.state.runs_other")),
                "side_file_missing" => (Word(ref h, "upd.why.side_file_missing", ("what", hand.Candidate.Runs ?? "")), Word(ref h, "upd.state.side_file_missing")),
                "runs_unlike_stored" => (Word(ref h, "upd.why.runs_unlike_stored", ("what", What(ref h, hand.Candidate.Runs ?? ""))), Word(ref h, "upd.state.runs_unlike_stored")),
                _ => (Word(ref h, hand.Code is { } why && UpdatesBodies.HasText(why) ? "upd.err." + why : "upd.manual_text"), Word(ref h, "upd.state.manual")),
            };
            (from, to, state, word) = (null, null, "warn", brief!);
        }
        else if (failed is not null)
        {
            var reason = Word(ref h, "upd.err." + (UpdatesBodies.HasText(failed) ? failed : "other"));
            var shortKey = "upd.short." + failed;
            var few = Word(ref h, h.Texts.Has(shortKey) ? shortKey : "upd.state.failed");
            (state, word, sentence) = ("blocked", few, reason);
            // nothing was changed, so there is nothing to call "put back"; the key starts it again
            putBack = PutBack(failed);
            if (!putBack) (from, to) = (null, null);
        }
        else if (shown is { State: "waiting", Candidate.MayRunFrom: { } day }) to += " · " + Word(ref h, "upd.short_from", ("day", day.ToString("dd.MM.", CultureInfo.InvariantCulture)));
        else if (shown is { Core: { } ask })
        {
            var at = Time(ask.AskedAt);
            (sentence, from, to, word) = (Word(ref h, ask.State is null ? "upd.core.asked" : "upd.core.state." + ask.State, ("when", at)), null, null, Word(ref h, "upd.state.core"));
        }
        else if (shown is { State: "core" }) to += " · " + Word(ref h, view.JulosInUse && view.JulosKnown ? "upd.short_core_julos" : "upd.short_core");
        else if (shown is { Candidate.Major: true })
        {
            (state, word) = ("warn", Word(ref h, "upd.short_major"));
        }

        if (hand is null && state == "waiting" && failed is null && shown is { Candidate.Change: "moved" })
            (from, to) = (Word(ref h, "upd.moved", ("tag", MovedTag(shown.Candidate.From))), null);
        if (services.Count > 1 && hand is null && state == "waiting" && failed is null && from is not null) from = string.Join(", ", services) + " · " + from;
        var notes = found.Select(r => r.Candidate.Notes).FirstOrDefault(n => !string.IsNullOrEmpty(n));
        var skip = canWrite && offered.Count > 0 && hand is null && !running && item is not { State: StepState.Done };
        return new Line(stack, from, to, state, word, sentence, notes is null ? null : notes.Length > 300 ? notes[..300] : notes, start, skip, Hand: hand is not null && !running && item is not { State: StepState.Done });
    }
}
