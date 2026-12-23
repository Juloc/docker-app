using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using Base.Core;
using Base.Data;
using Base.Service;
using DockerApp.Install;
using DockerApp.Stacks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DockerApp.Tests;

/// <summary>A stand-in for the forge: answers by address, records what was asked and with which Authorization header. The https addresses never reach a network.</summary>
internal sealed class FakeForge : HttpMessageHandler, IHttpClientFactory
{
    public readonly Dictionary<string, Func<HttpResponseMessage>> Routes = new();
    public readonly List<(string Url, string Auth)> Requests = [];

    public void Zip(string url, params (string Path, string Text)[] files) => Routes[url] = () => Ok(MakeZip(files));

    public static byte[] MakeZip(params (string Path, string Text)[] files)
    {
        using var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
            foreach (var (path, text) in files)
                using (var w = new StreamWriter(z.CreateEntry(path).Open(), new UTF8Encoding(false))) w.Write(text);
        return ms.ToArray();
    }

    public void ZipBytes(string url, params (string Path, byte[] Data)[] files) => Routes[url] = () => Ok(MakeZipBytes(files));

    public static byte[] MakeZipBytes(params (string Path, byte[] Data)[] files)
    {
        using var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
            foreach (var (path, data) in files)
                using (var w = z.CreateEntry(path).Open()) w.Write(data);
        return ms.ToArray();
    }

    public static HttpResponseMessage Ok(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

    /// <summary>Runs before a request is answered (to hold it back).</summary>
    public Func<string, Task>? Before;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        lock (Requests) Requests.Add((request.RequestUri!.ToString(), request.Headers.Authorization?.ToString() ?? ""));
        if (Before is { } wait) await wait(request.RequestUri!.ToString());
        return (Routes.TryGetValue(request.RequestUri!.ToString(), out var make) ? make() : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    public HttpClient CreateClient(string name) => new(this, disposeHandler: false);
}

/// <summary>A body of bytes that does not announce its length, as a chunked answer.</summary>
internal sealed class UnsizedContent(byte[] bytes) : HttpContent
{
    protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context) => stream.WriteAsync(bytes).AsTask();
    protected override bool TryComputeLength(out long length) { length = 0; return false; }
}

/// <summary>What a host name resolves to: a public documentation address unless the test says otherwise.</summary>
internal sealed class FakeResolver : ISourceResolver
{
    public readonly Dictionary<string, string[]> Hosts = new();
    public Task<IReadOnlyList<System.Net.IPAddress>> ResolveAsync(string host, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<System.Net.IPAddress>>([.. (Hosts.TryGetValue(host, out var ips) ? ips : ["192.0.2.10"]).Select(System.Net.IPAddress.Parse)]);
}

internal sealed class CapturedLog : ILoggerProvider, ILogger
{
    public readonly List<string> Lines = [];
    public ILogger CreateLogger(string categoryName) => this;
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    { lock (Lines) Lines.Add(formatter(state, exception) + exception); }
    public void Dispose() { }
}

/// <summary>Decision 182: sources of apps from elsewhere. The reading of an entry, each refusal, the caps of the fetch, the token, the listing and the page.</summary>
public class SourceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly IReadOnlySet<string> Own = new HashSet<string> { "todo", "files" };

    private const string Good = """
        # a good entry
        x-matos:
          id: notes
          name: Notes
          tagline: Write things down
          description: |
            A small notes app.
            Second line.
          category: office
          role: app
          icon: icon.png
          homepage: https://notes.example.com
          screenshots:
            - src: shots/one.png
              caption: The list
          state: beta
          ui:
            service: web
            port: 8080
            hostPort: 8081
            path: /app
            https: true
          shared: [web]
          platform: [linux/amd64]
          consumes:
            - capability: files.read
              version: "1"
              params: {scope: mine}
            - capability: notify
          variables:
            - key: SITE_NAME
              label: Site name
              default: My notes
              required: true
            - key: SECRET_SALT
              generate: password
              hidden: true
          folders:
            - volume: data
              name: Data
              readOnly: false
          notes:
            - Be kind
        services:
          web:
            image: registry.example.com/team/notes:1.0
            volumes:
              - data:/data
        volumes:
          data:
        """;

    private static EntryRead Read(string text, string? fallback = null) => SourceEntryParser.Read(text, fallback, Own);

    [Fact]
    public void A_good_entry_is_read_with_all_its_fields()
    {
        var r = Read(Good);
        Assert.True(r.Ok, string.Join("; ", r.Errors));
        var e = r.Entry!;
        Assert.Equal(("notes", "Notes", "Write things down", "office", "icon.png", "https://notes.example.com"), (e.Id, e.Name, e.Tagline, e.Category, e.IconUrl, e.Homepage));
        Assert.Equal("A small notes app.\nSecond line.", e.Description);
        var f = JsonDocument.Parse(e.FieldsJson).RootElement;
        Assert.Equal(8080, f.GetProperty("ui").GetProperty("port").GetInt32());
        Assert.True(f.GetProperty("ui").GetProperty("https").GetBoolean());
        Assert.Equal("files.read", f.GetProperty("consumes")[0].GetProperty("capability").GetString());
        Assert.Equal("mine", f.GetProperty("consumes")[0].GetProperty("params").GetProperty("scope").GetString());
        Assert.Equal("SITE_NAME", f.GetProperty("variables")[0].GetProperty("key").GetString());
        Assert.True(f.GetProperty("variables")[1].GetProperty("hidden").GetBoolean());
        Assert.Equal("data", f.GetProperty("folders")[0].GetProperty("volume").GetString());
    }

    [Fact]
    public void The_id_falls_back_to_the_folder_and_the_older_identity_and_mail_words_mean_consumes()
    {
        var r = Read("x-matos:\n  name: Mailer\n  identity: {}\n  mail:\n    mode: send\nservices:\n  web:\n    image: x/y:1\n", "mailer");
        Assert.True(r.Ok, string.Join("; ", r.Errors));
        Assert.Equal("mailer", r.Entry!.Id);
        var c = JsonDocument.Parse(r.Entry.FieldsJson).RootElement.GetProperty("consumes");
        Assert.Equal(["identity", "mail"], c.EnumerateArray().Select(x => x.GetProperty("capability").GetString()).ToArray());
        Assert.Equal("send", c[1].GetProperty("params").GetProperty("mode").GetString());
        Assert.False(Read("services:\n  web:\n    image: x/y:1\n").IsEntry);                       // no block: no entry
    }

    [Fact]
    public void The_older_identity_key_asks_for_the_sign_in_client_with_the_default_paths_and_an_explicit_one_keeps_its_params()
    {
        const string Tail = "services:\n  web:\n    image: x/y:1\n";
        var legacy = Read("x-matos:\n  name: A\n  identity: {}\n" + Tail, "a");
        Assert.True(legacy.Ok, string.Join("; ", legacy.Errors));
        var fields = StoreEntryRules.Read(legacy.Entry!.FieldsJson)!;
        Assert.True(fields.WantsOidc);
        Assert.Equal(new OidcPaths(null, null, null), fields.Paths);
        // a legacy key with params of its own never changes the default paths
        Assert.Equal(new OidcPaths(null, null, null), StoreEntryRules.Read(Read("x-matos:\n  name: A\n  identity:\n    callback: /x\n" + Tail, "a").Entry!.FieldsJson)!.Paths);

        var explicitOne = Read("x-matos:\n  name: B\n  consumes:\n    - capability: identity.oidc\n      params: {callback: /auth/cb}\n" + Tail, "b");
        var explicitFields = StoreEntryRules.Read(explicitOne.Entry!.FieldsJson)!;
        Assert.True(explicitFields.WantsOidc);
        Assert.Equal("/auth/cb", explicitFields.Paths.Callback);
        // both: the explicit params win, whichever comes first
        var both = Read("x-matos:\n  name: C\n  consumes:\n    - capability: identity.oidc\n      params: {callback: /auth/cb}\n  identity: {}\n" + Tail, "c");
        Assert.Equal("/auth/cb", StoreEntryRules.Read(both.Entry!.FieldsJson)!.Paths.Callback);
        // no sign-in asked: not wanted; mail alone is not sign-in
        Assert.False(StoreEntryRules.Read(Read("x-matos:\n  name: D\n  mail: {}\n" + Tail, "d").Entry!.FieldsJson)!.WantsOidc);
    }

    [Theory]
    [InlineData("role: proxy", "role")]
    [InlineData("role: mail", "role")]
    [InlineData("role: gadget", "role")]
    [InlineData("core: true", "core")]
    [InlineData("provision: {db: x}", "provision")]
    [InlineData("ui: {service: nope, port: 80}", "ui.service")]
    [InlineData("ui: {service: web, port: 0}", "ui.port")]
    [InlineData("ui: {service: web, port: 65536}", "ui.port")]
    [InlineData("ui: {service: web, port: abc}", "ui.port")]
    [InlineData("ui: {service: web, hostPort: 70000}", "ui.hostPort")]
    [InlineData("shared: [web, ghost]", "shared")]
    [InlineData("consumes: [{capability: Files}]", "consumes.capability")]
    [InlineData("consumes: [{capability: a.b.c}]", "consumes.capability")]
    [InlineData("icon: http://example.com/i.png", "icon")]
    [InlineData("icon: ../up.png", "icon")]
    [InlineData("homepage: https://user:pw@example.com", "homepage")]
    [InlineData("folders: [{volume: gone}]", "folders.volume")]
    [InlineData("folders: [{volume: loose}]", "folders.volume")]
    [InlineData("folders: [{volume: far}]", "folders.volume")]
    [InlineData("id: Bad_Id", "id")]
    [InlineData("id: todo", "id")]
    [InlineData("variables: [{key: A}, {key: A}]", "variables.key")]
    public void Each_rule_refuses_the_file_and_names_the_field(string line, string where)
    {
        var text = "x-matos:\n  name: N\n  id: ok-id\n  " + line + "\nservices:\n  web:\n    image: x/y:1\n    volumes:\n      - data:/d\n      - far:/f\nvolumes:\n  data:\n  loose:\n  far:\n    external: true\n";
        text = line.StartsWith("id:", StringComparison.Ordinal) ? text.Replace("  id: ok-id\n", "") : text;
        var r = Read(text);
        Assert.False(r.Ok);
        Assert.Contains(r.Errors, e => e.StartsWith(where + ":", StringComparison.Ordinal));
        Assert.Contains(line.StartsWith("id: todo", StringComparison.Ordinal) ? "an id of our own catalog" : "", string.Join(";", r.Errors));
    }

