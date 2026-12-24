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
        Assert.Contains("data-name=\"shop\"", list);
        Assert.Contains("stk-strip", list);                                      // the strip of numbers
        Assert.Contains("stk-chips", list);                                      // the chips: state and the automatic tags
        Assert.Contains("tg-core", list);                                        // caddy is protected: Core
        var (found, _) = await GetAsync(kit, "/stacks?q=sh", owner.Token);
        Assert.Contains("data-name=\"shop\"", found);
        Assert.DoesNotContain("data-name=\"demo\"", found);                      // the word searched cuts the list
        Assert.DoesNotContain("data-name=\"caddy\"", found);
        var (problems, _) = await GetAsync(kit, "/stacks?f=problems", owner.Token);
        Assert.Contains("data-name=\"demo\"", problems);                         // the demo web container is unhealthy
        Assert.DoesNotContain("data-name=\"caddy\"", problems);                  // a stack that runs in order is no problem
        var (core, _) = await GetAsync(kit, "/stacks?tag=core&group=tag", owner.Token);
        Assert.Contains("data-name=\"caddy\"", core);
        Assert.DoesNotContain("data-name=\"demo\"", core);
        Assert.Contains("stk-grp", core);                                        // grouped by tag: a head per group
        var (open, openResponse) = await GetAsync(kit, "/stacks?open=demo", owner.Token);
        KeepsItsBudget("/stacks?open=demo", openResponse);
        Assert.Contains(">demo-web-1<", open);                                  // a stack opened shows its containers in the same grid
        Assert.DoesNotContain(">demo-web-1<", list);
        Assert.Contains("aria-expanded=\"true\"", open);
        var (none, noneResponse) = await GetAsync(kit, "/stacks?q=" + new string('x', 81), owner.Token);
        Assert.Equal(HttpStatusCode.OK, noneResponse.StatusCode);               // a search that is too long is left out, not an error page
        Assert.Contains("data-name=\"shop\"", none);

        // the parts of the script: the containers of one stack and the sheet of a row
        var (kids, kidsResponse) = await GetAsync(kit, "/parts/stacks-list/demo?h=%2Fstacks", owner.Token);
        Assert.Equal(HttpStatusCode.OK, kidsResponse.StatusCode);
        Assert.Contains(">demo-web-1<", kids);
        Assert.Contains("stk-foot", kids);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(kit, "/parts/stacks-list/nope", owner.Token)).Response.StatusCode);
        // the "..." of a row is the base's row menu (C12): no sheet part, no sheet in the address; the old address leads to the stack's page
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(kit, "/parts/stacks-sheet?s=c%3Ademo-web-1&h=%2Fstacks", owner.Token)).Response.StatusCode);
        var (menuPage, _) = await GetAsync(kit, "/stacks?open=demo", owner.Token);
        Assert.DoesNotContain("stk-sheet", menuPage);
        Assert.DoesNotContain("data-sheet", menuPage);
        Assert.Contains("class=\"row-more q-more\"", menuPage);
        var old = await kit.Client.SendAsync(kit.Get("/stacks?open=demo&sheet=s%3Ademo", owner.Token), TestContext.Current.CancellationToken);
        Assert.Equal("/stacks/demo", old.Headers.Location?.OriginalString);

        // a stack's page opens on its overview (C11): the head, its containers with their row actions, the facts; Compose is the editor's page and the old tab address leads there
        var (overview, overviewResponse) = await GetAsync(kit, "/stacks/demo", owner.Token);
        Assert.Equal(HttpStatusCode.OK, overviewResponse.StatusCode);
        Assert.Contains("stk-ph", overview);
        Assert.Contains(">demo-web-1<", overview);
        Assert.Contains("stk-ov-facts", overview);
        Assert.Contains("stk-tabs", overview);
        var (_, composeResponse) = await GetAsync(kit, "/stacks/demo?tab=compose", owner.Token);
        Assert.Equal(HttpStatusCode.SeeOther, composeResponse.StatusCode);
        Assert.Equal("/stacks/demo/edit", composeResponse.Headers.Location!.OriginalString);
        var (stack, stackResponse) = await GetAsync(kit, "/stacks/demo?tab=history", owner.Token);
        Assert.Equal(HttpStatusCode.OK, stackResponse.StatusCode);
        Assert.Contains("stk-ph", stack);
        Assert.DoesNotContain(">demo-web-1<", stack);                            // the history is not the overview
        Assert.Contains("stk-tabs", stack);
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

    /// <summary>The names of the actions that stand as keys in a phone's top bar (the search is not one of the page's actions).</summary>
    [GeneratedRegex(@"class=""[^""]*\btop-act\b[^""]*\btop-key\b[^""]*""[^>]*aria-label=""([^""]+)""")]
    private static partial Regex KeyWords();

    /// <summary>The words of the pill's actions: its buttons' labels and the entries behind its three dots.</summary>
    [GeneratedRegex(@"<span class=""(?:act-label|grow)"">([^<]+)</span>")]
    private static partial Regex PillWords();

    [Fact]
    public async Task The_row_menu_and_the_head_of_a_stack_show_the_same_actions_in_the_same_order()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);

        var (list, _) = await GetAsync(kit, "/stacks", owner.Token);
        var (page, _) = await GetAsync(kit, "/stacks/demo", owner.Token);
        var row = list.IndexOf("data-name=\"demo\"", StringComparison.Ordinal);
        var menu = list.IndexOf("class=\"menu\"", row, StringComparison.Ordinal);
        var inMenu = MenuWords().Matches(list[menu..list.IndexOf("</b-menu>", menu, StringComparison.Ordinal)]).Select(m => m.Groups[1].Value).ToArray();
        // the page's actions stand in the top bar (base decisions 748, 877): on a phone as keys, the rest and the keys' twins behind the three dots; on a computer in the pill. The head has no row of its own
        var at = page.IndexOf("act-menu", StringComparison.Ordinal);
        Assert.True(at >= 0, "the page has its actions in the top bar");
        Assert.DoesNotContain("stk-pa-row", page);
        var behindDots = MenuWords().Matches(page[at..page.IndexOf("</div>", at, StringComparison.Ordinal)]).Select(m => m.Groups[1].Value).ToArray();
        var keys = KeyWords().Matches(page).Select(m => m.Groups[1].Value).ToArray();
        var pillAt = page.IndexOf("actions-dock", StringComparison.Ordinal);
        var pill = PillWords().Matches(page[pillAt..page.IndexOf("</div></div></div>", pillAt, StringComparison.Ordinal)]).Select(m => m.Groups[1].Value).ToArray();
        Assert.True(inMenu.Length > 6, "the menu has the whole set");
        // the page's own tabs (Compose, Env, Versions) are not repeated in its head: the rest is the menu's set in the menu's order, once in each place
        string[] tabs = ["Compose", "Env", "Versionen"];
        var expected = inMenu.Where(b => !tabs.Contains(b)).ToArray();
        Assert.Equal(expected, behindDots);
        Assert.Equal(expected, pill);
        Assert.NotEmpty(keys);
        Assert.Equal(expected.Take(keys.Length).ToArray(), keys);
    }

    [Fact]
    public async Task Every_logs_button_leads_to_the_one_logs_view_with_the_containers_chosen()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);

        foreach (var url in new[] { "/stacks?open=demo", "/stacks/demo", "/containers", "/containers/demo-web-1", "/containers/demo-web-1/terminal", "/parts/stacks-list/demo?h=%2Fstacks" })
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
        Assert.Contains("cchips", several);                                                         // the same page, the choice made
    }

    [Fact]
    public async Task The_stacks_list_has_an_updates_chip_and_update_all_and_no_separate_check_button()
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
        Assert.Contains("href=\"/stacks?f=update\"", list);                   // the chip "Updates"
        var (filtered, filteredResponse) = await GetAsync(kit, "/stacks?f=update", owner.Token);
        Assert.Equal(HttpStatusCode.OK, filteredResponse.StatusCode);
        Assert.Contains("aria-current=\"true\"", filtered);
    }

    [Fact]
    public async Task The_update_window_is_edited_only_on_the_updates_page_and_the_old_address_leads_there()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        var admin = await kit.AddPersonAsync("Test Admin", "admin");
        await LookAsync(kit);

        // the window is set under the settings (decision 260): the updates page names it in one line that leads there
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
        Assert.True(list.Contains("notice") || list.Contains("stk-strip"), "the list says what it can");
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(kit, "/stacks", owner.Token)).Response.StatusCode);
    }
}
