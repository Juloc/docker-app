using System.Net;
using System.Net.Http.Headers;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DockerApp.Install;

namespace DockerApp;

/// <summary>Something is refused: for one app (a digest that changed, a bad source entry, a registry that does not answer for it) that app is left as it was; for the build as a whole nothing is written.</summary>
public sealed class CatalogRefused(string message) : Exception(message);

/// <summary>What a build made: the new catalog, the versions it added ("app version") and the notes of what it skipped.</summary>
public sealed record CatalogBuilt(JsonObject Catalog, IReadOnlyList<string> Added, IReadOnlyList<string> Warnings, IReadOnlyDictionary<string, IReadOnlyList<NewAsset>>? Pictures = null);

/// <summary>
/// Builds the catalog (docs/CATALOG.md, decision 171): the public images of the apps, their digests and their install blocks. The port of <c>scripts/catalog-build</c>: for each source of
/// <c>catalog/sources.json</c> it reads the image's tags and digests from ghcr.io with an anonymous pull token and each tag's <c>store/install.json</c> from raw.githubusercontent.com, checks the block with
/// <see cref="CatalogFile"/>'s own parser, and adds only NEW versions. Versions are only ever added; a version whose digest differs from the catalog is refused: that APP stays as the catalog had it and the answer says so, the other apps go on (decision 212). The key <c>system</c> of a source is carried
/// to the app's entry, replacing what the catalog had. A <c>quick</c> run (decision 215) asks an app only for its tag list and then for the versions newer than the newest one the catalog holds; the full run looks at every tag and checks that a known version never changed. Everything else of the existing catalog (vetoed, may_run_from, other apps, notes) stays as it is. One call takes at most 30 seconds, the whole build 10 minutes.
/// </summary>
public partial class CatalogBuild(IHttpClientFactory http, TimeProvider? time = null)
{
    /// <summary>The name of the client in the factory.</summary>
    public const string ClientName = "catalog";

    public static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(30), TotalTimeout = TimeSpan.FromMinutes(10);

    private const string Accept = "application/vnd.oci.image.index.v1+json, application/vnd.docker.distribution.manifest.list.v2+json, application/vnd.oci.image.manifest.v1+json, application/vnd.docker.distribution.manifest.v2+json";

