using System.Net;
using System.Text.Json;
using DockerApp.Machine;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>
/// The live log (owner's decision 10 of 9 Dec 2026): the pure level and event JSON, the page /logs without script, the download door and who may read what. Against the stand-in engine; needs the test database (BASE_TEST_DB).
/// </summary>
public class LiveLogTests
{
    [Fact]
    public void A_line_has_a_level_from_its_stream_or_a_word_and_a_plain_word_is_no_level()
    {
        Assert.Equal("error", LogEvents.Level(new LogLine("t", true, "anything")));
        Assert.Equal("error", LogEvents.Level(new LogLine("t", false, "2026 ERROR db down")));
        Assert.Equal("error", LogEvents.Level(new LogLine("t", false, "level=error msg=x")));
        Assert.Equal("warn", LogEvents.Level(new LogLine("t", false, "WARN slow")));
        Assert.Equal("warn", LogEvents.Level(new LogLine("t", false, "level=WARN")));
        Assert.Equal("info", LogEvents.Level(new LogLine("t", false, "GET /errors 200")));
        Assert.Equal("info", LogEvents.Level(new LogLine("t", false, "")));
    }

    [Fact]
    public void The_event_is_json_with_the_time_the_text_and_the_level_and_markup_is_escaped()
    {
        var json = LogEvents.Json(new LogLine("2026-12-03T10:00:01.000000000Z", false, "WARN <b>\"x\"</b> & more\u2028"));
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(["t", "text", "level"], doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal("2026-12-03T10:00:01.000000000Z", doc.RootElement.GetProperty("t").GetString());
        Assert.Equal("WARN <b>\"x\"</b> & more\u2028", doc.RootElement.GetProperty("text").GetString());
        Assert.Equal("warn", doc.RootElement.GetProperty("level").GetString());
        Assert.DoesNotContain("<", json);                                   // never a tag on the wire, so a script that set it as markup would still get none
        Assert.DoesNotContain("\n", json);                                  // one SSE line
    }

    [Fact]
    public void A_line_of_the_file_has_its_time_and_marks_the_error_stream()
    {
        Assert.Equal("2026-12-03T10:00:01.000000000Z hello", LogEvents.FileLine(new LogLine("2026-12-03T10:00:01.000000000Z", false, "hello")));
        Assert.Equal("t [stderr] bad", LogEvents.FileLine(new LogLine("t", true, "bad")));
        Assert.Equal("no time", LogEvents.FileLine(new LogLine("", false, "no time")));
    }

    [Fact]
    public void Topics_are_apart_for_the_person_who_may_read_protected_logs()
    {
        Assert.NotEqual(LiveNames.LogsTopic("x"), LiveNames.LogsTopic("x", trusted: true));
        Assert.Equal("/api/live/logs/x", LiveNames.LogsStream("x"));
        Assert.Equal("/api/live/logs-all/x", LiveNames.LogsStream("x", trusted: true));
    }

    private static async Task<AppKit> StartAsync(FakeEngine engine) =>
        await AppKit.StartAsync(background: false, more: b =>
        {
            b.Configuration["DOCKER_SOCKET"] = engine.Path;
            b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
            b.Configuration["DOCKER_PROTECTED"] = "caddy";
        });

    private static async Task<(string Body, HttpResponseMessage Response)> GetAsync(AppKit kit, string url, string token)
    {
        var response = await kit.Client.SendAsync(kit.Get(url, token), TestContext.Current.CancellationToken);
        return (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), response);
    }

