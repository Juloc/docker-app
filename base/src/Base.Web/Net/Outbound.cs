using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Base.Core;

namespace Base.Web.Net;

/// <summary>
/// What an outbound connection to an address that a person or a hub names may reach (SEC-09). The default is the strictest: a name (no number, no localhost, no
/// name of a local network) that resolves to public addresses only, on any port.
/// </summary>
/// <param name="AllowPrivate">Also this machine and private networks (127/8, ::1, 10/8, 172.16/12, 192.168/16, fc00::/7, the rest of the non-public ranges). Never "any", multicast or link-local, whatever this says.</param>
/// <param name="Ports">The ports a connection may go to; null means any.</param>
/// <param name="AllowLiterals">An address typed as numbers (<c>192.0.2.7</c>, <c>[2001:db8::1]</c>) instead of a name.</param>
/// <param name="AllowLocalNames">A name without a dot, <c>localhost</c> and the names of a local network (the suffixes <c>.localhost</c>, <c>.local</c>, <c>.internal</c>, <c>.lan</c>, <c>.home.arpa</c>).</param>
/// <param name="SkipRefused">When a name resolves to several addresses, connect to the ones that pass and skip the others; by default the whole name is refused when one address fails.</param>
/// <param name="BlockOwn">Also refuse this server itself (127/8, ::1) and every address inside a network of its own interfaces (the database, the Docker and proxy networks), while other private networks (a LAN) stay allowed with <paramref name="AllowPrivate"/> (code <c>outbound.own_network</c>).</param>
/// <param name="Refused">Addresses or networks refused on top of everything else (code <c>outbound.own_network</c>), for example the ones the app's own public name leads to; judged on what the name resolves to when the socket connects.</param>
/// <param name="OwnExceptions">Networks that an administrator allows although they are in an own network (the LAN the server itself sits in); it lifts only the <paramref name="BlockOwn"/> refusal, never <c>Never</c> and never the refusal of <paramref name="AllowPrivate"/> being false. See <see cref="Outbound.ParseNetworks"/>.</param>
public sealed record OutboundRules(bool AllowPrivate = false, IReadOnlySet<int>? Ports = null, bool AllowLiterals = false, bool AllowLocalNames = false, bool SkipRefused = false,
    bool BlockOwn = false, IReadOnlyList<System.Net.IPNetwork>? OwnExceptions = null, IReadOnlyList<System.Net.IPNetwork>? Refused = null)
{
    /// <summary>The name lookup at the connection when the caller bounds it (<c>OutsidePictures</c>); null: the system's.</summary>
    internal Func<string, CancellationToken, Task<IPAddress[]>>? Lookup { get; init; }
}

/// <summary>
/// The connection was refused by the rules (SEC-09): the address, the name or what it resolves to is not allowed. <see cref="Code"/> is one of the codes of <see cref="Outbound"/>
/// (<c>outbound.address</c>, <c>.host</c>, <c>.port</c>, <c>.literal</c>, <c>.local_name</c>, <c>.plain_http</c>, <c>.private</c>, <c>.own_network</c> and, at the connection, <c>.unresolved</c> for a name that resolves to nothing),
/// each with a text <c>err.&lt;code&gt;</c> in the base, so an app can show the reason in the person's language.
/// </summary>
public sealed class OutboundRefusedException(string code, string message) : IOException(message)
{
    public string Code { get; } = code;
}

