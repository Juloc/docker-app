using Base.Data;
using System.Net;
using DockerApp.Machine;
using DockerApp.Schedules;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DockerApp.Tests;

/// <summary>
/// The schedules (decision 91) against the stand-in engine: the page and its form, the pause, the delete and the run by hand, and the clock (a due schedule runs, a late one is made up only within the hour, a paused one never, a failed run is a
/// message). Needs the test database (BASE_TEST_DB).
/// </summary>
public class ScheduleTests
{
    private static async Task<AppKit> StartAsync(FakeEngine engine) =>
        await AppKit.StartAsync(background: false, more: b =>
        {
            b.Configuration["DOCKER_SOCKET"] = engine.Path;
            b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
            b.Configuration["DOCKER_PROTECTED"] = "caddy";
        });

    private static async Task<string> GetAsync(AppKit kit, string url, string token, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var response = await kit.Client.SendAsync(kit.Get(url, token), TestContext.Current.CancellationToken);
        Assert.Equal(expected, response.StatusCode);
        return await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    }

    private static Task<HttpResponseMessage> PostAsync(AppKit kit, string url, string token, params (string, string)[] fields) =>
        kit.Client.SendAsync(kit.Post(url, token, fields), TestContext.Current.CancellationToken);

    private static (string, string)[] Form(string name, string kind = "cleanup_images", string freq = "weekly", string time = "03:00", params (string, string)[] more) =>
        [.. new (string, string)[] { ("name", name), ("kind", kind), ("freq", freq), ("weekday", "0"), ("month_day", "1"), ("time", time) }.Where(f => !more.Any(m => m.Item1 == f.Item1)), .. more];

    private static async Task<Guid> MakeAsync(AppKit kit, string token, string name, string kind = "cleanup_images", string freq = "weekly", string time = "03:00", params (string, string)[] more)
    {
        var made = await PostAsync(kit, "/schedules/new", token, Form(name, kind, freq, time, more));
        Assert.Equal(HttpStatusCode.SeeOther, made.StatusCode);
        return Guid.Parse(made.Headers.Location!.OriginalString.Split('/')[^1]);
    }

