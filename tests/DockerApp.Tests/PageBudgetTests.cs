// Made from the base (templates/app/tests/PageBudgetTests.cs): the budgets of every page of the app, by count (reported by check.sh, decision 725).
using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Base.Ui;

namespace DockerApp.Tests;

/// <summary>
/// Every page of the app that has a fixed address is asked once, as an administrator (who holds every permission), with the rows of <c>budget-seed.sql</c> behind it
/// (10 000 per list). Its service calls, its trips to the database and the size of its HTML are read from the answer's headers and compared with the budgets
/// the page declares (<c>[Budget]</c>; the default is 3 calls, 3 trips and 100 kB). A page that asks in a loop, or draws every row, is named as a warning
/// (decision 725: budgets are reported, not a gate); a page that fails or refuses an administrator is red.
/// Milliseconds are measured by the walkthrough of <c>base/tools/check.sh</c>, never asserted here: a count is the same on every machine and every run.
/// Pages with a value in their address (an id) are walked by the walkthrough, with the pages file of <c>scripts/</c>.
/// </summary>
public partial class PageBudgetTests
{
    [GeneratedRegex(@"calls=(\d+), trips=(\d+), statements=(\d+), bytes=(\d+)")]
    private static partial Regex Counts();

    [GeneratedRegex(@"calls=(\d+), trips=(\d+), kb=(\d+)")]
    private static partial Regex Budget();

    [Fact]
    public async Task Every_page_with_a_fixed_address_keeps_its_budgets_with_10000_rows()
    {
        var routes = typeof(DockerAppHost).Assembly.GetTypes()
            .Select(t => t.GetCustomAttribute<PageAttribute>())
            .Where(a => a is not null && !a.Route.Contains('{') && !a.IsPublic)
            .Select(a => a!.Route).Distinct().Order().ToList();
        Assert.NotEmpty(routes);

        await using var kit = await AppKit.StartAsync();
        var admin = await kit.AddPersonAsync("Test Admin", "admin");
        await kit.SeedAsync("budget-seed.sql", admin.Id);

        var asked = 0;
        var over = new List<string>();
        foreach (var route in routes)
        {
            var response = await kit.Client.SendAsync(kit.Get(route, admin.Token));
            if ((int)response.StatusCode is >= 300 and < 400 || response.StatusCode == HttpStatusCode.MethodNotAllowed) continue;       // an address that leads on, or only takes a form (a post): the walkthrough sees it
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{route} answered {(int)response.StatusCode}, not 200");       // a page that fails (5xx), or refuses an administrator, is red here
            asked++;
            var counts = Counts().Match(response.Headers.GetValues("X-Base-Counts").Single());
            var budget = Budget().Match(response.Headers.GetValues("X-Base-Budget").Single());
            Assert.True(counts.Success && budget.Success, $"{route}: X-Base-Counts or X-Base-Budget is missing");
            // a page over its budget is reported, not red (decision 725): check.sh prints these lines as warnings
            if (int.Parse(counts.Groups[1].Value) > int.Parse(budget.Groups[1].Value)) over.Add($"{route}: {counts.Groups[1]} service calls, budget {budget.Groups[1]}");
            if (int.Parse(counts.Groups[2].Value) > int.Parse(budget.Groups[2].Value)) over.Add($"{route}: {counts.Groups[2]} trips to the database, budget {budget.Groups[2]}");
            if (int.Parse(counts.Groups[4].Value) > int.Parse(budget.Groups[3].Value) * 1000) over.Add($"{route}: {counts.Groups[4]} bytes of HTML, budget {budget.Groups[3]} kB");
            // PERF-02: every connection of the request is counted. A page whose Execute service opens its own connection (fconns) should declare a [Budget], with the reason as a comment
            var own = int.Parse(Regex.Match(response.Headers.GetValues("X-Base-Counts").Single(), @"fconns=(\d+)").Groups[1].Value);
            if (own > 0 && !response.Headers.GetValues("X-Base-Budget").Single().Contains("declared=1")) over.Add($"{route}: {own} connection(s) of its own behind an Execute service and no [Budget] that says why");
        }
        Assert.True(asked > 0, "no page answered 200: the test asked nothing");
        if (over.Count > 0 && Environment.GetEnvironmentVariable("BASE_BUDGET_REPORT") is { Length: > 0 } report) File.AppendAllLines(report, over);
        foreach (var line in over) Console.WriteLine("budget over: " + line);
    }
}
