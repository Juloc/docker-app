using Base.Web.Net;

namespace Base.Web.Push;

/// <summary>
/// Which addresses are fit to be the endpoint of a push subscription (decision 403, SEC-01, SEC-09). The server calls only the endpoint the browser names, so it checks it hard: https, port 443, a name (no number, no localhost, no name of a local network),
/// no user info or fragment, and no way into a private network (SSRF). The rules are <see cref="Rules"/> of <see cref="Outbound"/>; the sender's client checks the resolved address again when the connection is made, so a name cannot point at a private
/// address between the check and the connection.
/// </summary>
public static class PushEndpoint
{
    public const int MaxLength = 1000;

    /// <summary>Public addresses only, port 443, names only.</summary>
    public static readonly OutboundRules Rules = new(Ports: new HashSet<int> { 443 });

    public static Uri? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxLength) return null;
        var checkedUri = Outbound.CheckAddress(text, Rules);
        return checkedUri.Ok && checkedUri.Value is { Scheme: "https", Fragment.Length: 0 } uri ? uri : null;
    }
}
