using System.Net;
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

    [Fact]
    public void Several_logs_are_merged_by_time_with_the_name_in_front_and_only_the_newest_stay()
    {
        var merged = LogMerge.Merge([
            ("b", [new LogLine("2026-12-10T10:00:02Z", false, "b2"), new LogLine("2026-12-10T10:00:04Z", true, "b4")]),
            ("a", [new LogLine("2026-12-10T10:00:01Z", false, "a1"), new LogLine("2026-12-10T10:00:02Z", false, "a2")])]);
        Assert.Equal(["a │ a1", "a │ a2", "b │ b2", "b │ b4"], merged.Select(l => l.Text));       // equal times: by name
        Assert.True(merged[3].Err);                                                                  // a line keeps its stream
        var many = Enumerable.Range(0, 400).Select(i => new LogLine("2026-12-10T10:00:00." + i.ToString("D3") + "Z", false, "n" + i)).ToList();
        var cut = LogMerge.Merge([("x", many)]);
        Assert.Equal(LogMerge.Max, cut.Count);
        Assert.Equal("x │ n399", cut[^1].Text);
        Assert.Equal("x │ n100", cut[0].Text);
    }

    [Fact]
    public void The_names_of_the_query_are_plain_once_each_and_at_most_eight()
    {
        Assert.Equal(["a", "b"], LogMerge.Names("a,b,a"));
        Assert.Equal(["a"], LogMerge.Names("a,../x, ,a b"));
        Assert.Empty(LogMerge.Names(null));
        Assert.Equal(LogMerge.MaxContainers, LogMerge.Names(string.Join(',', Enumerable.Range(0, 20).Select(i => "c" + i))).Count);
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
        Assert.Matches("<input [^>]*name=\"c\" value=\"demo-web-1\" checked", page);       // the chosen container is ticked, the others can be
        Assert.Contains("name=\"c\" value=\"demo-db-1\"", page);
        Assert.DoesNotContain("value=\"hand-made\"", page);                           // not ours to show
        Assert.Contains("<b-log", page);                                              // the base's live log
        Assert.Contains("class=\"logv\"", page);                                      // the first lines are in the page
        Assert.Contains("ready &lt;b&gt;now&lt;/b&gt;", page);                       // a line is text, never markup
        Assert.DoesNotContain("ready <b>now</b>", page);
        Assert.Contains("href=\"/api/logs/demo-web-1/download\"", page);              // the download is a plain link
        Assert.Contains("href=\"/containers/demo-web-1/terminal\"", page);            // the terminal beside the log (the owner may write)
        Assert.Contains("data-stream=\"/api/live/logs-all/demo-web-1\"", page);        // a person who may write listens to the stream that carries protected logs too
        Assert.Contains("c/LiveLog", page);                                           // the script of the base's part is linked
        var counts = response.Headers.GetValues("X-Base-Counts").Single();
        Assert.Matches(@"calls=[0-3], trips=[0-3],", counts);

        var (start, startResponse) = await GetAsync(kit, "/logs", owner.Token);        // no container named: one is chosen
        Assert.Equal(HttpStatusCode.OK, startResponse.StatusCode);
        Assert.Contains("<b-log", start);

        // several containers (decision 90): merged, each line with its container's name, not followed
        var (many, manyResponse) = await GetAsync(kit, "/logs?c=demo-web-1&c=demo-db-1", owner.Token);
        Assert.Equal(HttpStatusCode.OK, manyResponse.StatusCode);
        Assert.Contains("demo-web-1 │ ", many);
        Assert.Contains("demo-db-1 │ ", many);
        Assert.DoesNotContain("<b-log", many);                                        // nothing follows
        Assert.DoesNotContain("/api/logs/", many);                                    // no download of a mix
        Assert.Matches(@"calls=[0-3], trips=[0-3],", manyResponse.Headers.GetValues("X-Base-Counts").Single());
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(kit, "/logs?c=nope&c=nada", owner.Token)).Response.StatusCode);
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
        var lines = got.Select(e => System.Text.Json.JsonDocument.Parse(e.Data).RootElement).ToList();
        Assert.Equal(["ready <b>now</b> 1", "a warning ", "live line"], lines.Select(l => l.GetProperty("text").GetString()));
        Assert.Equal(["info", "error", "info"], lines.Select(l => l.GetProperty("level").GetString()));
        Assert.All(lines, l => Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z$", l.GetProperty("at").GetString()));      // the moment of the line (base decision 448): each person's page writes it in their zone
        Assert.False(trusted.Reader.TryRead(out _));                                  // what a person who may read protected logs gets goes to their own topic only
    }

    [Fact]
    public async Task A_merged_log_with_one_container_that_is_busy_is_busy_as_a_whole_not_a_log_with_a_part_missing()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        await LookAsync(kit);
        var ct = TestContext.Current.CancellationToken;
        var feed = kit.App.Services.GetRequiredService<LogFeed>();
        var access = kit.App.Services.GetRequiredService<DockerApp.Docker.DockerAccess>();
        Assert.Null((await feed.MergedAsync(["demo-web-1"], false, ct)).Error);                          // read and kept for a moment
        for (var lines = 1; lines <= 19; lines++) Assert.True((await access.LogsAsync("demo-web-1", lines, false, ct)).Ok);   // the 20 reads of the window are used
        var view = await feed.MergedAsync(["demo-web-1", "demo-db-1"], false, ct);                       // the first is kept, the second is busy
        Assert.Equal("busy", view.Error);
        Assert.Empty(view.Lines);
        Assert.Null((await feed.MergedAsync(["demo-web-1", "nope"], false, ct)).Error);                  // a container that is gone is still just left out
    }
}
