using Base.Service;

namespace Base.Accounts;

/// <summary>
/// What an app's code tells a person (<c>Notifier.SendAsync</c> of the web module, decision 399). <see cref="Kind"/> is the app's own word for the sort (a plain id), <see cref="Title"/> and <see cref="Body"/> are plain text in the person's language
/// as the app chose it, <see cref="Link"/> a path of this server or an https address, <see cref="Level"/> one of <c>info</c>, <c>ok</c>, <c>warn</c>, <c>danger</c>. With a <see cref="Key"/> a later notification of the same kind and key replaces this one.
/// </summary>
public sealed record NotificationDraft(string Kind, string Title, string Body = "", string? Link = null, string Level = "info", string? Key = null, IReadOnlyList<NotificationAction>? Actions = null)
{
    /// <summary>
    /// The id of the other app this message is about, so the phone and the page show that app's icon (decisions 1089 and 1092): a host with <c>DeskOptions.AppIcons</c> gives the id its icon door knows (a-z, 0-9 and dash, up to 64;
    /// anything else is left out). The summary after quiet hours shows the host's own icon.
    /// </summary>
    public string? IconApp { get; init; }

    /// <summary>
    /// The name of that other app as the HOST knows it (never what the app says about itself, it stands where the host's own name stands; decision 1092). The list and the toast show it over the title, and a title that begins with it and a
    /// colon loses that beginning there; the push keeps the title whole.
    /// </summary>
    public string? FromName { get; init; }
}

/// <summary>
/// One button of a notification (decision 949), at most two: <see cref="Text"/> in the person's language, <see cref="Path"/> a page of THIS server that takes the post (a query may say which answer it is), <see cref="Kind"/>
/// <c>primary</c> or <c>outline</c>, <see cref="Icon"/> a name of the icon set. <see cref="Confirms"/> is the purpose of the dangerous step the page takes, when it has one: the press of this button is then its confirmation, as of a
/// button of a page (decision 465), so the person presses once. The page checks the person's right itself: the notification gives none.
/// </summary>
public sealed record NotificationAction(string Text, string Path, string Kind = "outline", string? Icon = null, string? Confirms = null);

/// <summary>One notification as it is stored and shown.</summary>
public sealed record NotificationRow(long Id, string App, string Kind, string Title, string Body, string? Link, string Level, DateTimeOffset At, bool Read, IReadOnlyList<NotificationAction>? Actions = null, string? IconApp = null, string? FromName = null);

/// <summary>What waits for the end of a person's quiet hours: the number of unread notices held and when the first of them is told (null while none waits).</summary>
public sealed record NotificationWaiting(int Count, DateTimeOffset? Until);

/// <summary>The limits and the check of a draft: pure, so the app's code fails at the call that is wrong and nothing odd is ever stored.</summary>
public static class NotificationRules
{
    /// <summary>How many a person keeps: the older ones go in the write that adds a new one.</summary>
    public const int Keep = 200;

    public const int MaxKind = 40, MaxKey = 100, MaxTitle = 120, MaxBody = 300, MaxLink = 500, MaxActions = 2, MaxActionText = 40, MaxIcon = 40, MaxFrom = 80;

    public static readonly string[] Levels = ["info", "ok", "warn", "danger"];

    private static bool Plain(string value) => value.Length > 0 && value.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '_' or '-');

    /// <summary>Whether a link may be stored and shown: a path of this server or an https address.</summary>
    public static bool LinkOk(string link) =>
        link.Length <= MaxLink && (RequestChecks.IsLocalPath(link) || link.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(link, UriKind.Absolute, out _));

    /// <summary>
    /// Whether a button may post there: a path of this server ("/...", never "//"), written as it travels (visible ASCII, anything else percent-encoded; no backslash, no fragment, no ".."), at most <see cref="MaxLink"/> characters. So never a
    /// scheme, a host or a control character.
    /// </summary>
    public static bool ActionPathOk(string? path) =>
        path is not null && path.Length <= MaxLink && RequestChecks.IsLocalPath(path) && !path.Contains("..", StringComparison.Ordinal) && path.All(c => c is > ' ' and < '\u007f' and not ('"' or '<' or '>' or '\\' or '^' or '`' or '{' or '|' or '}' or '#'));

    private static string? ActionProblem(NotificationAction? a)
    {
        if (a is null) return "actions: no empty entry";
        if (string.IsNullOrWhiteSpace(a.Text) || a.Text.Length > MaxActionText || a.Text.Any(char.IsControl)) return "action text: 1 to " + MaxActionText + " characters of text";
        if (!ActionPathOk(a.Path)) return "action path: a path of this server";
        if (a.Kind is not ("primary" or "outline")) return "action kind: primary or outline";
        if (a.Icon is { } icon && (!Plain(icon) || icon.Length > MaxIcon)) return "action icon: a name of the icon set";
        if (a.Confirms is { } purpose && (!Plain(purpose) || purpose.Length > MaxKind)) return "action confirms: the purpose of a step";
        return null;
    }

    /// <summary>The first thing that is wrong with a draft, or null.</summary>
    public static string? Problem(NotificationDraft d)
    {
        if (!Plain(d.Kind) || d.Kind.Length > MaxKind) return "kind: 1 to " + MaxKind + " characters of a-z, 0-9, dot, dash, underscore";
        if (d.Key is { } key && (key.Length is 0 or > MaxKey || key.Any(char.IsControl))) return "key: 1 to " + MaxKey + " characters, no control character";
        if (string.IsNullOrWhiteSpace(d.Title) || d.Title.Length > MaxTitle || d.Title.Any(char.IsControl)) return "title: 1 to " + MaxTitle + " characters of text";
        if (d.Body.Length > MaxBody || d.Body.Any(c => char.IsControl(c) && c is not '\n')) return "body: at most " + MaxBody + " characters of text";
        if (d.Link is { } link && !LinkOk(link)) return "link: a path of this server or an https address";
        if (d.FromName is { } from && (string.IsNullOrWhiteSpace(from) || from.Length > MaxFrom || from.Any(char.IsControl))) return "from: 1 to " + MaxFrom + " characters of text";
        if (Array.IndexOf(Levels, d.Level) < 0) return "level: info, ok, warn or danger";
        if (d.Actions is { } actions)
        {
            if (actions.Count > MaxActions) return "actions: at most " + MaxActions;
            foreach (var a in actions) if (ActionProblem(a) is { } wrong) return wrong;
        }
        return null;
    }
}
