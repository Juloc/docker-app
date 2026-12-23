using System.Net;
using System.Text.RegularExpressions;
using DockerApp.Networks;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>
/// The networks (decision 87): the pure rules, and the page, a network's page, making and deleting a network against the stand-in engine. A network that a container is on, one of Docker's own and a protected one are not deleted; nothing
/// Docker sends beyond the fields the app reads reaches a page. Needs the test database (BASE_TEST_DB).
/// </summary>
public class NetworkTests
{
    [Theory]
    [InlineData("backend", true)]
    [InlineData("my_net.2-b", true)]
    [InlineData("Backend", false)]          // lower case only
    [InlineData("bridge", false)]           // Docker's own names
    [InlineData("host", false)]
    [InlineData("none", false)]
    [InlineData("new", false)]              // the address of the form
    [InlineData("-a", false)]
    [InlineData("a b", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void A_name_is_checked_before_it_goes_to_docker(string? name, bool valid) => Assert.Equal(valid, NetworkRules.ValidName(name));

    [Fact]
    public void A_name_of_64_characters_is_too_long() => Assert.False(NetworkRules.ValidName(new string('a', 64)));

    [Fact]
    public void A_row_names_three_containers_and_counts_the_rest()
    {
        var users = Enumerable.Range(1, 5).Select(i => new NetworkUser("c" + i, null, true)).ToList();
        var (names, more) = NetworkRules.FirstUsers(users);
        Assert.Equal(["c1", "c2", "c3"], names);
        Assert.Equal(2, more);
        Assert.Equal(0, NetworkRules.FirstUsers(users.Take(2).ToList()).More);
    }

    [Fact]
    public void Only_an_empty_network_that_docker_does_not_own_and_that_is_not_shielded_can_be_deleted()
    {
        NetworkFacts Net(string name, params string[] on) => new("a", name, "bridge", null, false, null, [.. on.Select(n => new NetworkMember(n, null))]);
        Assert.True(NetworkRules.CanDelete(Net("shop_default"), false));
        Assert.False(NetworkRules.CanDelete(Net("shop_default", "shop-web-1"), false));
        Assert.False(NetworkRules.CanDelete(Net("bridge"), false));
        Assert.False(NetworkRules.CanDelete(Net("shop_default"), true));
    }

    private static async Task<AppKit> StartAsync(FakeEngine engine) =>
        await AppKit.StartAsync(background: false, more: b =>
        {
            b.Configuration["DOCKER_SOCKET"] = engine.Path;
            b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
            b.Configuration["DOCKER_PROTECTED"] = "caddy";
        });

    private static async Task<(string Html, HttpResponseMessage Response)> GetAsync(AppKit kit, string url, string token)
    {
        var response = await kit.Client.SendAsync(kit.Get(url, token), TestContext.Current.CancellationToken);
        return (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), response);
    }

    private static async Task<string> WaitJobAsync(AppKit kit, HttpResponseMessage posted)
    {
        Assert.Equal(HttpStatusCode.SeeOther, posted.StatusCode);
        var id = Jobs.IdOf(posted);
        var runner = kit.App.Services.GetRequiredService<ActionRunner>();
        for (var i = 0; i < 200; i++)
        {
            if (runner.Find(id) is { Done: true } view) return view.Outcome!;
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
        throw new TimeoutException("The job did not end.");
    }

    [Fact]
    public async Task The_page_lists_the_networks_with_their_containers_and_never_shows_more_than_it_reads()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);

        var (list, response) = await GetAsync(kit, "/networks", owner.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(">demo_default<", list);
        Assert.Contains("172.18.1.0/24", list);
        Assert.Contains("demo-db-1, demo-web-1", list.Replace("&#44;", ","));                      // the containers on it, a few of them
        Assert.Contains("Intern<", list);                                                           // db-intern has no way out (the words come from the texts)
        Assert.DoesNotContain(FakeEngine.Secret, list);
        // one link per place (base decision 877), none twice in one: the key in the phone's top bar, its twin behind that bar's dots (shown only when the key does not fit) and the pill on a computer
        var links = Regex.Matches(list, "<a class=\"([^\"]*)\" href=\"/networks/new\"").Select(m => m.Groups[1].Value.Split(' ')).ToList();
        Assert.Equal(3, links.Count);
        Assert.Single(links, c => c.Contains("top-key"));
        Assert.Single(links, c => c.Contains("fit-twin"));
        Assert.Single(links, c => c.Contains("dock-act"));
        Assert.Matches(@"/go/[0-9a-f-]+/remove", list);                                            // an empty network has its delete place
        var row = (string name) => { var i = list.IndexOf(">" + name + "<", StringComparison.Ordinal); return list[i..list.IndexOf("</tr>", i, StringComparison.Ordinal)]; };
        Assert.DoesNotContain("/remove", row("demo_default"));                                    // one with containers does not
        Assert.DoesNotContain("/remove", row("bridge"));                                          // nor one of Docker's own
        Assert.DoesNotContain("/remove", row("caddy_default"));                                   // nor a protected one

        var (search, _) = await GetAsync(kit, "/networks?q=intern", owner.Token);
        Assert.Contains(">db-intern<", search);
        Assert.DoesNotContain(">demo_default<", search);
        var (byContainer, _) = await GetAsync(kit, "/networks?q=demo-db-1", owner.Token);
        Assert.Contains(">db-intern<", byContainer);
    }

    [Fact]
    public async Task A_network_page_links_its_containers_and_a_person_who_may_only_read_gets_no_way_to_delete()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        var viewer = await kit.AddPersonAsync("Test Viewer", "member");
        await kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);