    [Fact]
    public void A_name_is_required_and_a_text_that_is_not_yaml_is_an_error_of_the_file()
    {
        Assert.Contains(Read("x-matos:\n  id: abc\n").Errors, e => e.StartsWith("name:", StringComparison.Ordinal));
        foreach (var bad in new[] { "x-matos:\n  name: &a N\n", "x-matos:\n\tname: N\n", "a: 1\na: 2\n", "x-matos:\n  name: [N\n", "x-matos:\n  <<: *x\n" })
        {
            var r = Read(bad);
            Assert.False(r.Ok, bad);
            Assert.Contains(r.Errors, e => e.StartsWith("file: not readable", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void The_address_is_https_only_without_credentials_and_the_archive_address_follows_the_forge()
    {
        Assert.Equal("https://git.example.com/team/apps", SourceRules.NormalUrl(" https://Git.Example.com/team/apps.git/ "));
        foreach (var bad in new[] { "http://git.example.com/a", "https://user:pw@git.example.com/a", "https://localhost/a", "https://git.example.com:8443/a", "https://git.example.com/a?x=1", "ftp://x.example.com", "https://git.example.com/../a", "", "https://git.example.com/a b" })
            Assert.Null(SourceRules.NormalUrl(bad));
        Assert.Equal("https://github.com/o/r/archive/refs/heads/main.zip", SourceRules.ArchiveUrl("https://github.com/o/r", "main"));
        Assert.Equal("https://git.example.com/o/r/archive/feature/x.zip", SourceRules.ArchiveUrl("https://git.example.com/o/r", "feature/x"));
        Assert.Equal("https://gitlab.example.com/o/r/-/archive/main/r.zip", SourceRules.ArchiveUrl("https://gitlab.example.com/o/r", "main"));
        Assert.Equal("https://x.example.com/a.zip", SourceRules.ArchiveUrl("https://x.example.com/a.zip", "main"));
        Assert.True(SourceRules.IsFolder("") && SourceRules.IsFolder("apps/store") && !SourceRules.IsFolder("../x") && !SourceRules.IsFolder("/x"));
    }

    // ---- the fetch and its caps

    private static SourceFetcher Fetcher(FakeForge forge, FakeResolver? resolver = null) => new(forge, resolver ?? new FakeResolver(), Microsoft.Extensions.Logging.Abstractions.NullLogger<SourceFetcher>.Instance);

    [Fact]
    public async Task The_fetch_reads_the_three_layouts_and_takes_off_the_top_folder_of_the_archive()
    {
        var forge = new FakeForge();
        forge.Zip("https://git.example.com/t/a/archive/main.zip", ("a-main/apps/one/matos.yml", "x"), ("a-main/apps/two/matos.yml", "y"), ("a-main/apps/notes.yml", "x-matos:\n"), ("a-main/other/z.yml", "q"), ("a-main/apps/deep/er/matos.yml", "no"));
        var got = await Fetcher(forge).FetchAsync("https://git.example.com/t/a", "main", "apps", null, Ct);
        Assert.Null(got.Error);
        Assert.Equal(["notes.yml", "one/matos.yml", "two/matos.yml"], got.Files.Select(f => f.Path).Order().ToArray());
        Assert.Equal(["notes", "one", "two"], SourceFetcher.Entries(got.Files).Select(e => e.FallbackId).Order().ToArray());
        // one matos.yml at the root is the one entry; the rest is ignored
        var root = new[] { new SourceFile("matos.yml", "x", null), new SourceFile("other.yml", "x-matos:\n", null) };
        Assert.Single(SourceFetcher.Entries(root));
    }

    [Fact]
    public async Task The_caps_of_the_fetch_hold()
    {
        var forge = new FakeForge();
        var many = Enumerable.Range(0, SourceRules.MaxFiles + 1).Select(i => ($"f{i:000}.yml", "x-matos:\n")).ToArray();
        forge.Zip("https://git.example.com/t/many/archive/main.zip", many);
        Assert.Equal("too_many_files", (await Fetcher(forge).FetchAsync("https://git.example.com/t/many", "main", "", null, Ct)).Error);

        var big = new string('a', SourceRules.MaxFileBytes + 1);
        forge.Zip("https://git.example.com/t/big/archive/main.zip", ("big.yml", big), ("small.yml", "x-matos:\n"));
        var got = await Fetcher(forge).FetchAsync("https://git.example.com/t/big", "main", "", null, Ct);
        Assert.Equal("too_large", got.Files.Single(f => f.Path == "big.yml").Error);                // one file is the error of that file
        Assert.NotNull(got.Files.Single(f => f.Path == "small.yml").Text);

        var each = new string('b', SourceRules.MaxFileBytes - 10);
        forge.Zip("https://git.example.com/t/sum/archive/main.zip", Enumerable.Range(0, 11).Select(i => ($"s{i}.yml", each)).ToArray());
        Assert.Equal("too_large", (await Fetcher(forge).FetchAsync("https://git.example.com/t/sum", "main", "", null, Ct)).Error);      // 22 MB of files

        forge.Routes["https://git.example.com/t/huge/archive/main.zip"] = () => FakeForge.Ok(new byte[SourceRules.MaxTotalBytes + 1]);
        Assert.Equal("too_large", (await Fetcher(forge).FetchAsync("https://git.example.com/t/huge", "main", "", null, Ct)).Error);
        forge.Routes["https://git.example.com/t/junk/archive/main.zip"] = () => FakeForge.Ok("not a zip"u8.ToArray());
        Assert.Equal("not_an_archive", (await Fetcher(forge).FetchAsync("https://git.example.com/t/junk", "main", "", null, Ct)).Error);
        Assert.Equal("not_found", (await Fetcher(forge).FetchAsync("https://git.example.com/t/none", "main", "", null, Ct)).Error);
    }

    [Fact]
    public async Task A_redirect_must_be_https_and_the_token_goes_only_to_the_host_of_the_address()
    {
        var forge = new FakeForge();
        forge.Routes["https://git.example.com/t/a/archive/main.zip"] = () => new(HttpStatusCode.Found) { Headers = { Location = new Uri("https://cdn.example.net/blob/a.zip") } };
        forge.Zip("https://cdn.example.net/blob/a.zip", ("m.yml", "x-matos:\n"));
        var got = await Fetcher(forge).FetchAsync("https://git.example.com/t/a", "main", "", "tok-secret-1", Ct);
        Assert.Null(got.Error);
        Assert.Equal("Bearer tok-secret-1", forge.Requests[0].Auth);
        Assert.Equal("", forge.Requests[1].Auth);                                                       // the other host never sees the token
        forge.Routes["https://git.example.com/t/b/archive/main.zip"] = () => new(HttpStatusCode.Found) { Headers = { Location = new Uri("http://cdn.example.net/blob/a.zip") } };
        Assert.Equal("bad_redirect", (await Fetcher(forge).FetchAsync("https://git.example.com/t/b", "main", "", "tok-secret-1", Ct)).Error);
        forge.Routes["https://git.example.com/t/c/archive/main.zip"] = () => new(HttpStatusCode.Forbidden);
        Assert.Equal("unauthorized", (await Fetcher(forge).FetchAsync("https://git.example.com/t/c", "main", "", "tok-secret-1", Ct)).Error);
    }

    // ---- a github.com source with a folder: one listing, then only the candidate files

    private const string Api = "https://api.github.com/repos/example/apps/contents/catalog?ref=main";
    private const string Raw = "https://raw.githubusercontent.com/example/apps/main/catalog/";
    private const string Repo = "https://github.com/example/apps";

    private static string Listing(params (string Name, string Type, long Size, string? Url)[] items) => JsonSerializer.Serialize(items.Select(i => new Dictionary<string, object?>
        { ["name"] = i.Name, ["type"] = i.Type, ["size"] = i.Size, ["download_url"] = i.Url }));

    private static (string, string, long, string?) FileItem(string name, long size = 10) => (name, "file", size, Raw + name);

    private static void Json(FakeForge forge, string url, string json) => forge.Routes[url] = () => FakeForge.Ok(Encoding.UTF8.GetBytes(json));
    private static void RawText(FakeForge forge, string url, string text) => forge.Routes[url] = () => FakeForge.Ok(Encoding.UTF8.GetBytes(text));

    [Fact]
    public async Task A_github_folder_is_listed_once_and_only_its_candidate_files_are_read()
    {
        var forge = new FakeForge();
        Json(forge, Api, Listing(FileItem("one.yml"), FileItem("two.yaml"), FileItem("readme.md"), ("sub", "dir", 0, null), ("empty", "dir", 0, null), ("data.txt", "file", 5, Raw + "data.txt")));
        RawText(forge, Raw + "one.yml", "x-matos:\n");
        RawText(forge, Raw + "two.yaml", "services: {}\n");
        RawText(forge, Raw + "sub/matos.yml", "id: sub\n");                                            // "empty" has no matos.yml: 404, which is fine
        var got = await Fetcher(forge).FetchAsync(Repo, "main", "catalog", null, Ct);
        Assert.Null(got.Error);
        Assert.Equal(["one.yml", "sub/matos.yml", "two.yaml"], got.Files.Select(f => f.Path).ToArray());
        Assert.Equal("x-matos:\n", got.Files[0].Text);
        Assert.Equal(["one", "sub"], SourceFetcher.Entries(got.Files).Select(e => e.FallbackId).Order().ToArray());      // two.yaml carries no block
        Assert.Single(forge.Requests, r => r.Url.StartsWith("https://api.github.com/"));                  // one API call; no file goes through it
        Assert.DoesNotContain(forge.Requests, r => r.Url.Contains("/archive/"));
    }

    [Fact]
    public async Task A_listed_address_on_another_host_or_repository_is_refused()
    {
        foreach (var bad in new[] { "https://evil.example.com/example/apps/main/catalog/a.yml", "https://raw.githubusercontent.com/other/apps/main/catalog/a.yml", "http://raw.githubusercontent.com/example/apps/main/catalog/a.yml", "https://raw.githubusercontent.com.example.com/example/apps/a.yml", "https://u@raw.githubusercontent.com/example/apps/main/a.yml" })
        {
            var forge = new FakeForge();
            Json(forge, Api, Listing(("a.yml", "file", 10, bad)));
            RawText(forge, bad, "x-matos:\n");
            Assert.Equal("bad_listing", (await Fetcher(forge).FetchAsync(Repo, "main", "catalog", "tok-secret-1", Ct)).Error);
            Assert.Single(forge.Requests);                                                                // nothing beyond the listing was asked
        }
    }

    [Fact]
    public async Task The_token_goes_only_to_the_two_github_hosts_and_never_across_a_redirect()
    {
        var forge = new FakeForge();
        Json(forge, Api, Listing(FileItem("a.yml"), ("sub", "dir", 0, null), ("moved.yml", "file", 5, Raw + "moved.yml")));
        RawText(forge, Raw + "a.yml", "x-matos:\n");
        RawText(forge, Raw + "sub/matos.yml", "x\n");
        forge.Routes[Raw + "moved.yml"] = () => new(HttpStatusCode.Found) { Headers = { Location = new Uri("https://cdn.example.net/m.yml") } };
        RawText(forge, "https://cdn.example.net/m.yml", "x-matos:\n");
        var got = await Fetcher(forge).FetchAsync(Repo, "main", "catalog", "tok-secret-1", Ct);
        Assert.Null(got.Error);
        foreach (var (url, auth) in forge.Requests)
            Assert.Equal(new Uri(url).Host is "api.github.com" or "raw.githubusercontent.com" && url != "https://cdn.example.net/m.yml" ? "Bearer tok-secret-1" : "", auth);
        Assert.Equal("", forge.Requests.Single(r => r.Url.StartsWith("https://cdn.example.net/")).Auth);
        Assert.Equal("Bearer tok-secret-1", forge.Requests.Single(r => r.Url == Api).Auth);
        Assert.Equal("Bearer tok-secret-1", forge.Requests.First(r => r.Url == Raw + "a.yml").Auth);
        // a redirect of the listing itself does not carry it either
        var f2 = new FakeForge();
        f2.Routes[Api] = () => new(HttpStatusCode.MovedPermanently) { Headers = { Location = new Uri("https://api.github.com/repositories/1/contents/catalog?ref=main") } };
        Json(f2, "https://api.github.com/repositories/1/contents/catalog?ref=main", "[]");
        Assert.Null((await Fetcher(f2).FetchAsync(Repo, "main", "catalog", "tok-secret-1", Ct)).Error);
        Assert.Equal("Bearer tok-secret-1", f2.Requests[1].Auth);                                     // the same host again: it keeps the token
        // a redirect from the API to the raw host, or to anywhere else, does not
        var f4 = new FakeForge();
        f4.Routes[Api] = () => new(HttpStatusCode.Found) { Headers = { Location = new Uri(Raw + "x") } };
        Json(f4, Raw + "x", "[]");
        Assert.Null((await Fetcher(f4).FetchAsync(Repo, "main", "catalog", "tok-secret-1", Ct)).Error);
        Assert.Equal("", f4.Requests[1].Auth);
    }

    [Fact]
    public async Task The_caps_of_a_github_folder_count_what_is_listed_and_what_is_read()
    {
        // too many files
        var forge = new FakeForge();
        var many = Enumerable.Range(0, SourceRules.MaxFiles + 1).Select(i => FileItem($"f{i:000}.yml")).ToArray();
        Json(forge, Api, Listing(many));
        foreach (var m in many) RawText(forge, m.Item4!, "x-matos:\n");
        Assert.Equal("too_many_files", (await Fetcher(forge).FetchAsync(Repo, "main", "catalog", null, Ct)).Error);

        // a file over its cap by the listed size is not even asked for; by the bytes read it is cut
        forge = new FakeForge();
        Json(forge, Api, Listing(FileItem("listed.yml", SourceRules.MaxFileBytes + 1), FileItem("lies.yml", 10), FileItem("small.yml")));
        RawText(forge, Raw + "lies.yml", new string('a', SourceRules.MaxFileBytes + 1));
        RawText(forge, Raw + "small.yml", "x-matos:\n");
        var got = await Fetcher(forge).FetchAsync(Repo, "main", "catalog", null, Ct);
        Assert.Null(got.Error);
        Assert.Equal("too_large", got.Files.Single(f => f.Path == "listed.yml").Error);
        Assert.Equal("too_large", got.Files.Single(f => f.Path == "lies.yml").Error);
        Assert.NotNull(got.Files.Single(f => f.Path == "small.yml").Text);
        Assert.DoesNotContain(forge.Requests, r => r.Url == Raw + "listed.yml");

        // the total
        forge = new FakeForge();
        var each = new string('b', SourceRules.MaxFileBytes - 10);
        var items = Enumerable.Range(0, 11).Select(i => FileItem($"s{i}.yml", each.Length)).ToArray();
        Json(forge, Api, Listing(items));
        foreach (var i in items) RawText(forge, i.Item4!, each);
        Assert.Equal("too_large", (await Fetcher(forge).FetchAsync(Repo, "main", "catalog", null, Ct)).Error);
    }

    [Fact]
    public async Task Many_folders_without_a_file_are_fine_but_more_than_the_cap_of_probes_is_not()
    {
        var forge = new FakeForge();
        var dirs = Enumerable.Range(0, SourceRules.MaxFiles).Select(i => ($"d{i:000}", "dir", 0L, (string?)null)).ToArray();
        Json(forge, Api, Listing(dirs));                                                                  // none has a matos.yml: 404 each
        var got = await Fetcher(forge).FetchAsync(Repo, "main", "catalog", null, Ct);
        Assert.Null(got.Error);
        Assert.Empty(got.Files);
        Json(forge, Api, Listing([.. dirs, ("x", "dir", 0, null)]));
        Assert.Equal("too_many_files", (await Fetcher(forge).FetchAsync(Repo, "main", "catalog", null, Ct)).Error);
    }

    [Fact]
    public async Task Bytes_read_of_files_that_end_over_their_cap_count_toward_the_total()
    {
        var forge = new FakeForge();
        var items = Enumerable.Range(0, 12).Select(i => FileItem($"s{i}.yml", 0)).ToArray();           // the listing says 0
        Json(forge, Api, Listing(items));
        var body = Encoding.UTF8.GetBytes(new string('c', SourceRules.MaxFileBytes + 1000));
        foreach (var i in items) forge.Routes[i.Item4!] = () => new(HttpStatusCode.OK) { Content = new UnsizedContent(body) };      // no Content-Length: only the read can tell
        Assert.Equal("too_large", (await Fetcher(forge).FetchAsync(Repo, "main", "catalog", null, Ct)).Error);
        Assert.True(forge.Requests.Count < 13);                                                           // it stopped before the last files
    }

    [Theory]
    [InlineData("""[{"name":"a.yml","type":5,"size":1}]""")]
    [InlineData("""[{"name":7,"type":"file"}]""")]
    [InlineData("""[{"name":"a.yml","type":"file","size":"big","download_url":"https://raw.githubusercontent.com/example/apps/main/catalog/a.yml"}]""")]
    [InlineData("""[{"name":"a.yml","type":"file","size":1,"download_url":12}]""")]
    [InlineData("""[{"name":"a.yml","type":"file","size":1.5e30,"download_url":"https://raw.githubusercontent.com/example/apps/main/catalog/a.yml"}]""")]
    [InlineData("""[null, 3]""")]
    public async Task A_listing_with_fields_of_the_wrong_kind_is_a_bad_listing_not_an_exception(string json)
    {
        var forge = new FakeForge();
        Json(forge, Api, json);
        Assert.Equal("bad_listing", (await Fetcher(forge).FetchAsync(Repo, "main", "catalog", null, Ct)).Error);
    }

    [Fact]
    public async Task A_rate_limit_is_its_own_word_and_a_plain_refusal_stays_unauthorized()
    {
        var forge = new FakeForge();
        forge.Routes[Api] = () => new(HttpStatusCode.Forbidden) { Headers = { { "X-RateLimit-Remaining", "0" } } };
        Assert.Equal("rate_limited", (await Fetcher(forge).FetchAsync(Repo, "main", "catalog", null, Ct)).Error);
        forge.Routes[Api] = () => new(HttpStatusCode.TooManyRequests);
        Assert.Equal("rate_limited", (await Fetcher(forge).FetchAsync(Repo, "main", "catalog", null, Ct)).Error);
        forge.Routes[Api] = () => new(HttpStatusCode.Forbidden) { Headers = { RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(30)) } };
        Assert.Equal("rate_limited", (await Fetcher(forge).FetchAsync(Repo, "main", "catalog", null, Ct)).Error);
        forge.Routes[Api] = () => new(HttpStatusCode.Forbidden) { Headers = { { "X-RateLimit-Remaining", "57" } } };
        Assert.Equal("unauthorized", (await Fetcher(forge).FetchAsync(Repo, "main", "catalog", null, Ct)).Error);
    }

    [Fact]
    public async Task A_github_listing_that_is_no_folder_or_too_long_has_a_fixed_code_and_failures_keep_their_words()
    {
        var forge = new FakeForge();
        Json(forge, Api, """{"name":"catalog","type":"file","size":3,"download_url":null}""");
        Assert.Equal("bad_listing", (await Fetcher(forge).FetchAsync(Repo, "main", "catalog", null, Ct)).Error);
        Json(forge, Api, "not json");
        Assert.Equal("bad_listing", (await Fetcher(forge).FetchAsync(Repo, "main", "catalog", null, Ct)).Error);
        Json(forge, Api, "[" + string.Join(',', Enumerable.Repeat("{\"name\":\"d\",\"type\":\"dir\"}", 1001)) + "]");
        Assert.Equal("too_many_entries", (await Fetcher(forge).FetchAsync(Repo, "main", "catalog", null, Ct)).Error);
        Assert.Equal("not_found", (await Fetcher(new FakeForge()).FetchAsync(Repo, "main", "catalog", null, Ct)).Error);
        forge.Routes[Api] = () => new(HttpStatusCode.Forbidden);
        Assert.Equal("unauthorized", (await Fetcher(forge).FetchAsync(Repo, "main", "catalog", null, Ct)).Error);
        // a root file that is listed but gone is a failure of the fetch
        Json(forge, Api, Listing(FileItem("a.yml")));
        Assert.Equal("not_found", (await Fetcher(forge).FetchAsync(Repo, "main", "catalog", null, Ct)).Error);
        // a private address is refused before anything is sent
        var resolver = new FakeResolver();
        resolver.Hosts["api.github.com"] = ["10.0.0.5"];
        var f3 = new FakeForge();
        Assert.Equal("source_address_not_allowed", (await Fetcher(f3, resolver).FetchAsync(Repo, "main", "catalog", "tok-secret-1", Ct)).Error);
        Assert.Empty(f3.Requests);
    }

    [Fact]
    public async Task Another_host_or_no_folder_still_fetches_the_archive()
    {
        var forge = new FakeForge();
        forge.Zip("https://git.example.com/example/apps/archive/main.zip", ("apps-main/catalog/a.yml", "x-matos:\n"));
        var got = await Fetcher(forge).FetchAsync("https://git.example.com/example/apps", "main", "catalog", null, Ct);
        Assert.Equal(["a.yml"], got.Files.Select(f => f.Path).ToArray());
        forge.Zip("https://github.com/example/apps/archive/refs/heads/main.zip", ("apps-main/a.yml", "x-matos:\n"), ("apps-main/catalog/b.yml", "q"));
        Assert.Equal(["a.yml"], (await Fetcher(forge).FetchAsync(Repo, "main", "", null, Ct)).Files.Select(f => f.Path).ToArray());      // no folder: the archive
        Assert.DoesNotContain(forge.Requests, r => r.Url.StartsWith("https://api.github.com/"));
    }

    [Theory]
    [InlineData("127.0.0.1", false)] [InlineData("127.9.9.9", false)] [InlineData("::1", false)] [InlineData("0.0.0.0", false)] [InlineData("::", false)]
    [InlineData("10.1.2.3", false)] [InlineData("172.16.0.1", false)] [InlineData("172.31.255.1", false)] [InlineData("192.168.1.5", false)]
    [InlineData("169.254.169.254", false)] [InlineData("fe80::1", false)] [InlineData("fc00::5", false)] [InlineData("fd12::1", false)]
    [InlineData("100.64.0.1", false)] [InlineData("100.127.255.1", false)] [InlineData("224.0.0.1", false)] [InlineData("ff02::1", false)] [InlineData("::ffff:10.0.0.1", false)]
    [InlineData("172.32.0.1", true)] [InlineData("100.128.0.1", true)] [InlineData("192.0.2.10", true)] [InlineData("2001:db8::1", true)] [InlineData("8.8.8.8", true)]
    public void Only_public_addresses_are_allowed(string ip, bool allowed) => Assert.Equal(allowed, SourceAddresses.Allowed(System.Net.IPAddress.Parse(ip)));

    [Fact]
    public async Task A_host_that_resolves_to_a_local_or_private_address_is_refused_before_anything_is_sent_and_the_token_stays_home()
    {
        var forge = new FakeForge();
        forge.Zip("https://git.example.com/t/a/archive/main.zip", ("m.yml", "x-matos:\n"));
        var resolver = new FakeResolver();
        resolver.Hosts["git.example.com"] = ["127.0.0.1"];
        Assert.Equal("source_address_not_allowed", (await Fetcher(forge, resolver).FetchAsync("https://git.example.com/t/a", "main", "", "tok-secret-1", Ct)).Error);
        resolver.Hosts["git.example.com"] = ["192.0.2.10", "10.0.0.7"];                                  // one bad address among good ones refuses the name
        Assert.Equal("source_address_not_allowed", (await Fetcher(forge, resolver).FetchAsync("https://git.example.com/t/a", "main", "", null, Ct)).Error);
        Assert.Empty(forge.Requests);
        // a redirect to a host that resolves to a private address is refused, and the token went only to the first host
        resolver.Hosts["git.example.com"] = ["192.0.2.10"];
        resolver.Hosts["cdn.example.net"] = ["192.168.0.9"];
        forge.Routes["https://git.example.com/t/b/archive/main.zip"] = () => new(HttpStatusCode.Found) { Headers = { Location = new Uri("https://cdn.example.net/x.zip") } };
        Assert.Equal("source_address_not_allowed", (await Fetcher(forge, resolver).FetchAsync("https://git.example.com/t/b", "main", "", "tok-secret-1", Ct)).Error);
        Assert.Single(forge.Requests);
    }

    [Fact]
    public async Task Adding_a_source_on_a_private_host_is_refused_for_the_page_and_the_tool_alike()
    {
        await using var r = await Rig.StartAsync();
        r.Resolver.Hosts["forge.example.com"] = ["127.0.0.1"];
        var added = await r.Desk.AddAsync(r.Person, new SourceInput("Local", "https://forge.example.com/t/a", null, null, null), Ct);
        Assert.Equal("source_address_not_allowed", added.Error!.Code);
        var page = await r.Kit.Client.SendAsync(r.Kit.Post("/install/sources", r.Admin.Token, ("do", "add"), ("name", "Local"), ("url", "https://forge.example.com/t/a")), Ct);
        Assert.NotEqual(HttpStatusCode.Redirect, page.StatusCode);                                       // the form is shown again, not "added"
        Assert.NotEqual(HttpStatusCode.SeeOther, page.StatusCode);
        Assert.Equal(0L, await r.Kit.ScalarAsync("select count(*) from app_sources"));
        Assert.Empty(r.Forge.Requests);
    }

    // ---- the app: sources, listing, token, page

    private sealed class Rig : IAsyncDisposable
    {
        public required AppKit Kit;
        public required FakeCompose Compose;
        public required FakeEngine Engine;
        public required FakeForge Forge;
        public required CapturedLog Log;
        public required FakeResolver Resolver;
        public required (Guid Id, string Token) Admin, Owner;
        public SourceDesk Desk => Kit.App.Services.GetRequiredService<SourceDesk>();
        public Actor Person = new("person", "Test Admin", null);

        public static async Task<Rig> StartAsync(string? catalog = null)
        {
            var engine = new FakeEngine();
            var compose = new FakeCompose(engine);
            var forge = new FakeForge();
            var log = new CapturedLog();
            var resolver = new FakeResolver();
            compose.Config("{\"name\":\"x\",\"services\":{\"web\":{\"image\":\"registry.example.com/team/notes:1.0\"}}}");
            var kit = await AppKit.StartAsync(background: false, more: b =>
            {
                b.Configuration["DOCKER_CLI"] = compose.Cli;
                b.Configuration["DOCKER_SOCKET"] = engine.Path;
                b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
                if (catalog is not null) b.Configuration["DOCKER_CATALOG"] = catalog;
                b.Services.AddSingleton<IHttpClientFactory>(forge);
                b.Services.AddSingleton<ISourceResolver>(resolver);
                b.Logging.AddProvider(log);
            });
            return new Rig { Kit = kit, Compose = compose, Engine = engine, Forge = forge, Log = log, Resolver = resolver, Admin = await kit.AddPersonAsync("Test Admin", "admin"), Owner = await kit.AddPersonAsync("Test Owner", "owner") };
        }

        public async Task<(string Body, HttpStatusCode Status)> GetAsync(string url, string token)
        {
            var res = await Kit.Client.SendAsync(Kit.Get(url, token), Ct);
            return (await res.Content.ReadAsStringAsync(Ct), res.StatusCode);
        }

        public async Task<SourceList> ListAsync()
        {
            await using var tx = await SqlTx.BeginAsync(Kit.App.Services.GetRequiredService<Npgsql.NpgsqlDataSource>(), Ct);
            return await Kit.App.Services.GetRequiredService<SourceStore>().ListAsync(tx, Ct);
        }

        public async Task<List<ForeignEntry>> ListedAsync()
        {
            await using var tx = await SqlTx.BeginAsync(Kit.App.Services.GetRequiredService<Npgsql.NpgsqlDataSource>(), Ct);
            return await Kit.App.Services.GetRequiredService<SourceStore>().ListedAsync(tx, Ct);
        }

        public async ValueTask DisposeAsync() { await Kit.DisposeAsync(); Compose.Dispose(); await Engine.DisposeAsync(); }
    }

    private static string Entry(string id, string name = "N") => $"x-matos:\n  id: {id}\n  name: {name}\n  tagline: About {id}\nservices:\n  web:\n    image: registry.example.com/team/notes:1.0\n";

    [Fact]
    public async Task A_source_is_added_fetched_listed_with_the_first_added_winning_an_id_and_our_own_ids_refused()
    {
        await using var r = await Rig.StartAsync();
        r.Forge.Zip("https://git.example.com/t/one/archive/main.zip", ("one-main/notes.yml", Entry("notes", "Notes")), ("one-main/ai.yml", Entry("ai")), ("one-main/bad.yml", "x-matos:\n  name: B\n  role: proxy\n"), ("one-main/readme.yml", "a: 1\n"));
        r.Forge.Zip("https://git.example.com/t/two/archive/main.zip", ("matos.yml", Entry("notes", "Other notes")));
        var one = await r.Desk.AddAsync(r.Person, new SourceInput("First", "https://git.example.com/t/one", null, null, null), Ct);
        Assert.True(one.Ok, one.Error?.Code);
        Assert.Equal(("ok", 3, 1), (one.Value.State, one.Value.Entries, one.Value.Listed));
        var two = await r.Desk.AddAsync(r.Person, new SourceInput("Second", "https://git.example.com/t/two", null, null, null), Ct);
        Assert.Equal(("ok", 1, 0), (two.Value.State, two.Value.Entries, two.Value.Listed));

        var list = await r.ListAsync();
        Assert.Contains(list.Entries, e => e.Source == "First" && e.Path == "ai.yml" && e.Error!.Contains("an id of our own catalog", StringComparison.Ordinal));
        Assert.Contains(list.Entries, e => e.Path == "bad.yml" && e.State == "error" && e.Error!.Contains("engine roles are refused", StringComparison.Ordinal));
        Assert.Contains(list.Entries, e => e.Source == "Second" && e.State == "error" && e.Error!.Contains("First", StringComparison.Ordinal));
        Assert.DoesNotContain(list.Entries, e => e.Path == "readme.yml");                               // no block: not an entry

        // a duplicate place or name is refused; a fetch that fails keeps the entries of the good one
        Assert.Equal("source_exists", (await r.Desk.AddAsync(r.Person, new SourceInput("first", "https://git.example.com/t/three", null, null, null), Ct)).Error!.Code);
        r.Forge.Routes.Remove("https://git.example.com/t/one/archive/main.zip");
        var again = await r.Desk.FetchAsync(one.Value.Id, Ct);
        Assert.Equal(("error", "not_found"), (again.Value.State, again.Value.Error));
        Assert.Equal(1, (await r.Desk.FindAsync(one.Value.Id, Ct))!.Listed);
        // removing a source removes its entries; none installed from it, so no confirm
        Assert.True((await r.Desk.RemoveAsync(r.Person, one.Value.Id, false, Ct)).Ok);
        Assert.Equal(0L, await r.Kit.ScalarAsync($"select count(*) from app_source_entries where source_id = '{one.Value.Id}'"));
    }

    // ---- images (decision 197)

    public static byte[] Png(int total = 64) { var b = new byte[total]; new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(b, 0); b[^1] = 7; return b; }
    public static byte[] Jpeg() => [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, 0x4A, 0x46, 0x49, 0x46, 0];
    public static byte[] Webp() => [.. "RIFF"u8.ToArray(), 0x20, 0, 0, 0, .. "WEBPVP8 "u8.ToArray(), 1, 2, 3, 4];

    [Fact]
    public void Only_png_webp_and_jpeg_of_at_most_256_KB_are_kept_by_their_first_bytes()
    {
        Assert.Equal("image/png", SourceImages.Sniff(Png()));
        Assert.Equal("image/jpeg", SourceImages.Sniff(Jpeg()));
        Assert.Equal("image/webp", SourceImages.Sniff(Webp()));
        foreach (var refused in new[]
        {
            "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>"u8.ToArray(),
            "<?xml version=\"1.0\"?><svg/>"u8.ToArray(),
            "GIF89a"u8.ToArray(),
            "<!doctype html><html><body>hi</body></html>"u8.ToArray(),
            "this is text that is only named icon.png"u8.ToArray(),
            "RIFF\0\0\0\0WAVEfmt "u8.ToArray(),
            new byte[] { 0x89, 0x50, 0x4E, 0x47 },     // a signature that stops short
            Array.Empty<byte>(),
        })
        {
            Assert.Null(SourceImages.Sniff(refused));
            Assert.Equal("not_an_image", SourceImages.Accept("shot", 0, refused, null).Refusal);       // an SVG is only ever an icon, drawn to a WebP (decision 217)
        }
        Assert.NotNull(SourceImages.Accept("icon", 0, Png(SourceImages.MaxBytes), null).Asset);                     // exactly 256 KB
        Assert.Equal("too_large", SourceImages.Accept("icon", 0, Png(SourceImages.MaxBytes + 1), null).Refusal);
        var ok = SourceImages.Accept("shot", 2, Png(), "A caption").Asset!;
        Assert.Equal((SourceImages.Shot, 2, "image/png", "A caption"), (ok.Kind, ok.Index, ok.ContentType, ok.Caption));
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Png())), ok.Sha256);
    }