    private static async Task LookAsync(AppKit kit) =>
        await kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);

    [Fact]
    public async Task The_logs_page_is_a_chooser_and_the_live_log_that_works_without_script_with_the_terminal_beside_it()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);

        var (page, response) = await GetAsync(kit, "/logs?c=demo-web-1", owner.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("method=\"get\" action=\"/logs\"", page);               // the chooser is a plain form: it works without script
        Assert.Contains("<option value=\"demo-web-1\" selected", page);
        Assert.Contains("<option value=\"demo-db-1\"", page);
        Assert.DoesNotContain("value=\"hand-made\"", page);                           // not ours to show
        Assert.Contains("<dk-livelog", page);
        Assert.Contains("<li class=\"dk-lg-line\"", page);                           // the first lines are in the page
        Assert.Contains("ready &lt;b&gt;now&lt;/b&gt;", page);                       // a line is text, never markup
        Assert.DoesNotContain("ready <b>now</b>", page);
        Assert.Contains("href=\"/api/logs/demo-web-1/download\"", page);              // the download is a plain link
        Assert.Contains("href=\"/containers/demo-web-1/terminal\"", page);            // the terminal beside the log (the owner may write)
        Assert.Contains("data-stream=\"/api/live/logs-all/demo-web-1\"", page);        // a person who may write listens to the stream that carries protected logs too
        Assert.Contains("/p/LiveLog", page);                                          // the script and the style of the part are linked
        var counts = response.Headers.GetValues("X-Base-Counts").Single();
        Assert.Matches(@"calls=[0-3], trips=[0-3],", counts);

        var (start, startResponse) = await GetAsync(kit, "/logs", owner.Token);        // no container named: one is chosen
        Assert.Equal(HttpStatusCode.OK, startResponse.StatusCode);
        Assert.Contains("<dk-livelog", start);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(kit, "/logs?c=nope", owner.Token)).Response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(kit, "/logs?c=hand-made", owner.Token)).Response.StatusCode);
        Assert.Contains("href=\"/logs\"", (await GetAsync(kit, "/stacks", owner.Token)).Body);   // the place in the menu
    }

    [Fact]
    public async Task A_person_without_the_permission_gets_neither_the_page_nor_the_download_nor_the_streams()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var nobody = await kit.AddPersonAsync("Test Nobody", "member");
        await LookAsync(kit);

        foreach (var url in new[] { "/logs", "/logs?c=demo-web-1", "/api/logs/demo-web-1/download", "/api/live/logs/demo-web-1", "/api/live/logs-all/demo-web-1" })
            Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(kit, url, nobody.Token)).Response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await kit.Client.GetAsync("/api/logs/demo-web-1/download", TestContext.Current.CancellationToken)).StatusCode);
        Assert.DoesNotContain(engine.Requests(), l => l.Contains("/logs"));             // nothing of a log is read for them
    }

    [Fact]
    public async Task The_download_is_the_recent_log_as_a_text_attachment_and_a_protected_one_is_for_those_who_may_write()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await LookAsync(kit);

        var (text, response) = await GetAsync(kit, "/api/logs/demo-web-1/download", owner.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/plain", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Matches(@"^demo-web-1-\d{8}-\d{6}\.log$", response.Content.Headers.ContentDisposition.FileName);
        Assert.Contains("ready <b>now</b>", text);                                    // a file is the text as it is; the type and nosniff keep a browser from showing it as a page
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Contains("no-store", response.Headers.GetValues("Cache-Control").Single());
        Assert.Contains(engine.Requests(), r => r.Contains("tail=10000"));              // the whole recent log, up to 10000 lines
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(kit, "/api/logs/nope/download", owner.Token)).Response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(kit, "/api/logs/hand-made/download", owner.Token)).Response.StatusCode);
    }

    [Fact]
    public async Task Every_new_line_of_a_followed_log_is_one_event_log_on_the_topic_of_its_container_and_never_twice()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        await LookAsync(kit);
        var hub = kit.App.Services.GetRequiredService<Base.Web.LiveHub>();
        using var mine = hub.Subscribe(LiveNames.LogsTopic("demo-web-1"));
        using var trusted = hub.Subscribe(LiveNames.LogsTopic("demo-web-1", trusted: true));
        var feed = kit.App.Services.GetRequiredService<LogFeed>();
        Assert.True((await feed.OpenAsync("demo-web-1", false, TestContext.Current.CancellationToken)).Live);

        var got = new List<Base.Web.LiveEvent>();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        while (got.Count < 3) got.Add(await mine.Reader.ReadAsync(limit.Token));
        Assert.All(got, e => Assert.Equal("log", e.Name));
        var lines = got.Select(e => JsonSerializer.Deserialize<LogEvent>(e.Data)!).ToList();
        Assert.Equal(["ready <b>now</b> 1", "a warning ", "live line"], lines.Select(l => l.Text));
        Assert.Equal(["info", "error", "info"], lines.Select(l => l.Level));
        Assert.Equal(lines.Select(l => l.T).Order(StringComparer.Ordinal), lines.Select(l => l.T));       // in the order Docker wrote them
        Assert.False(trusted.Reader.TryRead(out _));                                  // what a person who may read protected logs gets goes to their own topic only
    }
}