    private static async Task<object?> UntilAsync(AppKit kit, string sql)
    {
        object? value = null;
        for (var i = 0; i < 300; i++)
        {
            value = await kit.ScalarAsync(sql);
            if (value is not null and not DBNull) return value;
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
        return value;
    }

    [Fact]
    public async Task The_page_explains_what_a_schedule_is_and_a_new_one_shows_in_plain_words_with_its_button_only_in_the_pill()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        var viewer = await kit.AddPersonAsync("Test Viewer", "member");

        var empty = await GetAsync(kit, "/schedules", owner.Token);
        Assert.Contains("Was ist ein Zeitplan?", empty);
        Assert.Contains("href=\"/schedules/new\"", empty);

        var id = await MakeAsync(kit, owner.Token, "Sunday clean-up", time: "3:00");
        var list = await GetAsync(kit, "/schedules", owner.Token);
        Assert.Contains("Sunday clean-up", list);
        Assert.Contains("jeden Sonntag 03:00", list);                                                     // no cron text
        Assert.DoesNotContain("* *", list);
        // one link per place (base decision 877), none twice in one: the key in the phone's top bar, its twin behind that bar's dots (shown only when the key does not fit) and the pill on a computer
        var links = System.Text.RegularExpressions.Regex.Matches(list, "<a class=\"([^\"]*)\" href=\"/schedules/new\"").Select(m => m.Groups[1].Value.Split(' ')).ToList();
        Assert.Equal(3, links.Count);
        Assert.Single(links, c => c.Contains("top-key"));
        Assert.Single(links, c => c.Contains("fit-twin"));
        Assert.Single(links, c => c.Contains("dock-act"));
        Assert.Contains($"/schedules/{id}/run", list);
        Assert.Contains($"/schedules/{id}/toggle", list);

        // a member holds no permission of this app: nothing opens and nothing is posted (the app has no role that only reads, so the markup of one is not asked for here)
        await GetAsync(kit, "/schedules", viewer.Token, HttpStatusCode.Forbidden);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(kit, "/schedules/new", viewer.Token, Form("x1"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(kit, $"/schedules/{id}/toggle", viewer.Token)).StatusCode);

        var one = await GetAsync(kit, $"/schedules/{id}", owner.Token);
        Assert.Contains("Sunday clean-up", one);
        Assert.Contains($"/schedules/{id}/edit", one);
        Assert.Equal(1L, await kit.ScalarAsync("select count(*) from schedules"));
        Assert.Equal(HttpStatusCode.NotFound, (await kit.Client.SendAsync(kit.Get("/schedules/" + Guid.NewGuid(), owner.Token), TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task A_wrong_time_a_taken_name_and_a_stack_that_is_not_there_or_not_ours_are_refused_and_nothing_is_stored()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);

        foreach (var bad in new[] { "25:00", "3pm", "03:5", "" })
            Assert.NotEqual(HttpStatusCode.SeeOther, (await PostAsync(kit, "/schedules/new", owner.Token, Form("A", time: bad))).StatusCode);
        Assert.NotEqual(HttpStatusCode.SeeOther, (await PostAsync(kit, "/schedules/new", owner.Token, Form(" "))).StatusCode);
        Assert.NotEqual(HttpStatusCode.SeeOther, (await PostAsync(kit, "/schedules/new", owner.Token, Form("A", kind: "run_a_script"))).StatusCode);
        Assert.NotEqual(HttpStatusCode.SeeOther, (await PostAsync(kit, "/schedules/new", owner.Token, Form("A", kind: "restart_stack"))).StatusCode);          // no stack named
        Assert.NotEqual(HttpStatusCode.SeeOther, (await PostAsync(kit, "/schedules/new", owner.Token, Form("A", kind: "restart_stack", more: [("target", "stack:ghost")]))).StatusCode);
        Assert.NotEqual(HttpStatusCode.SeeOther, (await PostAsync(kit, "/schedules/new", owner.Token, Form("A", kind: "restart_stack", more: [("target", "stack:caddy")]))).StatusCode);   // protected
        Assert.NotEqual(HttpStatusCode.SeeOther, (await PostAsync(kit, "/schedules/new", owner.Token, Form("A", kind: "restart_container", more: [("target", "container:ghost-1")]))).StatusCode);
        Assert.NotEqual(HttpStatusCode.SeeOther, (await PostAsync(kit, "/schedules/new", owner.Token, Form("A", kind: "restart_stack", more: [("target", "container:demo-web-1")]))).StatusCode);   // a container where a stack is needed
        Assert.NotEqual(HttpStatusCode.SeeOther, (await PostAsync(kit, "/schedules/new", owner.Token, Form("A", kind: "update_stack", more: [("target", "stack:demo")]))).StatusCode);   // not kept by the app
        Assert.Equal(0L, await kit.ScalarAsync("select count(*) from schedules"));

        var id = await MakeAsync(kit, owner.Token, "Demo restart", kind: "restart_stack", freq: "monthly", time: "04:30", more: [("target", "stack:demo"), ("month_day", "15")]);
        Assert.Equal("restart_stack|demo|monthly|15", await kit.ScalarAsync("select kind || '|' || target || '|' || freq || '|' || month_day from schedules"));
        Assert.Contains("am 15. jedes Monats 04:30", await GetAsync(kit, "/schedules", owner.Token));
        var taken = await PostAsync(kit, "/schedules/new", owner.Token, Form("Demo restart"));
        Assert.NotEqual(HttpStatusCode.SeeOther, taken.StatusCode);
        Assert.Contains("gibt es schon", await taken.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        var edited = await PostAsync(kit, $"/schedules/{id}/edit", owner.Token, Form("Demo restart", kind: "restart_container", freq: "daily", time: "05:00", more: [("target", "container:demo-web-1")]));
        Assert.Equal(HttpStatusCode.SeeOther, edited.StatusCode);
        Assert.Equal("restart_container|demo-web-1|daily|05:00", await kit.ScalarAsync("select kind || '|' || target || '|' || freq || '|' || to_char(make_time(hour, minute, 0), 'HH24:MI') from schedules"));
    }

    [Fact]
    public async Task The_clock_runs_a_due_schedule_once_by_its_own_kind_writes_the_history_line_of_the_schedule_and_moves_the_next_run_on()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);
        var desk = kit.App.Services.GetRequiredService<ScheduleDesk>();
        var id = await MakeAsync(kit, owner.Token, "Tidy", kind: "cleanup_images", freq: "daily");

        Assert.Empty(await desk.TickAsync(TestContext.Current.CancellationToken));                          // not due: nothing runs
        await kit.ScalarAsync($"update schedules set next_run_at = now() - interval '5 minutes' where id = '{id}'");
        Assert.Equal([id], await desk.TickAsync(TestContext.Current.CancellationToken));
        Assert.Equal("ok", await kit.ScalarAsync("select result from schedule_runs"));
        Assert.Equal(false, await kit.ScalarAsync("select by_hand from schedule_runs"));
        Assert.Equal(true, await kit.ScalarAsync($"select next_run_at > now() from schedules where id = '{id}'"));
        Assert.Equal("schedule|schedule Tidy|cleanup.run", await UntilAsync(kit, "select who_kind || '|' || who_id || '|' || action from history where who_kind = 'schedule' and result = 'ok'"));
        Assert.Empty(await desk.TickAsync(TestContext.Current.CancellationToken));                          // and not twice
        Assert.Equal(1L, await kit.ScalarAsync("select count(*) from schedule_runs"));

        var page = await GetAsync(kit, $"/schedules/{id}", owner.Token);
        Assert.Contains("Fertig", page);
        Assert.Contains("/history", page);
        Assert.Contains("Zeitplan: Tidy", await GetAsync(kit, "/history", owner.Token));
    }

    [Fact]
    public async Task A_tick_that_waited_for_a_hand_run_does_not_run_the_schedule_again_and_a_pause_made_meanwhile_is_kept()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        await kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);
        var desk = kit.App.Services.GetRequiredService<ScheduleDesk>();
        var id = await MakeAsync(kit, owner.Token, "Tidy", kind: "cleanup_images", freq: "daily");
        await kit.ScalarAsync($"update schedules set next_run_at = now() - interval '5 minutes' where id = '{id}'");