/// <summary>
/// The one guard for every connection from this server to an address that a person or a hub names (SEC-09, SSRF): the check of the typed address
/// (<see cref="CheckAddress"/>, <see cref="CheckHost"/>), a client that checks the address the socket really connects to (<see cref="CreateHandler"/>) and a plain
/// connection for other protocols (<see cref="ConnectAsync"/>). The typed address is only the first check; the name is looked up again when the connection is
/// made and every address is judged then, so a name cannot point at a private address between the check and the connection.
/// </summary>
public static class Outbound
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);
    private static readonly IPAddress AlibabaMetadata = new(new byte[] { 100, 100, 100, 200 }), OracleMetadata = new(new byte[] { 192, 0, 0, 192 });
    private static readonly string[] LocalSuffixes = [".localhost", ".local", ".internal", ".lan", ".home.arpa"];

    /// <summary>
    /// The first check of an address typed as a URL (http or https, no user info): its host and port against the rules. Returns the parsed address. Plain http is refused at once
    /// (<c>outbound.plain_http</c>) unless <see cref="OutboundRules.AllowPrivate"/>, because the connection allows plain http only to a private address anyway.
    /// </summary>
    public static Result<Uri> CheckAddress(string text, OutboundRules rules)
    {
        if (string.IsNullOrWhiteSpace(text) || !Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.UserInfo.Length > 0)
            return Error.Invalid("outbound.address", "The address is not a web address.");
        if (uri.Scheme == "http" && !rules.AllowPrivate) return Error.Invalid("outbound.plain_http", "Plain http is allowed only inside the own network.");
        var host = CheckHost(uri.IdnHost, uri.Port, rules);
        return host.Ok ? uri : host.Error!;
    }

    /// <summary>The first check of a host and port (a mail server): the form of the host (a name or, if allowed, a number) and the port. What a name resolves to is judged at the connection.</summary>
    public static Result CheckHost(string host, int port, OutboundRules rules)
    {
        host = (host ?? "").Trim().Trim('[', ']').TrimEnd('.').ToLowerInvariant();
        if (host.Length == 0 || host.Length > 253 || host.Any(char.IsWhiteSpace)) return Error.Invalid("outbound.host", "The host is not valid.");
        if (port is < 1 or > 65535 || (rules.Ports is { } ports && !ports.Contains(port))) return Error.Invalid("outbound.port", "This port is not allowed.");
        if (IPAddress.TryParse(host, out var ip))
        {
            if (!rules.AllowLiterals) return Error.Invalid("outbound.literal", "Use a name, not a number.");
            return Refusal(ip, rules) switch
            {
                null => Result.Success,
                "outbound.own_network" => Error.Invalid("outbound.own_network", "This address belongs to the server itself or to its own networks."),
                _ => Error.Invalid("outbound.private", "This address is not allowed."),
            };
        }
        if (!rules.AllowLocalNames && (!host.Contains('.') || host == "localhost" || LocalSuffixes.Any(suffix => host.EndsWith(suffix, StringComparison.Ordinal))))
            return Error.Invalid("outbound.local_name", "The name of a local network is not allowed.");
        return Result.Success;
    }

    /// <summary>
    /// Whether the rules allow a connection to this address. Always refused (<see cref="Never"/>): "any" (0.0.0.0, ::), 0/8, multicast and the reserved range above it (224/4 and 240/4, also the broadcast address),
    /// ff00::/8, link-local (169.254/16, fe80::/10, where cloud metadata lives), the old site-local range fec0::/10, the metadata addresses <c>fd00:ec2::/32</c> (AWS), the single metadata address of Alibaba
    /// and the single one of Oracle (both are /32 in the code), and an address of the local-use NAT64 range <c>64:ff9b:1::/48</c> that does not carry an IPv4 address as RFC 6052 says. Without <see cref="OutboundRules.AllowPrivate"/>
    /// also everything that is not public (loopback, private, CGNAT, documentation, 6to4, Teredo, the whole of <c>64:ff9b:1::/48</c>). An IPv4 address inside an IPv6 one (mapped, NAT64, compatible)
    /// is judged as the IPv4 address. With <see cref="OutboundRules.BlockOwn"/> also refused: this machine (127/8, ::1) and every address in a network of its own interfaces, unless it lies in
    /// <see cref="OutboundRules.OwnExceptions"/>; an exception lifts nothing else.
    /// </summary>
    public static bool IsAllowed(IPAddress address, OutboundRules rules) => Refusal(address, rules) is null;

    /// <summary>Why the rules refuse the address: <c>outbound.private</c> (not allowed at all), <c>outbound.own_network</c> (only BlockOwn refuses it), or null when it is allowed.</summary>
    private static string? Refusal(IPAddress address, OutboundRules rules)
    {
        var a = Unwrap(address);
        if (Never(a) || !(rules.AllowPrivate || (Public(a) && !LocalNat64(address)))) return "outbound.private";
        if (rules.Refused?.Any(n => n.Contains(a)) == true) return "outbound.own_network";
        if (!rules.BlockOwn) return null;
        if (IPAddress.IsLoopback(a) || Tunnel(a)) return "outbound.own_network";             // no exception lifts the loopback or a tunnel address
        var own = OwnNetworks();
        if (own.Any(n => n.PrefixLength == (a.AddressFamily == AddressFamily.InterNetwork ? 32 : 128) && n.Contains(a))) return "outbound.own_network";    // an own address or a gateway: never lifted
        return own.Any(n => n.Contains(a)) && !(rules.OwnExceptions is { } exceptions && exceptions.Any(n => n.Contains(a))) ? "outbound.own_network" : null;
    }

    /// <summary>6to4 (2002::/16), Teredo (2001::/32) and SIIT (<c>::ffff:0:a.b.c.d</c>): addresses that carry another address inside; BlockOwn refuses them outright.</summary>
    private static bool Tunnel(IPAddress a)
    {
        if (a.AddressFamily != AddressFamily.InterNetworkV6) return false;
        var b = a.GetAddressBytes();
        return (b[0] == 0x20 && b[1] == 0x02) || (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0 && b[3] == 0)
            || (b[..8].All(x => x == 0) && b[8] == 0xff && b[9] == 0xff && b[10] == 0 && b[11] == 0);
    }

    private static readonly OwnNetworkCache OwnCache = new(ReadInterfaces, TimeSpan.FromSeconds(30));     // read at most every 30 s (Docker networks come and go)

    /// <summary>
    /// Only for tests: the own networks given by the test instead of the interfaces (no cache), for the calls of this async flow. A /32 or /128 entry stands for an own address
    /// or a gateway: an exception never lifts it.
    /// </summary>
    internal static readonly AsyncLocal<Func<IReadOnlyList<IPNetwork>>?> TestOwnNetworks = new();

    /// <summary>
    /// The networks of this machine's interfaces: each unicast address with its prefix and as an address of its own (a /32 or /128), and each gateway as an address of its own
    /// (<see cref="OwnNetworkCache"/> reads them at most every 30 s).
    /// </summary>
    private static IReadOnlyList<IPNetwork> OwnNetworks() => TestOwnNetworks.Value is { } test ? test() : OwnCache.Get();

    /// <summary>
    /// A cache of a read that can fail: the read happens outside the lock and only the swap of the result is locked; a read that failed (<c>Complete</c> false: the list or an interface threw)
    /// never replaces a good list, and with none that one call fails closed (the private ranges count as own, <see cref="Unread"/>) and nothing is kept (the next call reads again).
    /// </summary>
    internal sealed class OwnNetworkCache(Func<(List<IPNetwork> Found, bool Complete)> read, TimeSpan age)
    {
        private readonly object _lock = new();
        private IReadOnlyList<IPNetwork>? _good;

        /// <summary>What stands for the own networks while none could be read: the private ranges 10/8, 172.16/12, 192.168/16, 100.64/10 and fc00::/7.</summary>
        internal static readonly IPNetwork[] Unread =
        [
            new(new IPAddress(new byte[] { 10, 0, 0, 0 }), 8), new(new IPAddress(new byte[] { 172, 16, 0, 0 }), 12), new(new IPAddress(new byte[] { 192, 168, 0, 0 }), 16),
            new(new IPAddress(new byte[] { 100, 64, 0, 0 }), 10), new(new IPAddress(new byte[] { 0xfc, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }), 7),
        ];
        private long _at;

        public IReadOnlyList<IPNetwork> Get()
        {
            lock (_lock)
                if (_good is { } cached && Stopwatch.GetElapsedTime(_at) < age) return cached;
            var (found, complete) = read();
            lock (_lock)
            {
                if (complete) { _good = found; _at = Stopwatch.GetTimestamp(); return found; }
                return _good ?? [.. found, .. Unread];       // nothing good yet: fail closed, every private range counts as own for this call (an exception still lifts a part of it)
            }
        }
    }

    private static (List<IPNetwork> Found, bool Complete) ReadInterfaces()
    {
        var found = new List<IPNetwork>();
        var complete = true;
        NetworkInterface[] nics;
        try { nics = NetworkInterface.GetAllNetworkInterfaces(); }
        catch (Exception) { return (found, false); }
        foreach (var nic in nics)
        {
            try
            {
                var props = nic.GetIPProperties();
                var mine = new List<IPNetwork>();
                foreach (var unicast in props.UnicastAddresses)
                {
                    var address = Unwrap(unicast.Address);
                    var v4 = address.AddressFamily == AddressFamily.InterNetwork;
                    var single = v4 ? 32 : 128;
                    mine.Add(Network(address, EffectivePrefix(address, unicast.PrefixLength, v4 ? MaskOf(unicast) : null)));
                    mine.Add(Network(address, single));
                }
                foreach (var gateway in props.GatewayAddresses)
                {
                    var address = Unwrap(gateway.Address);
                    mine.Add(Network(address, address.AddressFamily == AddressFamily.InterNetwork ? 32 : 128));
                }
                found.AddRange(mine);
            }
            catch (Exception) { complete = false; /* an interface that throws is skipped, and the read is not kept */ }
        }
        return (found, complete);
    }

    private static IPAddress? MaskOf(UnicastIPAddressInformation unicast)
    {
        try { return unicast.IPv4Mask; }
        catch (Exception) { return null; }
    }

    /// <summary>The prefix of an interface address: the reported one; when it is 0 or invalid, for IPv4 the length of its mask (the leading one bits); else the address alone.</summary>
    internal static int EffectivePrefix(IPAddress address, int reported, IPAddress? ipv4Mask)
    {
        var single = address.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        if (reported > 0 && reported <= single) return reported;
        if (single == 32 && ipv4Mask is { AddressFamily: AddressFamily.InterNetwork })
        {
            var count = 0;
            foreach (var x in ipv4Mask.GetAddressBytes())
            {
                if (x == 0xff) { count += 8; continue; }
                for (var bit = 0x80; bit > 0 && (x & bit) != 0; bit >>= 1) count++;
                break;
            }
            if (count > 0) return count;
        }
        return single;
    }

    /// <summary>The network of an address and a prefix length: the host bits are cleared (the scope of an IPv6 address is dropped).</summary>
    private static IPNetwork Network(IPAddress address, int prefix)
    {
        var bytes = address.GetAddressBytes();
        for (var i = 0; i < bytes.Length; i++)
            bytes[i] &= (byte)(prefix >= (i + 1) * 8 ? 0xff : prefix <= i * 8 ? 0x00 : 0xff << ((i + 1) * 8 - prefix));
        return new IPNetwork(new IPAddress(bytes), prefix);
    }

    /// <summary>
    /// A list of networks that an administrator typed (for <see cref="OutboundRules.OwnExceptions"/>): CIDRs (<c>192.0.2.0/24</c>) or single addresses (a /32 or /128), separated by commas, spaces or new lines; at most 50.
    /// Host bits of a CIDR are cleared. An IPv4 address is four dotted decimal parts; a prefix is not wider than /8 (IPv4) or /16 (IPv6); a range that holds the loopback and an IPv4 address inside an IPv6 one (mapped, NAT64, compatible) are refused. Every entry that is not a network is named in one error <c>outbound.networks</c> (the entries are in its <c>Fields</c> and its message); an empty text is an empty list.
    /// </summary>
    public static Result<IReadOnlyList<IPNetwork>> ParseNetworks(string? text)
    {
        var entries = (text ?? "").Split([',', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (entries.Length > MaxNetworks) return Error.Invalid("outbound.networks", $"At most {MaxNetworks} networks.");
        var networks = new List<IPNetwork>();
        var wrong = new List<string>();
        foreach (var entry in entries)
        {
            var slash = entry.IndexOf('/');
            var host = slash < 0 ? entry : entry[..slash];
            if (!(host.Contains(':') ? IPAddress.TryParse(host, out var ip) && !host.Contains('%') : DottedQuad(host, out ip))) { wrong.Add(entry); continue; }
            var v4 = ip!.AddressFamily == AddressFamily.InterNetwork;
            var single = v4 ? 32 : 128;
            var prefix = single;
            if (slash >= 0 && !(int.TryParse(entry[(slash + 1)..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out prefix) && prefix >= (v4 ? 8 : 16) && prefix <= single)) { wrong.Add(entry); continue; }     // not wider than /8 or /16
            var network = Network(ip, prefix);
            if (network.Contains(IPAddress.Loopback) || network.Contains(IPAddress.IPv6Loopback) || Unwrap(network.BaseAddress).AddressFamily != ip.AddressFamily) { wrong.Add(entry); continue; }     // no loopback range, no IPv4 inside IPv6
            networks.Add(network);
        }
        if (wrong.Count > 0)
            return new Error(ErrorKind.Invalid, "outbound.networks", "Not a network: " + string.Join(", ", wrong), wrong.Take(MaxNetworks).Distinct().ToDictionary(w => w, _ => "invalid"));
        return networks;
    }

    private const int MaxNetworks = 50;

    /// <summary>An IPv4 address as four dotted decimal parts (no <c>192.0.2</c>, no <c>10</c>, no <c>3232235777</c>, no leading zeros).</summary>
    private static bool DottedQuad(string text, out IPAddress? ip)
    {
        ip = null;
        var parts = text.Split('.');
        if (parts.Length != 4 || parts.Any(p => p.Length is 0 or > 3 || !p.All(char.IsAsciiDigit) || (p.Length > 1 && p[0] == '0') || int.Parse(p, System.Globalization.CultureInfo.InvariantCulture) > 255)) return false;
        ip = IPAddress.Parse(text);
        return true;
    }

    /// <summary>Whether the address is this machine or a private network (127/8, ::1, 10/8, 172.16/12, 192.168/16, fc00::/7); an IPv4 address inside an IPv6 one is judged as the IPv4 address.</summary>
    public static bool IsPrivate(IPAddress address)
    {
        var a = Unwrap(address);
        if (IPAddress.IsLoopback(a)) return true;
        var b = a.GetAddressBytes();
        return a.AddressFamily == AddressFamily.InterNetwork
            ? b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168)
            : (b[0] & 0xfe) == 0xfc;
    }

    /// <summary>
    /// A handler for an <see cref="HttpClient"/> that connects only as the rules allow, judged on what the name RESOLVES to when the socket connects: no redirect, no proxy,
    /// no cookie, five seconds to connect. A request over plain http goes only to a private address (so only with <see cref="OutboundRules.AllowPrivate"/>): nothing public travels in clear.
    /// The caller sets the rest (pooling, limits) and the time limit of the client.
    /// </summary>
    public static SocketsHttpHandler CreateHandler(OutboundRules rules) => new()
    {
        AllowAutoRedirect = false, UseProxy = false, UseCookies = false, ConnectTimeout = ConnectTimeout,
        ConnectCallback = async (context, ct) =>
        {
            var plain = !string.Equals(context.InitialRequestMessage.RequestUri?.Scheme, "https", StringComparison.OrdinalIgnoreCase);
            return new NetworkStream(await OpenAsync(context.DnsEndPoint.Host, context.DnsEndPoint.Port, rules, plain, ct).ConfigureAwait(false), ownsSocket: true);
        },
    };

    /// <summary>
    /// A connection to a host and port (a mail server): the name is looked up, every address judged, and the socket connects to a checked one; five seconds to connect.
    /// The stream is the bare connection: the caller wraps it in TLS (<c>SslStream</c>) for a server that speaks TLS. Throws <see cref="OutboundRefusedException"/> when the rules refuse.
    /// </summary>
    public static async Task<Stream> ConnectAsync(string host, int port, OutboundRules rules, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(ConnectTimeout);
        return new NetworkStream(await OpenAsync(host, port, rules, plain: false, limit.Token).ConfigureAwait(false), ownsSocket: true);
    }

    /// <summary>Only for tests: names resolved by the test instead of DNS, for the calls of this async flow.</summary>
    internal static readonly AsyncLocal<Func<string, IPAddress[]>?> TestResolve = new();

    /// <summary>The resolved addresses the socket may connect to: all of them when every one passes, none when one fails, or (with <see cref="OutboundRules.SkipRefused"/>) the ones that pass.</summary>
    internal static IPAddress[] Select(IPAddress[] resolved, OutboundRules rules, bool plain)
    {
        bool Fits(IPAddress a) => IsAllowed(a, rules) && (!plain || IsPrivate(a));
        return rules.SkipRefused ? resolved.Where(Fits).ToArray() : resolved.All(Fits) ? resolved : [];
    }

    private static async Task<Socket> OpenAsync(string host, int port, OutboundRules rules, bool plain, CancellationToken ct)
    {
        var form = CheckHost(host, port, rules);
        if (!form.Ok) throw new OutboundRefusedException(form.Error!.Code, form.Error.Message);
        var resolved = rules.Lookup is { } lookup ? await lookup(host, ct).ConfigureAwait(false)
            : TestResolve.Value is { } resolve ? resolve(host) : await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
        var addresses = Select(resolved, rules, plain);
        if (resolved.Length == 0) throw new OutboundRefusedException("outbound.unresolved", "The name does not lead anywhere.");
        if (addresses.Length == 0)
            throw resolved.Any(a => Refusal(a, rules) == "outbound.own_network") ? new OutboundRefusedException("outbound.own_network", "The address belongs to the server itself or to its own networks.")
                : plain && resolved.Any(a => IsAllowed(a, rules)) ? new OutboundRefusedException("outbound.plain_http", "Plain http is allowed only inside the own network.")
                : new OutboundRefusedException("outbound.private", "The address is not allowed.");
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try { await socket.ConnectAsync(addresses, port, ct).ConfigureAwait(false); return socket; }
        catch { socket.Dispose(); throw; }
    }

    /// <summary>
    /// The IPv4 address an IPv6 address carries, if it carries one: IPv4-mapped (<c>::ffff:a.b.c.d</c>), NAT64 (<c>64:ff9b::/96</c>, RFC 6052), the local-use NAT64 prefix
    /// <c>64:ff9b:1::/48</c> (RFC 8215), where the IPv4 address sits in bytes 6, 7, 9 and 10 (RFC 6052 for a /48 prefix) and the rest must be zero, and the old IPv4-compatible form
    /// (<c>::a.b.c.d</c>); else the address itself (also an address of <c>64:ff9b:1::/48</c> that is not built that way). The checks look at what is inside.
    /// </summary>
    internal static IPAddress Unwrap(IPAddress a)
    {
        if (a.IsIPv4MappedToIPv6) return a.MapToIPv4();
        if (a.AddressFamily != AddressFamily.InterNetworkV6) return a;
        var b = a.GetAddressBytes();
        if (LocalNat64(a)) return b[8] == 0 && b[11..].All(x => x == 0) ? new IPAddress(new[] { b[6], b[7], b[9], b[10] }) : a;
        var nat64 = b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xff && b[3] == 0x9b && b[4..12].All(x => x == 0);
        var compatible = b[..12].All(x => x == 0) && !(b[12] == 0 && b[13] == 0 && b[14] == 0 && b[15] <= 1);     // not :: and not ::1
        return nat64 || compatible ? new IPAddress(b[12..16]) : a;
    }

    /// <summary>Whether the address is in <c>64:ff9b:1::/48</c>, the local-use NAT64 range (RFC 8215).</summary>
    private static bool LocalNat64(IPAddress a)
    {
        if (a.AddressFamily != AddressFamily.InterNetworkV6) return false;
        var b = a.GetAddressBytes();
        return b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xff && b[3] == 0x9b && b[4] == 0x00 && b[5] == 0x01;
    }

    /// <summary>What no rule allows (the address is already unwrapped; what is still in <c>64:ff9b:1::/48</c> then is not a well-formed translation).</summary>
    private static bool Never(IPAddress a)
    {
        if (LocalNat64(a)) return true;
        if (a.Equals(IPAddress.Any) || a.Equals(IPAddress.IPv6Any) || a.IsIPv6Multicast || a.IsIPv6LinkLocal || a.IsIPv6SiteLocal) return true;
        var b = a.GetAddressBytes();
        if (a.AddressFamily == AddressFamily.InterNetwork) return b[0] == 0 || (b[0] == 169 && b[1] == 254) || b[0] >= 224 || a.Equals(AlibabaMetadata) || a.Equals(OracleMetadata);
        return b[0] == 0xfd && b[1] == 0x00 && b[2] == 0x0e && b[3] == 0xc2;
    }

    /// <summary>A public address (the address is already unwrapped): not loopback, not private, not CGNAT, not documentation, not a tunnel.</summary>
    private static bool Public(IPAddress a)
    {
        if (IPAddress.IsLoopback(a)) return false;
        var b = a.GetAddressBytes();
        if (a.AddressFamily == AddressFamily.InterNetwork)
            return !(b[0] is 10 or 127 || b[0] == 100 && b[1] is >= 64 and <= 127 || b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 192 && b[1] == 168
                || b[0] == 192 && b[1] == 0 && b[2] is 0 or 2 || b[0] == 198 && b[1] is 18 or 19 || b[0] == 198 && b[1] == 51 && b[2] == 100 || b[0] == 203 && b[1] == 0 && b[2] == 113);
        if (a.AddressFamily != AddressFamily.InterNetworkV6 || a.IsIPv6UniqueLocal) return false;
        if (b[..12].All(x => x == 0)) return false;                                  // ::/96: what is left of it after unwrapping is the unspecified and the loopback
        if (b[0] == 0x20 && b[1] == 0x02) return false;                              // 2002::/16 (6to4): an IPv4 address inside
        if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x00 && b[3] == 0x00) return false;   // 2001::/32 (Teredo): a tunnel
        return !(b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0d && b[3] == 0xb8);       // the range for documentation
    }
}
