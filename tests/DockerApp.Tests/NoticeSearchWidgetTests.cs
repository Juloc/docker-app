using System.Net;
using Base.Web.Desk;
using DockerApp.Events;
using DockerApp.Machine;
using DockerApp.Stacks;
using DockerApp.Backup;
using Base.Data;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DockerApp.Tests;

/// <summary>
/// Decision 211: the messages of a nearly full disk (once, with its numbers, again only after the disk was under the lower mark), the app's source of the base's search (names only, the page's permission) and the widget "Docker".
/// The message of a failed update is asserted where an update fails (DeployTests, UpdateDeskTests). Needs BASE_TEST_DB except for the pure rules.
/// </summary>
public class NoticeSearchWidgetTests
{
    private const long Gb = 1024L * 1024 * 1024;

    [Fact]
    public void The_disk_is_told_past_85_and_again_only_after_it_was_under_80()
    {
        Assert.Equal((false, false), EventRules.Disk(100, 15, false));      // 85 %: not past it
        Assert.Equal((true, true), EventRules.Disk(100, 14, false));
        Assert.Equal((false, true), EventRules.Disk(100, 5, true));
        Assert.Equal((false, true), EventRules.Disk(100, 20, true));        // 80 % is not yet under it
        Assert.Equal((false, false), EventRules.Disk(100, 21, true));
        Assert.Equal((false, false), EventRules.Disk(100, 18, false));      // 82 % between the marks, nothing sent yet
        Assert.Equal((false, true), EventRules.Disk(0, 0, true));           // an unreadable disk says and forgets nothing
    }

    [Fact]
    public async Task A_full_disk_is_one_message_with_the_numbers_and_the_switch_holds_it_back()
    {
        await using var kit = await AppKit.StartAsync(background: false);
        var notices = kit.App.Services.GetRequiredService<Notices>();
        var settings = kit.App.Services.GetRequiredService<Base.Web.Settings.SettingsStore>();
        var ct = TestContext.Current.CancellationToken;
        async Task<string> Count() => (await kit.ScalarAsync("select count(*)::text from hub_messages where kind = 'disk_low'"))!.ToString()!;

        await settings.SetInstanceAsync(EventRules.PushDiskKey, "false", ct);
        await notices.DiskAsync(100 * Gb, 10 * Gb, ct);
        Assert.Equal("0", await Count());
        await settings.SetInstanceAsync(EventRules.PushDiskKey, "true", ct);
        await notices.DiskAsync(100 * Gb, 10 * Gb, ct);
        await notices.DiskAsync(100 * Gb, 9 * Gb, ct);
        Assert.Equal("1", await Count());
        Assert.Equal("Die Platte, auf der Docker liegt, ist zu 90 % voll, 10,0 GB frei.|/volumes", await kit.ScalarAsync("select body || '|' || href from hub_messages"));
        // sent: the next one waits for under 80 %
        await kit.ScalarAsync("delete from hub_messages");       // as if it had gone out
        await notices.DiskAsync(100 * Gb, 18 * Gb, ct);
        await notices.DiskAsync(100 * Gb, 8 * Gb, ct);
        Assert.Equal("0", await Count());
        await notices.DiskAsync(100 * Gb, 30 * Gb, ct);
        await notices.DiskAsync(100 * Gb, 8 * Gb, ct);
        Assert.Equal("1", await Count());
    }

    private static FakeEngine Engine(int extra = 0)
    {
        var engine = new FakeEngine();
        for (var i = 0; i < extra; i++) engine.AddProject("extra" + i, "web", i % 2 == 0 ? "paused" : "running");
        return engine;
    }

