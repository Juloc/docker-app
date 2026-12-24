namespace Base.Web.Net;

/// <summary>
/// Under which names different people register their own names, and when two host names belong to one owner as far as a name says it. The ONE list of the family (no public suffix list: the common ones).
/// </summary>
public static class SharedSuffixes
{
    // second labels under a two-letter country domain: example.co.uk, example.com.au
    private static readonly HashSet<string> Registries = new(StringComparer.Ordinal) { "co", "com", "net", "org", "ac", "gov", "edu", "or", "ne", "gv" };

    private static readonly HashSet<string> Suffixes = new(StringComparer.Ordinal)
    {
        "uk", "co.uk", "me.uk", "org.uk", "ltd.uk", "plc.uk", "net.uk", "sch.uk", "ac.uk", "gov.uk", "nhs.uk",
        "onmicrosoft.com", "github.io", "gitlab.io", "web.app", "firebaseapp.com", "pages.dev", "workers.dev", "herokuapp.com", "azurewebsites.net", "cloudfront.net", "amazonaws.com", "blogspot.com",
        "netlify.app", "vercel.app", "appspot.com", "windows.net", "blob.core.windows.net", "web.core.windows.net", "duckdns.org",
    };

    /// <summary>Whether the name itself is one under which others register: it is nobody's own.</summary>
    public static bool IsSuffix(string host)
    {
        var labels = host.Split('.');
        return Suffixes.Contains(host) || (labels.Length == 2 && labels[1].Length == 2 && Registries.Contains(labels[0]));
    }

    /// <summary>Whose a host name is (lower case, punycode, no closing dot): the one label before the longest known shared suffix it ends in (else before its last label), with that suffix; null for a name without a dot or a bare suffix.</summary>
    public static string? Owner(string host)
    {
        if (!host.Contains('.') || IsSuffix(host)) return null;
        // Amazon's names come in too many forms to say which part is somebody's: there only the whole name is one owner
        if (host.EndsWith(".amazonaws.com", StringComparison.Ordinal)) return host;
        var labels = host.Split('.');
        for (var from = 1; from < labels.Length - 1; from++)
            if (IsSuffix(string.Join('.', labels[from..]))) return string.Join('.', labels[(from - 1)..]);
        return string.Join('.', labels[^2..]);
    }

    /// <summary>Whether two host names have one owner (<see cref="Owner"/>).</summary>
    public static bool SameOwner(string a, string b) => Owner(a) is { } owner && owner == Owner(b);
}
