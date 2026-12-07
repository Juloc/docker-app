namespace Base.Ui;

/// <summary>
/// The one rule for sending a person to ANOTHER server after a post (<see cref="PageResult.RedirectOut"/>, SEC-02). The hosts that may be gone to are named by the code of the page or service, never by a request; this class only decides.
/// It is pure so that it can be tested without a server: <see cref="Refusal"/> gives the reason a target is refused, or null when it may be gone to.
/// </summary>
public static class OutRedirect
{
    /// <summary>
    /// Why the address is refused, or null when it is allowed. The address must be absolute, <c>https</c> on the default port, without user and password, and its host must equal one of <paramref name="allowedHosts"/> exactly (no case, after IDN
    /// normalisation; no wildcard, no subdomain, no trailing dot). An empty list refuses everything. In <paramref name="development"/> only, a loopback host (<c>localhost</c>, <c>127.0.0.1</c>, <c>::1</c>) may use <c>http</c> and any port, and only when
    /// it is in the list too. The reason names no query and no fragment (it is logged).
    /// </summary>
    public static string? Refusal(Uri? to, IReadOnlyList<string>? allowedHosts, bool development)
    {
        if (allowedHosts is null || allowedHosts.Count == 0) return "no host is allowed";
        if (to is null || !to.IsAbsoluteUri) return "the address is not absolute";
        if (to.UserInfo.Length > 0) return "the address has a user";
        var host = Plain(to.IdnHost);
        if (host.Length == 0) return "the address has no host";
        var loopback = development && IsLoopbackName(host);
        if (loopback ? to.Scheme is not ("http" or "https") : to.Scheme != Uri.UriSchemeHttps) return "the scheme is not https";
        if (!loopback && !to.IsDefaultPort) return "the port is not the default";
        foreach (var allowed in allowedHosts)
            if (Normalize(allowed) is { } h && h == host) return null;
        return "the host is not an allowed host";
    }

    /// <summary>The host and the path, never the query or the fragment: what may be written to a log about an address.</summary>
    public static string ForLog(Uri? to) => to is { IsAbsoluteUri: true } ? to.IdnHost + to.AbsolutePath : "(not absolute)";

    private static bool IsLoopbackName(string host) => host is "localhost" or "127.0.0.1" or "::1";

    private static string Plain(string host) => host.Trim('[', ']').ToLowerInvariant();

    /// <summary>The allowed host in the form <see cref="Uri.IdnHost"/> has: lower case, punycode. Null for something that is no plain host name (a wildcard, a port, a path, a space): it never matches.</summary>
    private static string? Normalize(string? host)
    {
        if (string.IsNullOrEmpty(host)) return null;
        foreach (var c in host) if (c <= ' ' || c is '/' or '\\' or '@' or '*' or '?' or '#' or '%' or '\u007f') return null;
        if (host.Contains(':') && host is not ("::1" or "[::1]")) return null;     // a port; only the IPv6 loopback has colons
        try
        {
            if (!Uri.TryCreate("https://" + (host == "::1" ? "[::1]" : host) + "/", UriKind.Absolute, out var u) || u.UserInfo.Length > 0 || !u.IsDefaultPort) return null;
            var h = Plain(u.IdnHost);
            // the address must not have turned into another host (a dot dropped): the list holds what it says
            return h.EndsWith('.') != host.EndsWith('.') ? null : h;
        }
        catch (UriFormatException) { return null; }
    }
}
