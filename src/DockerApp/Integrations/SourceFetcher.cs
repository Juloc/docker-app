using System.IO.Compression;
using System.Net.Sockets;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DockerApp.Install;

/// <summary>A file of the folder of a source: its path in the folder, its text, or why it was not read (too large, not text).</summary>
public sealed record SourceFile(string Path, string? Text, string? Error);

/// <summary>What a fetch brought: the candidate files (Compose files at the root and <c>matos.yml</c> one folder down), or the fixed word of why it failed (never a text with the token).</summary>
public sealed record FetchResult(IReadOnlyList<SourceFile> Files, string? Error)
{
    public static FetchResult Failed(string code) => new([], code);

    /// <summary>Reads the images an entry names (decision 197), while the fetch is still at hand; null for a failed fetch. The caller disposes it.</summary>
    public SourceFetcher.ImageReader? Images { get; init; }
}

/// <summary>
/// Fetches the archive of a branch of a source over https (decision 182). The image has no git, so the forge's archive address is asked (a zip, read with the framework's own reader). Caps: an https address only, no more than three redirects (each again https), a
/// time limit, 20 MB downloaded, 200 files read, 2 MB a file and 20 MB in all. The token goes only to the host of the source's address, as a Bearer header, and never follows a redirect to another host.
/// </summary>
public sealed partial class SourceFetcher(IHttpClientFactory http, ISourceResolver resolver, ILogger<SourceFetcher> log)
{
    public const string ClientName = "app-sources";

    [GeneratedRegex(@"^[^/]+\.ya?ml\z", RegexOptions.IgnoreCase)] private static partial Regex RootFile();
    [GeneratedRegex(@"^[^/]+/matos\.yml\z", RegexOptions.IgnoreCase)] private static partial Regex FolderFile();

    public async Task<FetchResult> FetchAsync(string url, string branch, string folder, string? token, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(SourceRules.FetchLimit);
        try
        {
            using var client = http.CreateClient(ClientName);
            if (GitHubFolder(url, branch, folder) is { } repo)
            {
                var listed = await FetchGitHubFolderAsync(client, repo, token, limit.Token);
                return listed.Error is not null ? listed : listed with { Images = ImageReader.OfGitHub(http.CreateClient(ClientName), resolver, token, RawBase(repo), RepoRawBase(repo), TreeUrl(repo)) };
            }
            var got = await DownloadAsync(client, resolver, SourceRules.ArchiveUrl(url, branch), token, [new Uri(url).Host], false, false, SourceRules.MaxTotalBytes, null, limit.Token);
            if (got.Error is not null) return FetchResult.Failed(got.Error);
            try { var read = Read(got.Bytes!, folder); return read with { Images = ImageReader.OfArchive(http.CreateClient(ClientName), resolver, got.Bytes!, folder) }; }
            catch (InvalidDataException) { return FetchResult.Failed("not_an_archive"); }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return FetchResult.Failed("timeout"); }
        catch (HttpRequestException e) when (e.InnerException is AddressNotAllowedException) { return FetchResult.Failed(SourceAddresses.NotAllowed); }
        catch (HttpRequestException e) { log.LogInformation("A source could not be fetched: {Reason}", e.HttpRequestError); return FetchResult.Failed("unreachable"); }
    }

    private const string ApiHost = "api.github.com", RawHost = "raw.githubusercontent.com";
    private const int MaxListed = 1000;
    private static readonly string[] GitHubHosts = [ApiHost, RawHost];

    private sealed record GitHubRepo(string Owner, string Repo, string Branch, string Folder);

    /// <summary>A github.com source that names a folder (and is no archive address): its owner and repository, else null (the archive is fetched).</summary>
    private static GitHubRepo? GitHubFolder(string url, string branch, string folder)
    {
        if (folder.Length == 0 || url.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || !Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Host != "github.com") return null;
        var parts = u.AbsolutePath.Trim('/').Split('/');
        return parts.Length == 2 && parts.All(p => p.Length > 0) ? new GitHubRepo(parts[0], parts[1], branch, folder) : null;
    }

    private const string OverBudget = "over_budget";

