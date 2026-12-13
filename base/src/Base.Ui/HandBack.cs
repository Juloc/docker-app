using System.Text;

namespace Base.Ui;

/// <summary>
/// The schemes of the native apps a sign-in may be handed back to (decision 587): the ONE list the app names in its options (<c>BaseAppOptions.HandBackSchemes</c>, for example <c>["junotes"]</c>). <see cref="PageResult.HandBack"/> only
/// goes to a scheme on it; without a list no sign-in is handed back. A scheme of the right shape that is on the short list of web, browser and dangerous schemes (<see cref="HandBackRules.IsCustomScheme"/>) can never be on it, the start refuses it. The app's own list is the
/// guard; the short list only catches a slip (<c>http</c> for a custom scheme).
/// </summary>
public sealed class HandBackSchemes
{
    private readonly HashSet<string> _allowed;

    public HandBackSchemes(IEnumerable<string> allowed)
    {
        _allowed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var scheme in allowed)
        {
            if (!HandBackRules.IsCustomScheme(scheme)) throw new InvalidOperationException($"HandBackSchemes: '{scheme}' is no scheme of a native app (lower case letters, digits, '+', '-' and '.', a letter first, at most 32, and not on the short list of web, browser and dangerous schemes).");
            _allowed.Add(scheme);
        }
    }

    public bool Allows(string scheme) => _allowed.Contains(scheme);
}

/// <summary>The one place that says what a hand-back address is: a custom scheme, a plain host, and a query whose names and values are encoded.</summary>
internal static class HandBackRules
{
    /// <summary>The longest address handed back: a code and a state are short, and a long address is a mistake.</summary>
    public const int MaxLength = 2000;

    /// <summary>The schemes that are never a native app's own: the web's, the browser's, and those a browser or the system hands to a program with a reach beyond an app (a file share, a remote shell, a directory, a diagnostic tool, a store, an installer). The list is short on purpose and a deny list: it is not a promise that every other scheme is harmless, which only the app's own list decides.</summary>
    private static readonly HashSet<string> Never = new(StringComparer.Ordinal)
    {
        "http", "https", "javascript", "data", "file", "blob", "about", "vbscript", "ftp", "ws", "wss", "mailto", "tel", "sms", "view-source", "chrome", "intent", "content", "filesystem",
        "ms-msdt", "search-ms", "shell", "jar", "resource", "chrome-extension", "moz-extension", "ssh", "smb", "ldap", "market", "itms-services",
    };

    /// <summary>A scheme that may stand on the app's list: lower case, a letter first, then letters, digits, <c>+ - .</c> (RFC 3986), 2 to 32 characters, and not on the short list of schemes that are never an app's own (<see cref="Never"/>).</summary>
    public static bool IsCustomScheme(string? scheme) =>
        scheme is { Length: >= 2 and <= 32 } && scheme[0] is >= 'a' and <= 'z' && scheme.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '+' or '-' or '.') && !Never.Contains(scheme);

    /// <summary>A host of a hand-back address: letters, digits, dash, dot and underscore, 1 to 100 characters (no port, no user, no path: the app's name for the place).</summary>
    public static bool IsHost(string? host) => host is { Length: >= 1 and <= 100 } && host.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_');

    /// <summary>The address <c>scheme://host?name=value&amp;...</c>; every name and value is percent-encoded, so <c>&amp;</c>, <c>=</c>, <c>#</c>, a space or a non-ASCII letter stays inside its own value.</summary>
    public static string Build(string scheme, string host, IReadOnlyList<(string Name, string Value)> query)
    {
        var sb = new StringBuilder(scheme).Append("://").Append(host);
        for (var i = 0; i < query.Count; i++)
            sb.Append(i == 0 ? '?' : '&').Append(Uri.EscapeDataString(query[i].Name)).Append('=').Append(Uri.EscapeDataString(query[i].Value));
        return sb.ToString();
    }
}

/// <summary>
/// The page that answers <see cref="PageResult.HandBack"/>: the card of a door with one button, the address as its link, in the words of <c>handback.*</c>. The answer also carries <c>Refresh: 0; url=...</c>, so a browser goes on by itself; the link is
/// for the one that does not. No script.
/// </summary>
internal sealed class HandBackPage(Glyph mark, string address) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override void Define(PageBody page) =>
        page.Door().Title("handback.title").Add(new AuthCard(mark, "handback.title", new T("handback.line"), null, 0, 0, new LinkButton(address, "handback.go", primary: true) { Wide = true, NativeApp = true }));
}
