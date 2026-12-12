using System.Net;
using Base.Core;
using Base.Service;
using DockerApp.Actions;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>
/// The actions on a started app with a stand-in Docker engine (DESIGN 4.10): no step-up is asked (one click), the security history gets its lines, a refusal is the outcome, one action runs at a time, and every
/// page of V1 is written without an error. Needs the test database (BASE_TEST_DB).
/// </summary>
public class ActionTests
{
    private static async Task<AppKit> StartAsync(FakeEngine engine, string? protectedNames = null) =>
        await AppKit.StartAsync(more: b =>
        {
            b.Configuration["DOCKER_SOCKET"] = engine.Path;
            b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
            if (protectedNames is not null) b.Configuration["DOCKER_PROTECTED"] = protectedNames;
        });

    /// <summary>Runs a service the way a request does: the person's session, then the order of a call (permission, input, work).</summary>
    private static async Task<Result<ActionId>> StartAsOwner(AppKit kit, string token, StartActionInput input)
    {
        await using var scope = kit.App.Services.CreateAsyncScope();
        var request = scope.ServiceProvider.GetRequiredService<RequestScope>();
        request.Enter();
        await request.ResolveCallerAsync(token, TestContext.Current.CancellationToken);
        return await request.Run(scope.ServiceProvider.GetRequiredService<StartAction>(), input, TestContext.Current.CancellationToken);
    }

    private static async Task<ActionView> WaitDoneAsync(AppKit kit, string id)
    {
        var runner = kit.App.Services.GetRequiredService<ActionRunner>();
        for (var i = 0; i < 200; i++)
        {
            if (runner.Find(id) is { Done: true } view) return view;
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
        throw new TimeoutException("The action did not end.");
    }

    /// <summary>The requests to the engine that start or stop something (the watchers read from the start of the app; those are no writes).</summary>
    private static string[] Writes(FakeEngine engine) => engine.Writes();

    private static async Task LookAsync(AppKit kit)
    {
        await kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);
        await kit.App.Services.GetRequiredService<LoadSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task An_action_needs_no_fresh_proof_and_runs_at_once_for_a_person_who_may_write()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        engine.Clear();

        // no confirm of the session before: one click is enough (DECISIONS 52, 53, 67), and the history still gets its lines
        var started = await StartAsOwner(kit, owner.Token, new StartActionInput("project", "restart", "demo"));
        Assert.True(started.Ok, started.Error?.Code);
        await WaitDoneAsync(kit, started.Value.Id);
        Assert.Equal(4, engine.Writes().Length);                                                   // stop two, start two
        // the job is done in memory before its last history line is written: wait for the line (dev was red on a slow runner)
        string[] lines = [];
        for (var until = DateTime.UtcNow.AddSeconds(15); DateTime.UtcNow < until; await Task.Delay(50, TestContext.Current.CancellationToken))
            if ((lines = [.. (await kit.AuditAsync("docker.action")).Select(l => l.Event)]).Length >= 2) break;
        Assert.Equal(["docker.action.start", "docker.action.done"], lines);
        Assert.False(new StartAction(kit.App.Services.GetRequiredService<ActionRunner>()).Info.StepUp is not null, "the action declares no step-up");
    }

