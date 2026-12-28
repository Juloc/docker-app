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
    public async Task The_list_and_a_stack_show_what_runs_inside_their_budgets()
    {
        await using var engine = new FakeEngine { Health = "unhealthy" };          // the demo web container needs a look
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);

        // the first page is the stacks list
        var (_, homeResponse) = await GetAsync(kit, "/", owner.Token);
        Assert.Equal(HttpStatusCode.SeeOther, homeResponse.StatusCode);
        Assert.Equal("/stacks", homeResponse.Headers.Location!.OriginalString);

        var (list, listResponse) = await GetAsync(kit, "/stacks", owner.Token);
        KeepsItsBudget("/stacks", listResponse);
        string Stack(string name) => "href=\"/stacks/" + name + "\"";
        Assert.Contains(Stack("shop"), list);
        Assert.Contains("class=\"fbar", list);                                      // one bar: search and filters
        Assert.Contains("Läuft 1/1", list);                                          // one badge for the state: caddy runs
        Assert.DoesNotContain(">demo-web-1<", list);                                // the containers are on the stack's page
        var (found, _) = await GetAsync(kit, "/stacks?q=sh", owner.Token);
        Assert.Contains(Stack("shop"), found);
        Assert.DoesNotContain(Stack("demo"), found);                                // the word searched cuts the list
        var (problems, _) = await GetAsync(kit, "/stacks?f=problems", owner.Token);
        Assert.Contains(Stack("demo"), problems);                                   // the demo web container is unhealthy
        Assert.DoesNotContain(Stack("caddy"), problems);                            // a stack that runs in order is no problem
        var (core, _) = await GetAsync(kit, "/stacks?tag=core", owner.Token);
        Assert.Contains(Stack("caddy"), core);
        Assert.DoesNotContain(Stack("demo"), core);
        var (none, noneResponse) = await GetAsync(kit, "/stacks?q=" + new string('x', 81), owner.Token);
        Assert.Equal(HttpStatusCode.OK, noneResponse.StatusCode);                   // a search that is too long is left out, not an error page
        Assert.Contains(Stack("shop"), none);
        // the old address of a row's sheet leads to the stack's page; the old address of an opened row shows the list
        var old = await kit.Client.SendAsync(kit.Get("/stacks?open=demo&sheet=s%3Ademo", owner.Token), TestContext.Current.CancellationToken);
        Assert.Equal("/stacks/demo", old.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(kit, "/stacks?open=demo&group=tag", owner.Token)).Response.StatusCode);

        // a stack's page opens on its overview (C11): the head, its containers with their row actions, the facts; Compose is the editor's page and the old tab address leads there
        var (overview, overviewResponse) = await GetAsync(kit, "/stacks/demo", owner.Token);
        Assert.Equal(HttpStatusCode.OK, overviewResponse.StatusCode);
        Assert.Contains("/stacks/demo/settings", overview);
        Assert.Contains(">demo-web-1<", overview);
        Assert.Contains("class=\"t-row", overview);                              // the containers in the same table as the list of containers
        Assert.Contains("class=\"tabbar", overview);
        var (_, composeResponse) = await GetAsync(kit, "/stacks/demo?tab=compose", owner.Token);
        Assert.Equal(HttpStatusCode.SeeOther, composeResponse.StatusCode);
        Assert.Equal("/stacks/demo/settings", composeResponse.Headers.Location!.OriginalString);
        var (stack, stackResponse) = await GetAsync(kit, "/stacks/demo?tab=history", owner.Token);
        Assert.Equal(HttpStatusCode.OK, stackResponse.StatusCode);
        Assert.Contains("class=\"tabbar", stack);
        Assert.DoesNotContain(">demo-web-1<", stack);                            // the history is not the overview
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(kit, "/stacks/nope?tab=versions", owner.Token)).Response.StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await GetAsync(kit, "/stacks/bad%20name?tab=versions", owner.Token)).Response.StatusCode);
    }

    [GeneratedRegex(@"aria-label=""([^""]+)""")]
    private static partial Regex Labels();

    /// <summary>The words of the buttons of one block of a page (from the class named to its end), in order.</summary>
    private static string[] ButtonsOf(string html, string marker)
    {
        var at = html.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(at >= 0, marker);
        var end = html.IndexOf("</dl>", at, StringComparison.Ordinal);
        var block = html[at..(end < 0 ? html.Length : end)];
        return [.. Labels().Matches(block).Select(m => m.Groups[1].Value)];
    }

    [GeneratedRegex(@"<span class=""grow"">([^<]+)</span>")]
    private static partial Regex MenuWords();

    /// <summary>The words of the actions behind the top bar's three dots: the text after each icon of a link or a button.</summary>
    [GeneratedRegex(@"</svg>(?:<span class=""grow"">)?([^<]+)(?:</span>)?</(?:a|button)>")]
    private static partial Regex TopWords();

    [Fact]
    public async Task Every_logs_button_leads_to_the_one_logs_view_with_the_containers_chosen()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);

        foreach (var url in new[] { "/stacks", "/stacks/demo", "/containers", "/containers/demo-web-1", "/containers/demo-web-1/terminal" })
        {
            var (html, response) = await GetAsync(kit, url, owner.Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.DoesNotContain("?tab=logs", html);                          // the container page's Logs tab is gone: no button leads to it
        }
        var (stack, _) = await GetAsync(kit, "/stacks/demo", owner.Token);
        Assert.Matches(@"href=""/logs\?c=demo-[a-z0-9-]+(&amp;c=demo-[a-z0-9-]+)*""", stack);   // a stack's Logs: its containers chosen
        var (one, oneResponse) = await GetAsync(kit, "/logs?c=demo-web-1", owner.Token);
        Assert.Equal(HttpStatusCode.OK, oneResponse.StatusCode);
        Assert.Contains("<b-log", one);
        var (several, _) = await GetAsync(kit, "/logs?c=demo-web-1&c=demo-db-1", owner.Token);
        Assert.Contains("class=\"fbar", several);                                                  // the same page: the pick of containers in the bar, both ticked
        Assert.Matches("<option value=\"demo-db-1\" selected", several);
    }

    [Fact]
    public async Task The_stacks_list_has_an_update_filter_and_update_all_and_no_separate_check_button()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);

        foreach (var url in new[] { "/stacks", "/containers" })
        {
            var (html, _) = await GetAsync(kit, url, owner.Token);
            Assert.DoesNotContain("Check for updates", html);                  // C7: no second way into the check on the lists
            Assert.DoesNotContain("Updates prüfen", html);
            Assert.Contains("href=\"/updates\"", html);                       // "Update all" stays in the bar (it leads to the list, whose button starts it)
        }
        var (list, _) = await GetAsync(kit, "/stacks", owner.Token);
        Assert.Contains("name=\"u\"", list);                                  // the filter "Update" with its number
        var (filtered, filteredResponse) = await GetAsync(kit, "/stacks?f=update", owner.Token);   // the old address of the chip
        Assert.Equal(HttpStatusCode.OK, filteredResponse.StatusCode);
        Assert.Matches("<option value=\"yes\" selected[^>]*>verfügbar \\(0\\)<", filtered);
    }

    [Fact]
    public async Task The_update_window_is_saved_only_by_whom_may_change_the_settings()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        var admin = await kit.AddPersonAsync("Test Admin", "admin");
        await LookAsync(kit);

        // the window is set under the settings (decision 263): the updates page names it in one line that leads there
        var (list, _) = await GetAsync(kit, "/updates", admin.Token);
        Assert.Contains("href=\"/settings/updates\"", list);
        var (old, oldResponse) = await GetAsync(kit, "/updates?edit=window", admin.Token);
        Assert.Equal("/settings/updates", oldResponse.Headers.Location!.OriginalString);
        var (settingsPage, _) = await GetAsync(kit, "/settings/updates", admin.Token);
        Assert.Contains(DockerApp.Updates.UpdateRules.WindowOnKey, settingsPage);
        Assert.Contains("action=\"/settings/updates?card=window\"", settingsPage);
        Assert.Contains("name=\"need\"", settingsPage);
        var saved = await kit.Client.SendAsync(kit.Post("/settings/updates?card=window", admin.Token, (DockerApp.Updates.UpdateRules.WindowOnKey, "1"), (DockerApp.Updates.UpdateRules.WindowDaysKey, "all"), (DockerApp.Updates.UpdateRules.WindowStartKey, "2"), (DockerApp.Updates.UpdateRules.WindowHoursKey, "2"), (DockerApp.Updates.UpdateRules.CheckHoursKey, "6")), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.SeeOther, saved.StatusCode);
        Assert.Equal("/settings/updates", saved.Headers.Location!.OriginalString);
        var wrong = await kit.Client.SendAsync(kit.Post("/settings/updates?card=window", admin.Token, (DockerApp.Updates.UpdateRules.WindowOnKey, "1"), (DockerApp.Updates.UpdateRules.WindowStartKey, "99")), TestContext.Current.CancellationToken);
        Assert.NotEqual(HttpStatusCode.SeeOther, wrong.StatusCode);                // a wrong value stays at its field and saves nothing

        // a person without the settings' permission is led to the list and a post is refused (the guard is unchanged)
        var (_, closed) = await GetAsync(kit, "/settings/updates", owner.Token);
        Assert.Equal("/updates", closed.Headers.Location!.OriginalString);
        var refused = await kit.Client.SendAsync(kit.Post("/settings/updates?card=window", owner.Token, (DockerApp.Updates.UpdateRules.WindowOnKey, "1"), (DockerApp.Updates.UpdateRules.WindowStartKey, "5"), (DockerApp.Updates.UpdateRules.WindowDaysKey, "all"), (DockerApp.Updates.UpdateRules.WindowHoursKey, "2"), (DockerApp.Updates.UpdateRules.CheckHoursKey, "6")), TestContext.Current.CancellationToken);
        Assert.NotEqual("/settings/updates", refused.Headers.Location?.OriginalString);     // not taken for saved
        var (after, _) = await GetAsync(kit, "/settings/updates", admin.Token);
        Assert.Contains("value=\"2\"", after);
        Assert.DoesNotContain("value=\"5\"", after);                                       // nothing was stored
    }

    [Fact]
    public async Task A_look_that_failed_says_so_and_the_pages_still_answer()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        // no look yet at all: the page says Docker has not been asked, it does not fail
        var (list, response) = await GetAsync(kit, "/stacks", owner.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(list.Contains("notice") || list.Contains("empty"), "the list says what it can");
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(kit, "/stacks", owner.Token)).Response.StatusCode);
    }
}
