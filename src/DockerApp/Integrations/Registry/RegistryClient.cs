using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Base.Core;
using DockerApp.Updates;

namespace DockerApp.Registry;

/// <summary>
/// Where a registry is reached and which token servers are believed (slice 6, decision 74). The default is the registry's own address over https, and a token server that is the registry or belongs to the same domain (Docker Hub's is <c>auth.docker.io</c>).
/// The tests put the stand-in registry in its place; nothing else changes the routes.
/// </summary>
public sealed record RegistryRoutes(Func<string, string> BaseOf, Func<string, Uri, bool> RealmOk)
{
    public static readonly RegistryRoutes Default = new(host => "https://" + host, DefaultRealmOk);

    private static bool DefaultRealmOk(string apiHost, Uri realm)
    {
        if (realm.Scheme != Uri.UriSchemeHttps || realm.UserInfo.Length > 0 || !realm.IsDefaultPort) return false;
        var registry = apiHost.Split(':')[0];
        if (registry == ImageRef.HubApi) return realm.Host == "auth.docker.io";
        return realm.Host == registry || Parent(realm.Host) == Parent(registry);
    }

    /// <summary>The last two labels of a host name (<c>example.com</c>); a host with fewer is its own parent.</summary>
    private static string Parent(string host)
    {
        var labels = host.Split('.');
        return labels.Length <= 2 ? host : string.Join('.', labels[^2..]);
    }
}

/// <summary>
/// The client of the container registries' v2 API for the update check (slice 6, decision 74): the list of a repository's tags and the fingerprint of a tag. Anonymous only: the token flow of Docker Hub and GitHub's registry (an answer 401 with a
/// <c>WWW-Authenticate: Bearer</c> challenge, a token from the realm for <c>repository:&lt;name&gt;:pull</c>, the call again), and no credential is ever sent or kept. Every call has a time limit, no redirect is followed, an answer is read through a bounded
/// stream and parsed field by field, a tag list is read in at most five pages of at most 5000 tags in all, and every failure is a fixed code (<c>registry_unreachable</c>, <c>registry_not_found</c>, <c>registry_denied</c>,
/// <c>registry_rate_limited</c>, <c>registry_bad_answer</c>); the registry's words, a token and an address it names are never in a message or a log. Tokens are kept for as long as the registry says (30 to 300 seconds). It is the caller's duty to ask
/// seldom (<see cref="DockerApp.Updates.UpdateScanner"/> asks once for every repository and keeps the answer).
/// </summary>
public sealed partial class RegistryClient(RegistryRoutes routes, TimeProvider time, ILogger<RegistryClient> log) : IDisposable
{
    public const int MaxBody = 512 * 1024, MaxPages = 5, MaxTags = 5000, MaxToken = 16 * 1024;
    public static readonly TimeSpan CallLimit = TimeSpan.FromSeconds(15);
    private const string Accept = "application/vnd.oci.image.index.v1+json, application/vnd.docker.distribution.manifest.list.v2+json, application/vnd.oci.image.manifest.v1+json, application/vnd.docker.distribution.manifest.v2+json";

