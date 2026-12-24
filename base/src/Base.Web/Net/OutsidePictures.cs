using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using Base.Accounts;
using Base.Web.Files;
using Microsoft.Extensions.Logging.Abstractions;

namespace Base.Web.Net;

/// <summary>A picture fetched from outside: its bytes and the type the bytes themselves say (never what the server said).</summary>
public sealed record OutsidePicture(byte[] Data, string Type);

/// <summary>Fetches pictures a stranger's document names (an HTML mail), so that the app can put them into the document itself and the person's browser never talks to the stranger's server (decision 1000).</summary>
public interface IOutsidePictures
{
    /// <summary>
    /// Fetches the addresses (the first <see cref="OutsidePictures.MaxPictures"/> distinct ones) until all are done or <paramref name="ct"/> is cancelled; it never throws for that, it returns what it has.
    /// An address in the result with a null value was asked for and gave no picture (refused, too big, too slow, no picture); an address that is not in it was not finished.
    /// <paramref name="totalBytes"/>: what may be read for all of them together.
    /// </summary>
    Task<IReadOnlyDictionary<string, OutsidePicture?>> FetchAsync(IReadOnlyList<string> addresses, long totalBytes, CancellationToken ct);
}

/// <summary>
/// The one fetcher of pictures from outside (decision 1000, SEC-09). Only <c>https</c> (an <c>http</c> or <c>//</c> address is tried as https), port 443, names only, public addresses only, judged on the address the socket
/// connects to (<see cref="Outbound"/> with <see cref="OutboundRules.BlockOwn"/>). At most <see cref="MaxRedirects"/> redirects, followed by hand, each checked like the first address. Never this app itself:
/// no name under its own domain and no address its own public name leads to (the setting <c>site.address</c>, <see cref="PasskeySite"/>). Without that setting NOTHING is fetched (said once in the log), and nothing when its name
/// cannot be looked up. The gap this leaves: another address of the same server or home connection than the one the public name leads to is not known and not refused; a request there still needs a certificate that is
/// valid for the name asked, which this server does not have for a stranger's name, and the own domain stays refused. At most <see cref="InAll"/> name lookups are under way at once; one is over only when the system's
/// lookup has ended, not when its picture was given up. Only PNG, JPEG, GIF and WebP, known by their first bytes. Bytes are counted while they are read; no length the server announces is believed.
/// No cookie, no referrer, no encoding asked for, one plain User-Agent, no trace headers.
/// </summary>
public sealed class OutsidePictures : IOutsidePictures, IDisposable
{
    public const int MaxPictures = 60, MaxRedirects = 3, PerCall = 6, InAll = 24;
    public const int PictureBytes = 3 * 1024 * 1024;
    public const long TotalBytes = 6 * 1024 * 1024;
    public static readonly TimeSpan PictureTime = TimeSpan.FromSeconds(5);
    public const string UserAgent = "Mozilla/5.0";

    private const int MaxAddress = 4000;
    private readonly Func<string?> _ownHost;
    private readonly Func<OutboundRules, HttpMessageHandler> _handler;
    private readonly TimeSpan _time;
    private readonly SemaphoreSlim _all = new(InAll, InAll), _lookups = new(InAll, InAll);
    private readonly Func<string, Task<IPAddress[]>> _lookup;
    private readonly ILogger _log;
    private int _said;
    private Task<IPAddress[]>? _ownLookup;
    private readonly Lock _ownGate = new();

    public OutsidePictures(PasskeySite site, ILogger<OutsidePictures> log) : this(() => site.Where?.RpId, Handler, PictureTime, log: log) { }

    /// <summary>Only for tests: the own host, the handler, the time of one picture, the name lookup and the log.</summary>
    internal OutsidePictures(Func<string?> ownHost, Func<OutboundRules, HttpMessageHandler>? handler = null, TimeSpan? time = null, Func<string, Task<IPAddress[]>>? lookup = null, ILogger? log = null) =>
        (_ownHost, _handler, _time, _lookup, _log) = (ownHost, handler ?? Handler, time ?? PictureTime, lookup ?? SystemLookup, log ?? NullLogger.Instance);

