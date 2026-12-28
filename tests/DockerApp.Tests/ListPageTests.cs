using System.Net;
using DockerApp.Machine;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>The five lists (stacks, containers, images, volumes, networks) look and work like one another: one bar of filters that say their numbers, one table, the same signs. Made-up engine only.</summary>
public partial class OverviewPageTests
{
    private static readonly string[] Lists = ["/stacks", "/containers", "/images", "/volumes", "/networks"];

    private static string Option(string value, string words) => "<option value=\"" + value + "\"[^>]*>" + System.Text.RegularExpressions.Regex.Escape(words) + "<";

    [Fact]
    public async Task Every_list_has_one_bar_one_table_and_the_name_of_the_page_only_for_the_phones_bar()
    {
        await using var engine = new FakeEngine { ExtraImages = true };
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);

        foreach (var url in Lists)
        {
            var (html, response) = await GetAsync(kit, url, owner.Token);
            Assert.True(response.StatusCode == HttpStatusCode.OK, url);
            KeepsItsBudget(url, response);
            Assert.Contains("class=\"fbar", html);
            Assert.Contains("t-explorer", html);
            Assert.DoesNotContain("<h1>", html);                       // the sidebar says where one is; the phone's bar says it for a phone
            Assert.DoesNotContain("stk-", html);
        }
        var (stacks, _) = await GetAsync(kit, "/stacks", owner.Token);
        Assert.Contains("Läuft 2/2", stacks);
        Assert.Contains(">Aus<", stacks);
        var (images, _) = await GetAsync(kit, "/images", owner.Token);
        foreach (var column in new[] { "Image", "Herkunft", "Stand", "Größe", "Benutzt von", "Datum", "Quelle" }) Assert.Contains(column, images);
        Assert.Contains("unused/old:1", images);
        var (volumes, _) = await GetAsync(kit, "/volumes", owner.Token);
        Assert.Contains(">demo_data<", volumes);
        var (networks, _) = await GetAsync(kit, "/networks", owner.Token);
        Assert.Contains(">db-intern<", networks);
    }

    [Fact]
    public async Task Each_filter_says_its_numbers_and_cuts_the_list()
    {
        await using var engine = new FakeEngine { ExtraImages = true };
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        async Task<string> Page(string url) => (await GetAsync(kit, url, owner.Token)).Html;

        var stacks = await Page("/stacks");
        Assert.Matches(Option("stopped", "Aus (1)"), stacks);
        Assert.DoesNotContain("href=\"/stacks/demo\"", await Page("/stacks?f=stopped"));
        Assert.Contains("href=\"/stacks/shop\"", await Page("/stacks?f=stopped"));

        var containers = await Page("/containers");
        Assert.Matches(Option("demo", "demo (2)"), containers);
        var demo = await Page("/containers?stack=demo");
        Assert.Contains(">demo-db-1<", demo);
        Assert.DoesNotContain(">shop-api-1<", demo);

        var images = await Page("/images");
        Assert.Matches("<option value=\"unused\"[^>]*>ungenutzt \\(\\d+\\)<", images);
        var unused = await Page("/images?f=unused");
        Assert.Contains("unused/old:1", unused);
        Assert.DoesNotContain(">demo (", unused.Split("<tbody>")[^1]);
        Assert.Contains(" von ", unused);                                // "n von m"
        Assert.DoesNotContain("unused/old:1", await Page("/images?f=used"));

        Assert.DoesNotContain(">orphan<", await Page("/volumes?f=used"));
        Assert.Contains(">orphan<", await Page("/volumes?f=unused"));
        Assert.Contains(">demo_data<", await Page("/volumes?stack=demo"));
        Assert.DoesNotContain(">orphan<", await Page("/volumes?stack=demo"));

        var internalOnly = await Page("/networks?a=internal");
        Assert.Contains(">db-intern<", internalOnly);
        Assert.DoesNotContain(">bridge</a>", internalOnly);
        Assert.Matches(Option("internal", "Intern (1)"), internalOnly);
    }

    [Fact]
    public async Task A_search_that_finds_nothing_keeps_the_bar_and_offers_to_take_it_off()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        foreach (var url in Lists)
        {
            var (html, response) = await GetAsync(kit, url + "?q=nothing-like-this", owner.Token);
            Assert.True(response.StatusCode == HttpStatusCode.OK, url);
            Assert.Contains("class=\"fbar", html);
            Assert.Contains("t-none", html);
            Assert.Contains("href=\"" + url + "\"", html);
        }
    }

    [Fact]
    public async Task A_person_who_may_only_read_sees_the_lists_without_a_single_key_that_changes_something()
    {
        await using var engine = new FakeEngine { ExtraImages = true };
        await using var kit = await StartAsync(engine);
        var viewer = await kit.AddPersonAsync("Test Viewer", "viewer");
        await LookAsync(kit);
        foreach (var url in Lists)
        {
            var (html, response) = await GetAsync(kit, url, viewer.Token);
            Assert.True(response.StatusCode == HttpStatusCode.OK, url);
            foreach (var verb in new[] { "stop", "start", "restart", "pause", "remove", "pull", "copy", "update" })
                Assert.DoesNotContain("name=\"do\" value=\"" + verb + "\"", html);
            Assert.DoesNotContain("form=\"bulk-", html);
            Assert.DoesNotContain("href=\"/cleanup\"", html);
            Assert.DoesNotContain("/terminal", html.Replace("data-terminal", "", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Sixty_stacks_three_hundred_images_and_long_names_keep_the_budgets()
    {
        await using var engine = new FakeEngine();
        const string long_ = "eine-sehr-lange-stack-benennung-die-nirgends-hineinpasst-und-trotzdem-lesbar-bleiben-muss";
        for (var i = 0; i < 59; i++) engine.AddProject("stack-" + i.ToString("00", System.Globalization.CultureInfo.InvariantCulture), "web", "running");
        engine.AddProject(long_, "web", "running");
        for (var i = 0; i < 300; i++) engine.AddImage("registry.example.com/many/image-" + i.ToString("000", System.Globalization.CultureInfo.InvariantCulture) + ":1.0", (i + 1) * 1024L * 1024);
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        foreach (var url in Lists)
        {
            var (html, response) = await GetAsync(kit, url, owner.Token);
            Assert.True(response.StatusCode == HttpStatusCode.OK, url);
            if (url is "/stacks" or "/containers") Assert.Contains(long_, html);
            if (url == "/images") Assert.Contains("after=", html);                       // a long list goes on with "Next"
        }
        var (images, _) = await GetAsync(kit, "/images?q=image-299", owner.Token);
        Assert.Contains("image-299:1.0", images);
    }

    [Fact]
    public async Task The_server_writes_the_keys_each_in_its_fixed_place_and_a_key_comes_back_to_the_list()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        foreach (var url in new[] { "/stacks", "/containers" })
        {
            var (html, _) = await GetAsync(kit, url, owner.Token);
            // every row has the same number of places, a place a row lacks is empty
            var places = System.Text.RegularExpressions.Regex.Matches(html, "<div class=\"t-acts\">(.*?)</div>")
                .Select(m => System.Text.RegularExpressions.Regex.Matches(m.Groups[1].Value, "<(a |button |span class=\"t-gap|span class=\"btn)").Count).ToList();
            var apps = url == "/stacks" ? 1 : 0;                                              // the loose containers' row is no stack: it has its logs only
            Assert.True(places.Count(n => n != places.Max()) <= apps, url + ": " + string.Join(",", places));
            Assert.Contains("form=\"row-keys\"", html);
            Assert.Contains("id=\"row-keys\"", html);
        }
        var id = DockerApp.RowIds.Of("/stacks/demo");
        var (list, _) = await GetAsync(kit, "/stacks", owner.Token);
        Assert.Contains("formaction=\"/go/" + id + "/restart\"", list);
        var pressed = await kit.Client.SendAsync(kit.Post("/go/" + id + "/restart", owner.Token, ("next", "/stacks")), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.SeeOther, pressed.StatusCode);
        Assert.StartsWith("/stacks", pressed.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task A_container_row_folds_open_to_its_health_and_restarts()
    {
        await using var engine = new FakeEngine { Health = "unhealthy" };
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        foreach (var url in new[] { "/containers", "/stacks/demo" })
        {
            var (html, response) = await GetAsync(kit, url + "?panel=" + DockerApp.RowIds.Of("/containers/demo-web-1"), owner.Token);
            Assert.True(response.StatusCode == HttpStatusCode.OK, url);
            Assert.Contains("class=\"facts", html);
            Assert.Contains("Nicht gesund", html);
            Assert.Contains("Neustarts", html);
        }
    }

    [Fact]
    public async Task Thirty_five_stacks_stay_light_and_no_row_carries_a_form()
    {
        await using var engine = new FakeEngine();
        for (var i = 0; i < 31; i++) engine.AddProject("stack-" + i.ToString("00", System.Globalization.CultureInfo.InvariantCulture), "web", "running");
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        var (html, _) = await GetAsync(kit, "/stacks", owner.Token);
        Assert.InRange(System.Text.Encoding.UTF8.GetByteCount(html), 1, 110_000);
        Assert.DoesNotContain("name=\"do\"", html.Split("<tbody>")[1].Split("</tbody>")[0]);      // the keys share the one form of the page
    }

    [Fact]
    public async Task The_first_paint_of_a_live_cell_is_the_words_the_stream_sends()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);
        var (stacks, _) = await GetAsync(kit, "/stacks", owner.Token);
        var cells = LiveTexts(stacks);
        Assert.Contains(cells, c => c.Key.EndsWith("|status", StringComparison.Ordinal) && c.Value == "Läuft 2/2");
        Assert.Contains(cells, c => c.Key.EndsWith("|cpu", StringComparison.Ordinal));
        var (containers, _) = await GetAsync(kit, "/containers", owner.Token);
        Assert.Contains(LiveTexts(containers), c => c.Key.EndsWith("|runtime", StringComparison.Ordinal));
    }
}
