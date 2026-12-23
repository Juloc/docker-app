using System.Net;
using System.Text.Json.Nodes;
using DockerApp.Install;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace DockerApp.Tests;

/// <summary>Decision 186: the store fills itself. The watcher's own steps against a fake build: no network, no database.</summary>
public class CatalogWatcherTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("catalog-watch").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private sealed class Counting(Func<JsonObject> make) : CatalogBuild(new NoClients())
    {
        public int Runs;
        public bool Quick;
        public override Task<CatalogBuilt> RunAsync(JsonObject sources, JsonObject existing, CancellationToken ct, bool quick = false)
        {
            Runs++;
            Quick = quick;
            return Task.FromResult(new CatalogBuilt(make(), ["todo 0.2.0"], []));
        }
    }

    private sealed class NoClients : IHttpClientFactory { public HttpClient CreateClient(string name) => throw new HttpRequestException("no network in a test"); }

    private sealed class Failing : CatalogBuild
    {
        public Failing() : base(new NoClients()) { }
        public int Runs;
        public override Task<CatalogBuilt> RunAsync(JsonObject sources, JsonObject existing, CancellationToken ct, bool quick = false) { Runs++; throw new HttpRequestException("registry down"); }
    }

    private sealed class Watcher(CatalogPublisher p, CatalogFile f, IConfiguration c, TimeProvider t) : CatalogWatcher(p, f, null!, null!, c, t, NullLogger<CatalogWatcher>.Instance)
    {
        public int Notes;
        protected override ValueTask NoteAsync(int added, CancellationToken ct) { Notes++; return ValueTask.CompletedTask; }
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static JsonObject Catalog(params string[] versions) =>
        (JsonObject)JsonNode.Parse("{\"apps\":[{\"id\":\"todo\",\"install\":{\"label\":\"todo\",\"image\":\"ghcr.io/juloc/todo\",\"compose\":\"services:\\n  todo:\\n    image: {{image}}\\n\",\"service\":\"todo\",\"port\":8080,\"reach\":\"home\"},\"versions\":[" + string.Join(",", versions.Select((v, i) => "{\"version\":\"" + v + "\",\"fingerprint\":\"sha256:" + new string((char)('a' + i), 64) + "\"}")) + "]}]}")!;

    private (Watcher Watcher, string File, Clock Clock) Rig(CatalogBuild build, JsonObject? current, TimeSpan? age = null)
    {
        var file = Path.Combine(_dir, "catalog.json");
        var sources = Path.Combine(_dir, "sources.json");
        File.WriteAllText(sources, "{\"apps\":[]}");
        var clock = new Clock();
        if (current is not null)
        {
            File.WriteAllText(file, CatalogBuild.Text(current));
            File.SetLastWriteTimeUtc(file, clock.Now.UtcDateTime - (age ?? TimeSpan.Zero));
        }
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["DOCKER_CATALOG"] = file }).Build();
        var catalogFile = new CatalogFile(config);
        return (new Watcher(new CatalogPublisher(build, catalogFile, clock) { SourcesPath = sources }, catalogFile, config, clock), file, clock);
    }

    /// <summary>The app's services with this catalog build in place of the one that asks the network.</summary>
    private sealed class WithBuild(CatalogBuild build, string sources) : IServiceProviderFactory<IServiceCollection>
    {
        public IServiceCollection CreateBuilder(IServiceCollection services) => services;

        // the sources file lies next to the app only in the image, so the publisher of a test names its own
        public IServiceProvider CreateServiceProvider(IServiceCollection services) => new DefaultServiceProviderFactory().CreateServiceProvider(services.AddSingleton(build)
            .AddSingleton(sp => new CatalogPublisher(build, sp.GetRequiredService<CatalogFile>(), sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<CatalogPictures>()) { SourcesPath = sources }));
    }

    [Fact]
    public async Task The_publish_button_answers_with_the_page_and_leaves_one_line_in_the_history()
    {
        var ct = TestContext.Current.CancellationToken;
        var file = Path.Combine(_dir, "button.json");
        File.WriteAllText(file, CatalogBuild.Text(Catalog("0.1.0")));
        var sources = Path.Combine(_dir, "button-sources.json");
        File.WriteAllText(sources, "{\"apps\":[]}");
        await using var kit = await AppKit.StartAsync(more: b =>
        {
            b.Configuration["DOCKER_CATALOG"] = file;
            b.Host.UseServiceProviderFactory(new WithBuild(new Counting(() => Catalog("0.1.0", "0.2.0")), sources));
        });
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        var answer = await kit.Client.SendAsync(kit.Post("/install", owner.Token, ("do", "publish")), ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Contains("0.2.0", await answer.Content.ReadAsStringAsync(ct));
        Assert.Contains("0.2.0", File.ReadAllText(file));
        Assert.Equal(1L, await kit.ScalarAsync("select count(*) from history where action = 'catalog.publish'"));
    }

    [Fact]
    public async Task A_missing_file_is_published_at_start()
    {
        var build = new Counting(() => Catalog("0.2.0"));
        var (watcher, file, _) = Rig(build, null);
        Assert.Equal("published", await watcher.AtStartAsync(default));
        Assert.Equal(1, build.Runs);
        Assert.True(File.Exists(file));
        Assert.Equal(1, watcher.Notes);
    }

    [Fact]
    public async Task A_fresh_file_is_not_published_at_start_and_an_old_one_is()
    {
        var build = new Counting(() => Catalog("0.1.0", "0.2.0"));
        var (fresh, _, clock) = Rig(build, Catalog("0.1.0"), TimeSpan.FromMinutes(20));
        Assert.Equal("fresh", await fresh.AtStartAsync(default));
        Assert.Equal(0, build.Runs);
        File.SetLastWriteTimeUtc(Path.Combine(_dir, "catalog.json"), DateTime.UtcNow - TimeSpan.FromHours(30));
        clock.Now += TimeSpan.FromMinutes(2);
        Assert.Equal("published", await fresh.AtStartAsync(default));
        Assert.Equal(1, build.Runs);
    }

    [Fact]
    public async Task A_failure_leaves_the_file_as_it_is_and_a_version_is_never_lost()
    {
        var failing = new Failing();
        var (watcher, file, _) = Rig(failing, Catalog("0.1.0"), TimeSpan.FromDays(3));
        var before = File.ReadAllText(file);
        Assert.Equal("failed", await watcher.AtStartAsync(default));
        Assert.Equal(before, File.ReadAllText(file));

        // a build that would drop the old version is refused by the publisher as the button's run is
        var lossy = new Counting(() => Catalog("0.3.0"));
        var (other, file2, _) = Rig(lossy, Catalog("0.1.0"), TimeSpan.FromDays(3));
        var before2 = File.ReadAllText(file2);
        Assert.Equal("failed", await other.AtStartAsync(default));
        Assert.Equal(before2, File.ReadAllText(file2));
        Assert.Equal(0, other.Notes);
    }

    [Fact]
    public async Task The_hourly_run_is_quick_and_the_daily_one_full()
    {
        var build = new Counting(() => Catalog("0.1.0", "0.2.0"));
        var (watcher, _, clock) = Rig(build, Catalog("0.1.0"), TimeSpan.FromHours(2));
        Assert.Equal("published", await watcher.AtStartAsync(default));
        Assert.True(build.Quick);
        clock.Now += TimeSpan.FromMinutes(2);
        Assert.Equal("unchanged", await watcher.PublishAsync(default, full: true));
        Assert.False(build.Quick);
        Assert.Equal(1, watcher.Notes);                                   // a run that finds nothing leaves no history line

        var zone = TimeZoneInfo.Utc;
        Assert.Equal((TimeSpan.FromHours(1), false), CatalogWatcher.Next(new DateTimeOffset(2026, 12, 16, 1, 0, 0, TimeSpan.Zero), zone));
        Assert.Equal((TimeSpan.FromMinutes(20), true), CatalogWatcher.Next(new DateTimeOffset(2026, 12, 16, 4, 10, 0, TimeSpan.Zero), zone));
        Assert.Equal((TimeSpan.FromHours(1), false), CatalogWatcher.Next(new DateTimeOffset(2026, 12, 16, 4, 29, 59, 999, TimeSpan.Zero), zone));
    }

    [Fact]
    public void The_daily_run_waits_for_the_next_quiet_hour_of_the_local_clock()
    {
        var zone = TimeZoneInfo.Utc;
        Assert.Equal(new DateTimeOffset(2026, 12, 16, 4, 30, 0, TimeSpan.Zero), CatalogWatcher.NextQuiet(new DateTimeOffset(2026, 12, 15, 23, 0, 0, TimeSpan.Zero), zone));
        Assert.Equal(new DateTimeOffset(2026, 12, 16, 4, 30, 0, TimeSpan.Zero), CatalogWatcher.NextQuiet(new DateTimeOffset(2026, 12, 16, 1, 0, 0, TimeSpan.Zero), zone));
        Assert.Equal(new DateTimeOffset(2026, 12, 17, 4, 30, 0, TimeSpan.Zero), CatalogWatcher.NextQuiet(new DateTimeOffset(2026, 12, 16, 4, 30, 0, TimeSpan.Zero), zone));
    }
}