    private readonly HttpClient _http = new(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(5) }) { Timeout = Timeout.InfiniteTimeSpan };
    private readonly ConcurrentDictionary<string, (string Token, DateTimeOffset Until)> _tokens = new();

    [GeneratedRegex("(\\w+)=\"([^\"]*)\"")] private static partial Regex Parameter();
    [GeneratedRegex(@"^<([^>]{1,300})>;\s*rel=""?next""?")] private static partial Regex NextLink();
    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9._-]{0,127}\z")] private static partial Regex TagName();

    private sealed record Reply(int Status, string? Digest, string? Next, byte[] Body);

    public async Task<Result<IReadOnlyList<string>>> TagsAsync(ImageRef image, CancellationToken ct)
    {
        var tags = new List<string>();
        var path = "/v2/" + image.Repository + "/tags/list?n=1000";
        for (var page = 0; page < MaxPages && path is not null; page++)
        {
            var reply = await GetAsync(image, path, HttpMethod.Get, "application/json", ct);
            if (!reply.Ok) return reply.Error!;
            try
            {
                using var doc = JsonDocument.Parse(reply.Value!.Body);
                if (doc.RootElement.ValueKind != JsonValueKind.Object) return BadAnswer();
                if (doc.RootElement.TryGetProperty("tags", out var list) && list.ValueKind == JsonValueKind.Array)
                    foreach (var t in list.EnumerateArray())
                        if (t.ValueKind == JsonValueKind.String && t.GetString() is { } tag && TagName().IsMatch(tag) && tags.Count < MaxTags) tags.Add(tag);
            }
            catch (JsonException) { return BadAnswer(); }
            // the next page must stay on this repository's own API path: a registry cannot send us anywhere else
            path = reply.Value.Next is { } next && next.StartsWith("/v2/" + image.Repository + "/tags/list", StringComparison.Ordinal) ? next : null;
        }
        return tags;
    }

    /// <summary>The fingerprint a registry gives for a tag (the one the manifest or the index of a multi-platform image has).</summary>
    public async Task<Result<string>> DigestAsync(ImageRef image, string tag, CancellationToken ct)
    {
        if (!TagName().IsMatch(tag)) return Error.Invalid("invalid", "That is not a tag.");
        var reply = await GetAsync(image, "/v2/" + image.Repository + "/manifests/" + tag, HttpMethod.Head, Accept, ct);
        if (!reply.Ok) return reply.Error!;
        return ImageRef.IsDigest(reply.Value!.Digest) ? reply.Value.Digest! : BadAnswer();
    }

    private static Error BadAnswer() => Error.Conflict("registry_bad_answer", "The registry's answer is not understood.");

    private async Task<Result<Reply>> GetAsync(ImageRef image, string path, HttpMethod method, string accept, CancellationToken ct)
    {
        var key = image.ApiHost + "/" + image.Repository;
        var baseUrl = routes.BaseOf(image.ApiHost);
        string? token = _tokens.TryGetValue(key, out var kept) && kept.Until > time.GetUtcNow() ? kept.Token : null;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(CallLimit);
        try
        {
            var (status, reply, challenge) = await SendAsync(method, baseUrl + path, accept, token, limit.Token);
            if (status == 401 && challenge is not null)
            {
                var fetched = await TokenAsync(image, challenge, limit.Token);
                if (!fetched.Ok) return fetched.Error!;
                token = fetched.Value!;
                (status, reply, _) = await SendAsync(method, baseUrl + path, accept, token, limit.Token);
            }
            return status switch
            {
                200 => reply!,
                401 or 403 => Error.Conflict("registry_denied", "The registry does not let anyone look without signing in."),
                404 => Error.Conflict("registry_not_found", "The registry does not know that image."),
                429 => Error.Conflict("registry_rate_limited", "The registry asks to wait."),
                >= 500 => Error.Conflict("registry_unreachable", "The registry does not answer."),
                _ => BadAnswer(),
            };
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return Error.Conflict("registry_unreachable", "The registry does not answer."); }
        catch (Exception e) when (e is HttpRequestException or IOException or UriFormatException) { log.LogWarning("A registry cannot be reached: {Reason}", e.GetType().Name); return Error.Conflict("registry_unreachable", "The registry does not answer."); }
    }

    private async Task<(int Status, Reply? Reply, Dictionary<string, string>? Challenge)> SendAsync(HttpMethod method, string url, string accept, string? token, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.TryAddWithoutValidation("Accept", accept);
        request.Headers.TryAddWithoutValidation("User-Agent", "docker-app-update-check");
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        var status = (int)response.StatusCode;
        if (status == 401)
        {
            var bearer = response.Headers.WwwAuthenticate.FirstOrDefault(h => h.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase));
            return (status, null, bearer?.Parameter is { } p ? Parameter().Matches(p).ToDictionary(m => m.Groups[1].Value.ToLowerInvariant(), m => m.Groups[2].Value, StringComparer.Ordinal) : null);
        }
        if (status != 200) return (status, null, null);
        var body = method == HttpMethod.Head ? [] : await ReadBoundedAsync(await response.Content.ReadAsStreamAsync(ct), MaxBody, ct);
        if (body is null) return (0, null, null);
        var digest = response.Headers.TryGetValues("Docker-Content-Digest", out var d) ? d.FirstOrDefault() : null;
        string? next = null;
        if (response.Headers.TryGetValues("Link", out var links) && links.FirstOrDefault() is { } link && NextLink().Match(link) is { Success: true } m) next = m.Groups[1].Value;
        return (status, new Reply(status, digest, next, body), null);
    }

    private async Task<Result<string>> TokenAsync(ImageRef image, Dictionary<string, string> challenge, CancellationToken ct)
    {
        if (!challenge.TryGetValue("realm", out var realm) || !Uri.TryCreate(realm, UriKind.Absolute, out var uri) || !routes.RealmOk(image.ApiHost, uri)) return Error.Conflict("registry_denied", "The registry's token server is not accepted.");
        var query = (challenge.TryGetValue("service", out var service) ? "service=" + Uri.EscapeDataString(service) + "&" : "") + "scope=" + Uri.EscapeDataString("repository:" + image.Repository + ":pull");
        using var request = new HttpRequestMessage(HttpMethod.Get, new UriBuilder(uri) { Query = query }.Uri);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        request.Headers.TryAddWithoutValidation("User-Agent", "docker-app-update-check");
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if ((int)response.StatusCode == 429) return Error.Conflict("registry_rate_limited", "The registry asks to wait.");
        if (!response.IsSuccessStatusCode) return Error.Conflict("registry_denied", "The registry does not give a token.");
        var bytes = await ReadBoundedAsync(await response.Content.ReadAsStreamAsync(ct), MaxToken, ct);
        if (bytes is null) return BadAnswer();
        try
        {
            using var doc = JsonDocument.Parse(bytes);
            var root = doc.RootElement;
            var token = root.ValueKind == JsonValueKind.Object ? Text(root, "token") ?? Text(root, "access_token") : null;
            if (token is not { Length: > 0 and <= 8192 } || token.Any(ch => ch <= ' ' || ch > '~')) return BadAnswer();
            var seconds = root.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var n) ? Math.Clamp(n, 30, 300) : 60;
            _tokens[image.ApiHost + "/" + image.Repository] = (token, time.GetUtcNow().AddSeconds(seconds - 5));
            return token;
        }
        catch (JsonException) { return BadAnswer(); }
    }

    private static string? Text(JsonElement o, string name) => o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static async Task<byte[]?> ReadBoundedAsync(Stream stream, int max, CancellationToken ct)
    {
        await using var _ = stream;
        using var ms = new MemoryStream();
        var buffer = new byte[8192];
        int n;
        while ((n = await stream.ReadAsync(buffer, ct)) > 0)
        {
            if (ms.Length + n > max) return null;
            ms.Write(buffer, 0, n);
        }
        return ms.ToArray();
    }

    public void Dispose() => _http.Dispose();
}