    [Theory]
    [InlineData("../up.png")]
    [InlineData("shots/../../up.png")]
    [InlineData("/etc/passwd")]
    [InlineData("a\\b.png")]
    [InlineData("c:evil.png")]
    public void A_relative_image_path_with_dots_or_a_leading_slash_is_refused_by_the_parser_and_again_where_it_is_read(string src)
    {
        Assert.False(Read($"x-matos:\n  name: A\n  icon: {src}\nservices:\n  web:\n    image: x/y:1\n", "a").Ok);
        Assert.False(Read($"x-matos:\n  name: A\n  screenshots:\n    - src: {src}\nservices:\n  web:\n    image: x/y:1\n", "a").Ok);
        Assert.Null(SourceImages.Resolve("app/matos.yml", src));
        Assert.Null(SourceImages.Resolve("matos.yml", src));
    }

    [Fact]
    public void A_relative_image_is_a_file_next_to_the_entry_file()
    {
        Assert.Equal("shots/a.png", SourceImages.Resolve("notes.yml", "shots/a.png"));
        Assert.Equal("notes/shots/a.png", SourceImages.Resolve("notes/matos.yml", "shots/a.png"));
        Assert.Null(SourceImages.Resolve("notes/matos.yml", "shots//a.png"));
    }

    private const string ImgBlock = "  category: office\n  homepage: https://example.com/notes\n";

