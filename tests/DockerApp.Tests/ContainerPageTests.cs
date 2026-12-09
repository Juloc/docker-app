using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>
/// The list of the containers, the page of one container (its four tabs), the images and the volumes, and the one-click actions with their question, against the stand-in engine: each page keeps its budget, the filters in the address cut the
/// list, no value of an environment is ever in a page, and the old address leads on. Needs the test database (BASE_TEST_DB).
/// </summary>
public partial class ContainerPageTests
{
    [GeneratedRegex(@"calls=(\d+), trips=(\d+), statements=(\d+), bytes=(\d+)")]
    private static partial Regex Counts();

    [GeneratedRegex(@"calls=(\d+), trips=(\d+), kb=(\d+)")]
    private static partial Regex Budget();

    private static async Task<AppKit> StartAsync(FakeEngine engine) =>
        await AppKit.StartAsync(background: false, more: b =>
        {
            b.Configuration["DOCKER_SOCKET"] = engine.Path;
            b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
            b.Configuration["DOCKER_PROTECTED"] = "caddy";
        });

    private static async Task LookAsync(AppKit kit)
    {
        for (var i = 0; i < 2; i++) await kit.App.Services.GetRequiredService<LoadSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);
        await kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<(string Html, HttpResponseMessage Response)> GetAsync(AppKit kit, string url, string token)
    {
        var response = await kit.Client.SendAsync(kit.Get(url, token), TestContext.Current.CancellationToken);
        return (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), response);
    }

    private static void KeepsItsBudget(string url, HttpResponseMessage response)
    {
        var counts = Counts().Match(response.Headers.GetValues("X-Base-Counts").Single());
        var budget = Budget().Match(response.Headers.GetValues("X-Base-Budget").Single());
        Assert.True(counts.Success && budget.Success, url);
        Assert.True(int.Parse(counts.Groups[1].Value) <= int.Parse(budget.Groups[1].Value), $"{url}: {counts.Groups[1]} service calls, budget {budget.Groups[1]}");
        Assert.True(int.Parse(counts.Groups[2].Value) <= int.Parse(budget.Groups[2].Value), $"{url}: {counts.Groups[2]} trips, budget {budget.Groups[2]}");
        Assert.True(int.Parse(counts.Groups[4].Value) <= int.Parse(budget.Groups[3].Value) * 1000, $"{url}: {counts.Groups[4]} bytes, budget {budget.Groups[3]} kB");
        Assert.True(int.Parse(counts.Groups[1].Value) <= 1, $"{url}: one read serves the page, {counts.Groups[1]} calls");
    }

    [Fact]
    public async Task The_four_pages_and_every_tab_keep_their_budgets_and_show_what_runs()
    {
        await using var engine = new FakeEngine { Health = "unhealthy" };
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);

        var (list, listResponse) = await GetAsync(kit, "/containers", owner.Token);
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        KeepsItsBudget("/containers", listResponse);
        Assert.Contains(">demo-web-1<", list);
        Assert.DoesNotContain(">hand-made<", list);                     // a container with no label of the family and no Compose project is not shown
        Assert.Contains(">shop-api-1<", list);                       // a stack that is not taken over, stopped
        Assert.Contains("18080→8080", (await GetAsync(kit, "/containers?panel=" + DockerApp.RowIds.Of("/containers/demo-web-1"), owner.Token)).Html);       // the ports of the container are in its panel (a click on the row; the address writes it without script)
        Assert.Contains("href=\"/stacks/demo\"", (await GetAsync(kit, "/containers?panel=" + DockerApp.RowIds.Of("/containers/demo-web-1"), owner.Token)).Html);   // the stack as a link, in the panel
        Assert.Contains("/panels/containers/", list);                                                     // a row opens its panel
        Assert.Contains("@", list);                                    // image and the start of its fingerprint
        Assert.Contains("badge ok", list);
        Assert.Contains("class=\"t-menu\"", list);                      // the row's actions are in its one "⋯"
        // the actions that fit a container's state stand in its panel: a stopped container's start is a form of its own to its page, a stop and a restart ask first
        async Task<string> PanelOf(string name) => (await GetAsync(kit, "/containers?panel=" + DockerApp.RowIds.Of("/containers/" + name), owner.Token)).Html;
        Assert.Matches(@"action=""/containers/shop-api-1""", await PanelOf("shop-api-1"));
        Assert.Contains("/containers/demo-db-1/confirm/stop", await PanelOf("demo-db-1"));
        Assert.Contains("/containers/demo-db-1/confirm/restart", await PanelOf("demo-db-1"));
        Assert.DoesNotContain("/containers/caddy-caddy-1/confirm", await PanelOf("caddy-caddy-1"));          // the core's container has no buttons
        Assert.DoesNotContain("/containers/docker-app-app-1/confirm", await PanelOf("docker-app-app-1"));    // and neither the app's own
        Assert.DoesNotContain(">bad name", list);                      // a name that is no plain name is not shown
        Assert.Contains("t-explorer", list);                              // the list is the base's explorer table (not a live region: a redraw would lose a ticked row)

        foreach (var url in new[] { "/containers/demo-web-1", "/containers/demo-web-1?tab=logs", "/containers/demo-web-1?tab=settings", "/containers/demo-web-1?tab=load", "/containers/shop-api-1", "/containers/caddy-caddy-1?tab=settings" })
        {
            var (page, response) = await GetAsync(kit, url, owner.Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            KeepsItsBudget(url, response);
            Assert.Contains("tabbar", page);
            Assert.Contains("data-region=\"cload\"", page);             // the facts follow the machine live
        }
        var (overview, _) = await GetAsync(kit, "/containers/demo-web-1", owner.Token);
        Assert.Contains("demo_default", overview);                       // its network
        Assert.Contains("/srv/config", overview);                         // its mount
        Assert.Contains("demo_data", overview);                           // its volume
        Assert.Contains("href=\"/containers/demo-web-1?tab=logs\"", overview);   // the tabs are links
        var (logs, _) = await GetAsync(kit, "/containers/demo-web-1?tab=logs&q=warning", owner.Token);
        Assert.Contains("data-region=\"clogs\"", logs);
        Assert.Contains("dk-log", logs);
        Assert.Contains("a warning", logs);                               // the filtered line, as plain text of the page (no script needed)
        Assert.DoesNotContain("ready &lt;b&gt;now", logs);                // the other lines are cut by the word
        var (all, _) = await GetAsync(kit, "/containers/demo-web-1?tab=logs", owner.Token);
        Assert.Contains("ready &lt;b&gt;now&lt;/b&gt;", all);            // a line is text, never markup
        Assert.DoesNotContain("ready <b>now</b>", all);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(kit, "/containers/nope", owner.Token)).Response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(kit, "/containers/bad%20name", owner.Token)).Response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(kit, "/containers/hand-made", owner.Token)).Response.StatusCode);       // not ours to show

        var (images, imagesResponse) = await GetAsync(kit, "/images", owner.Token);
        KeepsItsBudget("/images", imagesResponse);
        Assert.Contains("x/y:1", images);
        Assert.Contains("badge gone", images);   // the image without a name is flagged
        Assert.Contains("demo-web-1", images);                            // who uses it (plain words: a click on the row opens the panel)
        var (oneImage, _) = await GetAsync(kit, "/images?q=y:2", owner.Token);
        Assert.Contains("x/y:2", oneImage);
        Assert.DoesNotContain("x/y:1<", oneImage);

        var (volumes, volumesResponse) = await GetAsync(kit, "/volumes", owner.Token);
        KeepsItsBudget("/volumes", volumesResponse);
        Assert.Contains(">demo_data<", volumes);
        Assert.Contains(">orphan<", volumes);
        Assert.Contains("demo-web-1", volumes);                            // the container that mounts it
        var volumePanel = (await GetAsync(kit, "/volumes?panel=" + DockerApp.RowIds.Of("/volumes/demo_data"), owner.Token)).Html;
        Assert.Contains("href=\"/stacks/demo\"", volumePanel);           // the stack Compose recorded, in the panel
        Assert.Contains("/var/lib/docker/volumes/demo_data/_data", volumePanel);
        Assert.DoesNotContain(">orphan<", (await GetAsync(kit, "/volumes?q=demo", owner.Token)).Html);

        // the parts that the live regions ask for answer on their own
        foreach (var part in new[] { "/panels/containers/" + DockerApp.RowIds.Of("/containers/demo-web-1"), "/parts/containers/demo-web-1/load", "/parts/containers/demo-web-1/load?view=load", "/parts/containers/demo-web-1/logs?q=ready" })
            Assert.Contains("class=\"", (await GetAsync(kit, part, owner.Token)).Html);
    }

    [Fact]
    public async Task The_chips_and_the_word_in_the_address_cut_the_list_and_count_for_the_word()
    {
        await using var engine = new FakeEngine { Health = "unhealthy" };
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);

        var (running, _) = await GetAsync(kit, "/containers?f=running", owner.Token);
        Assert.Contains(">demo-db-1<", running);
        Assert.DoesNotContain(">shop-api-1<", running);                   // stopped on purpose
        var (stopped, _) = await GetAsync(kit, "/containers?f=stopped", owner.Token);
        Assert.Contains(">shop-api-1<", stopped);
        Assert.DoesNotContain(">demo-db-1<", stopped);
        var (look, _) = await GetAsync(kit, "/containers?f=look", owner.Token);
        Assert.Contains(">demo-web-1<", look);                            // unhealthy: it needs a look
        Assert.DoesNotContain(">demo-db-1<", look);
        var (word, _) = await GetAsync(kit, "/containers?q=shop", owner.Token);
        Assert.Contains(">shop-api-1<", word);
        Assert.DoesNotContain(">demo-web-1<", word);
        Assert.Contains("aria-current=\"true\"", (await GetAsync(kit, "/containers?f=running&q=demo", owner.Token)).Html);
        var (tooLong, response) = await GetAsync(kit, "/containers?q=" + new string('x', 81), owner.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);              // a search that is too long is left out, not an error page
        Assert.Contains(">demo-web-1<", tooLong);
        var (wrong, _) = await GetAsync(kit, "/containers?f=nonsense", owner.Token);
        Assert.Contains(">shop-api-1<", wrong);                            // a state that is none is all
    }

    [Fact]
    public async Task No_value_of_an_environment_is_in_any_page_only_the_names_as_dots()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);

        var (settings, response) = await GetAsync(kit, "/containers/demo-web-1?tab=settings", owner.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(">SECRET<", settings);                              // the name
        Assert.Contains(">DB_HOST<", settings);
        Assert.Contains("••••••••", settings);                              // its value as dots
        Assert.Contains("curl -f http://localhost/health", settings);   // the health check is shown
        foreach (var url in new[] { "/containers/demo-web-1", "/containers/demo-web-1?tab=settings", "/containers/demo-web-1?tab=logs", "/containers/demo-web-1?tab=load", "/containers", "/stacks/demo", "/parts/containers/demo-web-1/load", "/", "/images", "/volumes" })
        {
            var (page, _) = await GetAsync(kit, url, owner.Token);
            Assert.DoesNotContain(FakeEngine.Secret, page);                 // the value of the environment
            Assert.DoesNotContain("postgres-host-value", page);
        }
        // and the answer of Docker is parsed so that no value is kept at all
        var details = Docker.EngineParse.Details(System.Text.Json.JsonDocument.Parse("{\"Config\":{\"Env\":[\"A=1\",\"B=hunter2\",\"=x\",\"bad name=2\"]}}").RootElement);
        Assert.Equal(["A", "B"], details.EnvNames);
        Assert.DoesNotContain("hunter2", System.Text.Json.JsonSerializer.Serialize(details));
    }

    [Fact]
    public async Task Start_is_one_click_and_a_stop_or_a_restart_asks_once_on_a_page_of_its_own_and_the_old_address_leads_on()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        engine.Clear();

        // an old address of a container's page
        var old = await kit.Client.SendAsync(kit.Get("/container/demo-web-1", owner.Token), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.SeeOther, old.StatusCode);
        Assert.Equal("/containers/demo-web-1", old.Headers.Location!.OriginalString);

        // the question, as a page that works without script
        var (ask, askResponse) = await GetAsync(kit, "/containers/demo-web-1/confirm/stop", owner.Token);
        Assert.Equal(HttpStatusCode.OK, askResponse.StatusCode);
        Assert.Contains("demo-web-1", ask);
        Assert.Contains("action=\"/containers/demo-web-1/confirm/stop\"", ask);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(kit, "/containers/demo-web-1/confirm/kill", owner.Token)).Response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(kit, "/stacks/nope/confirm/stop", owner.Token)).Response.StatusCode);
        Assert.Contains("/stacks/demo/confirm/restart", (await GetAsync(kit, "/stacks/demo", owner.Token)).Html);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(kit, "/stacks/demo/confirm/restart", owner.Token)).Response.StatusCode);
        Assert.Empty(engine.Writes());                                        // asking changes nothing

        // a post of a stop to the page itself leads to the question, it does not stop anything
        var detour = await kit.Client.SendAsync(kit.Post("/containers/demo-web-1", owner.Token, ("do", "stop")), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.SeeOther, detour.StatusCode);
        Assert.Equal("/containers/demo-web-1/confirm/stop", detour.Headers.Location!.OriginalString);
        Assert.Empty(engine.Writes());

        // the answer to the question starts the job at once, without a proof of the person (decisions 52, 53, 67)
        var done = await kit.Client.SendAsync(kit.Post("/containers/demo-web-1/confirm/stop", owner.Token), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.SeeOther, done.StatusCode);
        Assert.StartsWith("/actions/", done.Headers.Location!.OriginalString);
        var runner = kit.App.Services.GetRequiredService<ActionRunner>();
        var id = done.Headers.Location.OriginalString["/actions/".Length..];
        for (var i = 0; i < 100 && runner.Find(id) is not { Done: true }; i++) await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal("ok", runner.Find(id)!.Outcome);
        Assert.Contains("POST /v1.47/containers/" + FakeEngine.ContainerId(1) + "/stop?t=10", engine.Writes());
        Assert.Equal(["docker.action.start", "docker.action.done"], (await kit.AuditAsync("docker.action")).Select(l => l.Event));      // the history line stays

        // start is one click from the page, no question
        await LookAsync(kit);
        var start = await kit.Client.SendAsync(kit.Post("/containers/demo-web-1", owner.Token, ("do", "start")), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.SeeOther, start.StatusCode);
        Assert.StartsWith("/actions/", start.Headers.Location!.OriginalString);

        // a person who may only read does not even get the question
        var reader = await kit.AddPersonAsync("Test Reader", "member");
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(kit, "/containers/demo-web-1/confirm/stop", reader.Token)).Response.StatusCode);
    }

    [Fact]
    public async Task The_menu_of_a_row_leads_on_and_the_choice_of_several_goes_to_the_question()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        var id = DockerApp.RowIds.Of("/containers/demo-web-1");                      // written on a page: the id of a row is made of its path
        var go = await kit.Client.SendAsync(kit.Get("/go/" + id + "/restart", owner.Token), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.SeeOther, go.StatusCode);
        Assert.Equal("/containers/demo-web-1/confirm/restart", go.Headers.Location!.OriginalString);
        Assert.Equal(HttpStatusCode.NotFound, (await kit.Client.SendAsync(kit.Get("/go/" + id + "/sh", owner.Token), TestContext.Current.CancellationToken)).StatusCode);   // only the words of the table
        Assert.Equal(HttpStatusCode.NotFound, (await kit.Client.SendAsync(kit.Get("/go/" + Guid.NewGuid() + "/page", owner.Token), TestContext.Current.CancellationToken)).StatusCode);   // an id nobody wrote
        // the ticked rows lead to the page that asks first; nothing is started here
        var ask = await kit.Client.SendAsync(kit.Post("/bulk/containers/ask", owner.Token, ("do", "stop"), ("t", "demo-web-1"), ("t", "demo-db-1")), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.SeeOther, ask.StatusCode);
        Assert.Equal("/bulk/containers?do=stop&t=demo-web-1&t=demo-db-1", ask.Headers.Location!.OriginalString);
        Assert.Equal(HttpStatusCode.NotFound, (await kit.Client.SendAsync(kit.Post("/bulk/nothing/ask", owner.Token, ("do", "stop")), TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task A_person_who_may_not_read_the_app_gets_none_of_the_new_pages()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var nobody = await kit.AddPersonAsync("Test Nobody", "member");
        foreach (var url in new[] { "/containers", "/images", "/volumes", "/containers/demo-web-1?tab=settings", "/container/demo-web-1", "/panels/containers/" + DockerApp.RowIds.Of("/containers/demo-web-1"), "/parts/containers/demo-web-1/load" })
            Assert.Equal(HttpStatusCode.Forbidden, (await kit.Client.SendAsync(kit.Get(url, nobody.Token), TestContext.Current.CancellationToken)).StatusCode);
    }
}
