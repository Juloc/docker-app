using System.Net;
using System.Net.Sockets;

namespace Base.Accounts;

/// <summary>
/// Which addresses are fit to be the endpoint of a push subscription (decision 403, SEC-01). The server calls only the endpoint the browser names, so it checks it hard: https, port 443, a name (no number, no localhost, no name of a local network),
/// no user info or fragment, and no way into a private network (SSRF). The resolved address is checked again when the connection is made (<see cref="IsPublic"/>, used by the sender's connect callback), so a name cannot point at a private
/// address between the check and the connection.
/// </summary>
public static class PushEndpoint
{
    public const int MaxLength = 1000;

    public static Uri? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxLength || !Uri.TryCreate(text, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != "https" || uri.Port != 443 || uri.UserInfo.Length > 0 || uri.Fragment.Length > 0) return null;
        var host = uri.IdnHost.ToLowerInvariant().TrimEnd('.');
        if (host.Length == 0 || !host.Contains('.') || IPAddress.TryParse(host.Trim('[', ']'), out _)) return null;
        if (host == "localhost" || host.EndsWith(".localhost") || host.EndsWith(".local") || host.EndsWith(".internal") || host.EndsWith(".lan") || host.EndsWith(".home.arpa")) return null;
        return uri;
    }

    /// <summary>A public address: not loopback, not private, not link-local, not CGNAT, not multicast, not unspecified (also as IPv4 inside IPv6).</summary>
    public static bool IsPublic(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || ip.Equals(IPAddress.None)) return false;
        var b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetwork)
            return !(b[0] is 0 or 10 or 127 || b[0] >= 224 || b[0] == 100 && b[1] is >= 64 and <= 127 || b[0] == 169 && b[1] == 254 || b[0] == 172 && b[1] is >= 16 and <= 31
                || b[0] == 192 && b[1] == 168 || b[0] == 192 && b[1] == 0 && b[2] is 0 or 2 || b[0] == 198 && b[1] is 18 or 19 || b[0] == 198 && b[1] == 51 && b[2] == 100 || b[0] == 203 && b[1] == 0 && b[2] == 113);
        if (ip.AddressFamily != AddressFamily.InterNetworkV6) return false;
        if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || ip.IsIPv6UniqueLocal) return false;
        if (b.Take(12).All(x => x == 0)) return false;                               // ::/96: the unspecified, the loopback and the old IPv4-compatible form
        if (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xff && b[3] == 0x9b && b.Skip(4).Take(8).All(x => x == 0)) return false;   // 64:ff9b::/96: an IPv4 address behind a translator, maybe a private one
        if (b[0] == 0x20 && b[1] == 0x02) return false;                              // 2002::/16 (6to4): an IPv4 address inside
        if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x00 && b[3] == 0x00) return false;   // 2001::/32 (Teredo): a tunnel
        return !(b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0d && b[3] == 0xb8);       // the range for documentation
    }
}