    private static Task<IPAddress[]> SystemLookup(string host) => Outbound.TestResolve.Value is { } test ? Task.FromResult(test(host)) : Dns.GetHostAddressesAsync(host);

    // the slot is held until the lookup itself has ended: giving up on it does not stop the system's thread
    private async Task<IPAddress[]> LookupAsync(string host, CancellationToken ct)
    {
        await _lookups.WaitAsync(ct).ConfigureAwait(false);
        Task<IPAddress[]> running;
        try { running = _lookup(host); }
        catch
        {
            _lookups.Release();
            throw;
        }
        _ = running.ContinueWith(t => { _ = t.Exception; _lookups.Release(); }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return await running.WaitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>The guarded handler the fetcher uses: Outbound's, without a drain of refused answers, with short answer heads and without the headers of the request's trace.</summary>
    internal static SocketsHttpHandler Handler(OutboundRules rules)
    {
        var handler = Outbound.CreateHandler(rules);
        handler.ActivityHeadersPropagator = null;
        handler.MaxResponseHeadersLength = 32;       // kB
        handler.MaxResponseDrainSize = 0;
        return handler;
    }

    public void Dispose()
    {
        _all.Dispose();
        _lookups.Dispose();
    }

    public async Task<IReadOnlyDictionary<string, OutsidePicture?>> FetchAsync(IReadOnlyList<string> addresses, long totalBytes, CancellationToken ct)
    {
        var result = new Dictionary<string, OutsidePicture?>(StringComparer.Ordinal);
        var wanted = addresses.Distinct(StringComparer.Ordinal).Take(MaxPictures).ToList();
        if (wanted.Count == 0 || ct.IsCancellationRequested) return result;
        try
        {
            var own = _ownHost()?.Trim().TrimEnd('.').ToLowerInvariant();
            if (own is not { Length: > 0 })
            {
                if (Interlocked.Exchange(ref _said, 1) == 0) _log.LogWarning("No pictures from outside are fetched: this app has no public address (the setting site.address).");
                return result;
            }
            List<IPNetwork>? refused;
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                limit.CancelAfter(_time);
                refused = await OwnNetworksAsync(own, limit.Token);
            }
            if (refused is null) return result;       // known but not to be looked up: fetch nothing
            var rules = new OutboundRules(Ports: new HashSet<int> { 443 }, BlockOwn: true, Refused: refused) { Lookup = LookupAsync };
            using var client = new HttpClient(_handler(rules), disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
            var budget = new Budget(totalBytes);
            using var mine = new SemaphoreSlim(PerCall, PerCall);
            var work = wanted.Select(async address =>
            {
                try
                {
                    await mine.WaitAsync(ct);
                    try
                    {
                        await _all.WaitAsync(ct);
                        try
                        {
                            var picture = await OneAsync(client, address, rules, own, budget, ct);
                            if (picture is not null || !ct.IsCancellationRequested) lock (result) result[address] = picture;
                        }
                        finally { _all.Release(); }
                    }
                    finally { mine.Release(); }
                }
                catch (OperationCanceledException) { }
            }).ToList();
            await Task.WhenAll(work);
        }
        catch (OperationCanceledException) { }
        return result;
    }

    /// <summary>The addresses the app's own public name leads to (an IPv6 one with its /64, the network of a home connection), or null when it cannot be looked up.</summary>
    private async Task<List<IPNetwork>?> OwnNetworksAsync(string own, CancellationToken ct)
    {
        try
        {
            // beside the slots of the pictures, which strangers' names can fill: one lookup of the own name under way, shared by whoever asks meanwhile
            Task<IPAddress[]> running;
            lock (_ownGate) running = _ownLookup is { IsCompleted: false } under ? under : _ownLookup = _lookup(own);
            var found = await running.WaitAsync(ct).ConfigureAwait(false);
            var list = new List<IPNetwork>();
            foreach (var address in found.Select(Outbound.Unwrap))
            {
                if (address.AddressFamily == AddressFamily.InterNetwork) { list.Add(new IPNetwork(address, 32)); continue; }
                var bytes = address.GetAddressBytes();
                Array.Clear(bytes, 8, 8);
                list.Add(IPAddress.IsLoopback(address) ? new IPNetwork(address, 128) : new IPNetwork(new IPAddress(bytes), 64));
            }
            return list.Count == 0 ? null : list;
        }
        catch (Exception e) when (e is SocketException or ArgumentException or OperationCanceledException) { return null; }
    }

    /// <summary>
    /// Whether the host is the app's own domain or lies under it: the public name itself, everything below it, and (when the name has a part before its domain, <c>mail.example.com</c>) the domain above and everything
    /// below that, so the sibling apps of the same domain are not asked either. <c>example.co.uk</c> is no part of <c>co.uk</c>.
    /// </summary>
    internal static bool IsOwnDomain(string host, string own)
    {
        host = host.TrimEnd('.').ToLowerInvariant();
        if (Under(host, own)) return true;
        var labels = own.Split('.');
        if (labels.Length < 3) return false;
        var above = string.Join('.', labels[1..]);
        return !SharedSuffixes.IsSuffix(above) && Under(host, above);

        static bool Under(string host, string domain) => host == domain || host.EndsWith("." + domain, StringComparison.Ordinal);
    }

    /// <summary>The address as it is asked for: <c>http:</c> and <c>//</c> as https, else null unless it passes the rules and is not the app's own.</summary>
    private static Uri? Checked(string text, OutboundRules rules, string? own)
    {
        if (text.Length is 0 or > MaxAddress) return null;
        text = text.Trim();
        if (text.StartsWith("//", StringComparison.Ordinal)) text = "https:" + text;
        else if (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) text = "https://" + text["http://".Length..];
        var ok = Outbound.CheckAddress(text, rules);
        if (!ok.Ok || ok.Value!.Scheme != Uri.UriSchemeHttps) return null;
        return own is { Length: > 0 } && IsOwnDomain(ok.Value.IdnHost, own) ? null : ok.Value;
    }

    private async Task<OutsidePicture?> OneAsync(HttpClient client, string address, OutboundRules rules, string? own, Budget budget, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_time);        // for the picture with all its redirects
        try
        {
            var uri = Checked(address, rules, own);
            for (var hop = 0; uri is not null && hop <= MaxRedirects; hop++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("image/*"));
                using var answer = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
                if (answer.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
                {
                    if (answer.Headers.Location is not { } location) return null;
                    uri = Checked((location.IsAbsoluteUri ? location : new Uri(uri, location)).AbsoluteUri, rules, own);
                    continue;
                }
                return answer.StatusCode == HttpStatusCode.OK ? await ReadAsync(answer.Content, budget, limit.Token) : null;
            }
            return null;
        }
        catch (Exception) { return null; }       // whatever a stranger's server does, the picture is just missing; its address is nobody's to log
    }

    private static async Task<OutsidePicture?> ReadAsync(HttpContent content, Budget budget, CancellationToken ct)
    {
        await using var stream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var data = new MemoryStream();
        var chunk = new byte[16 * 1024];
        while (await stream.ReadAsync(chunk, ct).ConfigureAwait(false) is > 0 and var read)
        {
            if (data.Length + read > PictureBytes || !budget.Take(read)) return null;
            data.Write(chunk, 0, read);
        }
        var bytes = data.ToArray();
        var type = FileKinds.Sniff(bytes.AsSpan(0, Math.Min(bytes.Length, FileKinds.HeadBytes)));
        return FileKinds.IsImage(type) ? new OutsidePicture(bytes, type) : null;
    }

    private sealed class Budget(long bytes)
    {
        private long _left = bytes;
        public bool Take(int n) => Interlocked.Add(ref _left, -n) >= 0;
    }
}
