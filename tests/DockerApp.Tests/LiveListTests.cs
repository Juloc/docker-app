using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Base.Web;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>
/// The lists are live by the base's table (decision 446, replacing the app's stopgap of decision 85): the table writes <c>data-id</c> and <c>data-live</c> and the watcher publishes cells with the same words. Needs the test database (BASE_TEST_DB).
/// </summary>
public partial class OverviewPageTests
{
    [GeneratedRegex("<tr class=\"t-row[^\"]*\"[^>]*?data-id=\"([0-9a-f-]{36})\"(.*?)</tr>", RegexOptions.Singleline)]
    private static partial Regex LiveRows();

    [GeneratedRegex("<td[^>]*data-live=\"([^\"]+)\"[^>]*>(.*?)</td>", RegexOptions.Singleline)]
    private static partial Regex LiveCells();

    /// <summary>The words of every live cell of the table cells (not of the phone line) by <c>row|column</c>, without tags.</summary>
    /// <summary>The grid of the stacks list writes its live cells as spans after the id of the row.</summary>
    private static Dictionary<string, string> GridTexts(string html)
    {
        var found = new Dictionary<string, string>();
        var starts = Regex.Matches(html, "class=\"stk-row[^\"]*\"[^>]*?data-id=\"([0-9a-f-]{36})\"");
        for (var i = 0; i < starts.Count; i++)
        {
            var end = i + 1 < starts.Count ? starts[i + 1].Index : html.Length;
            foreach (Match cell in Regex.Matches(html[starts[i].Index..end], "data-live=\"(\\w+)\"[^>]*>([^<]*)<"))
                if (cell.Groups[1].Value != "bar") found[starts[i].Groups[1].Value + "|" + cell.Groups[1].Value] = WebUtility.HtmlDecode(cell.Groups[2].Value).Trim();
        }
        return found;
    }

    private static Dictionary<string, string> LiveTexts(string html)
    {
        var found = new Dictionary<string, string>();
        foreach (Match row in LiveRows().Matches(html))
            foreach (Match cell in LiveCells().Matches(row.Groups[2].Value))
                found[row.Groups[1].Value + "|" + cell.Groups[1].Value] = WebUtility.HtmlDecode(Regex.Replace(cell.Groups[2].Value, "<[^>]*>", "")).Trim();
        return found;
    }

    private static List<(string Row, string Col, string Text, string? State)> Cells(LiveSubscription sub)
    {
        var got = new List<(string, string, string, string?)>();
        while (sub.Reader.TryRead(out var e))
        {
            if (e.Name != "cell") continue;
            var v = JsonDocument.Parse(e.Data).RootElement;
            got.Add((v.GetProperty("row").GetString()!, v.GetProperty("col").GetString()!, v.GetProperty("text").GetString()!, v.TryGetProperty("state", out var s) ? s.GetString() : null));
        }
        return got;
    }

    [Fact]
    public async Task A_person_without_the_permission_does_not_get_the_cell_stream()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var nobody = await kit.AddPersonAsync("Test Nobody", "member");
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(kit, "/api/live/cells/containers", nobody.Token)).Response.StatusCode);
    }
}
