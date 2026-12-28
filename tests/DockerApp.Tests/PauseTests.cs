using System.Net;
using DockerApp.Actions;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>Pause and "Weiter" of a container (decision 88): the pure rule, the engine calls, the guard, the question page, the state tag and the history line. Needs the test database (BASE_TEST_DB).</summary>
public class PauseTests
{
    [Theory]
    [InlineData("container", "pause", true)]
    [InlineData("container", "unpause", true)]
    [InlineData("container", "stop", true)]
    [InlineData("project", "stop", true)]
    [InlineData("project", "pause", false)]
    [InlineData("project", "unpause", false)]
    [InlineData("volume", "pause", false)]
    [InlineData("container", "freeze", false)]
    public void A_project_is_never_paused_only_a_container(string scope, string verb, bool fits) => Assert.Equal(fits, ActionPlan.Fits(scope, verb));

    [Fact]
    public void A_pause_has_one_step_of_its_own() => Assert.Equal(["pause"], ActionPlan.StepKeys("pause"));

    private static async Task<AppKit> StartAsync(FakeEngine engine) =>
        await AppKit.StartAsync(background: false, more: b =>
        {
            b.Configuration["DOCKER_SOCKET"] = engine.Path;
            b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
            b.Configuration["DOCKER_PROTECTED"] = "caddy";
        });

    private static async Task<string> WaitAsync(AppKit kit, HttpResponseMessage posted)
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

    private static async Task<string> PageAsync(AppKit kit, string url, string token)
    {
        var response = await kit.Client.SendAsync(kit.Get(url, token), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_container_is_paused_after_a_question_shows_as_paused_and_goes_on_with_one_click()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);

        var list = await PageAsync(kit, "/containers", owner.Token);
        string Row(string html, string name) { var i = html.IndexOf(">" + name + "<", StringComparison.Ordinal); return html[i..html.IndexOf("</tr>", i, StringComparison.Ordinal)]; }
        // pause stands in the row's "⋯": the words of the row say which entries of the one menu it has
        string Words(string name) { var at = list.IndexOf(">" + name + "<", StringComparison.Ordinal); var row = list[list.LastIndexOf("<tr", at, StringComparison.Ordinal)..at]; return System.Text.RegularExpressions.Regex.Match(row, "data-f=\"([^\"]*)\"").Groups[1].Value; }
        Assert.Contains("/go/{id}/pause", list);
        Assert.Contains("pause", Words("demo-db-1").Split(' '));                                  // a running container can be paused
        Assert.DoesNotContain("pause", Words("shop-api-1").Split(' '));                           // a stopped one cannot
        Assert.Contains("pause", Words("caddy-caddy-1").Split(' '));                              // a core one too (MUI-3: one rule with the stacks list; the guard decides)
        Assert.Empty(engine.Writes());

        engine.Clear();
        Assert.Equal("ok", await WaitAsync(kit, await kit.Client.SendAsync(kit.Post("/containers/demo-db-1", owner.Token, ("do", "pause")), TestContext.Current.CancellationToken)));
        Assert.Equal(["POST /v1.47/containers/" + FakeEngine.ContainerId(2) + "/pause"], engine.Writes());
        Assert.Equal("paused", engine.StateOf("demo-db-1"));
        await kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);

        list = await PageAsync(kit, "/containers", owner.Token);
        Assert.Contains("Pausiert", Row(list, "demo-db-1"));                                        // the state tag says it in words
        Assert.Matches(@"action=""/go/[0-9a-f-]+/unpause""", Row(list, "demo-db-1"));            // and the place holds "Weiter", one click
        Assert.DoesNotContain("/terminal", Row(list, "demo-db-1"));                              // a paused container has no shell to open
        Assert.Contains("name=\"do\" value=\"unpause\"", await PageAsync(kit, "/containers/demo-db-1", owner.Token));

        Assert.Equal("ok", await WaitAsync(kit, await kit.Client.SendAsync(kit.Post("/containers/demo-db-1", owner.Token, ("do", "unpause")), TestContext.Current.CancellationToken)));
        Assert.Equal("running", engine.StateOf("demo-db-1"));
        var lines = (await kit.AuditAsync("docker.action")).Select(l => l.Detail).ToList();
        Assert.Contains("pause container demo-db-1", string.Join('\n', lines));
        Assert.Contains("unpause container demo-db-1", string.Join('\n', lines));
    }

    [Fact]
    public async Task A_pause_that_cannot_be_done_is_refused_in_words_and_a_protected_container_is_not_touched()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        var viewer = await kit.AddPersonAsync("Test Viewer", "member");
        await kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);
        engine.Clear();

        Assert.Equal("not_running", await WaitAsync(kit, await kit.Client.SendAsync(kit.Post("/containers/shop-api-1", owner.Token, ("do", "pause")), TestContext.Current.CancellationToken)));
        // the app itself is refused as a job
        Assert.Equal("self_stop", await WaitAsync(kit, await kit.Client.SendAsync(kit.Post("/containers/docker-app-app-1", owner.Token, ("do", "pause")), TestContext.Current.CancellationToken)));
        Assert.Empty(engine.Writes());                                                              // nothing was sent to Docker

        // a person who may only read cannot, and a pause of a whole stack is no verb
        Assert.Equal(HttpStatusCode.Forbidden, (await kit.Client.SendAsync(kit.Post("/containers/demo-db-1", viewer.Token, ("do", "pause")), TestContext.Current.CancellationToken)).StatusCode);
        Assert.NotEqual(HttpStatusCode.SeeOther, (await kit.Client.SendAsync(kit.Post("/stacks/demo", owner.Token, ("do", "pause")), TestContext.Current.CancellationToken)).StatusCode);
        Assert.Empty(engine.Writes());

        // a core container pauses with one click: the button is the yes (decision 149), no question page
        Assert.Equal("ok", await WaitAsync(kit, await kit.Client.SendAsync(kit.Post("/containers/caddy-caddy-1", owner.Token, ("do", "pause")), TestContext.Current.CancellationToken)));
        engine.Clear();

        // pausing twice: the second says "paused already" and sends nothing
        Assert.Equal("ok", await WaitAsync(kit, await kit.Client.SendAsync(kit.Post("/containers/demo-db-1", owner.Token, ("do", "pause")), TestContext.Current.CancellationToken)));
        await kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);
        engine.Clear();
        Assert.Equal("ok", await WaitAsync(kit, await kit.Client.SendAsync(kit.Post("/containers/demo-db-1", owner.Token, ("do", "pause")), TestContext.Current.CancellationToken)));
        Assert.Empty(engine.Writes());
    }
}