        // the tick chose the schedule as due, then waited while a run by hand went through; the hand run moved the next run on
        Assert.NotNull(await desk.RunAsync(id, byHand: true, TestContext.Current.CancellationToken));
        Assert.Null(await desk.RunAsync(id, byHand: false, TestContext.Current.CancellationToken));
        Assert.Equal(1L, await kit.ScalarAsync("select count(*) from schedule_runs"));

        // and a pause that came while it waited
        await kit.ScalarAsync($"update schedules set next_run_at = now() - interval '5 minutes', paused = true where id = '{id}'");
        Assert.Null(await desk.RunAsync(id, byHand: false, TestContext.Current.CancellationToken));
        Assert.Equal(1L, await kit.ScalarAsync("select count(*) from schedule_runs"));
    }

    [Fact]
    public async Task A_run_that_is_late_by_more_than_an_hour_is_skipped_a_paused_schedule_never_runs_and_a_next_run_is_made_when_there_is_none()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        var desk = kit.App.Services.GetRequiredService<ScheduleDesk>();
        var late = await MakeAsync(kit, owner.Token, "Late", freq: "daily");
        var paused = await MakeAsync(kit, owner.Token, "Paused", freq: "daily");
        Assert.Equal(HttpStatusCode.SeeOther, (await PostAsync(kit, $"/schedules/{paused}/toggle", owner.Token, ("next", "/schedules"))).StatusCode);
        Assert.Equal(true, await kit.ScalarAsync($"select paused and next_run_at is null from schedules where id = '{paused}'"));
        await kit.ScalarAsync($"update schedules set next_run_at = now() - interval '3 hours' where id = '{late}'");
        await kit.ScalarAsync($"update schedules set next_run_at = now() - interval '5 minutes' where id = '{paused}'");

        Assert.Empty(await desk.TickAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0L, await kit.ScalarAsync("select count(*) from schedule_runs"));
        Assert.Equal(true, await kit.ScalarAsync($"select next_run_at > now() from schedules where id = '{late}'"));   // only moved on

        await kit.ScalarAsync($"update schedules set next_run_at = null where id = '{late}'");
        Assert.Empty(await desk.TickAsync(TestContext.Current.CancellationToken));
        Assert.Equal(true, await kit.ScalarAsync($"select next_run_at > now() from schedules where id = '{late}'"));

        // going on again works the next run out from now: the missed one is not made up
        Assert.Equal(HttpStatusCode.SeeOther, (await PostAsync(kit, $"/schedules/{paused}/toggle", owner.Token)).StatusCode);
        Assert.Equal(true, await kit.ScalarAsync($"select not paused and next_run_at > now() from schedules where id = '{paused}'"));
    }

    [Fact]
    public async Task A_failed_run_shows_as_an_error_with_its_reason_and_queues_one_message_for_the_administrators()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        var desk = kit.App.Services.GetRequiredService<ScheduleDesk>();
        var id = Guid.NewGuid();
        // a container that is gone by the time it runs (a name the form would have refused, put in by hand)
        await kit.ScalarAsync($"insert into schedules (id, name, kind, target, freq, hour, minute, created_by, next_run_at, next_zone) values ('{id}', 'Ghost restart', 'restart_container', 'ghost-1', 'daily', 3, 0, 'x', now() - interval '1 minute', 'UTC')");
        Assert.Equal([id], await desk.TickAsync(TestContext.Current.CancellationToken));
        Assert.Equal("not_found", await kit.ScalarAsync("select result from schedule_runs"));
        var list = await GetAsync(kit, "/schedules", owner.Token);
        Assert.Contains("Fehler", list);
        Assert.Contains("Weg", list);                                                                         // the short reason
        Assert.Equal($"/schedules/{id}|schedule_failed|admin", await kit.ScalarAsync("select href || '|' || kind || '|' || audience_role from hub_messages"));
        Assert.Equal(true, await kit.ScalarAsync("select body like '%Ghost restart%' from hub_messages"));
    }

    [Fact]
    public async Task A_run_by_hand_runs_at_once_once_in_the_background_and_a_delete_takes_the_schedule_with_its_runs()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        var id = await MakeAsync(kit, owner.Token, "Tidy", freq: "daily");

        await GetAsync(kit, $"/schedules/{id}/run", owner.Token, HttpStatusCode.SeeOther);                          // a get runs nothing (decision 165: the post is the click)
        Assert.Equal(0L, await kit.ScalarAsync("select count(*) from schedule_runs"));
        var run = await PostAsync(kit, $"/schedules/{id}/run", owner.Token);
        Assert.Equal(HttpStatusCode.SeeOther, run.StatusCode);
        Assert.Equal("ok", await UntilAsync(kit, "select result from schedule_runs where result <> 'running'"));
        Assert.Equal(true, await kit.ScalarAsync("select by_hand from schedule_runs"));
        Assert.Contains("von Hand", await GetAsync(kit, $"/schedules/{id}", owner.Token));

        await GetAsync(kit, $"/schedules/{id}/delete", owner.Token, HttpStatusCode.SeeOther);
        Assert.Equal(1L, await kit.ScalarAsync("select count(*) from schedules"));
        Assert.Equal(HttpStatusCode.SeeOther, (await PostAsync(kit, $"/schedules/{id}/delete", owner.Token)).StatusCode);
        Assert.Equal(0L, await kit.ScalarAsync("select count(*) from schedules"));
        Assert.Equal(0L, await kit.ScalarAsync("select count(*) from schedule_runs"));
        Assert.Equal(1L, await kit.ScalarAsync("select count(*) from history where who_kind = 'schedule'"));      // what the run did stays
    }

    [Fact]
    public async Task Only_the_last_fifty_runs_of_a_schedule_are_kept()
    {
        await using var engine = new FakeEngine();
        await using var kit = await StartAsync(engine);
        var owner = await kit.AddPersonAsync("Test Owner", "owner");
        var id = await MakeAsync(kit, owner.Token, "Many", kind: "check_updates", freq: "daily");
        var store = kit.App.Services.GetRequiredService<ScheduleStore>();
        var db = kit.App.Services.GetRequiredService<NpgsqlDataSource>();
        for (var i = 0; i < 53; i++)
        {
            await using var tx = await Base.Data.SqlTx.BeginAsync(db, default);
            var run = await store.BeginRunAsync(tx, id, DateTimeOffset.UtcNow, false, default);
            await store.EndRunAsync(tx, run, id, DateTimeOffset.UtcNow, "ok", null, null, default);
            await tx.CommitAsync(default);
        }
        Assert.Equal(50L, await kit.ScalarAsync("select count(*) from schedule_runs"));
    }

    [Fact]
    public async Task A_schedule_that_updates_a_stack_uses_the_update_path_with_its_copy_and_leaves_the_schedule_as_the_author_of_the_version_and_of_the_lines()
    {
        await using var rig = await UpdateDeskTests.StartAsync();
        var id = Guid.NewGuid();
        await rig.Db.ExecAsync("insert into schedules (id, name, kind, target, freq, hour, minute, created_by, next_run_at, next_zone) values ($1, 'Update demo', 'update_stack', 'demo', 'daily', 3, 0, 'x', now() - interval '1 minute', 'UTC')", default, id);
        await rig.Scanner.ScanAsync(true, default);
        const string newRef = "registry.example.com/demo/web:1.1";
        rig.Compose.Config("{\"name\":\"demo\",\"services\":{\"web\":{\"image\":\"" + newRef + "\"},\"db\":{\"image\":\"postgres:18\"}}}");
        rig.Compose.Effect("up", 1, ("demo-web-1", newRef));
        var desk = rig.Kit.App.Services.GetRequiredService<ScheduleDesk>();
        Assert.Equal([id], await desk.TickAsync(TestContext.Current.CancellationToken));
        Assert.Equal("ok", await rig.ScalarAsync("select result from schedule_runs"));
        Assert.Equal("2", await rig.ScalarAsync("select current_version from stacks where name = 'demo'"));
        Assert.Equal("schedule", await rig.ScalarAsync("select author_kind from stack_versions where version = 2"));
        Assert.Equal("schedule|schedule Update demo", await rig.ScalarAsync("select who_kind || '|' || who_id from history where action = 'update.run'"));
        Assert.Equal("schedule", await rig.ScalarAsync("select distinct who_kind from history where action like 'stack.update%'"));
        // nothing newer is not a fault: the second run finds nothing to do and says ok
        await rig.Scanner.ScanAsync(true, default);
        Assert.Equal(id, await desk.RunAsync(id, true, TestContext.Current.CancellationToken) is not null ? id : Guid.Empty);
        Assert.Equal("ok", await rig.ScalarAsync("select result from schedule_runs order by id desc limit 1"));
    }
}
