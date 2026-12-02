namespace Base.Web.Door;

/// <summary>The one shape of an address the sign-in line may show: a plain host name (letters, digits, dots and dashes, not starting or ending with a dot or dash, at most 100) with an optional port. Anything else is no host name and is not shown.</summary>
internal static class HostName
{
    public static string? OrNull(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 100) return null;
        var host = value;
        var colon = value.LastIndexOf(':');
        if (colon >= 0)
        {
            var port = value.AsSpan(colon + 1);
            if (port.Length is 0 or > 5 || port.ContainsAnyExceptInRange('0', '9')) return null;
            host = value[..colon];
        }
        if (host.Length == 0 || host[0] is '.' or '-' || host[^1] is '.' or '-') return null;
        foreach (var c in host) if (!(char.IsAsciiLetterOrDigit(c) || c is '.' or '-')) return null;
        if (host.Contains("..", StringComparison.Ordinal)) return null;
        return value;
    }
}