    [GeneratedRegex(@"^sha256:[0-9a-f]{64}\z")] private static partial Regex DigestPattern();
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,99}/[A-Za-z0-9][A-Za-z0-9._-]{0,99}\z")] private static partial Regex RepoPattern();
    [GeneratedRegex("<([^>]+)>;\\s*rel=\"next\"")] private static partial Regex NextLink();

    public static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The catalog as the file holds it: two spaces of indent and a newline at the end, like the script's.</summary>
    public static string Text(JsonNode catalog) => catalog.ToJsonString(Pretty) + "\n";

    /// <summary>The versions of a catalog by app: "app" to its versions.</summary>
    public static Dictionary<string, HashSet<string>> VersionsOf(JsonObject catalog)
    {
        var all = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        if (catalog["apps"] is not JsonArray apps) return all;
        foreach (var a in apps.OfType<JsonObject>())
            if ((string?)a["id"] is { } id)
                all[id] = [.. (a["versions"] as JsonArray ?? []).OfType<JsonObject>().Select(v => (string?)v["version"] ?? "")];
        return all;
    }

    /// <summary>Builds the new catalog from the sources and the existing one (the existing object is not changed).</summary>
    public virtual async Task<CatalogBuilt> RunAsync(JsonObject sources, JsonObject existingCatalog, CancellationToken ct, bool quick = false)
    {
        using var total = CancellationTokenSource.CreateLinkedTokenSource(ct);
        total.CancelAfter(TotalTimeout);
        try { return await BuildAsync(sources, existingCatalog, quick, total.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new CatalogRefused("the build took longer than 10 minutes"); }
    }

    private async Task<CatalogBuilt> BuildAsync(JsonObject sources, JsonObject existingCatalog, bool quick, CancellationToken ct)
    {
        var existing = (JsonObject)existingCatalog.DeepClone();
        var warnings = new List<string>();
        var addedAll = new List<string>();
        var apps = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        var ids = new List<string>();
        if (existing["apps"] is JsonArray old)
        {
            var list = old.OfType<JsonObject>().ToList();
            old.Clear();                                       // detached: the nodes move into the new array at the end
            foreach (var a in list) { var id = (string?)a["id"] ?? ""; ids.Add(id); apps[id] = a; }
        }
        var net = new Net(http.CreateClient(ClientName));
        var entries = (sources["apps"] as JsonArray ?? throw new CatalogRefused("sources: no \"apps\" list")).OfType<JsonObject>().ToList();
        var refused = new List<string>();
        var pictures = new Dictionary<string, IReadOnlyList<NewAsset>>(StringComparer.Ordinal);
        var stamp = (time ?? TimeProvider.System).GetUtcNow().UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);
        foreach (var src in entries)
        {
            // one app never blocks the others: what is wrong with it (a version whose image was changed later, a source that does not answer) leaves the catalog's entry of THIS app as it was and is said
            try { await AppAsync(src); }
            catch (CatalogRefused e)
            {
                var name = (string?)src["id"] ?? "?";
                refused.Add(e.Message);
                warnings.Add($"{name}: left as it was in the catalog. {e.Message}");
            }
        }
        if (entries.Count > 0 && refused.Count == entries.Count) throw new CatalogRefused(refused[0]);      // nothing could be read at all (no network): a failed build, not an unchanged catalog

        async Task AppAsync(JsonObject src)
        {
            string aid = (string?)src["id"] ?? "", repo = (string?)src["repo"] ?? "", image = (string?)src["image"] ?? "";
            var systemOk = src["system"] is null || src["system"]!.GetValueKind() is JsonValueKind.True or JsonValueKind.False;
            if (!CatalogFile.IsAppId(aid) || !image.StartsWith("ghcr.io/", StringComparison.Ordinal) || !systemOk || !RepoPattern().IsMatch(repo))
                throw new CatalogRefused($"bad source entry {aid} (id as in the catalog, repo as owner/name, image on ghcr.io, system true or false)");
            var path = image["ghcr.io/".Length..];
            var token = await net.TokenAsync(path, ct);
            if (token is null) { warnings.Add($"{aid}: no public image {image} (not published yet?), skipped"); return; }
            var tags = (await net.TagsAsync(path, token, ct)).Where(CatalogFile.IsVersion).Distinct().OrderBy(CatalogFile.Order).ToList();
            if (tags.Count == 0) { warnings.Add($"{aid}: no version tags yet, skipped"); return; }
            var app = apps.GetValueOrDefault(aid) ?? new JsonObject { ["id"] = aid, ["versions"] = new JsonArray() };
            var versions = (app["versions"] as JsonArray ?? []).OfType<JsonObject>().ToList();
            var known = versions.ToDictionary(v => (string?)v["version"] ?? "", v => v, StringComparer.Ordinal);
            if (quick && known.Count > 0)
            {
                // nothing older is asked for again (decision 215): only what is newer than the newest version the catalog holds
                var newest = known.Keys.Where(CatalogFile.IsVersion).Select(CatalogFile.Order).DefaultIfEmpty(-1m).Max();
                tags = [.. tags.Where(t => CatalogFile.Order(t) > newest)];
                if (tags.Count == 0) return;
            }
            var added = new List<JsonObject>();
            JsonNode? install = null;
            JsonObject? shown = null;             // the store keys of the tag whose block is taken (decision 216)
            var shownTag = "";
            var bad = false;
            foreach (var t in tags)
            {
                var (block, parseFailed) = await net.InstallAsync(repo, t, ct);
                if (block is null && !parseFailed) { warnings.Add($"{aid} {t}: no store/install.json at this tag, skipped"); continue; }   // predates the store: skipped, not refused
                var extras = block is JsonObject whole ? StoreInfo.Split(whole) : [];      // checked, pinned and written without them
                if (block is JsonObject o && (string?)o["image"] != image)
                    throw new CatalogRefused($"{aid} {t}: store/install.json names the image '{(string?)o["image"]}', the sources say '{image}'");
                var problem = parseFailed ? "not JSON" : Problem(aid, block!);
                if (problem is not null)                       // one bad app never takes the whole store down: it is skipped and the catalog keeps what it had of it
                {
                    warnings.Add($"{aid} {t}: store/install.json refused ({problem}), the app is skipped");
                    bad = true;
                    break;
                }
                var d = await net.DigestAsync(path, t, token, ct);
                var more = (block!["images"] as JsonObject) ?? [];
                if (known.TryGetValue(t, out var have))
                {
                    if ((string?)have["fingerprint"] != d) throw new CatalogRefused($"{aid} {t}: the registry says {d}, the catalog says {(string?)have["fingerprint"]}. A version never changes: refused.");
                    // a version that is in the catalog never changes (T6): the digest of a further image is not read now, the version stays as it is
                    if (more.Any(m => (have["images"] as JsonObject)?.ContainsKey(m.Key) != true)) warnings.Add($"{aid} {t}: already in the catalog without all its further images, kept as it is");
                    // the install block of a version is pinned when the version first enters the catalog (decision 183): a different block for the same version is not taken, the first one stays
                    var pin = Pin(block!);
                    if ((string?)have["install_sha256"] is { } pinned && pinned != pin) { warnings.Add($"install block of {aid} {t} changed; kept the first"); continue; }
                    if (have["install_sha256"] is null) have["install_sha256"] = pin;     // a version from before the pins: pinned at the first build that sees it
                    (install, shown, shownTag) = (block, extras, t);      // the tags run oldest to newest: the last one that has a block wins
                    continue;
                }
                // a fresh version: one digest for each further image of the block; the store runs {{image:name}} by it
                var extra = new JsonObject();
                try
                {
                    foreach (var (name, other) in more.OrderBy(m => m.Key, StringComparer.Ordinal))
                    {
                        var otherPath = ((string?)other)!["ghcr.io/".Length..];
                        var otherToken = await net.TokenAsync(otherPath, ct) ?? throw new CatalogRefused($"the image {(string?)other} is not public (not published yet?)");
                        extra[name] = await net.DigestAsync(otherPath, t, otherToken, ct);
                    }
                }
                catch (CatalogRefused e)
                {
                    warnings.Add($"{aid} {t}: skipped, a further image has no such tag ({e.Message})");
                    continue;
                }
                (install, shown, shownTag) = (block, extras, t);
                var made = new JsonObject { ["version"] = t, ["fingerprint"] = d, ["install_sha256"] = Pin(block!) };
                if (extra.Count > 0) made["images"] = extra;
                added.Add(made);
            }
            if (bad) return;
            if (install is null && app["install"] is null) { warnings.Add($"{aid}: no tag has a store/install.json yet, skipped"); return; }
            foreach (var v in added)                                              // a digest stands for one version of one app (looked at before anything of this app is taken)
                if (apps.Values.Append(app).Concat([new JsonObject { ["id"] = aid, ["versions"] = new JsonArray([.. added.Where(x => x != v).Select(x => x.DeepClone())]) }])
                    .SelectMany(a => (a["versions"] as JsonArray ?? []).OfType<JsonObject>().Select(x => ((string?)a["id"], x)))
                    .FirstOrDefault(x => (string?)x.x["fingerprint"] == (string?)v["fingerprint"]) is { x: { } twin } hit)
                    throw new CatalogRefused($"the digest {(string?)v["fingerprint"]} stands for {aid} {(string?)v["version"]} and {hit.Item1} {(string?)twin["version"]}: refused");
            StoreInfo? info = null;
            if (install is not null)
            {
                app["install"] = install;
                var left = new List<string>();
                using (var doc = JsonDocument.Parse(shown!.ToJsonString())) info = StoreInfo.Read(doc.RootElement, left);
                warnings.AddRange(left.Select(w => $"{aid} {shownTag}: {w}"));
                if (info.HasText) app["store"] = info.ToCatalog(); else app.Remove("store");
                // the pictures are read when the tag is new (quick run) and at every full run; a registry or network failure keeps what is stored
                if (!quick || added.Any(v => (string?)v["version"] == shownTag))
                    if (await net.PicturesAsync(repo, shownTag, info, warnings, $"{aid} {shownTag}", ct) is { } made) pictures[aid] = made;
            }
            if (src["system"] is { } s && (bool)s) app["system"] = true;      // a system app (decision 106): set by the owner in the sources, never guessed; absent means false
            else app.Remove("system");
            var all = new JsonArray();
            foreach (var v in versions.Concat(added).OrderBy(v => CatalogFile.Order((string?)v["version"] ?? "0.0.0"))) { v.Parent?.AsArray().Remove(v); all.Add(v); }
            app["versions"] = all;
            // when the app first entered and when its newest version entered: written from now on only, never guessed for what was there before (decision 216)
            if (!apps.ContainsKey(aid)) app["added_at"] = stamp;
            var newestBefore = versions.Select(v => (string?)v["version"] ?? "").Where(CatalogFile.IsVersion).Select(CatalogFile.Order).DefaultIfEmpty(-1m).Max();
            if (added.Any(v => CatalogFile.Order((string?)v["version"] ?? "0.0.0") > newestBefore)) app["updated_at"] = stamp;
            if (!apps.ContainsKey(aid)) ids.Add(aid);
            apps[aid] = app;
            addedAll.AddRange(added.Select(v => aid + " " + (string?)v["version"]));
        }
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var a in apps.Values)
            foreach (var v in (a["versions"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var f = (string?)v["fingerprint"] ?? "";
                if (seen.TryGetValue(f, out var other)) throw new CatalogRefused($"the digest {f} stands for {(string?)a["id"]} {(string?)v["version"]} and {other}: refused");
                seen[f] = $"{(string?)a["id"]} {(string?)v["version"]}";
            }
        // (the digests of a version's further images are not in this list: they are other images, and may be shared by two versions of one app)
        var result = new JsonArray();
        foreach (var id in ids) result.Add(apps[id]);
        existing["apps"] = result;
        return new CatalogBuilt(existing, addedAll, warnings, pictures);
    }

    /// <summary>The pin of an install block: the sha256 of its canonical JSON (keys in order, no spaces), so the same block gives the same pin whatever its layout.</summary>
    public static string Pin(JsonNode block) => "sha256:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Canonical(block)))).ToLowerInvariant();

    private static string Canonical(JsonNode? n) => n switch
    {
        JsonObject o => "{" + string.Join(",", o.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => JsonSerializer.Serialize(p.Key) + ":" + Canonical(p.Value))) + "}",
        JsonArray a => "[" + string.Join(",", a.Select(Canonical)) + "]",
        null => "null",
        _ => n.ToJsonString(),
    };

    /// <summary>The reason the store would not read the block, or null: <see cref="CatalogFile"/>'s own parser, and that every further image is on ghcr.io (the build reads its digest there).</summary>
    private static string? Problem(string id, JsonNode block)
    {
        if (block is not JsonObject o) return "not an object";
        if (o["images"] is JsonObject more && more.Any(m => m.Value?.GetValueKind() != JsonValueKind.String || !((string)m.Value!).StartsWith("ghcr.io/", StringComparison.Ordinal))) return "images";
        using var doc = JsonDocument.Parse(o.ToJsonString());
        return CatalogFile.InstallOk(id, doc.RootElement) ? null : "the store would not read it";
    }

    /// <summary>The network: anonymous reads of a public registry and of public raw files.</summary>
    private sealed partial class Net(HttpClient client)
    {
        private async Task<(HttpStatusCode Status, HttpResponseHeaders Headers, byte[] Body)> Get(string url, string? token, bool head, CancellationToken ct, int? most = null)
        {
            using var each = CancellationTokenSource.CreateLinkedTokenSource(ct);
            each.CancelAfter(CallTimeout);
            using var req = new HttpRequestMessage(head ? HttpMethod.Head : HttpMethod.Get, url);
            if (token is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (head) req.Headers.TryAddWithoutValidation("Accept", Accept);
            req.Headers.UserAgent.ParseAdd("docker-app-catalog");
            try
            {
                using var res = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, each.Token);
                var body = head ? [] : most is null ? await res.Content.ReadAsByteArrayAsync(each.Token) : await ReadCapped(res.Content, most.Value, each.Token);
                return (res.StatusCode, res.Headers, body);
            }
            catch (Exception e) when (e is HttpRequestException or IOException || e is OperationCanceledException && !ct.IsCancellationRequested)
            {
                throw new CatalogRefused($"network: {url}: {(e is OperationCanceledException ? "no answer in 30 seconds" : e.Message)}");
            }
        }

        /// <summary>At most <paramref name="most"/> bytes and one more (so a file over the limit is seen as too large and never read whole).</summary>
        private static async Task<byte[]> ReadCapped(HttpContent content, int most, CancellationToken ct)
        {
            await using var stream = await content.ReadAsStreamAsync(ct);
            var buffer = new byte[most + 1];
            var at = 0;
            int n;
            while (at < buffer.Length && (n = await stream.ReadAsync(buffer.AsMemory(at), ct)) > 0) at += n;
            return buffer[..at];
        }

        public async Task<string?> TokenAsync(string path, CancellationToken ct)
        {
            var (st, _, body) = await Get("https://ghcr.io/token?" + "service=ghcr.io&scope=" + Uri.EscapeDataString($"repository:{path}:pull"), null, false, ct);
            if (st is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound) return null;          // not published yet or not public: the app is skipped with a note
            if (st != HttpStatusCode.OK) throw new CatalogRefused($"anonymous token for {path}: status {(int)st}");
            try { return (string?)JsonNode.Parse(body)?["token"] ?? throw new CatalogRefused($"anonymous token for {path}: no token in the answer"); }
            catch (JsonException) { throw new CatalogRefused($"anonymous token for {path}: not JSON"); }
        }

        public async Task<List<string>> TagsAsync(string path, string token, CancellationToken ct)
        {
            var output = new List<string>();
            string? url = $"https://ghcr.io/v2/{path}/tags/list?n=1000";
            while (url is not null)
            {
                var (st, headers, body) = await Get(url, token, false, ct);
                if (st != HttpStatusCode.OK) throw new CatalogRefused($"tag list of {path}: status {(int)st}");
                try { if (JsonNode.Parse(body)?["tags"] is JsonArray tags) output.AddRange(tags.Select(x => (string?)x ?? "")); }
                catch (JsonException) { throw new CatalogRefused($"tag list of {path}: not JSON"); }
                var link = headers.TryGetValues("Link", out var l) ? string.Join(",", l) : "";
                var m = NextLink().Match(link);
                url = m.Success ? new Uri(new Uri("https://ghcr.io"), m.Groups[1].Value).ToString() : null;
            }
            return output;
        }

        /// <summary>The digest of the tag as the registry gives it: for a multi-arch image the index's, which is what a pull by digest needs.</summary>
        public async Task<string> DigestAsync(string path, string tag, string token, CancellationToken ct)
        {
            var (st, headers, _) = await Get($"https://ghcr.io/v2/{path}/manifests/{tag}", token, true, ct);
            var d = headers.TryGetValues("Docker-Content-Digest", out var v) ? v.FirstOrDefault() : null;
            if (st != HttpStatusCode.OK || d is null || !DigestPattern().IsMatch(d)) throw new CatalogRefused($"no digest for {path}:{tag} (status {(int)st})");
            return d;
        }

        /// <summary>
        /// The icon and the screenshots the block names, read from the repository at its tag by the picture rules of the sources (<see cref="SourceImages"/>): inner paths only, at most 256 KB, by their first bytes. A missing or refused picture is a warning
        /// and left out. Null when one could not be read for a passing reason: the stored pictures then stay as they are.
        /// </summary>
        public async Task<IReadOnlyList<NewAsset>?> PicturesAsync(string repo, string tag, StoreInfo info, List<string> warnings, string what, CancellationToken ct)
        {
            var kept = new List<NewAsset>();
            var failed = false;
            async Task TakeAsync(string kind, int index, string label, string src, string? caption)
            {
                HttpStatusCode status; byte[] body;
                try { (status, _, body) = await Get($"https://raw.githubusercontent.com/{repo}/v{tag}/{string.Join('/', src.Split('/').Select(Uri.EscapeDataString))}", null, false, ct, SourceImages.MaxBytes); }
                catch (CatalogRefused) { failed = true; warnings.Add($"{what}: {label} could not be read"); return; }
                if (status is HttpStatusCode.NotFound) { warnings.Add($"{what}: {label} left out (not_found)"); return; }
                if (status != HttpStatusCode.OK) { failed = true; warnings.Add($"{what}: {label} could not be read"); return; }
                var (asset, why) = await SourceImages.AcceptAsync(kind, index, body, caption, ct);
                if (why == "unavailable") failed = true;      // a passing fault: what is stored stays
                if (asset is null) warnings.Add($"{what}: {label} left out ({why})"); else kept.Add(asset);
            }
            if (info.Icon is { } icon) await TakeAsync(SourceImages.Icon, 0, "icon", icon, null);
            var next = 0;
            foreach (var (shot, i) in (info.Screenshots ?? []).Select((x, i) => (x, i)))
            {
                var before = kept.Count;
                await TakeAsync(SourceImages.Shot, next, "screenshot " + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), shot.Src, shot.Caption);
                if (kept.Count > before) next++;
            }
            return failed ? null : kept;
        }

        /// <summary>The block of a tag; null with no failure: no such file (this version predates the store). A file that is not JSON comes back as a failure, so that app is skipped.</summary>
        public async Task<(JsonNode? Block, bool ParseFailed)> InstallAsync(string repo, string tag, CancellationToken ct)
        {
            var (st, _, body) = await Get($"https://raw.githubusercontent.com/{repo}/v{tag}/store/install.json", null, false, ct);
            if (st == HttpStatusCode.NotFound) return (null, false);
            if (st != HttpStatusCode.OK) throw new CatalogRefused($"store/install.json of {repo} at v{tag}: status {(int)st}");
            try { return JsonNode.Parse(body) is { } n ? (n, false) : (null, true); }
            catch (JsonException) { return (null, true); }
        }
    }
}
