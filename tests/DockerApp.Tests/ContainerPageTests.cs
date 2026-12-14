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
    public async Task A_core_a_loose_and_a_sibling_container_get_the_actions_of_the_stacks_list_on_their_pages_and_in_the_list()
    {
        await using var engine = new FakeEngine();
        var loose = engine.AddLoose("todo-app", "todo");
        var sibling = engine.AddProject("docker-app", "worker", "running");
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);

        // a core container: Restart and Pause post, Stop leads to the question, Terminal is a tab (MUI-3)
        var (core, coreResponse) = await GetAsync(kit, "/containers/caddy-caddy-1", owner.Token);
        Assert.Equal(HttpStatusCode.OK, coreResponse.StatusCode);
        Assert.Contains("name=\"do\" value=\"restart\"", core);
        Assert.Matches(@"href=""/containers/caddy-caddy-1/confirm/stop""", core);
        Assert.DoesNotContain("name=\"do\" value=\"stop\"", core);                                  // the question comes first, not a post
        Assert.Contains("href=\"/containers/caddy-caddy-1/terminal\"", core);

        // a loose container of the family: all of them, Stop is the button itself
        var (one, oneResponse) = await GetAsync(kit, "/containers/" + loose, owner.Token);
        Assert.Equal(HttpStatusCode.OK, oneResponse.StatusCode);
        Assert.Contains("name=\"do\" value=\"restart\"", one);
        Assert.Contains("name=\"do\" value=\"pause\"", one);
        Assert.Contains("name=\"do\" value=\"stop\"", one);
        Assert.Contains("href=\"/containers/" + loose + "/terminal\"", one);
        var (logs, _) = await GetAsync(kit, "/logs?c=caddy-caddy-1", owner.Token);
        Assert.Contains("href=\"/containers/caddy-caddy-1/terminal\"", logs);
        Assert.Contains("href=\"/containers/" + loose + "/terminal\"", (await GetAsync(kit, "/logs?c=" + loose, owner.Token)).Html);                         // the logs page offers the terminal where the list does

        // a second container of the app's own project: Stop and Pause greyed with the reason, Restart stays
        var (sib, _) = await GetAsync(kit, "/containers/" + sibling, owner.Token);
        Assert.Contains("name=\"do\" value=\"restart\"", sib);
        Assert.DoesNotContain("name=\"do\" value=\"stop\"", sib);
        Assert.DoesNotContain("name=\"do\" value=\"pause\"", sib);
        Assert.Contains("aria-disabled=\"true\"", sib);
        var (list, _) = await GetAsync(kit, "/containers", owner.Token);
        string Row(string name) { var i = list.IndexOf(">" + name + "<", StringComparison.Ordinal); var end = list.IndexOf("</tr>", i, StringComparison.Ordinal); return list[i..end]; }
        Assert.Contains("aria-disabled=\"true\"", Row(sibling));
        Assert.DoesNotMatch(@"/go/[0-9a-f-]+/(stop|pause)""", Row(sibling));
        Assert.Matches(@"/go/[0-9a-f-]+/restart""", Row(sibling));
        Assert.Matches(@"/go/[0-9a-f-]+/stop""", Row("caddy-caddy-1"));                              // the core's stop is a place in the row now (it leads to the question)
        Assert.Matches(@"/go/[0-9a-f-]+/terminal""", Row("caddy-caddy-1"));
        Assert.Matches(@"/go/[0-9a-f-]+/stop""", Row(loose));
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
        Assert.Matches("href=\"http://[^\"/]+:18080\"", list);                                         // a port is a link to the container on this machine (a new tab), not a text
        Assert.Contains("href=\"/stacks/demo\"", list);                                                    // the stack as a link
        Assert.Contains("href=\"/containers/demo-web-1\"", list);                                          // the name leads to the whole page (no side panel)
        Assert.DoesNotContain("/panels/containers/", list);
        Assert.Contains("class=\"t-gap\"", list);                                                          // a place a row lacks is a gap, so the icons keep their places
        Assert.Contains("badge ok", list);
        Assert.DoesNotContain("class=\"t-menu\"", list);                                                      // no menu of its own: the "..." is the base's row menu, the same entries as a stack's (C12)
        Assert.DoesNotContain("data-sheet", list);                                                           // the app's own sheet is gone
        Assert.Contains("class=\"t-more row-more cl-sheet\"", list);                                        // base's row menu (top layer, phone sheet), decision 539
        string Row(string name) { var i = list.IndexOf(">" + name + "<", StringComparison.Ordinal); var end = list.IndexOf("</tr>", i, StringComparison.Ordinal); return list[i..end]; }
        Assert.Contains("href=\"/logs?c=demo-web-1\"", Row("demo-web-1"));                                    // its Logs lead to the one logs view
        // a question opens as a dialog over the list (C2): the link names the dialog, the address is still a page
        Assert.Matches(@"href=""/containers/caddy-caddy-1/confirm/stop""[^>]*data-dialog", Row("caddy-caddy-1"));            // only a core container's stop asks; the other stops are the button itself
        Assert.Contains("name=\"do\" value=\"start\"", Row("shop-api-1"));                                    // the button is the confirmation, as before
        Assert.Contains("/containers/caddy-caddy-1/confirm/stop", Row("caddy-caddy-1"));                    // the core's stop still asks first, as before
        Assert.DoesNotContain("name=\"do\" value=\"stop\"", Row("caddy-caddy-1"));
        Assert.DoesNotContain("name=\"do\" value=\"stop\"", Row("docker-app-app-1"));                       // the app's own container has no stop
        Assert.DoesNotContain("/confirm/stop", Row("docker-app-app-1"));
        // the old address of a sheet leads to the container's page; a word that names nothing leads nowhere
        var old = await kit.Client.SendAsync(kit.Get("/containers?sheet=c%3Ademo-web-1", owner.Token), TestContext.Current.CancellationToken);
        Assert.Equal("/containers/demo-web-1", old.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(kit, "/containers?sheet=c%3A..%2Fx", owner.Token)).Response.StatusCode);
        // the actions that fit a container's state: a stopped container's start is a form of its own, a stop and a restart ask first, the core's and the app's own have none
        Assert.Matches(@"action=""/go/[0-9a-f-]+/start""", Row("shop-api-1"));
        Assert.Matches(@"/go/[0-9a-f-]+/stop""", Row("demo-db-1"));
        Assert.Matches(@"/go/[0-9a-f-]+/restart""", Row("demo-db-1"));
        Assert.Matches(@"/go/[0-9a-f-]+/stop""", Row("caddy-caddy-1"));                                   // (MUI-3) the core's Stop has its place in the row like in the stacks list; it leads to the question
        Assert.DoesNotMatch(@"/go/[0-9a-f-]+/stop""", Row("docker-app-app-1"));
        Assert.DoesNotContain(">bad name", list);                      // a name that is no plain name is not shown
        Assert.Contains("t-explorer", list);                              // the list is the base's explorer table (not a live region: a redraw would lose a ticked row)

        foreach (var url in new[] { "/containers/demo-web-1", "/containers/demo-web-1?tab=settings", "/containers/demo-web-1?tab=load", "/containers/shop-api-1", "/containers/caddy-caddy-1?tab=settings" })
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
        Assert.Contains("href=\"/logs?c=demo-web-1\"", overview);   // Logs leads to the one logs view (C3, C4)
        var (_, oldLogs) = await GetAsync(kit, "/containers/demo-web-1?tab=logs", owner.Token);
        Assert.Equal(HttpStatusCode.SeeOther, oldLogs.StatusCode);       // the old tab address still works: it leads there
        Assert.Equal("/logs?c=demo-web-1", oldLogs.Headers.Location!.OriginalString);
        var (logs, _) = await GetAsync(kit, "/logs?c=demo-web-1", owner.Token);
        Assert.Contains("<b-log", logs);                              // the live log: the first lines are in the page, so it works without script
        Assert.Contains("a warning", logs);
        Assert.Contains("ll-error", logs);              // a line of the error stream is an error
        Assert.Contains("href=\"/api/logs/demo-web-1/download\"", logs);   // the download is a plain link
        var all = logs;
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
        foreach (var part in new[] { "/panels/containers/" + DockerApp.RowIds.Of("/containers/demo-web-1"), "/parts/containers/demo-web-1/load", "/parts/containers/demo-web-1/load?view=load" })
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
    public async Task A_question_names_the_thing_in_its_title_and_the_links_to_it_open_a_dialog_but_every_step_still_asks_first()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        engine.Clear();

        // C2: the title names the thing, the page is the same without script
        foreach (var (url, name) in new[] { ("/containers/demo-web-1/confirm/stop", "demo-web-1"), ("/containers/demo-web-1/confirm/restart", "demo-web-1"), ("/stacks/demo/confirm/down", "demo"), ("/stacks/demo/confirm/forget", "demo") })
        {
            var (page, response) = await GetAsync(kit, url, owner.Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Matches(@"id=""sheet-title"">[^<]*" + System.Text.RegularExpressions.Regex.Escape(name), page);
            Assert.Contains("action=\"" + url + "\"", page);                                          // its one button posts to this address
        }
        // the links to a question carry the dialog mark: in the stacks list's row menu and on the container list's menu
        var (list, _) = await GetAsync(kit, "/stacks?open=demo", owner.Token);
        Assert.Matches(@"href=""/stacks/demo/confirm/down""[^>]*data-dialog", list);
        Assert.Matches(@"href=""/stacks/caddy/confirm/stop""[^>]*data-dialog", list);
        // a post that carries no yes gets the question, not the step: a core stack's stop; down and forget are taken only at the question's own address
        var core = await kit.Client.SendAsync(kit.Post("/stacks/caddy", owner.Token, ("do", "stop")), TestContext.Current.CancellationToken);
        Assert.Equal("/stacks/caddy/confirm/stop", core.Headers.Location?.OriginalString);
        foreach (var verb in new[] { "down", "forget" })           // no button of a page posts these to it: only the question's own address takes them, with its yes
            Assert.NotEqual(HttpStatusCode.SeeOther, (await kit.Client.SendAsync(kit.Post("/stacks/demo", owner.Token, ("do", verb)), TestContext.Current.CancellationToken)).StatusCode);
        Assert.Empty(engine.Writes());                                                                  // asking, and the dialogs, changed nothing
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
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(kit, "/stacks/demo/confirm/restart", owner.Token)).Response.StatusCode);
        Assert.Empty(engine.Writes());                                        // asking changes nothing

        // the button is the confirmation (base decisions 465, 466): a post of a restart to the page itself starts it at once, no question
        var direct = await kit.Client.SendAsync(kit.Post("/containers/demo-web-1", owner.Token, ("do", "restart")), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.SeeOther, direct.StatusCode);
        Assert.StartsWith("/actions/", direct.Headers.Location!.OriginalString);
        var first = kit.App.Services.GetRequiredService<ActionRunner>();
        var firstId = direct.Headers.Location.OriginalString["/actions/".Length..];
        for (var i = 0; i < 100 && first.Find(firstId) is not { Done: true }; i++) await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.NotEqual(HttpStatusCode.SeeOther, (await kit.Client.SendAsync(kit.Post("/containers/demo-web-1", owner.Token, ("do", "kill")), TestContext.Current.CancellationToken)).StatusCode);   // only the verbs of the buttons

        // the answer to the question starts the job at once, without a proof of the person (decisions 52, 53, 67)
        var done = await kit.Client.SendAsync(kit.Post("/containers/demo-web-1/confirm/stop", owner.Token), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.SeeOther, done.StatusCode);
        Assert.StartsWith("/actions/", done.Headers.Location!.OriginalString);
        var runner = kit.App.Services.GetRequiredService<ActionRunner>();
        var id = done.Headers.Location.OriginalString["/actions/".Length..];
        for (var i = 0; i < 100 && runner.Find(id) is not { Done: true }; i++) await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal("ok", runner.Find(id)!.Outcome);
        Assert.Contains("POST /v1.47/containers/" + FakeEngine.ContainerId(1) + "/stop?t=10", engine.Writes());
        Assert.Equal(["docker.action.start", "docker.action.done", "docker.action.start", "docker.action.done"], (await kit.AuditAsync("docker.action")).Select(l => l.Event));   // the restart of the page and the stop      // the history line stays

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
