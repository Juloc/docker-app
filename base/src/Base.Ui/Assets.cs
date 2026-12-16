using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Base.Ui;

/// <summary>
/// The files of the look (<c>.css</c> and <c>.js</c>) of the base and of the app: embedded, read once at start, compressed once (Brotli and gzip,
/// a middle level so the start stays fast) and served from memory under <c>/a/&lt;build id&gt;/...</c>. The build id is a hash over every name
/// and content, so an address changes exactly when a file does, and every answer under it may be cached for good.
/// </summary>
public sealed class Assets
{
    private sealed record Entry(byte[] Raw, byte[] Brotli, byte[] Gzip, string ContentType, bool Packed);

    private readonly Dictionary<string, Entry> _files = new(StringComparer.Ordinal);

    public string BuildId { get; }

    /// <summary>The address of a file under the build id.</summary>
    public string Url(string path) => $"/a/{BuildId}/{path}";

    /// <summary>Whether a file of this name exists.</summary>
    public bool Has(string path) => _files.ContainsKey(path);

    /// <summary>Reads the embedded files (<c>assets/...</c>) of the assemblies.</summary>
    public Assets(params Assembly[] assemblies) : this(assemblies, null) { }

    /// <param name="generated">Files made at start from data of the code (the dots of the colour presets), not read from the assembly.</param>
    public Assets(Assembly[] assemblies, IReadOnlyDictionary<string, byte[]>? generated)
    {
        var raw = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        var owner = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var assembly in assemblies)
            foreach (var resource in assembly.GetManifestResourceNames())
            {
                if (!resource.StartsWith("assets/", StringComparison.Ordinal)) continue;
                var path = resource["assets/".Length..];
                CheckVendored(path, 0);     // a vendored file of a wrong name or type stops the start, it is not skipped
                if (ContentTypeOf(path) is null) continue;
                using var stream = assembly.GetManifestResourceStream(resource)!;
                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                CheckVendored(path, ms.Length);
                if (!raw.TryAdd(path, ms.ToArray())) throw new InvalidOperationException($"The file '{path}' exists twice: in {owner[path]} and in {assembly.GetName().Name}. Rename one.");
                owner[path] = assembly.GetName().Name!;
            }

        if (generated is not null)
            foreach (var (path, bytes) in generated)
            {
                CheckVendored(path, bytes.Length);
                if (!raw.TryAdd(path, bytes)) throw new InvalidOperationException($"The file '{path}' exists twice.");
            }

        // the app's own symbols join the one sprite (KIT-01, decision 677); the app's file is never served alone
        if (raw.Remove("icons.app.svg", out var appIcons))
            raw["icons.svg"] = IconSprite.Merge(raw.TryGetValue("icons.svg", out var kitIcons) ? kitIcons : throw new InvalidOperationException("The app has icons.app.svg but the base's icon file is missing."), appIcons);

        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (path, bytes) in raw)
        {
            sha.AppendData(Encoding.UTF8.GetBytes(path));
            sha.AppendData([0]);
            sha.AppendData(bytes);
            sha.AppendData([0]);
        }
        BuildId = Convert.ToHexStringLower(sha.GetHashAndReset())[..16];

        foreach (var (path, bytes) in raw)
        {
            // a woff2 file is compressed already: it is served as it is (Brotli over it costs start time and saves nothing)
            var packed = !path.EndsWith(".woff2", StringComparison.Ordinal);
            _files[path] = packed
                ? new Entry(bytes, Compress(bytes, brotli: true), Compress(bytes, brotli: false), ContentTypeOf(path)!, true)
                : new Entry(bytes, bytes, bytes, ContentTypeOf(path)!, false);
        }
    }

    /// <summary>A file of a vendored library (<c>v/&lt;library&gt;/...</c>, decision 420) is at most this large: a browser library is not a data store.</summary>
    public const int VendoredMaxBytes = 2 * 1024 * 1024;

    /// <summary>
    /// What a vendored file must be (SEC-02, CODE-06), checked at start so a mistake stops the app and never reaches a browser: a name of letters, digits, <c>.</c>, <c>_</c>, <c>-</c> in 2 to 5 folders (the first is the library), no segment that
    /// starts with a dot (so no <c>..</c>), only <c>.js</c>, <c>.css</c> and <c>.woff2</c> (no html, no svg, no wasm: <c>script-src</c> has no <c>wasm-unsafe-eval</c>), and at most <see cref="VendoredMaxBytes"/>.
    /// </summary>
    internal static void CheckVendored(string path, long length)
    {
        if (!path.StartsWith("v/", StringComparison.Ordinal)) return;
        var parts = path.Split('/');
        var ok = parts.Length is >= 3 and <= 6 && parts.All(p => p.Length is > 0 and <= 80 && p[0] != '.' && p.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-'));
        if (!ok) throw new InvalidOperationException($"The vendored file '{path}' has a name that is not allowed.");
        if (!path.EndsWith(".js", StringComparison.Ordinal) && !path.EndsWith(".css", StringComparison.Ordinal) && !path.EndsWith(".woff2", StringComparison.Ordinal))
            throw new InvalidOperationException($"The vendored file '{path}' is not a .js, .css or .woff2 file.");
        if (length > VendoredMaxBytes) throw new InvalidOperationException($"The vendored file '{path}' is larger than {VendoredMaxBytes} bytes.");
    }

    private static string? ContentTypeOf(string path) =>
        path.EndsWith(".css", StringComparison.Ordinal) ? "text/css; charset=utf-8" :
        path.EndsWith(".js", StringComparison.Ordinal) ? "text/javascript; charset=utf-8" :
        path.EndsWith(".svg", StringComparison.Ordinal) ? "image/svg+xml" :
        path.EndsWith(".woff2", StringComparison.Ordinal) ? "font/woff2" : null;

    private static byte[] Compress(byte[] bytes, bool brotli)
    {
        using var ms = new MemoryStream();
        using (Stream z = brotli ? new BrotliStream(ms, CompressionLevel.Optimal, leaveOpen: true) : new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            z.Write(bytes);
        return ms.ToArray();
    }

    /// <summary>Serves <c>/a/{id}/{path}</c>; another build id, or a file that does not exist, is 404.</summary>
    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/a/{id}/{**path}", (HttpContext ctx, string id, string path) => Serve(ctx, id, path)).ExcludeFromDescription();

    private Task Serve(HttpContext ctx, string id, string path)
    {
        var response = ctx.Response;
        Base.Service.SecurityHeaders.Apply(ctx);
        if (id != BuildId || !_files.TryGetValue(path, out var file))
        {
            response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        }
        var accept = ctx.Request.Headers.AcceptEncoding.ToString();
        var body = file.Raw;
        if (!file.Packed) { /* a woff2 file is served as it is */ }
        else if (accept.Contains("br", StringComparison.Ordinal)) { body = file.Brotli; response.Headers.ContentEncoding = "br"; }
        else if (accept.Contains("gzip", StringComparison.Ordinal)) { body = file.Gzip; response.Headers.ContentEncoding = "gzip"; }
        response.ContentType = file.ContentType;
        response.Headers.CacheControl = "public, max-age=31536000, immutable";
        response.Headers.Vary = "Accept-Encoding";
        response.ContentLength = body.Length;
        return response.Body.WriteAsync(body, ctx.RequestAborted).AsTask();
    }
}
