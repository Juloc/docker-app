using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using DockerApp.Machine;
using Microsoft.Extensions.Configuration;

namespace DockerApp.Tests;

/// <summary>The catalog build and its publishing (decision 171), against a fake registry in a handler: no network, no database.</summary>
public class CatalogBuildTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("catalog-test").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private sealed class Handler(Dictionary<string, string[]> tags, Func<string, string, string?> block) : HttpMessageHandler
    {
        public readonly List<string> Asked = [];
        public readonly Dictionary<string, byte[]> Files = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var u = r.RequestUri!;
            Asked.Add(r.Method.Method + " " + u.Host + u.AbsolutePath);
            HttpResponseMessage Json(string t) => new(HttpStatusCode.OK) { Content = new StringContent(t) };
            if (u.Host == "ghcr.io" && u.AbsolutePath == "/token")
            {
                var path = Uri.UnescapeDataString(u.Query.Split("scope=")[1]).Split(':')[1];
                return Task.FromResult(tags.ContainsKey(path) ? Json("{\"token\":\"t\"}") : new HttpResponseMessage(HttpStatusCode.NotFound));
            }
            if (u.Host == "ghcr.io" && u.AbsolutePath.EndsWith("/tags/list", StringComparison.Ordinal))
                return Task.FromResult(Json("{\"tags\":[" + string.Join(",", tags[u.AbsolutePath["/v2/".Length..^"/tags/list".Length]].Select(t => "\"" + t + "\"")) + "]}"));
            if (u.Host == "ghcr.io" && u.AbsolutePath.Contains("/manifests/", StringComparison.Ordinal))
            {
                var res = new HttpResponseMessage(HttpStatusCode.OK);
                res.Headers.Add("Docker-Content-Digest", Digest(u.AbsolutePath));
                return Task.FromResult(res);
            }
            if (u.Host == "raw.githubusercontent.com")
            {
                if (Files.TryGetValue(u.AbsolutePath, out var file)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(file) });
                if (!u.AbsolutePath.EndsWith("/store/install.json", StringComparison.Ordinal)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                var parts = u.AbsolutePath.Split('/');                       // /Juloc/todo/v0.1.0/store/install.json
                return Task.FromResult(block(parts[2], parts[3][1..]) is { } b ? Json(b) : new HttpResponseMessage(HttpStatusCode.NotFound));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway));
        }
    }

    private sealed class Factory(HttpMessageHandler h) : IHttpClientFactory { public HttpClient CreateClient(string name) => new(h, false); }

    private static string Digest(string seed) => "sha256:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(seed))).ToLowerInvariant();
    private static string Fp(string app, string tag) => Digest($"/v2/juloc/{app}/manifests/{tag}");

    private static string Block(string app, string networks = "") =>
        "{\"label\":\"" + app + "\",\"image\":\"ghcr.io/juloc/" + app + "\",\"compose\":\"services:\\n  " + app + ":\\n    image: {{image}}\\n\",\"service\":\"" + app + "\",\"port\":8080,\"reach\":\"home\"" + networks + "}";

    private static JsonObject Sources(params (string App, bool System)[] apps) =>
        new() { ["apps"] = new JsonArray([.. apps.Select(a => (JsonNode)new JsonObject { ["id"] = a.App, ["repo"] = "Juloc/" + a.App, ["image"] = "ghcr.io/juloc/" + a.App, ["system"] = a.System ? true : null })]) };

    private static CatalogBuild Build(Dictionary<string, string[]> tags, Func<string, string, string?>? block = null) => new(new Factory(new Handler(tags, block ?? ((repo, _) => Block(repo.ToLowerInvariant())))));

    private static JsonObject Existing(string app, params string[] versions) =>
        (JsonObject)JsonNode.Parse("{\"apps\":[{\"id\":\"" + app + "\",\"install\":" + Block(app) + ",\"versions\":[" + string.Join(",", versions.Select(v => "{\"version\":\"" + v + "\",\"fingerprint\":\"" + Fp(app, v) + "\"}")) + "]}]}")!;

    [Fact]
    public async Task A_quick_run_asks_for_the_tag_list_and_only_for_the_newer_versions_and_the_full_run_refuses_a_changed_digest()
    {
        var tags = new Dictionary<string, string[]> { ["juloc/todo"] = ["0.1.0", "0.2.0"], ["juloc/remote"] = ["0.3.0"] };
        var handler = new Handler(tags, (repo, _) => Block(repo.ToLowerInvariant()));
        var build = new CatalogBuild(new Factory(handler));
        var sources = Sources(("todo", false), ("remote", false));
        var first = await build.RunAsync(sources, new JsonObject { ["apps"] = new JsonArray() }, default, quick: true);
        Assert.Equal(["todo 0.1.0", "todo 0.2.0", "remote 0.3.0"], first.Added);

        handler.Asked.Clear();
        var none = await build.RunAsync(sources, first.Catalog, default, quick: true);
        Assert.Equal(CatalogBuild.Text(first.Catalog), CatalogBuild.Text(none.Catalog));
        Assert.Equal(4, handler.Asked.Count);                                   // a token and the tag list for each of the two apps, nothing else

        tags["juloc/todo"] = ["0.1.0", "0.2.0", "0.3.0"];
        handler.Asked.Clear();
        var newer = await build.RunAsync(sources, first.Catalog, default, quick: true);
        Assert.Equal(["todo 0.3.0"], newer.Added);
        Assert.Equal(6, handler.Asked.Count);                                   // one manifest and one install.json for the new version
        Assert.DoesNotContain(handler.Asked, a => a.Contains("0.1.0", StringComparison.Ordinal) || a.Contains("0.2.0", StringComparison.Ordinal));

        // a known version whose image was changed later: the quick run does not look, the full run refuses that app and goes on with the other
        var changed = (JsonObject)first.Catalog.DeepClone();
        changed["apps"]![0]!["versions"]![0]!["fingerprint"] = "sha256:" + new string('9', 64);
        Assert.Empty((await build.RunAsync(sources, changed, default, quick: true)).Warnings);
        tags["juloc/remote"] = ["0.3.0", "0.4.0"];
        var full = await build.RunAsync(sources, changed, default);
        Assert.Equal(["remote 0.4.0"], full.Added);
        Assert.Contains(full.Warnings, w => w.StartsWith("todo: left as it was", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Ten_of_the_publishers_own_copies_stay_and_no_other_file_is_touched()
    {
        var tags = new Dictionary<string, string[]> { ["juloc/todo"] = ["0.1.0", "0.2.0"] };
        var (publisher, file, _) = Rig(Build(tags), Existing("todo", "0.1.0"));
        for (var i = 1; i <= 12; i++) File.WriteAllText(file + $".bak-20261201-1000{i:00}", "old");
        string[] others = [file + ".bak-manual", file + ".bak-20261101-100000.keep", Path.Combine(_dir, "other.json.bak-20261101-100000")];
        foreach (var o in others) File.WriteAllText(o, "mine");
        var done = await publisher.RunAsync(false, default);
        Assert.True(done.Ok);
        var copies = Directory.GetFiles(_dir, "catalog.json.bak-*").Select(Path.GetFileName).Where(n => n!.Length == "catalog.json.bak-20261201-100000".Length).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(10, copies.Count);
        Assert.Equal("catalog.json.bak-20261201-100004", copies[0]);
        Assert.Contains("catalog.json.bak-20261215-100000", copies);
        Assert.All(others, o => Assert.True(File.Exists(o)));
    }

    [Fact]
    public async Task The_store_keys_are_taken_off_the_block_read_bounded_and_never_refuse_a_version()
    {
        var tags = new Dictionary<string, string[]> { ["juloc/todo"] = ["0.1.0"] };
        const string extras = ",\"category\":\"office\",\"homepage\":\"http://example.com\",\"description\":{\"de\":\"Listen\",\"en\":\"Lists\"},\"releaseNotes\":\"New\",\"features\":[\"A\"],\"icon\":\"img/icon.png\",\"screenshots\":[{\"src\":\"img/a.png\",\"caption\":\"The list\"},{\"src\":\"../secret.png\"}]";
        var plain = await Build(tags).RunAsync(Sources(("todo", false)), new JsonObject { ["apps"] = new JsonArray() }, default);
        var handler = new Handler(tags, (_, _) => Block("todo", extras.Replace(",{\"src\":\"../secret.png\"}", "")));
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0 };
        handler.Files["/Juloc/todo/v0.1.0/img/a.png"] = png;                  // the icon is not there: left out, the version stays
        var made = await new CatalogBuild(new Factory(handler), new FakeTime()).RunAsync(Sources(("todo", false)), new JsonObject { ["apps"] = new JsonArray() }, default);
        var app = (JsonObject)made.Catalog["apps"]![0]!;
        Assert.Equal((string)plain.Catalog["apps"]![0]!["versions"]![0]!["install_sha256"]!, (string)app["versions"]![0]!["install_sha256"]!);      // the pin is of the block without them
        Assert.Equal(plain.Catalog["apps"]![0]!["install"]!.ToJsonString(), app["install"]!.ToJsonString());
        Assert.Equal("office", (string)app["store"]!["category"]!);
        Assert.Null(app["store"]!["homepage"]);                                                                                                   // not https
        Assert.Contains(made.Warnings, w => w.StartsWith("todo 0.1.0: homepage is left out", StringComparison.Ordinal));
        Assert.Contains(made.Warnings, w => w == "todo 0.1.0: icon left out (not_found)");
        Assert.Equal(("2026-12-15T10:00:00Z", "2026-12-15T10:00:00Z"), ((string)app["added_at"]!, (string)app["updated_at"]!));
        var shot = Assert.Single(made.Pictures!["todo"]);
        Assert.Equal(("shot", 0, "The list", "image/png"), (shot.Kind, shot.Index, shot.Caption, shot.ContentType));
        var read = CatalogFile.Parse(Encoding.UTF8.GetBytes(CatalogBuild.Text(made.Catalog)));
        Assert.Equal(CatalogState.Ok, read.State);
        Assert.Equal("Lists", read.PageOf("todo")!.Info.Description!.En);

        // a screenshot path that leaves the repository drops the screenshots only
        var bad = await new CatalogBuild(new Factory(new Handler(tags, (_, _) => Block("todo", extras)))).RunAsync(Sources(("todo", false)), new JsonObject { ["apps"] = new JsonArray() }, default);
        Assert.Contains(bad.Warnings, w => w.StartsWith("todo 0.1.0: screenshots is left out", StringComparison.Ordinal));
        Assert.Equal(["todo 0.1.0"], bad.Added);

        // an SVG icon of our own app is drawn to a WebP at the build
        var svg = new Handler(tags, (_, _) => Block("todo", ",\"icon\":\"img/icon.svg\""));
        svg.Files["/Juloc/todo/v0.1.0/img/icon.svg"] = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 8 8\"><rect width=\"8\" height=\"8\"/></svg>"u8.ToArray();
        var drawn = await new CatalogBuild(new Factory(svg)).RunAsync(Sources(("todo", false)), new JsonObject { ["apps"] = new JsonArray() }, default);
        Assert.Equal("image/webp", Assert.Single(drawn.Pictures!["todo"]).ContentType);

        // what was in the catalog before gets no date invented; a newer version gives the second one only
        tags["juloc/todo"] = ["0.1.0", "0.2.0"];
        var later = await new CatalogBuild(new Factory(new Handler(tags, (_, _) => Block("todo"))), new FakeTime()).RunAsync(Sources(("todo", false)), Existing("todo", "0.1.0"), default, quick: true);
        Assert.Null(later.Catalog["apps"]![0]!["added_at"]);
        Assert.Equal("2026-12-15T10:00:00Z", (string)later.Catalog["apps"]![0]!["updated_at"]!);
    }

    [Fact]
    public async Task A_new_tag_is_added_and_the_old_version_stays_as_it_is()
    {
        var existing = Existing("todo", "0.1.0");
        existing["apps"]![0]!["versions"]![0]!["vetoed"] = true;
        var made = await Build(new() { ["juloc/todo"] = ["latest", "0.1.0", "0.2.0", "sha-abc"] }).RunAsync(Sources(("todo", false)), existing, default);
        Assert.Equal(["todo 0.2.0"], made.Added);
        var versions = made.Catalog["apps"]![0]!["versions"]!.AsArray();
        Assert.Equal(["0.1.0", "0.2.0"], versions.Select(v => (string)v!["version"]!));
        Assert.True((bool)versions[0]!["vetoed"]!);                        // what the owner set stays
        Assert.Equal(Fp("todo", "0.2.0"), (string)versions[1]!["fingerprint"]!);
        Assert.Equal(CatalogState.Ok, CatalogFile.Parse(Encoding.UTF8.GetBytes(CatalogBuild.Text(made.Catalog))).State);
    }

    [Fact]
    public async Task A_tag_without_an_install_file_is_skipped_and_a_second_run_adds_nothing()
    {
        var tags = new Dictionary<string, string[]> { ["juloc/todo"] = ["0.1.0-dev.1", "0.1.0-dev.2", "0.1.0"] };
        var build = Build(tags, (repo, tag) => tag == "0.1.0-dev.1" ? null : Block("todo"));
        var first = await build.RunAsync(Sources(("todo", false)), new JsonObject { ["apps"] = new JsonArray() }, default);
        Assert.Equal(["todo 0.1.0-dev.2", "todo 0.1.0"], first.Added);
        Assert.Contains(first.Warnings, w => w.Contains("0.1.0-dev.1", StringComparison.Ordinal) && w.Contains("no store/install.json", StringComparison.Ordinal));
        var again = await build.RunAsync(Sources(("todo", false)), first.Catalog, default);
        Assert.Empty(again.Added);
        Assert.Equal(CatalogBuild.Text(first.Catalog), CatalogBuild.Text(again.Catalog));
        var none = await Build(tags, (_, _) => null).RunAsync(Sources(("todo", false)), new JsonObject { ["apps"] = new JsonArray() }, default);
        Assert.Empty(none.Catalog["apps"]!.AsArray());                              // no tag with a block: the app is skipped
    }

    [Fact]
    public async Task A_bad_block_skips_that_app_only_and_the_catalog_keeps_what_it_had_of_it()
    {
        var tags = new Dictionary<string, string[]> { ["juloc/evil"] = ["0.2.0"], ["juloc/todo"] = ["0.1.0"] };
        var build = Build(tags, (repo, _) => repo == "evil" ? Block("evil", ",\"owns_networks\":[\"host\"]") : Block("todo"));
        var existing = Existing("evil", "0.1.0");
        var made = await build.RunAsync(Sources(("evil", false), ("todo", false)), existing, default);
        Assert.Equal(["todo 0.1.0"], made.Added);
        Assert.Equal(["evil", "todo"], made.Catalog["apps"]!.AsArray().Select(a => (string)a!["id"]!));
        Assert.Equal(["0.1.0"], made.Catalog["apps"]![0]!["versions"]!.AsArray().Select(v => (string)v!["version"]!));
        Assert.Contains(made.Warnings, w => w.StartsWith("evil 0.2.0", StringComparison.Ordinal) && w.Contains("refused", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_version_the_registry_no_longer_lists_is_never_dropped_and_a_changed_digest_is_refused()
    {
        var existing = Existing("todo", "0.0.9", "0.1.0");
        var made = await Build(new() { ["juloc/todo"] = ["0.1.0"] }).RunAsync(Sources(("todo", false)), existing, default);
        Assert.Equal(["0.0.9", "0.1.0"], made.Catalog["apps"]![0]!["versions"]!.AsArray().Select(v => (string)v!["version"]!));
        existing["apps"]![0]!["versions"]![1]!["fingerprint"] = "sha256:" + new string('9', 64);
        await Assert.ThrowsAsync<CatalogRefused>(() => Build(new() { ["juloc/todo"] = ["0.1.0"] }).RunAsync(Sources(("todo", false)), existing, default));
    }

    [Fact]
    public async Task One_app_that_is_refused_stays_as_it_was_and_never_blocks_the_others()
    {
        var existing = Existing("remote", "0.3.0");
        existing["apps"]![0]!["versions"]![0]!["fingerprint"] = "sha256:" + new string('9', 64);       // the image of a published version was changed later
        var before = existing["apps"]![0]!.ToJsonString();
        var made = await Build(new() { ["juloc/remote"] = ["0.3.0", "0.4.0"], ["juloc/health"] = ["0.1.0-dev.1"] }).RunAsync(Sources(("remote", false), ("health", false)), existing, default);
        Assert.Equal(["health 0.1.0-dev.1"], made.Added);
        Assert.Equal(before, made.Catalog["apps"]![0]!.ToJsonString());                                  // nothing of the refused app is taken, its newer version neither
        Assert.Contains(made.Warnings, w => w.StartsWith("remote: left as it was", StringComparison.Ordinal) && w.Contains("0.3.0", StringComparison.Ordinal));
        Assert.Equal(CatalogState.Ok, CatalogFile.Parse(Encoding.UTF8.GetBytes(CatalogBuild.Text(made.Catalog))).State);
        // a bad entry of the sources list is that entry's fault only; when nothing at all can be read the build is refused
        var bad = Sources(("health", false));
        bad["apps"]!.AsArray().Insert(0, new JsonObject { ["id"] = "Not An Id", ["repo"] = "x", ["image"] = "docker.io/x" });
        Assert.Equal(["health 0.1.0-dev.1"], (await Build(new() { ["juloc/health"] = ["0.1.0-dev.1"] }).RunAsync(bad, new JsonObject { ["apps"] = new JsonArray() }, default)).Added);
    }

    [Fact]
    public async Task A_new_version_is_pinned_and_a_changed_install_block_of_a_known_version_keeps_the_first()
    {
        var tags = new Dictionary<string, string[]> { ["juloc/todo"] = ["0.1.0"] };
        var first = await Build(tags).RunAsync(Sources(("todo", false)), new JsonObject { ["apps"] = new JsonArray() }, default);
        var pin = (string)first.Catalog["apps"]![0]!["versions"]![0]!["install_sha256"]!;
        Assert.Matches("^sha256:[0-9a-f]{64}$", pin);
        Assert.Equal(CatalogState.Ok, CatalogFile.Parse(Encoding.UTF8.GetBytes(CatalogBuild.Text(first.Catalog))).State);
        // the same block again: nothing changes, and a block with its keys in another order is the same block
        var same = await Build(tags).RunAsync(Sources(("todo", false)), first.Catalog, default);
        Assert.Equal(CatalogBuild.Text(first.Catalog), CatalogBuild.Text(same.Catalog));
        // another block for the same version: kept as it was, with a warning
        var changed = await Build(tags, (_, _) => Block("todo", ",\"owns_networks\":[]").Replace("8080", "9090")).RunAsync(Sources(("todo", false)), first.Catalog, default);
        Assert.Contains(changed.Warnings, w => w == "install block of todo 0.1.0 changed; kept the first");
        Assert.Equal(CatalogBuild.Text(first.Catalog), CatalogBuild.Text(changed.Catalog));
    }

    [Fact]
    public async Task The_system_mark_of_the_source_is_carried_and_replaces_the_catalogs()
    {
        var tags = new Dictionary<string, string[]> { ["juloc/todo"] = ["0.1.0"] };
        var marked = await Build(tags).RunAsync(Sources(("todo", true)), Existing("todo", "0.1.0"), default);
        Assert.True((bool)marked.Catalog["apps"]![0]!["system"]!);
        var plain = await Build(tags).RunAsync(Sources(("todo", false)), marked.Catalog, default);
        Assert.Null(plain.Catalog["apps"]![0]!["system"]);
        await Assert.ThrowsAsync<CatalogRefused>(() => Build(tags).RunAsync(new JsonObject { ["apps"] = new JsonArray(new JsonObject { ["id"] = "todo", ["repo"] = "Juloc/todo", ["image"] = "ghcr.io/juloc/todo", ["system"] = "yes" }) }, Existing("todo", "0.1.0"), default));
    }

    // ---- the publisher

    private sealed class Lossy(JsonObject result) : CatalogBuild(new Factory(new Handler([], (_, _) => null)))
    {
        public override Task<CatalogBuilt> RunAsync(JsonObject sources, JsonObject existing, CancellationToken ct, bool quick = false) => Task.FromResult(new CatalogBuilt(result, [], []));
    }

    private (CatalogPublisher Publisher, string File, FakeTime Time) Rig(CatalogBuild build, JsonObject? current)
    {
        var file = Path.Combine(_dir, "catalog.json");
        if (current is not null) File.WriteAllText(file, CatalogBuild.Text(current));
        var sources = Path.Combine(_dir, "sources.json");
        File.WriteAllText(sources, Sources(("todo", false)).ToJsonString());
        var time = new FakeTime();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["DOCKER_CATALOG"] = file }).Build();
        return (new CatalogPublisher(build, new CatalogFile(config), time) { SourcesPath = sources }, file, time);
    }

    private sealed class FakeTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task Publishing_refuses_a_catalog_that_would_lose_a_version_and_names_it()
    {
        var (publisher, file, _) = Rig(new Lossy(Existing("todo", "0.1.0")), Existing("todo", "0.0.9", "0.1.0"));
        var before = File.ReadAllText(file);
        var r = await publisher.RunAsync(false, default);
        Assert.False(r.Ok);
        Assert.Equal("would_lose", r.Error!.Code);
        Assert.Contains("todo 0.0.9", r.Error.Message, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllText(file));
        Assert.Single(Directory.GetFiles(_dir, "catalog.json*"));
    }

    [Fact]
    public async Task A_dry_run_writes_nothing_and_a_publish_keeps_a_copy_and_swaps_the_file_in()
    {
        var tags = new Dictionary<string, string[]> { ["juloc/todo"] = ["0.1.0", "0.2.0"] };
        var (publisher, file, time) = Rig(Build(tags), Existing("todo", "0.1.0"));
        var before = File.ReadAllText(file);

        var dry = await publisher.RunAsync(true, default);
        Assert.True(dry.Ok);
        Assert.Equal(["todo 0.2.0"], dry.Value!.Added);
        Assert.Null(dry.Value.Backup);
        Assert.Equal(before, File.ReadAllText(file));
        Assert.Single(Directory.GetFiles(_dir, "catalog.json*"));

        var done = await publisher.RunAsync(false, default);       // a check does not use up the minute of a publish
        Assert.True(done.Ok);
        Assert.Equal("catalog.json.bak-20261215-100000", done.Value!.Backup);
        Assert.Equal(before, File.ReadAllText(Path.Combine(_dir, done.Value.Backup!)));
        var now = CatalogFile.Parse(File.ReadAllBytes(file));
        Assert.Contains(now.Versions, v => v.AppId == "todo" && v.Version == "0.2.0");
        Assert.Empty(Directory.GetFiles(_dir, ".catalog-*"));

        var again = await publisher.RunAsync(false, default);      // once a minute
        Assert.Equal("too_many", again.Error!.Code);
        time.Now += TimeSpan.FromMinutes(2);
        var same = await publisher.RunAsync(false, default);       // nothing new: no copy, no change
        Assert.True(same.Value!.Unchanged);
        Assert.Null(same.Value.Backup);
        Assert.Equal(2, Directory.GetFiles(_dir, "catalog.json*").Length);
    }
}
