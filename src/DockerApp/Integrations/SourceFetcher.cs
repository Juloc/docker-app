using System.IO.Compression;
using System.Net.Sockets;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;

namespace DockerApp.Install;

/// <summary>A file of the folder of a source: its path in the folder, its text, or why it was not read (too large, not text).</summary>
public sealed record SourceFile(string Path, string? Text, string? Error);

/// <summary>What a fetch brought: the candidate files (Compose files at the root and <c>matos.yml</c> one folder down), or the fixed word of why it failed (never a text with the token).</summary>
public sealed record FetchResult(IReadOnlyList<SourceFile> Files, string? Error)
{
    public static FetchResult Failed(string code) => new([], code);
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
        byte[] archive;
        try
        {
            using var client = http.CreateClient(ClientName);
            var got = await DownloadAsync(client, resolver, SourceRules.ArchiveUrl(url, branch), token, limit.Token);
            if (got.Error is not null) return FetchResult.Failed(got.Error);
            archive = got.Bytes!;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return FetchResult.Failed("timeout"); }
        catch (HttpRequestException e) when (e.InnerException is AddressNotAllowedException) { return FetchResult.Failed(SourceAddresses.NotAllowed); }
        catch (HttpRequestException e) { log.LogInformation("A source could not be fetched: {Reason}", e.HttpRequestError); return FetchResult.Failed("unreachable"); }
        try { return Read(archive, folder); }
        catch (InvalidDataException) { return FetchResult.Failed("not_an_archive"); }
    }

    private static async Task<(byte[]? Bytes, string? Error)> DownloadAsync(HttpClient client, ISourceResolver resolver, string first, string? token, CancellationToken ct)
    {
        var current = new Uri(first);
        var home = current.Host;
        for (var hop = 0; hop <= 3; hop++)
        {
            // the host is resolved and vetted before every hop; the real handler connects to the vetted address itself (SourceAddresses.Connect)
            var vetted = await SourceAddresses.VetAsync(resolver, current.Host, ct);
            if (vetted.Error is { } refused) return (null, refused);
            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            if (token is { Length: > 0 } && string.Equals(current.Host, home, StringComparison.OrdinalIgnoreCase)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                if (response.Headers.Location is not { } to) return (null, "bad_redirect");
                var next = to.IsAbsoluteUri ? to : new Uri(current, to);
                if (next.Scheme != Uri.UriSchemeHttps || next.UserInfo.Length > 0) return (null, "bad_redirect");
                current = next;
                continue;
            }
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return (null, "unauthorized");
            if (response.StatusCode == HttpStatusCode.NotFound) return (null, "not_found");
            if (!response.IsSuccessStatusCode) return (null, "http_" + (int)response.StatusCode);
            if (response.Content.Headers.ContentLength > SourceRules.MaxTotalBytes) return (null, "too_large");
            await using var body = await response.Content.ReadAsStreamAsync(ct);
            using var all = new MemoryStream();
            var buffer = new byte[81920];
            int n;
            while ((n = await body.ReadAsync(buffer, ct)) > 0)
            {
                if (all.Length + n > SourceRules.MaxTotalBytes) return (null, "too_large");
                all.Write(buffer, 0, n);
            }
            return (all.ToArray(), null);
        }
        return (null, "too_many_redirects");
    }

    /// <summary>The candidate files of the folder: the top folder of an archive that has exactly one is taken off first (<c>repo-main/</c>), then the folder of the source; only <c>*.yml</c> at its root and <c>matos.yml</c> one folder below are read.</summary>
    public static FetchResult Read(byte[] archive, string folder)
    {
        using var zip = new ZipArchive(new MemoryStream(archive), ZipArchiveMode.Read);
        var names = zip.Entries.Where(e => e.Name.Length > 0).Select(e => e.FullName.Replace('\\', '/')).ToList();
        var top = names.Select(n => n.Contains('/') ? n[..n.IndexOf('/')] : "").Distinct().ToList();
        var strip = top.Count == 1 && top[0].Length > 0 ? top[0] + "/" : "";
        var prefix = strip + (folder.Length > 0 ? folder + "/" : "");
        var files = new List<SourceFile>();
        long total = 0;
        foreach (var e in zip.Entries.Where(e => e.Name.Length > 0).OrderBy(e => e.FullName, StringComparer.Ordinal))
        {
            var full = e.FullName.Replace('\\', '/');
            if (!full.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var rel = full[prefix.Length..];
            if (rel.Split('/').Any(p => p is "" or "." or "..") || !(RootFile().IsMatch(rel) || FolderFile().IsMatch(rel))) continue;
            if (files.Count >= SourceRules.MaxFiles) return FetchResult.Failed("too_many_files");
            if (e.Length > SourceRules.MaxFileBytes) { files.Add(new SourceFile(rel, null, "too_large")); continue; }
            using var s = e.Open();
            using var buf = new MemoryStream();
            var chunk = new byte[16384];
            int n; var over = false;
            while ((n = s.Read(chunk, 0, chunk.Length)) > 0)
            {
                if (buf.Length + n > SourceRules.MaxFileBytes) { over = true; break; }
                buf.Write(chunk, 0, n);
            }
            if (over) { files.Add(new SourceFile(rel, null, "too_large")); continue; }
            total += buf.Length;
            if (total > SourceRules.MaxTotalBytes) return FetchResult.Failed("too_large");
            try { files.Add(new SourceFile(rel, new UTF8Encoding(false, true).GetString(buf.GetBuffer(), 0, (int)buf.Length), null)); }
            catch (DecoderFallbackException) { files.Add(new SourceFile(rel, null, "not_text")); }
        }
        return new FetchResult(files, null);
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
