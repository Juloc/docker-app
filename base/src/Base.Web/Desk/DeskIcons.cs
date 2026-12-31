using System.Collections.Concurrent;
using System.Net.Http.Headers;
using Base.Ui;
using Base.Web.Files;
using Base.Web.Net;

namespace Base.Web.Desk;

/// <summary>The one HTTP client the desk's icons are fetched with. A wrapper so a test can put in a client with a fake app (a message handler); the real one is <see cref="Create"/>.</summary>
public sealed class DeskIconHttp(HttpClient client)
{
    public HttpClient Client { get; } = client;

    /// <summary>
    /// The guard of every outbound connection (SEC-09, <see cref="Outbound"/>) with the allowances of the family's apps (<see cref="HubDirectory.Rules"/>): they live on the host's own network (http://todo.example:8080), so private addresses and local names are reached,
    /// plain http only to a private one, and never "any", multicast or link-local. No redirect (an app must not send the server elsewhere), no proxy, 3 seconds in all. The address comes from the host's memory (<see cref="DeskOptions.AppIcons"/>), never from a request (SEC-01).
    /// </summary>
    public static DeskIconHttp Create() => new(new HttpClient(HubDirectory.CreateHandler(), disposeHandler: true)
    { Timeout = TimeSpan.FromSeconds(3), DefaultRequestHeaders = { UserAgent = { new ProductInfoHeaderValue("BaseApp", null) } } });
}

/// <summary>
/// The icon of an app of another address. The desk draws a themed symbol now (KIT-04, decision 468: <see cref="Symbol(string)"/>, <see cref="Fill"/>); the PNG door below stays for a host that still links it. It is shown through this server (decision 414, SEC-02: a page shows images of itself only). The picture is the app's own <c>/icon-192.png</c> (every app of the family serves it; an app's file in its web root wins there, so
/// it is its real artwork) when it is a small, plain PNG; else one drawn here from a symbol and a hue. Foreign bytes are never passed on unless they are a PNG of 16 to 1024 pixels a side: no SVG, no HTML. A good picture is kept 6 hours, a failure 10 minutes;
/// one fetch at a time per app.
/// </summary>
public sealed class DeskIcons(Func<string, ForeignAppIcon?> apps, DeskIconHttp http, TimeProvider time) : IAppSymbols
{
    /// <summary>The whole fetch of one file, the body included: the client's timeout does not cover a body that drips.</summary>
    public static readonly TimeSpan Deadline = TimeSpan.FromSeconds(3);

    public const int MaxBytes = 256 * 1024, MaxEntries = 500;
    public static readonly TimeSpan GoodFor = TimeSpan.FromHours(6), FailedFor = TimeSpan.FromMinutes(10);

    public const int MaxManifestBytes = 16 * 1024;

    private sealed record Sym(string? Symbol, string Origin, DateTimeOffset Until, bool Dock = false, bool Read = false);      // Read: a manifest came, so Dock is what it says