    private static string ImageEntry(string id, string lines) =>
        $"x-matos:\n  id: {id}\n  name: N\n{ImgBlock}{lines}services:\n  web:\n    image: registry.example.com/team/notes:1.0\n";

    private static async Task<List<(string Kind, int Index, string Type, string Sha, int Length, string? Caption)>> AssetsOfAsync(Rig r)
    {
        await using var tx = await SqlTx.BeginAsync(r.Kit.App.Services.GetRequiredService<Npgsql.NpgsqlDataSource>(), Ct);
        return await tx.QueryAsync("select kind, idx, content_type, sha256, octet_length(bytes), caption from app_source_assets order by kind, idx", x => (x.GetString(0), x.GetInt32(1), x.GetString(2), x.GetString(3), x.GetInt32(4), x.IsDBNull(5) ? null : x.GetString(5)), Ct);
    }

    [Fact]
    public async Task A_fetch_keeps_the_good_images_names_the_refused_ones_on_the_entry_and_replaces_them_at_the_next_fetch()
    {
        await using var r = await Rig.StartAsync();
        var url = "https://git.example.com/t/img/archive/main.zip";
        var text = ImageEntry("notes", "  icon: icon.png\n  screenshots:\n    - src: shots/a.png\n      caption: The list\n    - src: shots/b.svg\n    - src: shots/c.png\n    - src: https://img.example.com/d.webp\n    - src: shots/big.png\n    - src: shots/none.png\n    - src: shots/seven.png\n");
        r.Forge.ZipBytes(url, ("notes.yml", Encoding.UTF8.GetBytes(text)), ("icon.png", Png(100)), ("shots/a.png", Png()), ("shots/b.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8.ToArray()),
            ("shots/c.png", "just text"u8.ToArray()), ("shots/big.png", Png(SourceImages.MaxBytes + 1)), ("shots/seven.png", Jpeg()));
        r.Forge.Routes["https://img.example.com/d.webp"] = () => FakeForge.Ok(Webp());
        var added = await r.Desk.AddAsync(r.Person, new SourceInput("Img", "https://git.example.com/t/img", null, null, "tok-secret-9"), Ct);
        Assert.True(added.Ok, added.Error?.Code);
        Assert.Equal(("ok", 1, 1), (added.Value.State, added.Value.Entries, added.Value.Listed));          // the entry stays listed

        var kept = await AssetsOfAsync(r);
        Assert.Equal([("icon", 0, "image/png"), ("shot", 0, "image/png"), ("shot", 1, "image/webp")], kept.Select(a => (a.Kind, a.Index, a.Type)).ToArray());
        Assert.Equal("The list", kept.Single(a => a.Kind == "shot" && a.Index == 0).Caption);
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Png(100))), kept.Single(a => a.Kind == "icon").Sha);
        Assert.Equal(100, kept.Single(a => a.Kind == "icon").Length);
        var note = (await r.ListAsync()).Entries.Single().Error!;
        foreach (var word in new[] { "screenshot 2 refused (not_an_image)", "screenshot 3 refused (not_an_image)", "screenshot 5 refused (too_large)", "screenshot 6 refused (not_found)" }) Assert.Contains(word, note);
        Assert.StartsWith("images:", note);

