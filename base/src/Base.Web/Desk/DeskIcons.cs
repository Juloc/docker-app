using System.Collections.Concurrent;
using System.Net.Http.Headers;
using Base.Web.Files;

namespace Base.Web.Desk;

/// <summary>The one HTTP client the desk's icons are fetched with. A wrapper so a test can put in a client with a fake app (a message handler); the real one is <see cref="Create"/>.</summary>
public sealed class DeskIconHttp(HttpClient client)
{
    public HttpClient Client { get; } = client;

    /// <summary>
    /// No redirect (an app must not send the server elsewhere), no proxy, 3 seconds in all. Unlike the push client it may reach private addresses: the apps of a host live on its own network (http://todo.example:8080), and the address
    /// comes from the host's memory (<see cref="DeskOptions.AppIcons"/>), never from a request (SEC-01).
    /// </summary>
    public static DeskIconHttp Create() => new(new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(3) }, disposeHandler: true)
    { Timeout = TimeSpan.FromSeconds(3), DefaultRequestHeaders = { UserAgent = { new ProductInfoHeaderValue("BaseApp", null) } } });
}

/// <summary>
/// The icon of an app of another address, shown through this server (decision 414, SEC-02: a page shows images of itself only). The picture is the app's own <c>/icon-192.png</c> (every app of the family serves it; an app's file in its web root wins there, so
/// it is its real artwork) when it is a small, plain PNG; else one drawn here from a symbol and a hue. Foreign bytes are never passed on unless they are a PNG of 16 to 1024 pixels a side: no SVG, no HTML. A good picture is kept 6 hours, a failure 10 minutes;
/// one fetch at a time per app.
/// </summary>
public sealed class DeskIcons(Func<string, ForeignAppIcon?> apps, DeskIconHttp http, TimeProvider time)
{
    public const int MaxBytes = 256 * 1024, MaxEntries = 500;
    public static readonly TimeSpan GoodFor = TimeSpan.FromHours(6), FailedFor = TimeSpan.FromMinutes(10);

    private sealed class Slot { public readonly SemaphoreSlim Gate = new(1, 1); public string? Origin; public byte[]? Png; public DateTimeOffset Until; }

    private readonly ConcurrentDictionary<string, Slot> _slots = new(StringComparer.Ordinal);

    /// <summary>The PNG for an app id, or null when the host does not know the id. Never throws for a broken app.</summary>
    public async Task<byte[]?> GetAsync(string id, CancellationToken ct)
    {
        if (!DeskPaths.IsIconId(id) || apps(id) is not { } app) return null;
        // when the cache is full, a new id is served without being kept
        var slot = _slots.Count >= MaxEntries && !_slots.ContainsKey(id) ? new Slot() : _slots.GetOrAdd(id, _ => new Slot());
        await slot.Gate.WaitAsync(ct);
        try
        {
            if (slot.Png is { } kept && slot.Origin == app.Origin && time.GetUtcNow() < slot.Until) return kept;
            var good = await FetchAsync(app.Origin, ct);
            slot.Png = good ?? Draw(app);
            slot.Origin = app.Origin;
            slot.Until = time.GetUtcNow() + (good is null ? FailedFor : GoodFor);
            return slot.Png;
        }
        finally { slot.Gate.Release(); }
    }

    private async Task<byte[]?> FetchAsync(string origin, CancellationToken ct)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.UserInfo.Length > 0 || uri.PathAndQuery != "/") return null;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(uri, "/icon-192.png"));
            using var response = await http.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode != System.Net.HttpStatusCode.OK || response.Content.Headers.ContentLength > MaxBytes) return null;       // a redirect is a 3xx: not followed, not taken
            await using var body = await response.Content.ReadAsStreamAsync(ct);
            var buffer = new byte[MaxBytes + 1];
            var n = 0;
            while (n < buffer.Length)
            {
                var read = await body.ReadAsync(buffer.AsMemory(n), ct);
                if (read == 0) break;
                n += read;
            }
            return n <= MaxBytes && IsSmallPng(buffer.AsSpan(0, n)) ? buffer[..n] : null;
        }
        catch (Exception e) when (e is not OutOfMemoryException && !ct.IsCancellationRequested) { return null; }      // any failure of the app (refused, timed out, cut off mid-body) is a failure, drawn instead; only the person leaving stops it
    }

    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>The PNG signature, then the IHDR chunk first, and a width and height of 16 to 1024 each.</summary>
    internal static bool IsSmallPng(ReadOnlySpan<byte> b)
    {
        if (b.Length < 24 || !b[..8].SequenceEqual(Signature) || !b.Slice(12, 4).SequenceEqual("IHDR"u8)) return false;
        var w = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(b[16..]);
        var h = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(b[20..]);
        return w is >= 16 and <= 1024 && h is >= 16 and <= 1024;
    }

    private static byte[] Draw(ForeignAppIcon app)
    {
        var (bg, fg, _) = Pwa.ColoursOfHue(app.AccentHue);
        return Raster.Png(192, Pwa.Glyph(app.Icon ?? "grid"), bg, fg, Raster.Kind.Any);
    }
}

internal static class DeskIconDoor
{
    public static void MapDeskIconDoor(this IEndpointRouteBuilder app) => app.MapGet(DeskPaths.IconPattern, ServeAsync).ExcludeFromDescription();

    private static async Task<IResult> ServeAsync(HttpContext ctx, string id, DeskIcons icons)
    {
        if (await FileDoors.SessionAsync(ctx) is not { } session) return Results.Empty;      // SEC-03: the session, like the file doors
        await session.Scope.Sql.ReleaseAsync();                                              // the fetch must not hold the request's connection
        if (await icons.GetAsync(id, ctx.RequestAborted) is not { } png) { await FileDoors.Errors(ctx).WriteAsync(ctx, Base.Core.Error.NotFound()); return Results.Empty; }
        var headers = ctx.Response.Headers;
        headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
        headers["X-Content-Type-Options"] = "nosniff";
        headers.CacheControl = "private, max-age=3600";
        return Results.Bytes(png, "image/png");
    }
}