    [Fact]
    public async Task A_person_who_may_only_read_cannot_start_an_action()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var reader = await kit.AddPersonAsync("Test Reader", "member");
        await LookAsync(kit);
        engine.Clear();
        Assert.Equal(ErrorKind.Forbidden, (await StartAsOwner(kit, reader.Token, new StartActionInput("project", "restart", "demo"))).Error!.Kind);
        Assert.Empty(Writes(engine));
        Assert.Empty(await kit.AuditAsync("docker.action"));
    }

    [Fact]
    public async Task A_wrong_input_is_refused_before_the_proof_is_asked_for_and_a_person_without_the_right_is_refused_first()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        foreach (var bad in new[] { new StartActionInput("project", "kill", "demo"), new StartActionInput("pod", "stop", "demo"), new StartActionInput("project", "stop", "../etc"), new StartActionInput("project", "stop", ""), new StartActionInput("project", "stop", "a b") })
            Assert.Equal("invalid", (await StartAsOwner(kit, owner.Token, bad)).Error!.Code);       // an invalid input says so
        var nobody = await kit.AddPersonAsync("Test Nobody", "member");
        Assert.Equal(ErrorKind.Forbidden, (await StartAsOwner(kit, nobody.Token, new StartActionInput("project", "stop", "demo"))).Error!.Kind);
        Assert.Empty(Writes(engine));
    }

    [Fact]
    public async Task A_confirmed_action_runs_the_steps_and_leaves_a_line_when_it_starts_and_when_it_ends()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);

        var id = (await StartAsOwner(kit, owner.Token, new StartActionInput("project", "restart", "demo"))).Value.Id;
        var job = await WaitDoneAsync(kit, id);
        Assert.Equal("ok", job.Outcome);
        Assert.All(job.Steps, s => Assert.Equal(StepState.Done, s.State));
        Assert.Equal(["stop", "start", "health"], job.Steps.Select(s => s.Key));
        Assert.Equal("demo-web-1, demo-db-1", job.Steps[0].Detail);
        Assert.Equal(100, job.Percent);

        var lines = await kit.AuditAsync("docker.action");
        Assert.Equal(["docker.action.start", "docker.action.done"], lines.Select(l => l.Event));
        Assert.Equal("restart project demo", lines[0].Detail);
        Assert.StartsWith("restart project demo: ok (", lines[1].Detail);
        Assert.DoesNotContain("Test Owner", string.Join(" ", lines.Select(l => l.Detail)));       // the person is the line's own field, never part of the words
    }

    [Fact]
    public async Task A_core_container_asks_first_for_a_person_and_stops_once_the_person_said_yes_and_the_history_says_so()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine, protectedNames: "demo-db-1");
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);

        var asked = await StartAsOwner(kit, owner.Token, new StartActionInput("container", "stop", "demo-db-1"));
        Assert.Equal("confirm_core", asked.Error!.Code);                                          // a question, not a job: no line, nothing sent
        Assert.Empty(await kit.AuditAsync("docker.action"));
        Assert.Empty(Writes(engine));

        var job = await WaitDoneAsync(kit, (await StartAsOwner(kit, owner.Token, new StartActionInput("container", "stop", "demo-db-1", Confirmed: true))).Value.Id);
        Assert.Equal("ok", job.Outcome);
        Assert.Equal(["docker.action.start", "docker.action.done"], (await kit.AuditAsync("docker.action")).Select(l => l.Event));
    }

    [Fact]
    public async Task The_app_itself_may_be_restarted_but_a_person_cannot_stop_it_even_with_a_yes_and_the_outcome_and_the_history_say_so()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);

        var job = await WaitDoneAsync(kit, (await StartAsOwner(kit, owner.Token, new StartActionInput("container", "stop", "docker-app-app-1", Confirmed: true))).Value.Id);
        Assert.Equal("self_stop", job.Outcome);
        Assert.Equal(StepState.Failed, job.Steps[0].State);
        var lines = await kit.AuditAsync("docker.action");
        Assert.Equal(["docker.action.start", "docker.action.failed"], lines.Select(l => l.Event));
        Assert.StartsWith("stop container docker-app-app-1: self_stop", lines[1].Detail);
        Assert.Empty(Writes(engine));
    }

    [Fact]
    public async Task An_action_for_something_that_is_not_on_the_machine_does_not_start_and_leaves_no_line()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        engine.Clear();
        Assert.Equal(ErrorKind.NotFound, (await StartAsOwner(kit, owner.Token, new StartActionInput("project", "stop", "nope"))).Error!.Kind);
        Assert.Equal(ErrorKind.NotFound, (await StartAsOwner(kit, owner.Token, new StartActionInput("container", "stop", "nope-1"))).Error!.Kind);
        Assert.Equal(ErrorKind.NotFound, (await StartAsOwner(kit, owner.Token, new StartActionInput("project", "stop", "apps"))).Error!.Kind);       // the stack of the family's own things is no Compose project
        Assert.Empty(Writes(engine));
        Assert.Empty(await kit.AuditAsync("docker.action"));
    }

    [Fact]
    public async Task Only_one_action_runs_at_a_time()
    {
        await using var engine = new FakeEngine { WriteDelay = TimeSpan.FromMilliseconds(700) };
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);

        var first = await StartAsOwner(kit, owner.Token, new StartActionInput("project", "stop", "demo"));
        Assert.True(first.Ok);
        var second = await StartAsOwner(kit, owner.Token, new StartActionInput("container", "stop", "demo-web-1"));
        Assert.Equal("action_busy", second.Error!.Code);
        await WaitDoneAsync(kit, first.Value.Id);
        Assert.Single(await kit.AuditAsync("docker.action.start"));
    }

    [Fact]
    public async Task An_unhealthy_container_after_a_start_is_a_failed_action()
    {
        await using var engine = new FakeEngine { Health = "unhealthy" };
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        var job = await WaitDoneAsync(kit, (await StartAsOwner(kit, owner.Token, new StartActionInput("container", "restart", "demo-web-1"))).Value.Id);
        Assert.Equal("unhealthy", job.Outcome);
        Assert.Equal(StepState.Failed, job.Steps.Single(s => s.Key == "health").State);
        Assert.Equal("docker.action.failed", (await kit.AuditAsync("docker.action")).Last().Event);
    }

    [Fact]
    public async Task Every_page_of_V1_is_written_with_its_numbers_and_no_text_of_docker_is_markup()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var admin = await kit.AddPersonAsync("Test Admin", "admin");
        await LookAsync(kit);
        var id = (await StartAsOwner(kit, admin.Token, new StartActionInput("project", "restart", "demo"))).Value.Id;
        await WaitDoneAsync(kit, id);

        async Task<string> Page(string url, HttpStatusCode status = HttpStatusCode.OK)
        {
            var response = await kit.Client.SendAsync(kit.Get(url, admin.Token), TestContext.Current.CancellationToken);
            var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.True(status == response.StatusCode, $"{url}: {(int)response.StatusCode}");
            return html;
        }

        // the first page leads to the stacks; the list has the strip, the chips and a row per stack that opens its containers
        var home = await kit.Client.SendAsync(kit.Get("/", admin.Token), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.SeeOther, home.StatusCode);
        Assert.Equal("/stacks", home.Headers.Location!.OriginalString);
        var list = await Page("/stacks");
        Assert.Contains("stk-strip", list);
        Assert.Contains("stk-chips", list);
        Assert.Contains("data-name=\"shop\"", list);
        Assert.Contains("href=\"/containers/shop-api-1?from=stack\"", await Page("/stacks?open=shop"));
        // a container opened from its stack goes back to that stack's open row; opened from the list it goes back to the list
        static string Head(string html) => html[html.IndexOf("shell-head", StringComparison.Ordinal)..][..500];
        Assert.Contains("href=\"/stacks?open=shop\"", Head(await Page("/containers/shop-api-1?from=stack")));
        Assert.Contains("href=\"/containers\"", Head(await Page("/containers/shop-api-1")));
        var stack = await Page("/stacks?open=demo");
        Assert.Contains("href=\"/containers/demo-db-1?from=stack\"", stack);
        var versions = await Page("/stacks/demo?tab=history");
        Assert.Contains("stk-tabs", versions);                                                          // the head of the stack's page: its actions and the four tabs
        var container = await Page("/containers/demo-web-1");
        Assert.Contains("name=\"do\" value=\"stop\"", container);                                       // the button does it, no question page between
        Assert.Contains("class=\"bars\"", await Page("/containers/demo-web-1?tab=load"));
        container = await Page("/containers/demo-web-1?tab=logs");
        Assert.Contains("ready &lt;b&gt;now&lt;/b&gt;", container);                             // a log line is text, never markup
        Assert.DoesNotContain("ready <b>now</b>", container);
        Assert.Contains("class=\"resbox\"", await Page("/actions/" + id));
        Assert.Contains("Noch nicht geprüft", await Page("/updates"));                                // no check has been made yet                                 // no check has been made yet
        await Page("/stacks/nope?tab=versions", HttpStatusCode.NotFound);
        await Page("/containers/nope", HttpStatusCode.NotFound);
        await Page("/actions/" + new string('0', 32), HttpStatusCode.NotFound);
        await Page("/actions/not-an-id", HttpStatusCode.NotFound);
        Assert.Contains("<b-log", container);                                                  // the log is the live log; it follows its own stream, not a region
        Assert.Contains("data-stream=\"/api/live/logs", container);
        Assert.Contains("href=\"/api/logs/demo-web-1/download\"", container);
        // the parts the live regions ask for answer on their own
        foreach (var part in new[] { "/parts/stacks-list/demo", "/parts/stacks-sheet?s=s%3Ademo", "/parts/containers/demo-web-1/load", "/parts/actions/" + id })
            Assert.Contains("class=\"", await Page(part));
    }

    [Fact]
    public async Task A_person_who_may_not_read_the_app_gets_none_of_its_pages()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var nobody = await kit.AddPersonAsync("Test Nobody", "member");
        foreach (var url in new[] { "/", "/stacks", "/stacks/demo", "/containers/demo-web-1", "/containers", "/images", "/volumes", "/updates", "/stacks/demo?tab=history", "/parts/stacks-list/demo", "/parts/stacks-sheet?s=c%3Ademo-web-1", "/actions/" + new string('0', 32) })
            Assert.Equal(HttpStatusCode.Forbidden, (await kit.Client.SendAsync(kit.Get(url, nobody.Token), TestContext.Current.CancellationToken)).StatusCode);
        Assert.DoesNotContain(engine.Requests(), l => l.Contains("/logs"));          // nothing of a log is read for a person who may not read
    }
}