    private sealed class Slot
    {
        public readonly SemaphoreSlim Gate = new(1, 1), SymGate = new(1, 1);
        public string? Origin; public byte[]? Png; public DateTimeOffset Until;
        public volatile Sym? Sym;
    }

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
        var body = await FetchBodyAsync(origin, "/icon-192.png", MaxBytes, ct);
        return body is not null && IsSmallPng(body) ? body : null;
    }

    /// <summary>The body of GET origin+path when it is a 200 of at most <paramref name="max"/> bytes; null for anything else (a redirect is a 3xx: not followed, not taken).</summary>
    private async Task<byte[]?> FetchBodyAsync(string origin, string path, int max, CancellationToken ct)
    {
        if (Outbound.CheckAddress(origin, HubDirectory.Rules) is not { Ok: true, Value: var uri } || uri.PathAndQuery != "/") return null;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(Deadline);
            var token = limit.Token;
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(uri, path));
            using var response = await http.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            if (response.StatusCode != System.Net.HttpStatusCode.OK || response.Content.Headers.ContentLength > max) return null;
            await using var body = await response.Content.ReadAsStreamAsync(token);
            var buffer = new byte[max + 1];
            var n = 0;
            while (n < buffer.Length)
            {
                var read = await body.ReadAsync(buffer.AsMemory(n), token);
                if (read == 0) break;
                n += read;
            }
            return n <= max ? buffer[..n] : null;
        }
        catch (Exception e) when (e is not OutOfMemoryException && !ct.IsCancellationRequested) { return null; }      // any failure of the app (refused, timed out, cut off mid-body) is a failure, drawn instead; only the person leaving stops it
    }

    /// <summary>
    /// The symbol a manifest announces (<c>base_symbol</c>): only when the body is small JSON, an object, and the value is the name of a symbol of the kit's icon set; anything else (not JSON, another type, an unknown name, a script-like string) is none.
    /// </summary>
    internal static string? ParseSymbol(ReadOnlySpan<byte> body) => ParseManifest(body).Symbol;

    /// <summary>
    /// Whether a manifest opts in to the dock (<c>base_dock</c>, decision 475): only when the body is small JSON, an object, and the value is the boolean <c>true</c>. The string "true", 1, an object, an array, false or a missing key are all no.
    /// </summary>
    internal static bool ParseDock(ReadOnlySpan<byte> body) => ParseManifest(body).Dock;

    /// <summary>What the desk reads of a manifest (a body of at most <see cref="MaxManifestBytes"/> that is a JSON object): the symbol and the dock opt-in, each strict; anything else is none.</summary>
    internal static (string? Symbol, bool Dock) ParseManifest(ReadOnlySpan<byte> body)
    {
        if (body.Length is 0 or > MaxManifestBytes) return (null, false);
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(body.ToArray(), new System.Text.Json.JsonDocumentOptions { MaxDepth = 16 });
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object) return (null, false);
            var root = doc.RootElement;
            var symbol = root.TryGetProperty("base_symbol", out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String
                && v.GetString() is { Length: <= 64 } name && Base.Ui.IconSprite.Has(name) ? name : null;
            var dock = root.TryGetProperty("base_dock", out var d) && d.ValueKind == System.Text.Json.JsonValueKind.True;
            return (symbol, dock);
        }
        catch (System.Text.Json.JsonException) { return (null, false); }
    }

    private Slot? SlotFor(string id) => _slots.Count >= MaxEntries && !_slots.ContainsKey(id) ? null : _slots.GetOrAdd(id, _ => new Slot());

    private bool Fresh(Slot slot, ForeignAppIcon app) => slot.Sym is { } s && s.Origin == app.Origin && time.GetUtcNow() < s.Until;

    private async Task RefreshSymbolAsync(Slot slot, ForeignAppIcon app, CancellationToken ct)
    {
        // the caller holds SymGate; it is released here
        try
        {
            var body = await FetchBodyAsync(app.Origin, "/manifest.webmanifest", MaxManifestBytes, ct);
            var (symbol, dock) = ParseManifest(body ?? []);
            var before = slot.Sym is { } s && s.Origin == app.Origin ? s : null;
            // a failed fetch keeps what was good (the symbol, the dock opt-in) for a shorter time; a manifest that has no symbol keeps the good symbol, but the dock opt-in always follows the manifest read last
            if (body is null && before is not null) slot.Sym = before with { Until = time.GetUtcNow() + FailedFor };
            else
            {
                var kept = symbol ?? before?.Symbol;
                slot.Sym = new Sym(kept, app.Origin, time.GetUtcNow() + (body is null ? FailedFor : GoodFor), dock, body is not null);      // a manifest that was read is an answer (also "no symbol, no dock") for the full time; only a failed fetch is asked again soon
            }
        }
        finally { slot.SymGate.Release(); }
    }

    /// <summary>
    /// The symbol the app announces in its manifest, from the cache; null when none is known yet. A page never waits: a stale or missing entry starts one fetch in the background (one at a time per app) and the page shows the letter this time.
    /// </summary>
    public string? Symbol(string id) => Cached(id)?.Symbol;

    /// <summary>Whether the app's manifest opts in to the dock (<c>base_dock: true</c>, decision 475), from the same cache and the same fetch as the symbol; false until known.</summary>
    public bool Dock(string id) => Cached(id)?.Dock ?? false;

    private Sym? Cached(string id)
    {
        if (!DeskPaths.IsIconId(id) || apps(id) is not { } app || SlotFor(id) is not { } slot) return null;
        var kept = slot.Sym is { } s && s.Origin == app.Origin ? s : null;
        if (Fresh(slot, app) || !slot.SymGate.Wait(0)) return kept;
        if (Fresh(slot, app)) { slot.SymGate.Release(); return kept; }       // another refresh finished between the two looks
        _ = Task.Run(() => RefreshSymbolAsync(slot, app, CancellationToken.None));
        return kept;
    }

    /// <summary>The same, waiting for the fetch (for a test, and for a caller that may wait).</summary>
    public async Task<string?> SymbolAsync(string id, CancellationToken ct)
    {
        if (!DeskPaths.IsIconId(id) || apps(id) is not { } app || SlotFor(id) is not { } slot) return null;
        await slot.SymGate.WaitAsync(ct);
        if (Fresh(slot, app)) { slot.SymGate.Release(); return slot.Sym!.Symbol; }
        await RefreshSymbolAsync(slot, app, ct);
        return slot.Sym?.Symbol;
    }

    /// <summary>
    /// Fills the symbol of every app that has none and that the host knows as a foreign app: the host's <see cref="ForeignAppIcon.Icon"/> when it is a symbol of the kit, else the symbol the app announced (cached), else none (the letter).
    /// An app that has a symbol keeps it. Never waits for the network.
    /// </summary>
    public IReadOnlyList<AppEntry> Fill(IReadOnlyList<AppEntry> list)
    {
        var filled = new List<AppEntry>(list.Count);
        foreach (var a in list)
        {
            if (DeskPaths.IsIconId(a.Id) && apps(a.Id) is { } foreign)
            {
                var manifest = Cached(a.Id);
                var symbol = a.Symbol ?? (foreign.Icon is { } own && Base.Ui.IconSprite.Has(own) ? own : manifest?.Symbol);
                var dock = a.Dock || (manifest?.Dock ?? false);
                var noDock = !dock && manifest is { Read: true };
                filled.Add(symbol == a.Symbol && dock == a.Dock && noDock == a.NoDock ? a : a with { Symbol = symbol, Dock = dock, NoDock = noDock });
            }
            else filled.Add(a);
        }
        return filled;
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

    private static byte[] Draw(ForeignAppIcon app) =>
        Raster.Png(192, Pwa.Glyph(app.Icon ?? "grid"), Pwa.InkOfHue(app.AccentHue), Raster.Kind.Any);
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
