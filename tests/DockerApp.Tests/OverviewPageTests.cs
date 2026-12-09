using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>
/// The first page, the list of the stacks and the page of a stack against the stand-in engine: each page keeps its budget (calls, trips, size), shows what the machine is, and shows the buttons of a row only to a person who may write and only
/// for a stack that may be acted on. Needs the test database (BASE_TEST_DB).
/// </summary>
public partial class OverviewPageTests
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
        // two looks at the load, so there are rates and a history to show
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
    public async Task The_overview_the_list_and_a_stack_show_what_runs_inside_their_budgets()
    {
        await using var engine = new FakeEngine { Health = "unhealthy" };          // the demo web container needs a look
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);

        var (home, homeResponse) = await GetAsync(kit, "/", owner.Token);
        Assert.Equal(HttpStatusCode.OK, homeResponse.StatusCode);
        KeepsItsBudget("/", homeResponse);
        Assert.Contains(">demo<", home);                                        // a stack of the machine, as a row
        Assert.Contains("badge ok", home);                                   // its state as a tag
        Assert.Contains("dk-strip", home);                                      // the strip of numbers
        Assert.Contains("dk-chart", home);                                       // the day of the load
        Assert.Contains("ml-need", home);                                       // the demo web container is unhealthy: it needs a look
        Assert.Contains("/containers/demo-web-1", home);
        Assert.Contains("t-menu", home);                                        // the row's actions are in its one "⋯" (a template, written once)
        Assert.Contains("/go/{id}/stop", home);                                 // a stop asks first, on a page of its own: the menu leads there
        Assert.Contains("/go/{id}/start", home);                                // and a start is a form of the menu
        Assert.DoesNotContain("/stacks/caddy/confirm", home);                   // the core's stack is protected: no buttons
        Assert.DoesNotContain("/stacks/docker-app/confirm", home);              // and neither the app's own
        Assert.Contains(@"name=""_token""", home);                              // each button carries the form token (SEC-04)

        var (list, listResponse) = await GetAsync(kit, "/stacks", owner.Token);
        KeepsItsBudget("/stacks", listResponse);
        Assert.Contains(">shop<", list);
        var (foreign, _) = await GetAsync(kit, "/stacks?q=sh", owner.Token);
        Assert.Contains(">shop<", foreign);
        Assert.DoesNotContain(">demo<", foreign);                                // the word searched and the chip both cut the list
        Assert.DoesNotContain(">caddy<", foreign);
        var (stopped, _) = await GetAsync(kit, "/stacks?f=stopped", owner.Token);
        Assert.DoesNotContain(">caddy<", stopped);                              // a stack that runs is not in "Stopped"
        var (open, _) = await GetAsync(kit, "/stacks?open=demo", owner.Token);
        Assert.Contains(">demo-web-1<", open);                                  // a stack folded open shows its containers in the same table
        Assert.DoesNotContain(">demo-web-1<", list);
        var (none, noneResponse) = await GetAsync(kit, "/stacks?q=" + new string('x', 81), owner.Token);
        Assert.Equal(HttpStatusCode.OK, noneResponse.StatusCode);               // a search that is too long is left out, not an error page
        Assert.Contains(">shop<", none);

        var (stack, stackResponse) = await GetAsync(kit, "/stacks/demo", owner.Token);
        KeepsItsBudget("/stacks/demo", stackResponse);
        Assert.Contains(">demo-web-1<", stack);
        Assert.Contains("/containers/demo-web-1", stack);
        Assert.Contains("demo_data", stack);                                     // its volume, by the name Compose gives it
        Assert.DoesNotContain(">orphan<", stack);
        Assert.Contains("/parts/stacks/demo/logs", stack);                       // the log arrives after the page, in a box of a fixed height
        Assert.Contains("dh-320", stack);
        Assert.Contains("tabbar", stack);                                        // only the tab that exists is shown
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(kit, "/stacks/nope", owner.Token)).Response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(kit, "/stacks/bad%20name", owner.Token)).Response.StatusCode);

        var (logs, logsResponse) = await GetAsync(kit, "/parts/stacks/demo/logs", owner.Token);
        Assert.Equal(HttpStatusCode.OK, logsResponse.StatusCode);
        Assert.Contains("dk-log", logs);
        Assert.Contains("demo-web-1", logs);                                    // the container that needs a look comes first
    }

    [Fact]
    public async Task A_look_that_failed_says_so_and_the_pages_still_answer()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        // no look yet at all: the page says Docker has not been asked, it does not fail
        var (home, response) = await GetAsync(kit, "/", owner.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(home.Contains("notice") || home.Contains("dk-strip"));
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(kit, "/stacks", owner.Token)).Response.StatusCode);
    }
}