    /// <summary>All the bytes a fetch has read, kept or dropped: the 20 MB cap counts them all.</summary>
    private sealed class Tally { public long Read; }

    /// <summary>A string field of a JSON object; false when it is missing or of another kind.</summary>
    private static bool Text(JsonElement item, string key, out string? value)
    {
        value = null;
        if (!item.TryGetProperty(key, out var v) || v.ValueKind != JsonValueKind.String) return false;
        value = v.GetString();
        return true;
    }

    private static string Escaped(string path) => string.Join('/', path.Split('/').Select(Uri.EscapeDataString));

    /// <summary>
    /// A github.com source with a folder (decision 182, addendum): one call to the contents API lists the folder, then only the candidate files are read from their raw addresses (never through the API, so a fetch costs one API call). The token goes to the
    /// first request of each address on the two GitHub hosts and to no other host, never across a redirect. The caps are those of the archive path, counted on what is read.
    /// </summary>
    private async Task<FetchResult> FetchGitHubFolderAsync(HttpClient client, GitHubRepo repo, string? token, CancellationToken ct)
    {
        var listUrl = $"https://{ApiHost}/repos/{Uri.EscapeDataString(repo.Owner)}/{Uri.EscapeDataString(repo.Repo)}/contents/{Escaped(repo.Folder)}?ref={Uri.EscapeDataString(repo.Branch)}";
        var tally = new Tally();
        var listing = await DownloadAsync(client, resolver, listUrl, token, GitHubHosts, true, true, SourceRules.MaxTotalBytes, tally, ct);
        if (listing.Error is not null) return FetchResult.Failed(listing.Error == OverBudget ? "too_large" : listing.Error);

        var roots = new List<(string Name, long Size, string Url)>();
        var dirs = new List<string>();
        try
        {
            using var doc = JsonDocument.Parse(listing.Bytes!);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return FetchResult.Failed("bad_listing");
            if (doc.RootElement.GetArrayLength() > MaxListed) return FetchResult.Failed("too_many_entries");
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                // a field of the wrong kind is a bad listing, never an exception
                if (item.ValueKind != JsonValueKind.Object || !Text(item, "name", out var name) || !Text(item, "type", out var type)) return FetchResult.Failed("bad_listing");
                if (name is "" or "." or ".." || name!.Contains('/') || name.Contains('\\')) continue;
                if (type == "dir") dirs.Add(name);
                else if (type == "file" && RootFile().IsMatch(name))
                {
                    long size = 0;
                    if (item.TryGetProperty("size", out var z) && (z.ValueKind != JsonValueKind.Number || !z.TryGetInt64(out size))) return FetchResult.Failed("bad_listing");
                    if (!Text(item, "download_url", out var dl) || !RawAddress(dl, repo)) return FetchResult.Failed("bad_listing");
                    roots.Add((name, size, dl!));
                }
            }
        }
        catch (JsonException) { return FetchResult.Failed("bad_listing"); }
        if (dirs.Count > SourceRules.MaxFiles) return FetchResult.Failed("too_many_files");      // each folder is one more request: at most as many probes as files

