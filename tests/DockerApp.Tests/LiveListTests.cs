using System.Net;
using System.Text.RegularExpressions;

namespace DockerApp.Tests;

/// <summary>
/// The lists are live by values only (decision 85): the small part that the script asks for must carry exactly the cells the page wrote, with the same text, and every row of the page must be in it (else the script shows "list changed" and
/// leaves the rows alone). Needs the test database (BASE_TEST_DB).
/// </summary>
public partial class OverviewPageTests
{
    [GeneratedRegex("data-live=\"([^\"]+)\"")]
    private static partial Regex LiveKeys();

    /// <summary>The text of every live cell by its key: what follows the key up to the next cell or the end of the table cell, without tags.</summary>
    private static Dictionary<string, string> LiveTexts(string html)
    {
        var found = new Dictionary<string, string>();
        var marks = LiveKeys().Matches(html);
        for (var i = 0; i < marks.Count; i++)
        {
            var from = marks[i].Index + marks[i].Length;
            var to = i + 1 < marks.Count ? marks[i + 1].Index : html.Length;
            var segment = html[from..to].Split("</td>")[0].Split("</div>")[0];
            found[marks[i].Groups[1].Value] = WebUtility.HtmlDecode(Regex.Replace(segment, "<[^>]*(>|$)", "")).Trim().TrimStart('>').Trim();
        }
        return found;
    }

    [Fact]
    public async Task The_live_part_of_a_list_carries_the_cells_of_the_page_with_the_same_texts()
    {
        await using var engine = new FakeEngine { Health = "unhealthy" };
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);

        foreach (var (page, part) in new[] { ("/containers", "/parts/containers-values"), ("/stacks?open=demo", "/parts/stacks-values?open=demo"), ("/containers?f=running&q=web", "/parts/containers-values?f=running&q=web") })
        {
            var (html, response) = await GetAsync(kit, page, owner.Token);
            var (values, valuesResponse) = await GetAsync(kit, part, owner.Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(HttpStatusCode.OK, valuesResponse.StatusCode);
            Assert.Contains("data-live-feed", html);                                   // the hook of the script and its notice
            Assert.Contains("p/LiveValues.js", html);
            var onPage = LiveTexts(html.Split("data-live-feed")[0]);
            var inPart = LiveTexts(values);
            Assert.NotEmpty(onPage);
            Assert.Equal(onPage.Keys.Order(), inPart.Keys.Order());                      // the same rows and columns, or the script would show the notice
            foreach (var (key, text) in onPage) Assert.True(text == inPart[key], $"{page}: {key} is '{text}' on the page and '{inPart[key]}' in the part");
        }
        Assert.Contains("s/demo:state", (await GetAsync(kit, "/stacks?open=demo", owner.Token)).Html);
        Assert.Contains("c/demo-web-1:cpu", (await GetAsync(kit, "/stacks?open=demo", owner.Token)).Html);       // an open stack's container is a live row of its own
    }
}
