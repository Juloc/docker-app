using System.Net;
using System.Text;
using Base.Ui;
using Base.Web;

namespace DockerApp.Events;

/// <summary>
/// The messages this app tells people through the hub (decision 78, CONTRACT-04): a crash, an out-of-memory kill, a failing health check, a restart loop, and an AI that opened a terminal. They go to the role "admin" (the
/// administrators of this app: no person is clearly the owner, and a hub sub is not known of an AI's caller). A message is made here from the texts of the app in the default language (the hub has one text for everybody) and is cut to the
/// limits of the hub BEFORE it is handed over, so queueing it inside the write that caused it never throws. Nothing of Docker's own text, no log line and no setting is in a message, only the code of the event and the container.
/// </summary>
public sealed class EventMessages(TextCatalog texts)
{
    /// <summary>Who gets every message of this app.</summary>
    public static readonly HubAudience Audience = HubAudience.OfRole("admin");

    private const int Kind = 40, Title = 60, Body = 200, Href = 200, Dedupe = 100;

    /// <summary>The message of an event that opened a new line of the history. The dedupe key (the kind and the container) lets the base drop a second one while the first still waits.</summary>
    public HubMessage Of(FoundEvent found)
    {
        var kind = EventRules.Action(found.Kind);
        var one = Plain(found.Container, 63);
        return Make(kind, texts, kind, one, "/containers/" + Path(found.Container), kind + ":" + found.Container);
    }

    /// <summary>The message that an AI opened a terminal (decision 64): the container, and the path of the recording.</summary>
    public HubMessage AiOpenedTerminal(string container, Guid session) =>
        Make(Terminal.TerminalRules.AiOpenedMessage, texts, Terminal.TerminalRules.AiOpenedMessage, Plain(container, 63), "/terminals/" + session.ToString("N"), Terminal.TerminalRules.AiOpenedMessage + ":" + session.ToString("N"));

    /// <summary>The message that a run of a schedule failed (decision 91): the schedule's name (in the place the texts call {container}) and the path of its page. One waiting message for each schedule.</summary>
    public HubMessage ScheduleFailed(string name, Guid id) =>
        Make("schedule_failed", texts, "schedule_failed", Plain(name, 50), "/schedules/" + id.ToString("D"), "schedule_failed:" + id.ToString("N"));

    /// <summary>The message that the data of a stack could not be put back after a bad update (decision 187): the stack stays stopped, its page says more.</summary>
    public HubMessage DataBackFailed(string stack) =>
        Make("data_back_failed", texts, "data_back_failed", Plain(stack, 63), "/stacks/" + Path(stack), "data_back_failed:" + stack);

    /// <summary>The message that an update which started by itself did not go through before a guard or a way back had anything to say.</summary>
    public HubMessage UpdateNotDone(string stack) => Update(stack, "msg.update_failed.body_failed");

    /// <summary>The message that an update of a stack ended bad: <paramref name="oldRuns"/> says whether the old version runs again. Only the stack's name, never a line of a log. One waiting message for each stack.</summary>
    public HubMessage UpdateFailed(string stack, bool oldRuns) => Update(stack, oldRuns ? "msg.update_failed.body_back" : "msg.update_failed.body_stopped");

    private HubMessage Update(string stack, string body)
    {
        var one = Plain(stack, 63);
        return new(Cut("update_failed", Kind), Cut(Text(texts, "msg.update_failed.title", one), Title), Cut(Text(texts, body, one), Body), Audience,
            Cut("/stacks/" + Path(stack), Href), Cut("update_failed:" + stack, Dedupe));
    }

    /// <summary>The message that the disk Docker lives on is nearly full: the share that is used and the room that is left.</summary>
    public HubMessage DiskLow(long total, long free)
    {
        var format = texts.For(null).Format;
        Span<char> b = stackalloc char[Base.Ui.Format.BufferSize];
        var percent = new string(b[..Base.Ui.Format.Number(b, Math.Floor((total - free) * 100.0 / total), 0, format)]);
        const double Gb = 1024 * 1024 * 1024;
        var room = new string(b[..Base.Ui.Format.Number(b, free / Gb, 1, format)]) + " GB";
        var body = Text(texts, "msg.disk_low.body", "").Replace("{percent}", percent, StringComparison.Ordinal).Replace("{free}", room, StringComparison.Ordinal);
        return new(Cut("disk_low", Kind), Cut(Text(texts, "msg.disk_low.title", ""), Title), Cut(body, Body), Audience, "/volumes", "disk_low");
    }

