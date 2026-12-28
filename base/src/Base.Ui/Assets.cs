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
/// a middle level so the start stays fast) and served from memory under <c>/a/&lt;hash of the file&gt;/...</c>. The hash covers the file's content and what it names, so an address changes exactly when the file does (or a file it names), and every answer under it may be cached for good.
/// </summary>
public sealed class Assets
{
    private sealed record Entry(byte[] Raw, byte[] Brotli, byte[] Gzip, string ContentType, bool Packed, string Hash);

    private readonly Dictionary<string, Entry> _files = new(StringComparer.Ordinal);

    /// <summary>A hash over every name and content: it names a build as a whole (the worker's cache), never an address of a file.</summary>
    public string BuildId { get; }

    /// <summary>
    /// The address of a file: <c>/a/&lt;hash of this file&gt;/&lt;path&gt;</c>. The hash covers the file's own bytes and, for a script or a stylesheet, the addresses of the files it names (an import, a <c>new URL('./file.js', import.meta.url)</c> of a worker or worklet, a <c>url()</c>),
    /// so a changed file gets a new address and so does everything that names it, and nothing else does.
    /// </summary>
    public string Url(string path) =>
        _files.TryGetValue(path, out var file) ? $"/a/{file.Hash}/{path}" : throw new InvalidOperationException($"The file '{path}' is not in the build.");

    /// <summary>The parts linked on use (decision 1083): which of them a piece of markup needs.</summary>
    internal PartStyles Parts { get; }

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

        // kit.css and the standalone part files are made from the sources the assemblies carry (decision 862)
        var sources = KitCss.Sources(assemblies);
        Parts = new PartStyles(sources.TryGetValue("Styles/kit.parts", out var list) ? KitCss.ReadEntries(Encoding.UTF8.GetString(list)) : []);
        foreach (var (path, bytes) in KitCss.Files(sources))
            if (!raw.TryAdd(path, bytes)) throw new InvalidOperationException($"The file '{path}' exists twice.");

        // the pages an ordinary link opens as a window (DIALOG-01): DialogHost.js imports their routes
        if (!raw.TryAdd("c/dialog-pages.js", DialogPages.Module(assemblies))) throw new InvalidOperationException("The file 'c/dialog-pages.js' exists twice.");

        if (generated is not null)
            foreach (var (path, bytes) in generated)
            {
                CheckVendored(path, bytes.Length);
                if (!raw.TryAdd(path, bytes)) throw new InvalidOperationException($"The file '{path}' exists twice.");
            }

        // the app's own symbols join the one sprite (KIT-01, decision 677); the app's file is never served alone
        if (raw.Remove("icons.app.svg", out var appIcons))
            foreach (var sprite in new[] { "icons.svg", "icons-16.svg" })
                raw[sprite] = IconSprite.Merge(raw.TryGetValue(sprite, out var kitIcons) ? kitIcons : throw new InvalidOperationException("The app has icons.app.svg but the base's icon file is missing."), appIcons);

        // every relative reference inside a script or stylesheet (an import, a url()) is written as the absolute address of the file it names, so a module is one module
        // whoever imports it and a font or icon file is versioned by its own bytes; the importer's hash then includes what it imports
        var final = new Dictionary<string, (byte[] Bytes, string Hash)>(StringComparer.Ordinal);
        foreach (var path in raw.Keys) Finish(path, raw, final, []);

        Parts.Read(final.Where(f => f.Key.EndsWith(".js", StringComparison.Ordinal)).ToDictionary(f => f.Key, f => Encoding.UTF8.GetString(f.Value.Bytes), StringComparer.Ordinal));

        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (path, (bytes, hash)) in final.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            sha.AppendData(Encoding.UTF8.GetBytes(path));
            sha.AppendData([0]);
            sha.AppendData(Encoding.UTF8.GetBytes(hash));
            sha.AppendData([0]);
        }
        BuildId = Convert.ToHexStringLower(sha.GetHashAndReset())[..16];

        foreach (var (path, (bytes, hash)) in final)
        {
            // a woff2 file is compressed already: it is served as it is (Brotli over it costs start time and saves nothing)
            var packed = !path.EndsWith(".woff2", StringComparison.Ordinal);
            _files[path] = packed
                ? new Entry(bytes, Compress(bytes, brotli: true), Compress(bytes, brotli: false), ContentTypeOf(path)!, true, hash)
                : new Entry(bytes, bytes, bytes, ContentTypeOf(path)!, false, hash);
        }
    }

    private static readonly System.Text.RegularExpressions.Regex ScriptRef = new(@"(?<pre>\b(?:from|import|new\s+URL)\s*\(?\s*)(?<q>['""])(?<ref>\.{1,2}/[^'""\r\n]+)\k<q>", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex StyleRef = new(@"url\(\s*(?<q>['""]?)(?<ref>[^)'""\s]+)\k<q>\s*\)", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static (byte[] Bytes, string Hash) Finish(string path, SortedDictionary<string, byte[]> raw, Dictionary<string, (byte[] Bytes, string Hash)> done, List<string> chain)
    {
        if (done.TryGetValue(path, out var known)) return known;
        if (chain.Contains(path)) throw new InvalidOperationException($"The files {string.Join(" -> ", chain.Append(path))} name each other in a circle; their addresses cannot depend on each other.");
        chain.Add(path);
        var bytes = raw[path];
        var isScript = path.EndsWith(".js", StringComparison.Ordinal);
        var isStyle = path.EndsWith(".css", StringComparison.Ordinal);
        if (isScript || isStyle)
        {
            bytes = Encoding.UTF8.GetBytes(isStyle ? LeanFiles.Style(Encoding.UTF8.GetString(bytes)) : LeanFiles.Script(Encoding.UTF8.GetString(bytes)));
            string Swap(string reference)
            {
                if (reference.StartsWith("data:", StringComparison.Ordinal) || reference.StartsWith('#') || reference.Contains("://", StringComparison.Ordinal) || reference.StartsWith('/')) return reference;
                var target = Combine(path, reference.Split('#', '?')[0]);
                if (target is null || !raw.ContainsKey(target)) return reference;
                var suffix = reference[reference.Split('#', '?')[0].Length..];
                return $"/a/{Finish(target, raw, done, chain).Hash}/{target}{suffix}";
            }
            var text = Encoding.UTF8.GetString(bytes);
            text = isScript
                ? ScriptRef.Replace(text, m => m.Groups["pre"].Value + m.Groups["q"].Value + Swap(m.Groups["ref"].Value) + m.Groups["q"].Value)
                : StyleRef.Replace(text, m => "url(" + m.Groups["q"].Value + Swap(m.Groups["ref"].Value) + m.Groups["q"].Value + ")");
            bytes = Encoding.UTF8.GetBytes(text);
        }
        chain.RemoveAt(chain.Count - 1);
        var hash = Convert.ToHexStringLower(SHA256.HashData([.. Encoding.UTF8.GetBytes(path), 0, .. bytes]))[..16];
        return done[path] = (bytes, hash);
    }

    /// <summary>The path a relative reference names from the file at <paramref name="from"/>, or null when it leaves the root.</summary>
    internal static string? Combine(string from, string reference)
    {
        var parts = new List<string>(from.Split('/')[..^1]);
        foreach (var part in reference.Split('/'))
        {
            if (part is "" or ".") continue;
            if (part == "..") { if (parts.Count == 0) return null; parts.RemoveAt(parts.Count - 1); }
            else parts.Add(part);
        }
        return string.Join('/', parts);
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
        if (!_files.TryGetValue(path, out var file) || id != file.Hash)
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