    private static async Task<AppKit> StartAsync(FakeEngine engine, bool desk = false)
    {
        var kit = await AppKit.StartAsync(background: false, more: b =>
        {
            b.Configuration["DOCKER_SOCKET"] = engine.Path;
            b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
        }, options: desk ? o => o with { Desk = new Base.Web.Desk.DeskOptions { Apps = _ => [] } } : null);
        await kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);
        return kit;
    }

    private static async Task<string> BodyAsync(AppKit kit, string url, string token)
    {
        using var response = await kit.Client.SendAsync(kit.Get(url, token), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    }

    private static async Task SeedStackAsync(AppKit kit, string name, string compose, string env)
    {
        var store = kit.App.Services.GetRequiredService<StackStore>();
        await using var tx = await SqlTx.BeginAsync(kit.App.Services.GetRequiredService<NpgsqlDataSource>(), TestContext.Current.CancellationToken);
        var id = await store.CreateAsync(tx, new NewStack(name, "family"), default);
        await store.AddVersionAsync(tx, id, new NewVersion(compose, env, "first", "adopt", "test"), default);
        await store.SetCurrentAsync(tx, id, 1, default);
        await tx.CommitAsync(default);
    }

    [Fact]
    public async Task The_search_finds_stacks_containers_and_pages_but_never_a_secret_and_a_viewer_gets_no_page_of_writing()
    {
        await using var engine = Engine();
        await using var kit = await StartAsync(engine, desk: true);
        await SeedStackAsync(kit, "keptstack", "services:\n  web:\n    image: a:1\n    labels: [\"x=PLANTEDSECRET\"]\n", "DB_PASSWORD=PLANTEDSECRET\n");
        var admin = (await kit.AddPersonAsync("admin one", "admin")).Token;
        var viewer = (await kit.AddPersonAsync("viewer one", "viewer")).Token;

        var stacks = await BodyAsync(kit, "/desk/search/results?q=demo", admin);
        Assert.Contains("href=\"/stacks/demo\"", stacks);
        Assert.Contains("href=\"/containers/demo-web-1\"", stacks);
        Assert.Contains("href=\"/stacks/keptstack\"", await BodyAsync(kit, "/desk/search/results?q=kept", admin));      // a kept stack with no container
        foreach (var q in new[] { "PLANTEDSECRET", "DB_PASSWORD" })
            Assert.DoesNotContain("href=\"/stacks/", await BodyAsync(kit, "/desk/search/results?q=" + q, admin));

        Assert.Contains("href=\"/cleanup\"", await BodyAsync(kit, "/desk/search/results?q=Clean", admin));
        Assert.DoesNotContain("href=\"/cleanup\"", await BodyAsync(kit, "/desk/search/results?q=Clean", viewer));
        Assert.DoesNotContain("href=\"/settings/events\"", await BodyAsync(kit, "/desk/search/results?q=Docker-", viewer));
        var source = kit.App.Services.GetServices<ISearchSource>().Single(s => s.Id == "docker");
        Assert.Equal("docker.read", source.Permission);                                                                   // the base asks it only for a person who holds it
        Assert.True(source.OnByDefault);
    }

    [Theory]
    [InlineData("1x1")]
    [InlineData("2x1")]
    [InlineData("2x2")]
    [InlineData("4x2")]
    public async Task The_widget_draws_every_size_with_no_stacks_and_with_many(string size)
    {
        await using (var empty = await AppKit.StartAsync(background: false))
        {
            var token = (await empty.AddPersonAsync("v", "viewer")).Token;
            var none = await BodyAsync(empty, "/widgets/status?size=" + size, token);         // no Docker: not read yet
            Assert.Contains("wg-page", none);
            if (size is "1x1" or "2x1") Assert.Contains("Noch nicht gelesen", none);
        }

        await using var engine = Engine(extra: 12);
        engine.AddProject("\"><b>evil", "web", "exited");
        await using var kit = await StartAsync(engine);
        var viewer = (await kit.AddPersonAsync("w", "viewer")).Token;
        var page = await BodyAsync(kit, "/widgets/status?size=" + size, viewer);
        Assert.Contains("target=\"_blank\"", page);
        Assert.DoesNotContain("<b>evil", page);
        Assert.Contains("mit Problem", page);
        if (size is "2x2" or "4x2")
        {
            Assert.Contains("weitere", page);                                                  // more are down than the red tile names
            Assert.Contains("Prozessor", page);
            Assert.Contains("class=\"trio many\"", page);
            Assert.DoesNotContain("href=\"/settings", page);
        }
    }

    [Fact]
    public void A_free_size_is_read_in_fields_and_nonsense_is_the_size_of_the_base()
    {
        Assert.Equal((4, 2), DockerApp.Pages.StatusWidget.Fields("4x2", "1x1"));
        Assert.Equal((2, 2), DockerApp.Pages.StatusWidget.Fields("99x1", "2x2"));
        Assert.Equal((2, 1), DockerApp.Pages.StatusWidget.Fields(null, "2x1"));
    }

    private static ContainerRow Box(string name, string state, int exit = 0, string health = "") => new(name, name, null, null, null, null, state, state == "running", health, exit, false, 0, null, [], null, CatalogHint.None);

    private static WidgetData Widget(IEnumerable<string> kept, params StackView[] stacks) =>
        ReadWidget.Make(new MachineView(null, DateTimeOffset.UtcNow, null, stacks, CatalogState.Missing), WidgetLoad.Of(new LoadView(null, DateTimeOffset.UtcNow, new HostLoad(1, 1, 100, 30), new Dictionary<string, ContainerLoad>())), ["ok", "ok"], kept, null);

    [Fact]
    public void Stacks_that_are_stopped_on_purpose_or_kept_without_containers_are_off_and_no_warning()
    {
        var data = Widget(["ok", "gone"], new StackView("ok", [Box("a", "running")]), new StackView("stopped", [Box("b", "exited")]));
        Assert.Equal((1, 2, 2, 70), (data.Running, data.Off, data.Updates, data.Load.Disk));
        Assert.Equal(["ok"], data.Waiting);
        Assert.Empty(data.Down);
    }

    [Fact]
    public void Down_is_a_fault_the_worst_first_and_off_is_counted_beside_it()
    {
        var data = Widget([], new StackView("ok", [Box("a", "running")]), new StackView("paused", [Box("p", "paused")]), new StackView("stopped", [Box("b", "exited")]),
            new StackView("sick", [Box("s", "running", health: "unhealthy")]), new StackView("crashed", [Box("c", "exited", 1)]));
        Assert.Equal((1, 1), (data.Running, data.Off));
        Assert.Equal(["crashed", "sick", "paused"], data.Down.Select(d => d.Name));
    }

    [Fact]
    public void A_container_that_ran_once_and_ended_with_0_is_no_fault()
    {
        var data = Widget([], new StackView("init", [Box("web", "running"), Box("migrate", "exited")]), new StackView("broken", [Box("web2", "running"), Box("migrate2", "exited", 2)]));
        Assert.Equal((1, 0), (data.Running, data.Off));
        Assert.Equal(["broken"], data.Down.Select(d => d.Name));
    }
}
