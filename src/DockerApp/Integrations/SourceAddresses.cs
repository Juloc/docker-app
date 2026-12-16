using System.Net;
using System.Net.Sockets;

namespace DockerApp.Install;

/// <summary>Answers which addresses a host name has. A seam so that a test can say what a name resolves to.</summary>
public interface ISourceResolver
{
    Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken ct);
}

public sealed class DnsSourceResolver : ISourceResolver
{
    public async Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken ct) => await Dns.GetHostAddressesAsync(host, ct);
}

/// <summary>Thrown inside a connect when the vetted address is not allowed; the fetcher turns it into <see cref="SourceAddresses.NotAllowed"/>.</summary>
public sealed class AddressNotAllowedException() : Exception(SourceAddresses.NotAllowed);

/// <summary>
/// Which addresses a source may be fetched from (decision 182): public ones only. Loopback, private (10/8, 172.16/12, 192.168/16, fc00::/7), link-local (169.254/16, fe80::/10), CGNAT (100.64/10), unspecified and multicast are refused, and a name that
/// resolves to any one of them is refused whole. The real handler connects to the address that was vetted, so a changed DNS answer between the check and the connect cannot lead elsewhere.
/// </summary>
public static class SourceAddresses
{
    public const string NotAllowed = "source_address_not_allowed";

    public static bool Allowed(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || ip.Equals(IPAddress.Broadcast)) return false;
        var b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetwork)
            return !(b[0] is 0 or 10 or >= 224 || b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 192 && b[1] == 168 || b[0] == 169 && b[1] == 254 || b[0] == 100 && b[1] is >= 64 and <= 127);
        if (ip.AddressFamily != AddressFamily.InterNetworkV6) return false;
        return !(b[0] >= 0xfc && b[0] <= 0xfd || b[0] == 0xfe && (b[1] & 0xc0) is 0x80 or 0xc0 || b[0] == 0xff);
    }

    /// <summary>Resolves a host and checks every address of it. Error: <see cref="NotAllowed"/>, <c>unreachable</c> (no address), or null.</summary>
    public static async Task<(IReadOnlyList<IPAddress> Addresses, string? Error)> VetAsync(ISourceResolver resolver, string host, CancellationToken ct)
    {
        IReadOnlyList<IPAddress> all;
        try { all = await resolver.ResolveAsync(host, ct); }
        catch (SocketException) { return ([], "unreachable"); }
        if (all.Count == 0) return ([], "unreachable");
        return all.Any(a => !Allowed(a)) ? ([], NotAllowed) : (all, null);
    }

    /// <summary>The handler of the app's fetches: no redirect (the fetcher follows them), no cookies, and a connect that goes to the vetted address only.</summary>
    public static HttpMessageHandler Handler(ISourceResolver resolver) => new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        ConnectCallback = async (context, ct) =>
        {
            var vetted = await VetAsync(resolver, context.DnsEndPoint.Host, ct);
            if (vetted.Error == NotAllowed) throw new HttpRequestException("address not allowed", new AddressNotAllowedException());
            if (vetted.Error is not null) throw new HttpRequestException("unreachable");
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(vetted.Addresses[0], context.DnsEndPoint.Port), ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch { socket.Dispose(); throw; }
        },
    };
}
