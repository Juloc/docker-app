using Base.Service;

namespace Base.Accounts;

/// <summary>
/// What an app's code tells a person (<c>Notifier.SendAsync</c> of the web module, decision 399). <see cref="Kind"/> is the app's own word for the sort (a plain id), <see cref="Title"/> and <see cref="Body"/> are plain text in the person's language
/// as the app chose it, <see cref="Link"/> a path of this server or an https address, <see cref="Level"/> one of <c>info</c>, <c>ok</c>, <c>warn</c>, <c>danger</c>. With a <see cref="Key"/> a later notification of the same kind and key replaces this one.
/// </summary>
public sealed record NotificationDraft(string Kind, string Title, string Body = "", string? Link = null, string Level = "info", string? Key = null);

/// <summary>One notification as it is stored and shown.</summary>
public sealed record NotificationRow(long Id, string App, string Kind, string Title, string Body, string? Link, string Level, DateTimeOffset At, bool Read);

/// <summary>What waits for the end of a person's quiet hours: the number of unread notices held and when the first of them is told (null while none waits).</summary>
public sealed record NotificationWaiting(int Count, DateTimeOffset? Until);

/// <summary>The limits and the check of a draft: pure, so the app's code fails at the call that is wrong and nothing odd is ever stored.</summary>
public static class NotificationRules
{
    /// <summary>How many a person keeps: the older ones go in the write that adds a new one.</summary>
    public const int Keep = 200;

    public const int MaxKind = 40, MaxKey = 100, MaxTitle = 120, MaxBody = 300, MaxLink = 500;

    public static readonly string[] Levels = ["info", "ok", "warn", "danger"];

    private static bool Plain(string value) => value.Length > 0 && value.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '_' or '-');

    /// <summary>Whether a link may be stored and shown: a path of this server or an https address.</summary>
    public static bool LinkOk(string link) =>
        link.Length <= MaxLink && (RequestChecks.IsLocalPath(link) || link.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(link, UriKind.Absolute, out _));

    /// <summary>The first thing that is wrong with a draft, or null.</summary>
    public static string? Problem(NotificationDraft d)
    {
        if (!Plain(d.Kind) || d.Kind.Length > MaxKind) return "kind: 1 to " + MaxKind + " characters of a-z, 0-9, dot, dash, underscore";
        if (d.Key is { } key && (key.Length is 0 or > MaxKey || key.Any(char.IsControl))) return "key: 1 to " + MaxKey + " characters, no control character";
        if (string.IsNullOrWhiteSpace(d.Title) || d.Title.Length > MaxTitle || d.Title.Any(char.IsControl)) return "title: 1 to " + MaxTitle + " characters of text";
        if (d.Body.Length > MaxBody || d.Body.Any(c => char.IsControl(c) && c is not '\n')) return "body: at most " + MaxBody + " characters of text";
        if (d.Link is { } link && !LinkOk(link)) return "link: a path of this server or an https address";
        if (Array.IndexOf(Levels, d.Level) < 0) return "level: info, ok, warn or danger";
        return null;
    }
}