    /// <summary>The message that a restore from a machine backup failed after the stack was stopped and the old state could not be put back either (decision 203): the stack stays stopped, its point is kept.</summary>
    public HubMessage RestoreNotBack(string stack) =>
        Make("restore_not_back", texts, "restore_not_back", Plain(stack, 63), "/backup", "restore_not_back:" + stack);

    /// <summary>The message that a machine backup failed (decision 188): the name of its set, and the page of the backup.</summary>
    public HubMessage BackupFailed(string set) =>
        Make("backup_failed", texts, "backup_failed", Plain(set, 63), "/backup", "backup_failed");

    /// <summary>The message that a machine backup ended ok but a target did not take it (decision 188, addendum 6): the target's name and the words of its code (the words of <c>backup.nas_code.&lt;code&gt;</c>, else the general ones), several targets one after the other.</summary>
    public HubMessage BackupTargetFailed(IEnumerable<(string Name, string Code)> failed)
    {
        var set = texts.For(null);
        var lines = failed.Select(t => Plain(t.Name, 40) + ": " + Plain(WebUtility.HtmlDecode(Encoding.UTF8.GetString(set.TryGet("backup.nas_code." + t.Code, out var own) ? own : set.Get("backup.nas_code.failed"))), 160));
        return Make("backup_target_failed", texts, "backup_target_failed", string.Join("; ", lines), "/backup", "backup_target_failed");
    }

    /// <summary>The message that a good machine backup leaves out something of a kept or core stack that the one before held (decision 207): the stack and the volume.</summary>
    public HubMessage BackupGap(IReadOnlyList<(string Stack, string Item)> gaps) =>
        Make("backup_gap", texts, "backup_gap", string.Join("; ", gaps.Select(g => g.Stack == g.Item ? Plain(g.Stack, 63) : Plain(g.Stack, 63) + ": " + Plain(g.Item, 120))), "/backup", "backup_gap");

    /// <summary>The message that the test restore of the machine backup failed: the stack it tried.</summary>
    public HubMessage BackupTestFailed(string stack) =>
        Make("backup_test_failed", texts, "backup_test_failed", Plain(stack, 63), "/backup", "backup_test_failed");

    private HubMessage Make(string kind, TextCatalog catalog, string key, string container, string href, string dedupe) =>
        new(Cut(Slug(kind), Kind), Cut(Text(catalog, "msg." + key + ".title", container), Title), Cut(Text(catalog, "msg." + key + ".body", container), Body), Audience, Cut(href, Href), Cut(dedupe, Dedupe));

    private static string Text(TextCatalog catalog, string key, string container) =>
        Plain(WebUtility.HtmlDecode(Encoding.UTF8.GetString(catalog.For(null).Get(key))).Replace("{container}", container, StringComparison.Ordinal), 1000);

    /// <summary>Single line, no control characters, trimmed, at most <paramref name="max"/> characters (never inside a surrogate pair).</summary>
    internal static string Plain(string text, int max)
    {
        var line = new string(text.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        return Cut(line, max);
    }

    private static string Cut(string text, int max)
    {
        if (text.Length <= max) return text;
        var n = char.IsHighSurrogate(text[max - 1]) ? max - 1 : max;
        return text[..n].TrimEnd();
    }

    private static string Slug(string kind) => new(kind.ToLowerInvariant().Select(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '_' or '-' ? c : '-').ToArray());

    /// <summary>A path part with nothing that is not a letter, a digit or one of . _ - (container names are such; anything else is cut out so the path stays a path).</summary>
    private static string Path(string name) => new(name.Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-').ToArray());
}