        var (page, response) = await GetAsync(kit, "/networks/demo_default", owner.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("href=\"/containers/demo-web-1\"", page);
        Assert.DoesNotContain(FakeEngine.Secret, page);
        Assert.DoesNotContain("/remove\"", page);                                          // containers are on it: no delete button
        var (empty, _) = await GetAsync(kit, "/networks/shop_default", owner.Token);
        Assert.Contains("/networks/shop_default/remove", empty);
        var (bridge, _) = await GetAsync(kit, "/networks/bridge", owner.Token);
        Assert.DoesNotContain("/remove\"", bridge);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(kit, "/networks/not-there", owner.Token)).Response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(kit, "/networks/bad;name", owner.Token)).Response.StatusCode);
        var (readOnly, _) = await GetAsync(kit, "/networks/shop_default", viewer.Token);
        Assert.DoesNotContain("/networks/shop_default/remove", readOnly);
    }

    [Fact]
    public async Task A_network_is_made_internal_or_not_and_a_name_that_is_taken_or_not_allowed_is_refused()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);

        var made = await kit.Client.SendAsync(kit.Post("/networks/new", owner.Token, ("name", "backend"), ("internal", "on")), TestContext.Current.CancellationToken);
        Assert.Equal("ok", await WaitJobAsync(kit, made));
        Assert.True(engine.NetworkOf("backend")?.Internal);
        var open = await kit.Client.SendAsync(kit.Post("/networks/new", owner.Token, ("name", "frontend")), TestContext.Current.CancellationToken);
        Assert.Equal("ok", await WaitJobAsync(kit, open));
        Assert.False(engine.NetworkOf("frontend")?.Internal);

        var taken = await kit.Client.SendAsync(kit.Post("/networks/new", owner.Token, ("name", "backend")), TestContext.Current.CancellationToken);
        Assert.Equal("name_taken", await WaitJobAsync(kit, taken));
        engine.Clear();
        foreach (var bad in new[] { "bridge", "Big", "a b", "../x", "" })
        {
            var refused = await kit.Client.SendAsync(kit.Post("/networks/new", owner.Token, ("name", bad)), TestContext.Current.CancellationToken);
            Assert.NotEqual(HttpStatusCode.SeeOther, refused.StatusCode);
        }
        Assert.DoesNotContain(engine.Writes(), w => w.Contains("/networks/create"));                // nothing of that was sent to Docker
        var history = await kit.AuditAsync("docker.action");
        Assert.Contains(history, h => h.Detail.Contains("create network backend (internal)"));
    }

    [Fact]
    public async Task A_network_is_deleted_only_when_nothing_is_on_it_and_docker_is_not_asked_otherwise()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);

        var got = await kit.Client.SendAsync(kit.Get("/networks/shop_default/remove", owner.Token), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.SeeOther, got.StatusCode);                                      // a get only leads to the network (decision 165)
        Assert.True(engine.HasNetworkNamed("shop_default"));
        engine.Clear();
        foreach (var name in new[] { "demo_default", "bridge", "caddy_default", "docker-app_default" })
        {
            var refused = await kit.Client.SendAsync(kit.Post($"/networks/{name}/remove", owner.Token), TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.SeeOther, refused.StatusCode);
            Assert.NotEqual("ok", await WaitJobAsync(kit, refused));
            Assert.True(engine.HasNetworkNamed(name), name);
        }
        Assert.DoesNotContain(engine.Requests(), r => r.StartsWith("DELETE /v1.47/networks"));       // the checks come before any call that removes
        var done = await kit.Client.SendAsync(kit.Post("/networks/shop_default/remove", owner.Token), TestContext.Current.CancellationToken);
        Assert.Equal("ok", await WaitJobAsync(kit, done));
        Assert.False(engine.HasNetworkNamed("shop_default"));
    }

    [Fact]
    public async Task A_person_who_may_only_read_cannot_make_or_delete_a_network()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var viewer = await kit.AddPersonAsync("Test Viewer", "member");
        engine.Clear();
        Assert.Equal(HttpStatusCode.Forbidden, (await kit.Client.SendAsync(kit.Post("/networks/new", viewer.Token, ("name", "x1")), TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await kit.Client.SendAsync(kit.Post("/networks/shop_default/remove", viewer.Token), TestContext.Current.CancellationToken)).StatusCode);
        Assert.Empty(engine.Writes());
    }
}