        var set = new Collector();
        var raw = RawBase(repo);
        var wanted = roots.Select(r => (Path: r.Name, r.Size, r.Url, Probe: false)).Concat(dirs.Select(d => (Path: d + "/matos.yml", Size: 0L, Url: raw + Uri.EscapeDataString(d) + "/matos.yml", Probe: true)))
            .Where(w => Collector.Wanted(w.Path)).OrderBy(w => w.Path, StringComparer.Ordinal).ToList();
        foreach (var w in wanted)
        {
            if (w.Size > SourceRules.MaxFileBytes) { if (set.Full) return FetchResult.Failed("too_many_files"); set.Over(w.Path); continue; }
            var got = await DownloadAsync(client, resolver, w.Url, token, GitHubHosts, true, true, SourceRules.MaxFileBytes, tally, ct);
            if (got.Error == "not_found" && w.Probe) continue;                                          // a folder without matos.yml has none
            if (set.Full) return FetchResult.Failed("too_many_files");
            if (got.Error == OverBudget) return FetchResult.Failed("too_large");
            if (got.Error == "too_large") { set.Over(w.Path); continue; }
            if (got.Error is not null) return FetchResult.Failed(got.Error);
            if (set.Add(w.Path, got.Bytes!, got.Bytes!.Length) is { } failed) return failed;
        }
        return new FetchResult(set.Files, null);
    }

    private static string RepoRawBase(GitHubRepo repo) => $"https://{RawHost}/{Uri.EscapeDataString(repo.Owner)}/{Uri.EscapeDataString(repo.Repo)}/{Escaped(repo.Branch)}/";

    private static string TreeUrl(GitHubRepo repo) => $"https://{ApiHost}/repos/{Uri.EscapeDataString(repo.Owner)}/{Uri.EscapeDataString(repo.Repo)}/git/trees/{Uri.EscapeDataString(repo.Branch)}?recursive=1";

    /// <summary>The files of a repository from its tree (no links); empty when the answer is not one, or says it is cut off (then "exactly one" cannot be said).</summary>
    private static List<string> TreeFiles(byte[] json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.TryGetProperty("truncated", out var cut) && cut.ValueKind == JsonValueKind.True || !root.TryGetProperty("tree", out var tree) || tree.ValueKind != JsonValueKind.Array) return [];
            var files = new List<string>();
            foreach (var item in tree.EnumerateArray())
                if (item.ValueKind == JsonValueKind.Object && Text(item, "type", out var type) && type == "blob" && Text(item, "path", out var path) && !(Text(item, "mode", out var mode) && mode == "120000")) files.Add(path!);
            return files;
        }
        catch (JsonException) { return []; }
    }

    private static string RawBase(GitHubRepo repo) => $"https://{RawHost}/{Uri.EscapeDataString(repo.Owner)}/{Uri.EscapeDataString(repo.Repo)}/{Escaped(repo.Branch)}/{Escaped(repo.Folder)}/";

    /// <summary>A listed download address is https on the raw host, inside the same owner and repository, no credentials, no other port.</summary>
    private static bool RawAddress(string? url, GitHubRepo repo) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.Host == RawHost && u.IsDefaultPort && u.UserInfo.Length == 0
        && u.AbsolutePath.StartsWith($"/{Uri.EscapeDataString(repo.Owner)}/{Uri.EscapeDataString(repo.Repo)}/", StringComparison.OrdinalIgnoreCase);

    private static async Task<(byte[]? Bytes, string? Error)> DownloadAsync(HttpClient client, ISourceResolver resolver, string first, string? token, string[] tokenHosts, bool firstHopOnly, bool github, int maxBytes, Tally? tally, CancellationToken ct)
    {
        var current = new Uri(first);
        var home = current.Host;
        for (var hop = 0; hop <= 3; hop++)
        {
            // the host is resolved and vetted before every hop; the real handler connects to the vetted address itself (SourceAddresses.Connect)
            var vetted = await SourceAddresses.VetAsync(resolver, current.Host, ct);
            if (vetted.Error is { } refused) return (null, refused);
            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            if (github)
            {
                request.Headers.UserAgent.ParseAdd(ClientName);
                if (current.Host == ApiHost) request.Headers.Accept.ParseAdd("application/vnd.github+json");
            }
            if (token is { Length: > 0 } && (!firstHopOnly || string.Equals(current.Host, home, StringComparison.OrdinalIgnoreCase)) && tokenHosts.Contains(current.Host, StringComparer.OrdinalIgnoreCase)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                if (response.Headers.Location is not { } to) return (null, "bad_redirect");
                var next = to.IsAbsoluteUri ? to : new Uri(current, to);
                if (next.Scheme != Uri.UriSchemeHttps || next.UserInfo.Length > 0) return (null, "bad_redirect");
                current = next;
                continue;
            }
            if (github && (response.StatusCode == HttpStatusCode.TooManyRequests || response.StatusCode == HttpStatusCode.Forbidden && (response.Headers.RetryAfter is not null || response.Headers.TryGetValues("X-RateLimit-Remaining", out var left) && left.Contains("0")))) return (null, "rate_limited");
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return (null, "unauthorized");
            if (response.StatusCode == HttpStatusCode.NotFound) return (null, "not_found");
            if (!response.IsSuccessStatusCode) return (null, "http_" + (int)response.StatusCode);
            if (response.Content.Headers.ContentLength > maxBytes) return (null, "too_large");
            await using var body = await response.Content.ReadAsStreamAsync(ct);
            using var all = new MemoryStream();
            var buffer = new byte[81920];
            int n;
            while ((n = await body.ReadAsync(buffer, ct)) > 0)
            {
                if (tally is not null && (tally.Read += n) > SourceRules.MaxTotalBytes) return (null, OverBudget);
                if (all.Length + n > maxBytes) return (null, "too_large");
                all.Write(buffer, 0, n);
            }
            return (all.ToArray(), null);
        }
        return (null, "too_many_redirects");
    }

    /// <summary>
    /// Reads the images of the entries of ONE fetch (decision 197): a relative reference is a file of the source's folder, read the way the fetch read its files (the archive already held, or the raw address of the GitHub folder with the token to the GitHub hosts only); when it is
    /// not there it is looked up in the source's repository by its path suffix (decision 217: one listing of the repository's files per fetch, see <see cref="SourceImages.FindBySuffix"/>). An
    /// absolute https address goes through the same vetted client with no token, at most three redirects and ten seconds. At most 256 KB an image, 16 MB, two minutes and four at once for all of them; a failure is a fixed word, never an address.
    /// </summary>
    public sealed class ImageReader : IDisposable
    {
        public static readonly TimeSpan PerImage = TimeSpan.FromSeconds(10), Overall = TimeSpan.FromMinutes(2);
        public const long Budget = 16 * 1024 * 1024;
        /// <summary>The most images one fetch reads, relative and absolute together (an entry list cannot make this app ask for thousands).</summary>
        public const int MaxRequests = 400;
        public const int AtOnce = 4;
        private const int MaxTree = 8 * 1024 * 1024;

        private readonly HttpClient _client;
        private readonly ISourceResolver _resolver;
        private readonly Func<string, CancellationToken, Task<(byte[]? Bytes, string? Error)>> _inner, _whole;
        private readonly Func<CancellationToken, Task<IReadOnlyList<string>>> _list;
        private readonly IDisposable? _owned;
        private readonly SemaphoreSlim _slots = new(AtOnce, AtOnce);
        private readonly object _gate = new();
        private Task<IReadOnlyList<string>>? _listing;
        private CancellationTokenSource? _all;         // started at the first image: the two minutes are for the images alone
        private long _spent;
        private int _asked;

        private ImageReader(HttpClient client, ISourceResolver resolver, Func<string, CancellationToken, Task<(byte[]?, string?)>> inner, Func<string, CancellationToken, Task<(byte[]?, string?)>> whole,
            Func<CancellationToken, Task<IReadOnlyList<string>>> list, IDisposable? owned)
        { _client = client; _resolver = resolver; _inner = inner; _whole = whole; _list = list; _owned = owned; }

        internal static ImageReader OfGitHub(HttpClient client, ISourceResolver resolver, string? token, string folderBase, string repoBase, string treeUrl)
        {
            Func<string, CancellationToken, Task<(byte[]?, string?)>> At(string from) => (path, ct) => DownloadAsync(client, resolver, from + Escaped(path), token, GitHubHosts, true, true, SourceImages.MaxBytes, null, ct);
            return new(client, resolver, At(folderBase), At(repoBase), async ct =>
            {
                var got = await DownloadAsync(client, resolver, treeUrl, token, GitHubHosts, true, true, MaxTree, null, ct);
                return got.Bytes is null ? [] : TreeFiles(got.Bytes);
            }, null);
        }

        internal static ImageReader OfArchive(HttpClient client, ISourceResolver resolver, byte[] archive, string folder)
        {
            var zip = new ZipArchive(new MemoryStream(archive), ZipArchiveMode.Read);
            var top = PrefixOf(zip, "");
            var prefix = folder.Length > 0 ? folder + "/" : "";
            var files = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);      // by the path in the repository
            foreach (var e in zip.Entries.Where(e => e.Name.Length > 0))
                if (e.FullName.Replace('\\', '/') is { } full && full.StartsWith(top, StringComparison.Ordinal)) files.TryAdd(full[top.Length..], e);
            var one = new object();                     // the archive is read by one at a time
            (byte[]?, string?) Read(string path)
            {
                if (!files.TryGetValue(path, out var e)) return (null, "not_found");
                if (e.Length > SourceImages.MaxBytes) return (null, "too_large");
                try
                {
                    lock (one)
                    {
                        using var s = e.Open();
                        using var buf = new MemoryStream();
                        var chunk = new byte[16384];
                        int n;
                        while ((n = s.Read(chunk, 0, chunk.Length)) > 0)
                        {
                            if (buf.Length + n > SourceImages.MaxBytes) return (null, "too_large");
                            buf.Write(chunk, 0, n);
                        }
                        return (buf.ToArray(), null);
                    }
                }
                // a broken stream or a method the reader does not know is one refused image, never the end of the fetch
                catch (Exception x) when (x is InvalidDataException or IOException or NotSupportedException) { return (null, "not_an_image"); }
            }
            return new(client, resolver, (path, ct) => Task.FromResult(Read(prefix + path)), (path, ct) => Task.FromResult(Read(path)), ct => Task.FromResult<IReadOnlyList<string>>([.. files.Keys]), zip);
        }

        /// <summary>The bytes of a reference of the entry whose file is <paramref name="entryFile"/>, or the fixed word of why not. May be called for many images at once: four are read at a time.</summary>
        public async Task<(byte[]? Bytes, string? Error)> ReadAsync(string entryFile, string src, CancellationToken ct)
        {
            CancellationTokenSource all;
            lock (_gate) all = _all ??= new CancellationTokenSource(Overall);
            if (Interlocked.Increment(ref _asked) > MaxRequests) return (null, "image_limit");
            try { await _slots.WaitAsync(all.Token); }
            catch (OperationCanceledException) { return (null, "timeout"); }
            try
            {
                if (all.IsCancellationRequested) return (null, "timeout");
                if (Interlocked.Read(ref _spent) >= Budget) return (null, "over_budget");
                using var one = CancellationTokenSource.CreateLinkedTokenSource(ct, all.Token);
                one.CancelAfter(PerImage);
                (byte[]? Bytes, string? Error) got;
                try
                {
                    if (src.StartsWith("https://", StringComparison.Ordinal))
                    {
                        if (!Uri.TryCreate(src, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || u.UserInfo.Length > 0) return (null, "bad_path");
                        got = await DownloadAsync(_client, _resolver, src, null, [], false, false, SourceImages.MaxBytes, null, one.Token);
                    }
                    else
                    {
                        if (SourceImages.Resolve(entryFile, src) is not { } path) return (null, "bad_path");
                        got = await _inner(path, one.Token);
                        if (got.Error == "not_found")
                        {
                            Task<IReadOnlyList<string>> listing;
                            lock (_gate) listing = _listing ??= _list(all.Token);
                            if (SourceImages.FindBySuffix(await listing.WaitAsync(one.Token), src) is { } found) got = await _whole(found, one.Token);
                        }
                    }
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return (null, "timeout"); }
                catch (HttpRequestException e) when (e.InnerException is AddressNotAllowedException) { return (null, SourceAddresses.NotAllowed); }
                catch (HttpRequestException) { return (null, "unreachable"); }
                catch (Exception x) when (x is InvalidDataException or IOException) { return (null, "not_an_image"); }
                if (got.Bytes is not null) Interlocked.Add(ref _spent, got.Bytes.Length);
                return got;
            }
            finally { _slots.Release(); }
        }

        public void Dispose() { _all?.Dispose(); _slots.Dispose(); _client.Dispose(); _owned?.Dispose(); }
    }

    /// <summary>The files taken so far and the rules every source of files shares (the zip and the GitHub folder): which names are candidates, the count, the cap of a file and of the total, text only.</summary>
    private sealed class Collector
    {
        public readonly List<SourceFile> Files = [];
        private long total;

        public bool Full => Files.Count >= SourceRules.MaxFiles;

        /// <summary>Only <c>*.yml</c> at the root and <c>matos.yml</c> one folder below, no empty, dot or dot-dot part.</summary>
        public static bool Wanted(string rel) => !rel.Split('/').Any(p => p is "" or "." or "..") && (RootFile().IsMatch(rel) || FolderFile().IsMatch(rel));

        public void Over(string rel) => Files.Add(new SourceFile(rel, null, "too_large"));

        /// <summary>Takes a file whose bytes are within the cap of a file; null, or the failure of the whole fetch (the total is over its cap).</summary>
        public FetchResult? Add(string rel, byte[] bytes, int length)
        {
            total += length;
            if (total > SourceRules.MaxTotalBytes) return FetchResult.Failed("too_large");
            try { Files.Add(new SourceFile(rel, new UTF8Encoding(false, true).GetString(bytes, 0, length), null)); }
            catch (DecoderFallbackException) { Files.Add(new SourceFile(rel, null, "not_text")); }
            return null;
        }
    }

    /// <summary>Where the folder of the source lies in the archive: the top folder that has the only one is taken off (<c>repo-main/</c>), then the folder.</summary>
    private static string PrefixOf(ZipArchive zip, string folder)
    {
        var names = zip.Entries.Where(e => e.Name.Length > 0).Select(e => e.FullName.Replace('\\', '/')).ToList();
        var top = names.Select(n => n.Contains('/') ? n[..n.IndexOf('/')] : "").Distinct().ToList();
        var strip = top.Count == 1 && top[0].Length > 0 ? top[0] + "/" : "";
        return strip + (folder.Length > 0 ? folder + "/" : "");
    }

    /// <summary>The candidate files of the folder: the top folder of an archive that has exactly one is taken off first (<c>repo-main/</c>), then the folder of the source; only <c>*.yml</c> at its root and <c>matos.yml</c> one folder below are read.</summary>
    public static FetchResult Read(byte[] archive, string folder)
    {
        using var zip = new ZipArchive(new MemoryStream(archive), ZipArchiveMode.Read);
        var prefix = PrefixOf(zip, folder);
        var set = new Collector();
        foreach (var e in zip.Entries.Where(e => e.Name.Length > 0).OrderBy(e => e.FullName, StringComparer.Ordinal))
        {
            var full = e.FullName.Replace('\\', '/');
            if (!full.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var rel = full[prefix.Length..];
            if (!Collector.Wanted(rel)) continue;
            if (set.Full) return FetchResult.Failed("too_many_files");
            if (e.Length > SourceRules.MaxFileBytes) { set.Over(rel); continue; }
            using var s = e.Open();
            using var buf = new MemoryStream();
            var chunk = new byte[16384];
            int n; var over = false;
            while ((n = s.Read(chunk, 0, chunk.Length)) > 0)
            {
                if (buf.Length + n > SourceRules.MaxFileBytes) { over = true; break; }
                buf.Write(chunk, 0, n);
            }
            if (over) { set.Over(rel); continue; }
            if (set.Add(rel, buf.GetBuffer(), (int)buf.Length) is { } failed) return failed;
        }
        return new FetchResult(set.Files, null);
    }

    /// <summary>Which files are entries: <c>matos.yml</c> at the root alone; else the root's Compose files that carry the block, and the folders' <c>matos.yml</c>. The fallback id is the folder's name or the file's name without its end.</summary>
    public static IReadOnlyList<(SourceFile File, string FallbackId)> Entries(IReadOnlyList<SourceFile> files)
    {
        if (files.FirstOrDefault(f => f.Path.Equals("matos.yml", StringComparison.OrdinalIgnoreCase)) is { } one) return [(one, "")];
        var list = new List<(SourceFile, string)>();
        foreach (var f in files)
        {
            if (f.Path.Contains('/')) list.Add((f, f.Path[..f.Path.IndexOf('/')].ToLowerInvariant()));
            else if (f.Text is null || SourceEntryParser.Mentions(f.Text)) list.Add((f, System.IO.Path.GetFileNameWithoutExtension(f.Path).ToLowerInvariant()));
        }
        return list;
    }
}
