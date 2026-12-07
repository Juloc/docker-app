namespace Base.Web;

/// <summary>
/// Who a message to the hub is for: exactly ONE of a person (the hub's own id of them, the <c>sub</c> of their sign-in through the hub) or a role (everybody who holds it in this app). The hub delivers only to people who hold a role in this
/// app; it never writes to everybody and never to the people of another app (CONTRACT stage 3).
/// </summary>
public sealed record HubAudience(string? Person = null, string? Role = null)
{
    public const int MaxPerson = 100, MaxRole = 64;

    public static HubAudience OfPerson(string hubSub) => new(Person: hubSub);

    public static HubAudience OfRole(string role) => new(Role: role);

    /// <summary>The first thing that is wrong with the audience, or null.</summary>
    public string? Problem()
    {
        if ((Person is null) == (Role is null)) return "audience: exactly one of person and role";
        if (Person is { } p && (p.Length is 0 or > MaxPerson || p.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)))) return "audience.person: 1 to " + MaxPerson + " characters, the hub's id of the person";
        if (Role is { } r && (r.Length is 0 or > MaxRole || !r.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':'))) return "audience.role: 1 to " + MaxRole + " characters of letters, digits and - _ . :";
        return null;
    }
}

/// <summary>
/// One message an app tells people through the hub (<see cref="HubMessages.QueueAsync"/>): a fixed <see cref="Kind"/> of the app (a-z, digits, dot, dash, underscore: what a log may say), a <see cref="Title"/> of at most 60 and a
/// <see cref="Body"/> of at most 200 characters of plain text (nothing private: it travels to a phone), an optional <see cref="Href"/> that is RELATIVE (the hub joins it with the address registered for the app, and follows nothing),
/// who it is for, and an optional <see cref="Dedupe"/> key (the hub drops the same key for the same audience for 30 minutes; so does the outbox while one waits). The limits are the hub's own (JulOS <c>NotifyRules</c>): a message that
/// passes here is not refused for its shape there, so a wrong call fails at the caller and nothing odd is ever stored.
/// </summary>
public sealed record HubMessage(string Kind, string Title, string Body, HubAudience Audience, string? Href = null, string? Dedupe = null)
{
    public const int MaxKind = 40, MaxTitle = 60, MaxBody = 200, MaxHref = 200, MaxDedupe = 100;

    private static bool Plain(string s) => s.Length > 0 && s.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '_' or '-');

    private static bool Printable(string s) => !s.Any(c => char.IsControl(c) && c is not '\n');

    /// <summary>The first thing that is wrong with the message, or null.</summary>
    public string? Problem()
    {
        if (Kind is null || !Plain(Kind) || Kind.Length > MaxKind) return "kind: 1 to " + MaxKind + " characters of a-z, 0-9, dot, dash, underscore";
        if (string.IsNullOrWhiteSpace(Title) || Title.Trim().Length > MaxTitle || !Printable(Title) || Title.Contains('\n')) return "title: 1 to " + MaxTitle + " characters of text, one line";
        if (Body is null || Body.Trim().Length > MaxBody || !Printable(Body)) return "body: at most " + MaxBody + " characters of text";
        if (Href is { } href && HrefProblem(href) is { } hp) return "href: " + hp;
        if (Audience is null) return "audience: exactly one of person and role";
        if (Audience.Problem() is { } ap) return ap;
        if (Dedupe is { } d && (d.Length is 0 or > MaxDedupe || !Printable(d))) return "dedupe: 1 to " + MaxDedupe + " characters";
        return null;
    }

    /// <summary>A relative address: a path that starts with one slash (no <c>//</c>, no backslash, no scheme), without space or control character.</summary>
    public static string? HrefProblem(string href)
    {
        if (href.Length is 0 or > MaxHref) return "1 to " + MaxHref + " characters";
        if (href[0] != '/' || href.StartsWith("//", StringComparison.Ordinal) || href.StartsWith("/\\", StringComparison.Ordinal)) return "relative, a path that starts with /";
        if (href.Any(c => char.IsControl(c) || c is ' ' or '\\')) return "no space, backslash or control character";
        return null;
    }
}