        // the token went to the forge's host only: the image on another host asked with none
        Assert.Contains(r.Forge.Requests, q => q.Url == "https://img.example.com/d.webp" && q.Auth == "");
        Assert.DoesNotContain(r.Forge.Requests, q => q.Url.StartsWith("https://img.example.com", StringComparison.Ordinal) && q.Auth != "");
        Assert.DoesNotContain(r.Log.Lines, l => l.Contains("tok-secret-9", StringComparison.Ordinal));
        // the shots beyond six are not even asked for
        Assert.DoesNotContain(r.Forge.Requests, q => q.Url.Contains("seven", StringComparison.Ordinal));

        // listing asks nobody
        var asked = r.Forge.Requests.Count;
        var listed = await r.ListedAsync();
        Assert.Equal(asked, r.Forge.Requests.Count);
        var one = listed.Single();
        Assert.True(one.HasIcon);
        Assert.Equal([(0, "The list"), (1, (string?)null)], one.Shots!.Select(x => (x.Index, x.Caption)).ToArray());

        // the next fetch replaces them: a file without an icon any more has none
        r.Forge.ZipBytes(url, ("notes.yml", Encoding.UTF8.GetBytes(ImageEntry("notes", "  screenshots:\n    - src: shots/a.png\n"))), ("shots/a.png", Jpeg()));
        Assert.True((await r.Desk.FetchAsync(added.Value.Id, Ct)).Ok);
        Assert.Equal([("shot", 0, "image/jpeg")], (await AssetsOfAsync(r)).Select(a => (a.Kind, a.Index, a.Type)).ToArray());
        // removing the source removes its images
        Assert.True((await r.Desk.RemoveAsync(r.Person, added.Value.Id, false, Ct)).Ok);
        Assert.Empty(await AssetsOfAsync(r));
    }

    [Fact]
    public async Task An_entry_of_a_github_folder_reads_its_images_from_the_raw_address_with_the_token_to_github_only()
    {
        await using var r = await Rig.StartAsync();
        Json(r.Forge, Api, Listing(("sub", "dir", 0, null)));
        RawText(r.Forge, Raw + "sub/matos.yml", ImageEntry("gh", "  icon: icon.png\n  screenshots:\n    - src: https://img.example.com/s.png\n"));
        r.Forge.Routes[Raw + "sub/icon.png"] = () => FakeForge.Ok(Png(20));
        r.Forge.Routes["https://img.example.com/s.png"] = () => FakeForge.Ok(Png(30));
        var added = await r.Desk.AddAsync(r.Person, new SourceInput("Gh", Repo, null, "catalog", "tok-gh-1"), Ct);
        Assert.True(added.Ok, added.Error?.Code);
        Assert.Equal(["icon", "shot"], (await AssetsOfAsync(r)).Select(a => a.Kind).ToArray());
        Assert.Contains(r.Forge.Requests, q => q.Url == Raw + "sub/icon.png" && q.Auth == "Bearer tok-gh-1");
        Assert.Contains(r.Forge.Requests, q => q.Url == "https://img.example.com/s.png" && q.Auth == "");
    }

    [Fact]
    public async Task An_image_address_that_resolves_to_a_private_host_is_refused_and_asked_for_nothing()
    {
        await using var r = await Rig.StartAsync();
        r.Resolver.Hosts["intranet.example.com"] = ["10.0.0.5"];
        r.Forge.ZipBytes("https://git.example.com/t/p/archive/main.zip", ("notes.yml", Encoding.UTF8.GetBytes(ImageEntry("notes", "  icon: https://intranet.example.com/i.png\n"))));
        var added = await r.Desk.AddAsync(r.Person, new SourceInput("P", "https://git.example.com/t/p", null, null, null), Ct);
        Assert.Equal(("ok", 1), (added.Value.State, added.Value.Listed));
        Assert.Empty(await AssetsOfAsync(r));
        Assert.Contains("icon refused (source_address_not_allowed)", (await r.ListAsync()).Entries.Single().Error);
        Assert.DoesNotContain(r.Forge.Requests, q => q.Url.Contains("intranet", StringComparison.Ordinal));
    }

    // ---- the store's doors for the images and the list (decision 197)

    private static async Task<string> KeyAsync(Rig r, string origin, string scope)
    {
        var key = Base.Accounts.ConnectRules.NewKey();
        await using var tx = await SqlTx.BeginAsync(r.Kit.App.Services.GetRequiredService<Npgsql.NpgsqlDataSource>(), Ct);
        await tx.ExecAsync("insert into connected_apps (id, origin, name, return_uri, scopes, key_hash, linked_at) values ($1, $2, 'Store', $3, array[$4], $5, now())", Ct, Guid.NewGuid(), origin, origin + "/back", scope, Base.Accounts.ConnectRules.Hash(key));
        await tx.CommitAsync(Ct);
        return key;
    }

    private static HttpRequestMessage Ask(string url, string? key, string? ifNoneMatch = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (key is not null) request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
        if (ifNoneMatch is not null) request.Headers.TryAddWithoutValidation("If-None-Match", ifNoneMatch);
        return request;
    }

    private static string Detailed(string id, string extra) =>
        $"x-matos:\n  id: {id}\n  name: {id}\n{extra}services:\n  web:\n    image: registry.example.com/team/notes:1.0\n";

    private static async Task<Rig> StockedAsync()
    {
        var r = await Rig.StartAsync();
        var notes = Detailed("notes", "  category: office\n  homepage: https://example.com/notes\n  icon: icon.png\n  screenshots:\n    - src: a.jpg\n      caption: The list\n    - src: b.png\n  ui:\n    service: web\n    port: 8080\n    path: /app/start\n");
        r.Forge.ZipBytes("https://git.example.com/t/st/archive/main.zip", ("notes.yml", Encoding.UTF8.GetBytes(notes)), ("bare.yml", Encoding.UTF8.GetBytes(Detailed("bare", ""))), ("odd.yml", Encoding.UTF8.GetBytes(Detailed("odd", "  category: tools\n  homepage: https://example.com/odd\n  ui:\n    service: web\n    port: 80\n    path: /fine\n"))),
            ("icon.png", Png(50)), ("a.jpg", Jpeg()), ("b.png", Png(60)));
        Assert.True((await r.Desk.AddAsync(r.Person, new SourceInput("St", "https://git.example.com/t/st", null, null, null), Ct)).Ok);
        // what a fetch can never produce, put into the stored rows: a homepage that is not https, a start path that the parser's check refuses
        await using var tx = await SqlTx.BeginAsync(r.Kit.App.Services.GetRequiredService<Npgsql.NpgsqlDataSource>(), Ct);
        await tx.ExecAsync("update app_source_entries set homepage = 'http://example.com/odd', fields = jsonb_set(fields, '{ui,path}', '\"//evil.example.com/x\"') where app_id = 'odd'", Ct);
        await tx.CommitAsync(Ct);
        return r;
    }

    [Fact]
    public async Task The_image_doors_need_the_store_key_with_the_scope_and_serve_the_stored_bytes_with_their_headers()
    {
        await using var r = await StockedAsync();
        var store = await KeyAsync(r, "https://store.example.com", "install");
        var other = await KeyAsync(r, "https://hub.example.com", "apps.read");
        var asked = r.Forge.Requests.Count;
        foreach (var url in new[] { "/api/install/v1/apps/notes/icon", "/api/install/v1/apps/notes/screenshots/0" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await r.Kit.Client.SendAsync(Ask(url, null), Ct)).StatusCode);                  // no key
            Assert.Equal(HttpStatusCode.Unauthorized, (await r.Kit.Client.SendAsync(Ask(url, "cak_wrong"), Ct)).StatusCode);          // a key that is none
            Assert.Equal(HttpStatusCode.Unauthorized, (await r.Kit.Client.SendAsync(Ask(url, other), Ct)).StatusCode);                // a key of another scope
        }
        var icon = await r.Kit.Client.SendAsync(Ask("/api/install/v1/apps/notes/icon", store), Ct);
        Assert.Equal(HttpStatusCode.OK, icon.StatusCode);
        Assert.Equal(Png(50), await icon.Content.ReadAsByteArrayAsync(Ct));
        Assert.Equal("image/png", icon.Content.Headers.ContentType!.MediaType);
        Assert.Equal("nosniff", icon.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("default-src 'none'; sandbox", icon.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal((true, TimeSpan.FromHours(1)), (icon.Headers.CacheControl!.Private, icon.Headers.CacheControl.MaxAge));
        var etag = "\"" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Png(50))) + "\"";
        Assert.Equal(etag, icon.Headers.ETag!.Tag);
        var shot = await r.Kit.Client.SendAsync(Ask("/api/install/v1/apps/notes/screenshots/0", store), Ct);
        Assert.Equal("image/jpeg", shot.Content.Headers.ContentType!.MediaType);
        Assert.Equal(Jpeg(), await shot.Content.ReadAsByteArrayAsync(Ct));
        Assert.Equal(Png(60), await (await r.Kit.Client.SendAsync(Ask("/api/install/v1/apps/notes/screenshots/1", store), Ct)).Content.ReadAsByteArrayAsync(Ct));
        Assert.Equal(HttpStatusCode.NotModified, (await r.Kit.Client.SendAsync(Ask("/api/install/v1/apps/notes/icon", store, etag), Ct)).StatusCode);
        // none: an entry without images, a number past the last, a number that is none, an id that is none, our own kind of name that is not an entry
        foreach (var url in new[] { "/api/install/v1/apps/bare/icon", "/api/install/v1/apps/bare/screenshots/0", "/api/install/v1/apps/notes/screenshots/2", "/api/install/v1/apps/notes/screenshots/9", "/api/install/v1/apps/notes/screenshots/-1",
            "/api/install/v1/apps/notes/screenshots/x", "/api/install/v1/apps/ghost/icon", "/api/install/v1/apps/Bad_Id/icon" })
            Assert.Equal(HttpStatusCode.NotFound, (await r.Kit.Client.SendAsync(Ask(url, store), Ct)).StatusCode);
        Assert.Equal(asked, r.Forge.Requests.Count);                                                                                  // the doors never ask a foreign address
    }

    [Fact]
    public async Task The_list_of_the_store_carries_the_images_category_homepage_and_path_of_a_foreign_entry_and_leaves_out_what_it_has_not()
    {
        await using var r = await StockedAsync();
        var store = await KeyAsync(r, "https://store.example.com", "install");
        var res = await r.Kit.Client.SendAsync(Ask("/api/install/v1/apps", store), Ct);
        var body = await res.Content.ReadAsStringAsync(Ct);
        Assert.True(res.StatusCode == HttpStatusCode.OK, res.StatusCode + " " + body);
        var apps = JsonDocument.Parse(body).RootElement.GetProperty("apps").EnumerateArray().ToDictionary(a => a.GetProperty("id").GetString()!);

        var notes = apps["notes"];
        Assert.Equal("/api/install/v1/apps/notes/icon", notes.GetProperty("iconUrl").GetString());
        var shots = notes.GetProperty("screenshots").EnumerateArray().ToList();
        Assert.Equal(["/api/install/v1/apps/notes/screenshots/0", "/api/install/v1/apps/notes/screenshots/1"], shots.Select(x => x.GetProperty("url").GetString()).ToArray());
        Assert.Equal("The list", shots[0].GetProperty("caption").GetString());
        Assert.False(shots[1].TryGetProperty("caption", out _));
        Assert.Equal(("office", "https://example.com/notes", "/app/start"), (notes.GetProperty("category").GetString(), notes.GetProperty("homepage").GetString(), notes.GetProperty("path").GetString()));

        string[] fields = ["iconUrl", "screenshots", "category", "homepage", "path"];
        foreach (var f in fields) Assert.False(apps["bare"].TryGetProperty(f, out _), f);                                              // nothing to say: nothing written
        var odd = apps["odd"];
        Assert.False(odd.TryGetProperty("homepage", out _));                                                                           // http is refused
        Assert.False(odd.TryGetProperty("path", out _));                                                                               // a path the parser refuses
        Assert.Equal("tools", odd.GetProperty("category").GetString());
        // the door paths are all the store gets: no foreign address is in the list
        Assert.DoesNotContain("img.example.com", body);
        Assert.DoesNotContain("icon.png", body);
        foreach (var other in apps.Values.Where(a => !a.TryGetProperty("foreign", out _))) foreach (var f in fields) Assert.False(other.TryGetProperty(f, out _));
    }

    [Fact]
    public async Task The_list_of_the_store_carries_what_an_app_page_needs_for_our_own_apps_and_the_source_of_a_foreign_one()
    {
        var dir = Directory.CreateTempSubdirectory("store-page").FullName;
        try
        {
            var file = Path.Combine(dir, "catalog.json");
            File.WriteAllText(file, "{\"apps\":[{\"id\":\"todo\",\"added_at\":\"2026-12-01T00:00:00Z\",\"updated_at\":\"2026-12-02T00:00:00Z\",\"store\":{\"description\":{\"de\":\"Listen\",\"en\":\"Lists\"},\"releaseNotes\":\"One\\nTwo\",\"features\":[\"Fast\",{\"en\":\"Small\"}],\"category\":\"office\",\"homepage\":\"https://example.com/todo\"},"
                + "\"install\":{\"label\":\"Todo\",\"image\":\"ghcr.io/juloc/todo\",\"compose\":\"services:\\n  todo:\\n    image: {{image}}\\n\",\"service\":\"todo\",\"port\":8080},\"versions\":[{\"version\":\"0.1.0\",\"fingerprint\":\"sha256:" + new string('a', 64) + "\"}]}]}");
            await using var r = await Rig.StartAsync(file);
            var (icon, _) = SourceImages.Accept(SourceImages.Icon, 0, Png(40), null);
            var (shot, _) = SourceImages.Accept(SourceImages.Shot, 0, Jpeg(), "The list");
            await r.Kit.App.Services.GetRequiredService<CatalogPictures>().SaveAsync(new Dictionary<string, IReadOnlyList<NewAsset>> { ["todo"] = [icon!, shot!] }, Ct);
            r.Forge.Zip("https://git.example.com/t/src/archive/main.zip", ("notes.yml", Detailed("notes", "  description: A foreign one\n")));
            Assert.True((await r.Desk.AddAsync(r.Person, new SourceInput("Src", "https://git.example.com/t/src", null, null, null), Ct)).Ok);
            var store = await KeyAsync(r, "https://store.example.com", "install");

            var body = await (await r.Kit.Client.SendAsync(Ask("/api/install/v1/apps", store), Ct)).Content.ReadAsStringAsync(Ct);
            var apps = JsonDocument.Parse(body).RootElement.GetProperty("apps").EnumerateArray().ToDictionary(a => a.GetProperty("id").GetString()!);
            var todo = apps["todo"];
            Assert.Equal(("Listen", "Lists"), (todo.GetProperty("description").GetProperty("de").GetString(), todo.GetProperty("description").GetProperty("en").GetString()));
            Assert.Equal("One\nTwo", todo.GetProperty("releaseNotes").GetString());
            Assert.Equal("Fast", todo.GetProperty("features")[0].GetString());
            Assert.Equal("Small", todo.GetProperty("features")[1].GetProperty("en").GetString());
            Assert.Equal(("office", "https://example.com/todo"), (todo.GetProperty("category").GetString(), todo.GetProperty("homepage").GetString()));
            Assert.Equal(("2026-12-01T00:00:00Z", "2026-12-02T00:00:00Z"), (todo.GetProperty("addedAt").GetString(), todo.GetProperty("updatedAt").GetString()));
            Assert.Equal("/api/install/v1/apps/todo/icon", todo.GetProperty("iconUrl").GetString());
            Assert.Equal("The list", todo.GetProperty("screenshots")[0].GetProperty("caption").GetString());
            Assert.False(todo.TryGetProperty("sourceUrl", out _));
            Assert.Equal("https://git.example.com/t/src", apps["notes"].GetProperty("sourceUrl").GetString());
            Assert.Equal("A foreign one", apps["notes"].GetProperty("description").GetString());
            Assert.False(apps["notes"].TryGetProperty("addedAt", out _));

            var served = await r.Kit.Client.SendAsync(Ask("/api/install/v1/apps/todo/screenshots/0", store), Ct);
            Assert.Equal(Jpeg(), await served.Content.ReadAsByteArrayAsync(Ct));
        }
        finally { Directory.Delete(dir, true); }
    }

    // ---- the path suffix in the repository (decision 217)

    [Fact]
    public void A_reference_is_found_by_its_path_suffix_only_when_that_is_one_file()
    {
        string[] files = ["src/Y/wwwroot/img/apps/notes.svg", "src/Y/wwwroot/img/store/notes/1.webp", "docs/img/store/notes/2.webp", "a/b/img/store/notes/2.webp", "one/pic.png", "two/pic.png", "src/img/pic2.png", "other/pic2.png",
            "x/img/eq.png", "y/img/eq.png", "root.png", "lone/a b.png"];
        Assert.Equal("src/Y/wwwroot/img/apps/notes.svg", SourceImages.FindBySuffix(files, "img/apps/notes.svg"));
        Assert.Equal("src/Y/wwwroot/img/store/notes/1.webp", SourceImages.FindBySuffix(files, "img/store/notes/1.webp"));
        Assert.Equal("a/b/img/store/notes/2.webp", SourceImages.FindBySuffix(files, "img/store/notes/2.webp"));         // of several the shortest below an img folder
        Assert.Null(SourceImages.FindBySuffix(files, "pic.png"));                                                          // several, none below img
        Assert.Equal("src/img/pic2.png", SourceImages.FindBySuffix(files, "pic2.png"));                                 // several, one below img
        Assert.Null(SourceImages.FindBySuffix(files, "eq.png"));                                                           // two of the same length
        Assert.Equal("root.png", SourceImages.FindBySuffix(files, "root.png"));
        Assert.Null(SourceImages.FindBySuffix(files, "ic.png"));                                                           // a whole name, never a part of one
        Assert.Null(SourceImages.FindBySuffix(files, "../root.png"));
        Assert.Null(SourceImages.FindBySuffix(files, "/root.png"));
    }

    [Fact]
    public async Task A_picture_that_is_not_beside_the_entry_is_looked_up_in_the_repository_with_one_listing()
    {
        await using var r = await Rig.StartAsync();
        const string tree = "https://api.github.com/repos/example/apps/git/trees/main?recursive=1";
        var repoRaw = Raw[..Raw.LastIndexOf("catalog/", StringComparison.Ordinal)];
        Json(r.Forge, Api, Listing(("sub", "dir", 0, null)));
        RawText(r.Forge, Raw + "sub/matos.yml", ImageEntry("gh", "  icon: img/apps/gh.svg\n  screenshots:\n    - src: img/store/gh/1.webp\n    - src: img/store/gh/2.webp\n"));
        Json(r.Forge, tree, "{\"tree\":[{\"path\":\"src/Y/wwwroot/img/apps/gh.svg\",\"type\":\"blob\",\"mode\":\"100644\"},{\"path\":\"src/Y/wwwroot/img/store/gh/1.webp\",\"type\":\"blob\",\"mode\":\"100644\"},"
            + "{\"path\":\"src/Y/wwwroot/img/store/gh/2.webp\",\"type\":\"blob\",\"mode\":\"120000\"}],\"truncated\":false}");
        r.Forge.Routes[repoRaw + "src/Y/wwwroot/img/apps/gh.svg"] = () => FakeForge.Ok("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 8 8\"><circle cx=\"4\" cy=\"4\" r=\"4\"/></svg>"u8.ToArray());
        r.Forge.Routes[repoRaw + "src/Y/wwwroot/img/store/gh/1.webp"] = () => FakeForge.Ok(Webp());
        var added = await r.Desk.AddAsync(r.Person, new SourceInput("Gh", Repo, null, "catalog", "tok-gh-1"), Ct);
        Assert.True(added.Ok, added.Error?.Code);
        Assert.Equal([("icon", "image/webp"), ("shot", "image/webp")], (await AssetsOfAsync(r)).Select(a => (a.Kind, a.Type)).ToArray());
        Assert.Single(r.Forge.Requests, q => q.Url == tree);
        Assert.Contains("screenshot 2 refused (not_found)", (await r.ListAsync()).Entries.Single().Error);                 // a link in the repository is no file

        // the archive that is already held is its own listing
        r.Forge.ZipBytes("https://git.example.com/t/live/archive/main.zip", ("live-main/src/X/Catalog/apps/notes.yml", Encoding.UTF8.GetBytes(ImageEntry("zipped", "  icon: img/apps/zipped.png\n"))),
            ("live-main/src/Y/wwwroot/img/apps/zipped.png", Png(70)));
        var zip = await r.Desk.AddAsync(r.Person, new SourceInput("Live", "https://git.example.com/t/live", null, "src/X/Catalog/apps", null), Ct);
        Assert.True(zip.Ok, zip.Error?.Code);
        Assert.Contains(await AssetsOfAsync(r), a => a.Kind == "icon" && a.Length == 70);
    }

    // ---- review fixes: embedded IPv4, the proxy, a corrupt archive entry, request amplification

    [Theory]
    [InlineData("::c000:201", false)]                       // ::/96, IPv4-compatible
    [InlineData("::808:808", false)]
    [InlineData("::ffff:10.0.0.1", false)]                  // mapped: the IPv4 list applies
    [InlineData("::ffff:127.0.0.1", false)]
    [InlineData("::ffff:8.8.8.8", true)]
    [InlineData("64:ff9b::a00:1", false)]                   // NAT64 (10.0.0.1)
    [InlineData("64:ff9b::808:808", false)]                 // refused whole, public embedded or not
    [InlineData("64:ff9b:1::1", false)]
    [InlineData("2002:a00:1::1", false)]                    // 6to4 of 10.0.0.1
    [InlineData("2002:7f00:1::", false)]                    // of 127.0.0.1
    [InlineData("2002:c000:1::1", false)]                   // of 192.0.0.1
    [InlineData("2002:808:808::1", true)]                   // of 8.8.8.8: public
    [InlineData("2001:0:4136:e378:8000:63bf:3fff:fdd2", false)]   // Teredo
    [InlineData("2001:db8::1", true)]
    [InlineData("2606:4700::1111", true)]
    [InlineData("192.0.0.1", false)]
    [InlineData("192.0.0.170", false)]
    [InlineData("192.0.1.1", true)]
    [InlineData("192.0.2.10", true)]
    [InlineData("198.18.0.1", false)]
    [InlineData("198.19.255.254", false)]
    [InlineData("198.17.255.255", true)]
    [InlineData("198.20.0.1", true)]
    public void Embedded_private_IPv4_in_IPv6_and_the_reserved_IPv4_ranges_are_refused(string ip, bool allowed) => Assert.Equal(allowed, SourceAddresses.Allowed(System.Net.IPAddress.Parse(ip)));

    [Fact]
    public void The_handler_of_the_fetches_uses_no_proxy_and_follows_no_redirect()
    {
        var handler = Assert.IsType<SocketsHttpHandler>(SourceAddresses.Handler(new FakeResolver()));
        Assert.False(handler.UseProxy);
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseCookies);
        Assert.Null(handler.Proxy);
    }

    private static byte[] Patched(byte[] zip, string name, Action<byte[], int, int> patch)
    {
        // finds the local header (PK 03 04) and the central entry (PK 01 02) of a name and lets the test change them
        var copy = (byte[])zip.Clone();
        var key = Encoding.ASCII.GetBytes(name);
        for (var i = 0; i + 46 + key.Length < copy.Length; i++)
        {
            if (copy[i] == 0x50 && copy[i + 1] == 0x4B && copy[i + 2] == 0x01 && copy[i + 3] == 0x02 && copy.AsSpan(i + 46, key.Length).SequenceEqual(key)) patch(copy, i, -1);
            if (copy[i] == 0x50 && copy[i + 1] == 0x4B && copy[i + 2] == 0x03 && copy[i + 3] == 0x04 && copy.AsSpan(i + 30, key.Length).SequenceEqual(key)) patch(copy, i, 1);
        }
        return copy;
    }

    [Fact]
    public async Task A_corrupt_image_entry_of_the_archive_is_one_refused_image_and_the_fetch_goes_on()
    {
        await using var r = await Rig.StartAsync();
        var text = ImageEntry("notes", "  icon: icon.png\n  screenshots:\n    - src: bad.png\n    - src: good.png\n");
        var big = new byte[5000]; Png().CopyTo(big, 0);
        var zip = FakeForge.MakeZipBytes(("notes.yml", Encoding.UTF8.GetBytes(text)), ("icon.png", big), ("bad.png", big), ("good.png", Png()));
        zip = Patched(zip, "icon.png", (b, at, kind) => { if (kind < 0) { b[at + 10] = 99; b[at + 11] = 0; } else { b[at + 8] = 99; b[at + 9] = 0; } });        // a method nobody reads
        zip = Patched(zip, "bad.png", (b, at, kind) => { if (kind > 0) b[at + 30 + 7 + (b[at + 28] | b[at + 29] << 8)] = 0x07; });                                // a deflate block type that does not exist
        r.Forge.Routes["https://git.example.com/t/bad/archive/main.zip"] = () => FakeForge.Ok(zip);
        var added = await r.Desk.AddAsync(r.Person, new SourceInput("Bad", "https://git.example.com/t/bad", null, null, null), Ct);
        Assert.True(added.Ok, added.Error?.Code);
        Assert.Equal(("ok", 1, 1), (added.Value.State, added.Value.Entries, added.Value.Listed));
        Assert.Equal([("shot", 0)], (await AssetsOfAsync(r)).Select(a => (a.Kind, a.Index)).ToArray());              // the good one is kept
        var note = (await r.ListAsync()).Entries.Single().Error!;
        Assert.Contains("icon refused (not_an_image)", note);
        Assert.Contains("screenshot 1 refused (not_an_image)", note);
    }

    [Fact]
    public async Task One_fetch_asks_for_at_most_400_images_four_at_once_and_only_for_entries_that_are_listed()
    {
        await using var r = await Rig.StartAsync();
        var shots = string.Concat(Enumerable.Range(0, 6).Select(n => $"    - src: https://img.example.com/s{n}.png\n"));
        var files = Enumerable.Range(0, 60).Select(i => ($"e{i:00}.yml", Encoding.UTF8.GetBytes(ImageEntry($"e{i:00}", $"  icon: https://img.example.com/{i:00}.png\n  screenshots:\n{shots}")))).ToList();
        foreach (var i in Enumerable.Range(0, 60)) r.Forge.Routes[$"https://img.example.com/{i:00}.png"] = () => FakeForge.Ok(Png());
        foreach (var n in Enumerable.Range(0, 6)) r.Forge.Routes[$"https://img.example.com/s{n}.png"] = () => FakeForge.Ok(Png());
        r.Forge.ZipBytes("https://git.example.com/t/many/archive/main.zip", [.. files]);
        var now = 0; var most = 0;
        r.Forge.Before = async url =>
        {
            if (!url.StartsWith("https://img.example.com/", StringComparison.Ordinal)) return;
            var mine = Interlocked.Increment(ref now);
            lock (files) most = Math.Max(most, mine);
            await Task.Delay(5);
            Interlocked.Decrement(ref now);
        };
        var added = await r.Desk.AddAsync(r.Person, new SourceInput("Many", "https://git.example.com/t/many", null, null, null), Ct);
        Assert.Equal(("ok", 60, 60), (added.Value.State, added.Value.Entries, added.Value.Listed));
        Assert.Equal(400, r.Forge.Requests.Count(q => q.Url.StartsWith("https://img.example.com/", StringComparison.Ordinal)));       // 60 entries of 7: the last 20 are not asked
        Assert.Equal(400L, await r.Kit.ScalarAsync("select count(*) from app_source_assets"));
        Assert.InRange(most, 2, SourceFetcher.ImageReader.AtOnce);
        var entries = (await r.ListAsync()).Entries;
        Assert.Contains(entries, e => e.Error is not null && e.Error.Contains("refused (image_limit)", StringComparison.Ordinal));
        Assert.All(entries, e => Assert.Equal("ok", e.State));                                                                       // still listed
        r.Forge.Before = null;

        // a second source, added later, with ids the first has: those entries are not listed and nothing is asked for their images
        r.Forge.Routes["https://img.example.com/second.png"] = () => FakeForge.Ok(Png());
        r.Forge.Zip("https://git.example.com/t/two/archive/main.zip", ("a.yml", ImageEntry("e00", "  icon: https://img.example.com/second.png\n")), ("b.yml", ImageEntry("fresh", "  icon: https://img.example.com/second.png\n")),
            ("c.yml", ImageEntry("fresh", "  icon: https://img.example.com/third.png\n")));
        r.Forge.Routes["https://img.example.com/third.png"] = () => FakeForge.Ok(Png());
        Assert.True((await r.Desk.AddAsync(r.Person, new SourceInput("Two", "https://git.example.com/t/two", null, null, null), Ct)).Ok);
        Assert.Equal(1, r.Forge.Requests.Count(q => q.Url.EndsWith("/second.png", StringComparison.Ordinal)));                   // b.yml's only; e00 lost to the first source
        Assert.DoesNotContain(r.Forge.Requests, q => q.Url.EndsWith("/third.png", StringComparison.Ordinal));                    // the second "fresh" lost to the first file
    }

    [Fact]
    public async Task A_file_that_needs_exceptions_is_listed_with_that_word_and_one_the_check_refuses_is_an_error()
    {
        await using var r = await Rig.StartAsync();
        r.Compose.Config("{\"name\":\"x\",\"services\":{\"web\":{\"image\":\"registry.example.com/team/notes:1.0\",\"privileged\":true}}}");
        r.Forge.Zip("https://git.example.com/t/g/archive/main.zip", ("notes.yml", Entry("notes")));
        var got = await r.Desk.AddAsync(r.Person, new SourceInput("G", "https://git.example.com/t/g", null, null, null), Ct);
        var list = await r.ListAsync();
        var e = list.Entries.Single();
        Assert.True(e.State is "needs_grant" or "error", e.State + " " + e.Error);
        if (e.State == "needs_grant") Assert.Contains("needs the owner's grant", e.Error);
        else Assert.StartsWith("compose:", e.Error);
        Assert.True(got.Ok);
    }

    [Fact]
    public async Task The_store_list_carries_foreign_and_source_for_source_entries_only()
    {
        await using var r = await Rig.StartAsync();
        r.Forge.Zip("https://git.example.com/t/one/archive/main.zip", ("notes.yml", Entry("notes", "Notes")));
        await r.Desk.AddAsync(r.Person, new SourceInput("Elsewhere", "https://git.example.com/t/one", null, null, null), Ct);
        var desk = r.Kit.App.Services.GetRequiredService<InstallDesk>();
        var listed = await r.ListedAsync();
        var json = JsonSerializer.Serialize(desk.List(new HashSet<string>(), false, null, listed), new JsonSerializerOptions(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
        var apps = JsonDocument.Parse(json).RootElement.GetProperty("apps");
        var notes = apps.EnumerateArray().Single(a => a.GetProperty("id").GetString() == "notes");
        Assert.True(notes.GetProperty("foreign").GetBoolean());
        Assert.Equal("Elsewhere", notes.GetProperty("source").GetString());
        Assert.Equal("Notes", notes.GetProperty("label").GetString());
        Assert.Equal("About notes", notes.GetProperty("summary").GetProperty("en").GetString());
        Assert.False(notes.GetProperty("installed").GetBoolean());
        foreach (var a in apps.EnumerateArray().Where(a => a.GetProperty("id").GetString() != "notes")) { Assert.False(a.TryGetProperty("foreign", out _)); Assert.False(a.TryGetProperty("source", out _)); }

        // the read tool and the page show them too, in their own group with the warning
        var tool = (await r.GetAsync("/install", r.Owner.Token)).Body;
        Assert.Contains("Elsewhere", tool);
        Assert.Contains("Zugriff auf Docker auf dieser Maschine", tool);
        Assert.Contains("Apps aus anderen Quellen", tool);
    }

    [Fact]
    public async Task The_page_of_the_sources_is_the_administrators_and_a_token_is_never_shown_stored_plain_or_logged()
    {
        await using var r = await Rig.StartAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await r.GetAsync("/install/sources", r.Owner.Token)).Status);
        var denied = await r.Kit.Client.SendAsync(r.Kit.Post("/install/sources", r.Owner.Token, ("do", "add"), ("name", "X"), ("url", "https://git.example.com/t/p")), Ct);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(0L, await r.Kit.ScalarAsync("select count(*) from app_sources"));

        const string Token = "tok-throwaway-7f3a9c1d2e";
        r.Forge.Zip("https://git.example.com/t/p/archive/dev.zip", ("notes.yml", Entry("notes")));
        var res = await r.Kit.Client.SendAsync(r.Kit.Post("/install/sources", r.Admin.Token, ("do", "add"), ("name", "Private"), ("url", "https://git.example.com/t/p"), ("branch", "dev"), ("folder", ""), ("token", Token)), Ct);
        Assert.True((int)res.StatusCode is 200 or 302 or 303, res.StatusCode.ToString());
        Assert.Equal("Bearer " + Token, r.Forge.Requests.Single().Auth);                                // sent to the source's host
        var (page, status) = await r.GetAsync("/install/sources", r.Admin.Token);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Private", page);
        Assert.Contains("mit Token", page);
        Assert.DoesNotContain(Token, page);
        Assert.DoesNotContain(Token, (await r.GetAsync("/install", r.Admin.Token)).Body);
        Assert.Equal(1L, await r.Kit.ScalarAsync("select count(*) from app_sources where token_sealed is not null and position(convert_to('" + Token + "', 'UTF8') in token_sealed) = 0"));
        Assert.DoesNotContain(r.Log.Lines, l => l.Contains(Token, StringComparison.Ordinal));
        // the list service (a tool) answers without it
        var listed = await r.ListAsync();
        var answer = JsonSerializer.Serialize(listed);
        Assert.DoesNotContain(Token, answer);
        Assert.True(listed.Sources.Single().Authed);
        // a bad address is refused with a message that does not hold the token
        var bad = await r.Desk.AddAsync(r.Person, new SourceInput("Bad", "http://git.example.com/x", null, null, Token), Ct);
        Assert.Equal("invalid", bad.Error!.Code);
        Assert.DoesNotContain(Token, JsonSerializer.Serialize(bad.Error));
    }

    [Fact]
    public async Task The_source_tools_adding_and_removing_ask_the_person_the_rest_runs_freed_and_no_answer_holds_the_token()
    {
        await using var r = await Rig.StartAsync();
        var data = r.Kit.App.Services.GetRequiredService<DataSources>().Write;
        string bearer;
        await using (var tx = await SqlTx.BeginAsync(data, Ct))
        {
            bearer = (await new Base.Accounts.AccessTokenStore(data).CreateAsync(tx, r.Admin.Id, r.Admin.Id, "laptop", 30, false, DateTimeOffset.UtcNow, Ct))!.Token;
            await tx.CommitAsync(Ct);
        }
        foreach (var tool in new[] { "add_app_source", "fetch_app_source", "remove_app_source" })
            await r.Kit.ScalarAsync($"insert into freed_tools (user_id, tool, mode, freed_at) values ('{r.Admin.Id}', '{tool}', 'free', now()) returning 1");

        async Task<(bool Error, string Text)> Call(string tool, object args)
        {
            var body = JsonSerializer.Serialize(new Dictionary<string, object?> { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call", ["params"] = new { name = tool, arguments = args } });
            var req = new HttpRequestMessage(HttpMethod.Post, "/api/mcp/v1") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + bearer);
            var res = JsonDocument.Parse(await (await r.Kit.Client.SendAsync(req, Ct)).Content.ReadAsStringAsync(Ct)).RootElement;
            if (res.TryGetProperty("error", out var rpc)) return (true, rpc.ToString());
            var result = res.GetProperty("result");
            return (result.GetProperty("isError").GetBoolean(), result.GetProperty("content")[0].GetProperty("text").GetString()!);
        }

        const string Token = "tok-throwaway-55aa77bb99";
        r.Forge.Zip("https://git.example.com/t/p/archive/main.zip", ("notes.yml", Entry("notes")));
        // adding sends a token outside and lists programs (decision 209): a free row does not free it
        var asked = await Call("add_app_source", new { name = "Tooled", url = "https://git.example.com/t/p", token = Token });
        Assert.True(asked.Error, asked.Text);
        Assert.Contains("approval_needed", asked.Text);
        Assert.DoesNotContain(Token, asked.Text);
        Assert.Equal(0L, await r.Kit.ScalarAsync("select count(*) from app_sources"));
        var added = await r.Kit.App.Services.GetRequiredService<SourceDesk>().AddAsync(new Actor("person", r.Admin.Id.ToString(), null), new SourceInput("Tooled", "https://git.example.com/t/p", null, null, Token), Ct);
        Assert.True(added.Ok);
        var id = added.Value!.Id.ToString();
        var listed = await Call("list_app_sources", new { });
        Assert.False(listed.Error, listed.Text);
        Assert.Contains("Tooled", listed.Text);
        Assert.Contains("notes", listed.Text);
        Assert.DoesNotContain(Token, listed.Text);
        var fetched = await Call("fetch_app_source", new { id });
        Assert.False(fetched.Error, fetched.Text);
        Assert.DoesNotContain(Token, fetched.Text);
        Assert.DoesNotContain(r.Log.Lines, l => l.Contains(Token, StringComparison.Ordinal));
        Assert.Equal(0L, await r.Kit.ScalarAsync("select count(*) from history where target like '%" + Token + "%' or result like '%" + Token + "%'"));
        // removing is dangerous: a free row does not free it, the door asks the person and nothing is removed
        var removed = await Call("remove_app_source", new { id });
        Assert.True(removed.Error, removed.Text);
        Assert.Contains("approval_needed", removed.Text);
        Assert.Equal(1L, await r.Kit.ScalarAsync("select count(*) from app_sources"));
    }
}
