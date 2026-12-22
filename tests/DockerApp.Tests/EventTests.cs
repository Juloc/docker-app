using System.Net;
using System.Text;
using Base.Data;
using DockerApp.Docker;
using DockerApp.Events;
using DockerApp.Machine;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DockerApp.Tests;

/// <summary>
/// Docker's events (slice 7, decision 75): what an event of the engine means (crash, out of memory, unhealthy, restart loop, and what is NO alarm: a stop or a restart that somebody asked for, the work of this app), the line of the history with its
/// count, the messages that wait for JulOS, the list "needs a look" with its button "Seen", and a stream that is lost and found again. The pure rules need no database; the rest runs the app against the stand-in engine and needs BASE_TEST_DB.
/// </summary>
public class EventTests
{
    private static readonly EventSettings Defaults = EventRules.Read(new Dictionary<string, string>());
    private static readonly DateTimeOffset T0 = new(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);

    private static EngineEvent Ev(string action, int secs = 0, int? exit = null, string name = "demo-web-1", string? project = "demo", string? app = null) =>
        new("container", action, FakeEngine.ContainerId(1), name, T0.AddSeconds(secs), project, app, exit);

    // ---- the meaning of an event (pure)

    [Fact]
    public void A_die_with_an_error_code_that_nobody_asked_for_is_a_crash_and_a_clean_one_is_not()
    {
        var c = new EventClassifier();
        var found = Assert.Single(c.Judge(Ev("die", exit: 1), false, Defaults));
        Assert.Equal((EventKind.Crash, "demo-web-1", "demo", 1), (found.Kind, found.Container, found.Stack, found.ExitCode));
        Assert.Empty(new EventClassifier().Judge(Ev("die", exit: 0), false, Defaults));
        Assert.Empty(new EventClassifier().Judge(Ev("start"), false, Defaults));
    }

    [Fact]
    public void A_stop_or_restart_that_somebody_asked_for_is_no_crash_whoever_asked_and_a_signal_long_ago_does_not_excuse_a_crash()
    {
        var c = new EventClassifier();
        Assert.Empty(c.Judge(Ev("kill"), false, Defaults));                       // the engine says kill before the die of every stop
        Assert.Empty(c.Judge(Ev("die", 1, exit: 137), false, Defaults));
        Assert.Empty(c.Judge(Ev("die", 20, exit: 1), false, Defaults));           // inside the grace
        var later = Assert.Single(c.Judge(Ev("die", 100, exit: 1), false, Defaults));   // a minute and a half after the signal: that one is a crash again
        Assert.Equal(EventKind.Crash, later.Kind);
    }

    [Fact]
    public void The_work_of_this_app_is_no_alarm_but_a_kernel_kill_for_memory_always_is()
    {
        var c = new EventClassifier();
        Assert.Empty(c.Judge(Ev("die", exit: 1), true, Defaults));
        Assert.Empty(c.Judge(Ev("health_status: unhealthy", 1), true, Defaults));
        Assert.Equal(EventKind.Oom, Assert.Single(c.Judge(Ev("oom", 2), true, Defaults)).Kind);
        Assert.Equal(EventKind.Unhealthy, Assert.Single(c.Judge(Ev("health_status: unhealthy", 3), false, Defaults)).Kind);
        Assert.Empty(c.Judge(Ev("health_status: healthy", 4), false, Defaults));
    }

    [Fact]
    public void An_out_of_memory_kill_is_one_event_and_its_die_is_not_a_second_one()
    {
        var c = new EventClassifier();
        Assert.Equal(EventKind.Oom, Assert.Single(c.Judge(Ev("oom"), false, Defaults)).Kind);
        Assert.Empty(c.Judge(Ev("die", 1, exit: 137), false, Defaults));
        Assert.Equal(EventKind.Crash, Assert.Single(c.Judge(Ev("die", 60, exit: 137), false, Defaults)).Kind);   // the memory was fine a minute ago
    }

    [Fact]
    public void A_restart_loop_is_so_many_endings_nobody_asked_for_in_so_many_minutes_and_a_slow_trickle_is_none()
    {
        var c = new EventClassifier();
        Assert.Equal([EventKind.Crash], c.Judge(Ev("die", 0, exit: 1), false, Defaults).Select(f => f.Kind));
        Assert.Equal([EventKind.Crash], c.Judge(Ev("die", 30, exit: 1), false, Defaults).Select(f => f.Kind));
        Assert.Equal([EventKind.Crash, EventKind.RestartLoop], c.Judge(Ev("die", 60, exit: 1), false, Defaults).Select(f => f.Kind));
        var slow = new EventClassifier();
        foreach (var minute in new[] { 0, 6, 12, 18 }) Assert.DoesNotContain(slow.Judge(Ev("die", minute * 60, exit: 1), false, Defaults), f => f.Kind == EventKind.RestartLoop);
        var strict = Defaults with { LoopRestarts = 2, LoopMinutes = 1 };
        var two = new EventClassifier();
        two.Judge(Ev("die", 0, exit: 0), false, strict);
        Assert.Equal([EventKind.RestartLoop], two.Judge(Ev("die", 20, exit: 0), false, strict).Select(f => f.Kind));      // a loop of clean endings is a loop too
        var asked = new EventClassifier();
        for (var i = 0; i < 5; i++) { asked.Judge(Ev("kill", i * 40), false, Defaults); Assert.Empty(asked.Judge(Ev("die", i * 40 + 1, exit: 0), false, Defaults)); }   // five restarts by hand are no loop
    }

    [Fact]
    public void Only_containers_the_app_shows_count_and_a_family_label_is_enough()
    {
        Assert.Empty(new EventClassifier().Judge(Ev("die", exit: 1, project: null), false, Defaults));                       // a helper container of a copy: no project, no label
        Assert.Single(new EventClassifier().Judge(Ev("die", exit: 1, project: null, app: "notes"), false, Defaults));
        Assert.Empty(new EventClassifier().Judge(Ev("die", exit: 1) with { Type = "network" }, false, Defaults));
        Assert.Empty(new EventClassifier().Judge(Ev("die", exit: 1) with { Name = null }, false, Defaults));
    }

    [Fact]
    public void The_settings_are_the_defaults_when_nothing_is_stored_and_a_wrong_number_is_clamped()
    {
        Assert.Equal(new EventSettings(true, true, true, true, 10, 3, 10, true, true), Defaults);
        var stored = new Dictionary<string, string> { [EventRules.PushCrashKey] = "false", [EventRules.RepeatMinutesKey] = "99999", [EventRules.LoopRestartsKey] = "1", [EventRules.LoopMinutesKey] = "x" };
        var read = EventRules.Read(stored);
        Assert.Equal((false, true, EventRules.MaxRepeat, EventRules.MinLoopRestarts, EventRules.DefaultLoopMinutes), (read.PushCrash, read.PushOom, read.RepeatMinutes, read.LoopRestarts, read.LoopMinutes));
        Assert.False(read.Pushes(EventKind.Crash));
        Assert.True(read.Pushes(EventKind.RestartLoop));
    }

    [Fact]
    public void An_event_of_a_container_that_the_live_list_shows_is_left_out_of_the_open_ones()
    {
        var open = new List<NeedEvent> { new(1, EventKind.Crash, "demo-web-1", "demo", 1, T0), new(2, EventKind.Oom, "demo-db-1", "demo", 2, T0.AddMinutes(1)), new(3, EventKind.Unhealthy, "shop-api-1", "shop", 1, T0) };
        var web = new ContainerRow("abc", "demo-web-1", "demo", "web", null, "img", "running", true, "unhealthy", 0, false, 0, null, [], null, CatalogHint.None);
        var live = new[] { new LookItem("demo", web, LookReason.Unhealthy) };
        Assert.Equal([3, 2], EventRules.Shown(open, live).Select(e => e.Id));      // the unhealthy first, then the worse of the rest by the newest
    }

    [Fact]
    public void The_events_carry_their_attributes_and_an_action_with_a_colon_is_one_and_a_command_line_is_none()
    {
        var parse = (string json) => { using var doc = System.Text.Json.JsonDocument.Parse(json); return EngineParse.Event(doc.RootElement); };
        var die = parse(FakeEngine.Event("die", "demo-web-1", 1, T0, exit: 3))!;
        Assert.Equal(("die", "demo-web-1", "demo", 3, FakeEngine.ContainerId(1)), (die.Action, die.Name, die.Project, die.ExitCode, die.Id));
        Assert.Equal("health_status: unhealthy", parse(FakeEngine.Event("health_status: unhealthy", "demo-web-1", 1, T0))!.Action);
        Assert.Null(parse(FakeEngine.Event("exec_start: sh -c 'curl x'", "demo-web-1", 1, T0)));
    }

    [Fact]
    public async Task A_line_is_read_across_reads_and_a_line_over_the_limit_ends_the_reading()
    {
        var text = "one\r\ntwo\n\nthree";
        var lines = new BoundedLines(new SlowStream(Encoding.UTF8.GetBytes(text), 3), 20);
        Assert.Equal(["one", "two", "", "three"], new[] { await lines.ReadAsync(default), await lines.ReadAsync(default), await lines.ReadAsync(default), await lines.ReadAsync(default) });
        Assert.Null(await lines.ReadAsync(default));
        Assert.False(lines.TooLong);
        var long1 = new BoundedLines(new SlowStream(Encoding.UTF8.GetBytes("ok\n" + new string('x', 100) + "\nnever\n"), 7), 50);
        Assert.Equal("ok", await long1.ReadAsync(default));
        Assert.Null(await long1.ReadAsync(default));
        Assert.True(long1.TooLong);
        Assert.Null(await long1.ReadAsync(default));            // and it does not read on
    }

    private sealed class SlowStream(byte[] data, int chunk) : Stream
    {
        private int _at;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            var n = Math.Min(Math.Min(chunk, buffer.Length), data.Length - _at);
            data.AsMemory(_at, n).CopyTo(buffer);
            _at += n;
            return await ValueTask.FromResult(n);
        }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public void A_job_of_this_app_covers_its_stack_and_a_little_after_it_ended_and_nothing_else()
    {
        var clock = new Base.Core.ManualTime(T0);
        var own = new OwnWork(clock);
        Assert.False(own.Covers("demo", "demo-web-1", T0));
        var key = own.Began("demo", null);
        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.True(own.Covers("demo", "demo-web-1", T0.AddSeconds(30)));
        Assert.False(own.Covers("shop", "shop-api-1", T0.AddSeconds(30)));
        own.Ended(key);
        Assert.True(own.Covers("demo", "demo-web-1", T0.AddSeconds(30) + OwnWork.Grace - TimeSpan.FromSeconds(1)));
        Assert.False(own.Covers("demo", "demo-web-1", T0.AddSeconds(30) + OwnWork.Grace + TimeSpan.FromSeconds(1)));
        Assert.False(own.Covers("demo", "demo-web-1", T0.AddMinutes(-1)));                  // before it began
        own.Began(null, "shop-api-1");                                                      // a job of one container without a stack
        Assert.True(own.Covers(null, "shop-api-1", T0.AddSeconds(30)));
        Assert.False(own.Covers(null, "other", T0.AddSeconds(30)));
        own.Began("demo", null);
        Assert.False(own.Covers("demo", "demo-web-1", T0.AddHours(3)));                     // a job that never ended covers for two hours at most
    }

    // ---- the app against the stand-in engine

    private static readonly EventTiming Fast = new(TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(200), TimeSpan.FromMinutes(5));

    private static Task<AppKit> StartAsync(FakeEngine engine, EventTiming? timing = null) =>
        AppKit.StartAsync(background: false, more: b =>
        {
            b.Configuration["DOCKER_SOCKET"] = engine.Path;
            b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
            b.Configuration["DOCKER_PROTECTED"] = "caddy";
            b.Services.AddSingleton(timing ?? Fast);
        });

    private static async Task<bool> UntilAsync(Func<Task<bool>> done, int seconds = 15)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < until)
        {
            if (await done()) return true;
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
        return await done();
    }

    private static async Task<long> CountAsync(AppKit kit, string where) => Convert.ToInt64(await kit.ScalarAsync("select count(*) from history where " + where));

    private static DateTimeOffset Now() => DateTimeOffset.UtcNow;

    /// <summary>
    /// The time of an event that a script of the stand-in engine says. The follower drops what is older than its start minus 5 seconds (what happened before the app started is not an alarm), and a test takes its time before the app is started: on a busy
    /// machine the start took longer than that, the events were dropped and the test waited out its 15 seconds (the flaky EventTests). So a script says a time a minute ahead: always "after the start", whatever the load.
    /// </summary>
    private static DateTimeOffset Scripted() => DateTimeOffset.UtcNow.AddMinutes(1);

    [Fact]
    public async Task A_crash_is_a_line_of_docker_in_the_history_with_a_message_that_waits_and_a_repeat_only_counts()
    {
        await using var fake = new FakeEngine();
        var now = Scripted();
        fake.EventScripts.Enqueue([FakeEngine.Event("die", "demo-web-1", 1, now, exit: 2), FakeEngine.Event("die", "demo-web-1", 1, now.AddSeconds(1), exit: 2), FakeEngine.Hold]);
        await using var kit = await StartAsync(fake);
        Assert.True(await UntilAsync(async () => Convert.ToInt32(await kit.ScalarAsync("select coalesce(max(times), 0) from history where action = 'event.crash'")) == 2));
        Assert.Equal(1, await CountAsync(kit, "action = 'event.crash'"));
        Assert.Equal(("docker", "demo", "demo-web-1", "crashed"), (await kit.ScalarAsync("select who_kind || '|' || stack || '|' || target || '|' || result from history where action = 'event.crash'") as string)!.Split('|') is [var a, var b, var c, var d] ? (a, b, c, d) : default);
        Assert.Equal(1L, await kit.ScalarAsync("select count(*) from hub_messages"));                       // the repeat queued no second message
        Assert.Equal("/containers/demo-web-1|event.crash|admin|waiting", await kit.ScalarAsync("select href || '|' || kind || '|' || audience_role || '|' || state from hub_messages"));   // for the administrators; the app is not connected to a hub: it waits
        Assert.Equal("event.crash:demo-web-1", await kit.ScalarAsync("select dedupe from hub_messages"));
        Assert.Equal(true, await kit.ScalarAsync("select length(title) <= 60 and length(body) <= 200 and body like '%demo-web-1%' and title !~ '[\\r\\n]' from hub_messages"));
    }

    [Fact]
    public async Task A_stop_by_anybody_and_the_work_of_the_app_leave_no_line_and_a_later_crash_still_does()
    {
        await using var fake = new FakeEngine();
        var now = Scripted();
        await using var kit = await StartAsync(fake);
        var own = kit.App.Services.GetRequiredService<OwnWork>();
        var job = own.Began("shop", null);
        fake.EventScripts.Enqueue([
            FakeEngine.Event("kill", "demo-web-1", 1, now), FakeEngine.Event("die", "demo-web-1", 1, now, exit: 137), FakeEngine.Event("stop", "demo-web-1", 1, now),         // a stop by hand
            FakeEngine.Event("die", "shop-api-1", 4, now, project: "shop", exit: 1), FakeEngine.Event("health_status: unhealthy", "shop-api-1", 4, now, project: "shop"),         // under a job of ours
            FakeEngine.Event("oom", "demo-db-1", 2, now), FakeEngine.Hold]);                                                                                                       // the marker
        // the stream is opened by the follower after the script is queued: it is already running, so it takes the script on its next connection
        Assert.True(await UntilAsync(async () => await CountAsync(kit, "action = 'event.oom'") == 1));
        Assert.Equal(0, await CountAsync(kit, "action in ('event.crash', 'event.unhealthy', 'event.restart_loop')"));
        own.Ended(job);
    }

    [Fact]
    public async Task An_out_of_memory_kill_is_one_line_and_not_also_a_crash()
    {
        await using var fake = new FakeEngine();
        var now = Scripted();
        fake.EventScripts.Enqueue([FakeEngine.Event("oom", "demo-db-1", 2, now), FakeEngine.Event("die", "demo-db-1", 2, now, exit: 137), FakeEngine.Event("health_status: unhealthy", "demo-web-1", 1, now), FakeEngine.Hold]);
        await using var kit = await StartAsync(fake);
        Assert.True(await UntilAsync(async () => await CountAsync(kit, "action = 'event.unhealthy'") == 1));
        Assert.Equal(1, await CountAsync(kit, "action = 'event.oom'"));
        Assert.Equal(0, await CountAsync(kit, "action = 'event.crash'"));
    }

    [Fact]
    public async Task A_container_that_keeps_ending_is_a_crash_with_a_count_and_one_restart_loop()
    {
        await using var fake = new FakeEngine();
        var now = Scripted();
        fake.EventScripts.Enqueue([.. Enumerable.Range(0, 4).Select(i => FakeEngine.Event("die", "demo-web-1", 1, now.AddSeconds(i), exit: 1)), FakeEngine.Hold]);
        await using var kit = await StartAsync(fake);
        Assert.True(await UntilAsync(async () => Convert.ToInt32(await kit.ScalarAsync("select coalesce(max(times), 0) from history where action = 'event.crash'")) == 4));
        // the crash line is counted before the loop line of the same ending is: wait for the last thing the script makes (the fourth ending, the second count of the loop), then look
        Assert.True(await UntilAsync(async () => Convert.ToInt32(await kit.ScalarAsync("select coalesce(max(times), 0) from history where action = 'event.restart_loop'")) == 2));
        Assert.Equal(1, await CountAsync(kit, "action = 'event.crash'"));
        Assert.Equal(1, await CountAsync(kit, "action = 'event.restart_loop'"));
        Assert.Equal(2, Convert.ToInt32(await kit.ScalarAsync("select times from history where action = 'event.restart_loop'")));     // the third and the fourth ending
        Assert.Equal(2L, await kit.ScalarAsync("select count(*) from hub_messages"));
    }

    [Fact]
    public async Task A_kind_that_is_switched_off_writes_its_line_but_sends_no_message()
    {
        await using var fake = new FakeEngine();
        fake.EventScripts.Enqueue([FakeEngine.Hold]);
        await using var kit = await StartAsync(fake);
        await kit.App.Services.GetRequiredService<Base.Web.Settings.SettingsStore>().SetInstanceAsync(EventRules.PushCrashKey, "false", TestContext.Current.CancellationToken);
        // no event before the setting: the processor keeps its settings for 30 seconds, so an event of the stream that a slow runner handled first would have kept "on" (dev was red on CI); the event goes through the processor, as the follower sends it
        var processor = kit.App.Services.GetRequiredService<EventProcessor>();
        await processor.HandleAsync(new EngineEvent("container", "die", FakeEngine.ContainerId(2), "demo-db-1", Now(), "demo", null, 1), TestContext.Current.CancellationToken);
        Assert.True(await UntilAsync(async () => await CountAsync(kit, "action = 'event.crash' and target = 'demo-db-1'") == 1));
        Assert.Equal(0L, await kit.ScalarAsync("select count(*) from hub_messages where href = '/containers/demo-db-1'"));
    }

    [Fact]
    public async Task A_lost_stream_is_found_again_from_where_it_stopped_and_what_was_seen_is_not_counted_twice()
    {
        await using var fake = new FakeEngine();
        var now = Scripted();
        fake.EventScripts.Enqueue([FakeEngine.Event("die", "demo-web-1", 1, now, exit: 1)]);                       // the stream ends
        fake.EventScripts.Enqueue([FakeEngine.Event("die", "demo-web-1", 1, now, exit: 1), FakeEngine.Event("die", "demo-db-1", 2, now.AddSeconds(2), exit: 1), FakeEngine.Hold]);    // the same second again, then a new one
        await using var kit = await StartAsync(fake);
        Assert.True(await UntilAsync(async () => await CountAsync(kit, "action = 'event.crash' and target = 'demo-db-1'") == 1));
        Assert.True(fake.EventConnections >= 2);
        Assert.Equal(1, Convert.ToInt32(await kit.ScalarAsync("select times from history where action = 'event.crash' and target = 'demo-web-1'")));      // the repeat of the second was not counted
        var since = fake.EventSinces();
        Assert.True(long.Parse(since[^1]) >= now.ToUnixTimeSeconds());
    }

    [Fact]
    public async Task A_stream_with_a_line_that_is_no_json_ends_and_the_next_one_goes_on()
    {
        await using var fake = new FakeEngine();
        var now = Scripted();
        fake.EventScripts.Enqueue(["not json at all"]);
        fake.EventScripts.Enqueue([new string('x', EngineLimits), FakeEngine.Hold]);            // a line over the limit
        fake.EventScripts.Enqueue([FakeEngine.Event("oom", "demo-db-1", 2, now), FakeEngine.Hold]);
        await using var kit = await StartAsync(fake);
        Assert.True(await UntilAsync(async () => await CountAsync(kit, "action = 'event.oom'") == 1));
        Assert.True(fake.EventConnections >= 3);
    }

    private const int EngineLimits = DockerEngine.MaxEventLine + 10;

    [Fact]
    public async Task Each_new_line_queues_one_message_in_its_own_transaction_the_same_waiting_one_is_not_queued_twice_and_a_long_name_is_cut_to_the_limits()
    {
        await using var fake = new FakeEngine();
        fake.EventScripts.Enqueue([FakeEngine.Event("die", "demo-web-1", 1, Scripted(), exit: 1), FakeEngine.Event("oom", "demo-db-1", 2, Scripted()), FakeEngine.Hold]);
        await using var kit = await StartAsync(fake);
        Assert.True(await UntilAsync(async () => Convert.ToInt64(await kit.ScalarAsync("select count(*) from hub_messages")) == 2));
        Assert.Equal(["event.crash|/containers/demo-web-1", "event.oom|/containers/demo-db-1"], (await kit.ScalarAsync("select string_agg(kind || '|' || href, ',' order by id) from hub_messages") as string)!.Split(','));

        // the messages as the app makes them never break the limits of the hub, whatever the container is called, and the same one with the same key waits once
        var db = kit.App.Services.GetRequiredService<NpgsqlDataSource>();
        var messages = kit.App.Services.GetRequiredService<Base.Web.HubMessages>();
        var made = kit.App.Services.GetRequiredService<EventMessages>();
        var odd = new FoundEvent(EventKind.Crash, "x\n" + new string('é', 300) + "\U0001F600", "demo", 1, Now());
        Assert.Null(made.Of(odd).Problem());
        await using (var tx = await SqlTx.BeginAsync(db, TestContext.Current.CancellationToken))
        {
            Assert.True(await messages.QueueAsync(tx, made.Of(odd), TestContext.Current.CancellationToken));
            Assert.False(await messages.QueueAsync(tx, made.Of(odd), TestContext.Current.CancellationToken));
            await tx.CommitAsync(TestContext.Current.CancellationToken);
        }
        Assert.Equal(3L, await kit.ScalarAsync("select count(*) from hub_messages"));
    }

    [Fact]
    public async Task The_same_thing_inside_the_window_is_one_line_after_it_a_new_one_and_a_repeat_opens_a_seen_line_again()
    {
        await using var fake = new FakeEngine();
        await using var kit = await StartAsync(fake);
        var db = kit.App.Services.GetRequiredService<NpgsqlDataSource>();
        var store = kit.App.Services.GetRequiredService<EventStore>();
        var found = new FoundEvent(EventKind.Unhealthy, "demo-web-1", "demo", null, T0);
        var window = TimeSpan.FromMinutes(5);
        async Task<RecordedEvent> Record(DateTimeOffset at, long? seen = null)
        {
            await using var tx = await SqlTx.BeginAsync(db, TestContext.Current.CancellationToken);
            var r = await store.RecordAsync(tx, found, window, at, TestContext.Current.CancellationToken);
            if (seen is { } id) Assert.True(await store.MarkSeenAsync(tx, id, "ines", at, TestContext.Current.CancellationToken));
            await tx.CommitAsync(TestContext.Current.CancellationToken);
            return r;
        }
        var first = await Record(T0);
        Assert.True(first.IsNew);
        var again = await Record(T0.AddMinutes(4), seen: first.Id);
        Assert.Equal((first.Id, 2, false), (again.Id, again.Times, again.IsNew));
        Assert.Equal(1L, await kit.ScalarAsync("select count(*) from history where seen_at is not null"));
        var reopened = await Record(T0.AddMinutes(8));                                  // the window runs from the newest moment, and a repeat opens the line again
        Assert.Equal((first.Id, 3, false), (reopened.Id, reopened.Times, reopened.IsNew));
        Assert.Equal(0L, await kit.ScalarAsync("select count(*) from history where seen_at is not null"));
        var next = await Record(T0.AddMinutes(30));
        Assert.True(next.IsNew);
        Assert.NotEqual(first.Id, next.Id);
        Assert.Equal(2L, await kit.ScalarAsync("select count(*) from history where action = 'event.unhealthy'"));
    }

    // ---- the pages

    private static async Task LookAsync(AppKit kit)
    {
        for (var i = 0; i < 2; i++) await kit.App.Services.GetRequiredService<LoadSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);
        await kit.App.Services.GetRequiredService<MachineSnapshot>().RefreshAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<string> BodyAsync(AppKit kit, string url, string token)
    {
        var request = kit.Get(url, token);
        request.Headers.Add("Accept-Language", "en");
        var response = await kit.Client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Needs_a_look_lists_the_open_events_and_the_held_failed_updates_and_the_button_marks_one_as_seen()
    {
        await using var fake = new FakeEngine();
        await using var kit = await StartAsync(fake);
        await LookAsync(kit);
        var admin = await kit.AddPersonAsync("Test Admin", "admin");
        var db = kit.App.Services.GetRequiredService<NpgsqlDataSource>();
        long id;
        await using (var tx = await SqlTx.BeginAsync(db, TestContext.Current.CancellationToken))
        {
            id = (await kit.App.Services.GetRequiredService<EventStore>().RecordAsync(tx, new FoundEvent(EventKind.Oom, "shop-api-1", "shop", null, Now()), TimeSpan.FromMinutes(10), Now(), TestContext.Current.CancellationToken)).Id;
            await tx.CommitAsync(TestContext.Current.CancellationToken);
        }
        await kit.ScalarAsync("insert into update_failures (stack, target, result, failed_at) values ('demo', 'registry.example.com/demo/web:9', 'rolled_back', now() - interval '1 day'), ('shop', 'registry.example.com/shop/api:9', 'rolled_back', now() - interval '10 days')");

        // the briefing page is gone (the first page is the stacks list): the events wait in the history, the button of a line still marks it as seen
        var get = await kit.Client.SendAsync(kit.Get("/events/" + id + "/seen", admin.Token), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.SeeOther, get.StatusCode);       // a plain address only leads to the button
        Assert.Equal(0L, await kit.ScalarAsync("select count(*) from history where seen_at is not null"));
        var post = await kit.Client.SendAsync(kit.Post("/events/" + id + "/seen", admin.Token), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.SeeOther, post.StatusCode);
        Assert.Equal(1L, await kit.ScalarAsync("select count(*) from history where seen_at is not null and seen_by = 'Test Admin'"));
        await kit.Client.SendAsync(kit.Post("/events/" + id + "/seen", admin.Token), TestContext.Current.CancellationToken);      // nothing open is left to mark: not found, nothing changes
        Assert.Equal(1L, await kit.ScalarAsync("select count(*) from history where seen_at is not null"));
    }

    [Fact]
    public async Task The_events_show_in_the_history_with_their_count_and_the_settings_page_says_what_waits()
    {
        await using var fake = new FakeEngine();
        fake.EventScripts.Enqueue([FakeEngine.Event("die", "demo-web-1", 1, Scripted(), exit: 1), FakeEngine.Event("die", "demo-web-1", 1, Scripted(), exit: 1), FakeEngine.Hold]);
        await using var kit = await StartAsync(fake);
        var admin = await kit.AddPersonAsync("Test Admin", "admin");
        Assert.True(await UntilAsync(async () => Convert.ToInt32(await kit.ScalarAsync("select coalesce(max(times), 0) from history where action = 'event.crash'")) == 2));
        var history = await BodyAsync(kit, "/history?f=errors", admin.Token);
        Assert.Contains("Ended with an error", history);
        Assert.Contains("×2", history);
        Assert.Contains("Crashed", history);
        Assert.DoesNotContain("Ended with an error", await BodyAsync(kit, "/history?f=actions", admin.Token));         // an event is not an action
        var settings = await BodyAsync(kit, "/settings/events", admin.Token);
        Assert.Contains("Waiting now: 1", settings);
        Assert.Contains("not connected to the hub for messages", settings);
    }

    [Fact]
    public async Task The_errors_filter_lists_deploy_failures_and_a_line_that_ran_for_too_long()
    {
        await using var fake = new FakeEngine();
        await using var kit = await StartAsync(fake);
        var admin = await kit.AddPersonAsync("Test Admin", "admin");
        await kit.ScalarAsync("insert into history (at, who_kind, who_id, action, stack, target, result) values (now(), 'person', 'x', 'stack.update', 'deploy-bad', null, 'failed:no_file'), (now(), 'person', 'x', 'stack.update', 'old-running', null, 'running'), (now(), 'person', 'x', 'stack.update', 'fresh-running', null, 'running'), (now(), 'person', 'x', 'stack.update', 'fine-one', null, 'ok')");
        await kit.ScalarAsync("update history set at = now() - interval '3 hours' where stack = 'old-running'");
        var errors = await BodyAsync(kit, "/history?f=errors", admin.Token);
        Assert.Contains("deploy-bad", errors);
        Assert.Contains("old-running", errors);
        Assert.DoesNotContain("fresh-running", errors);
        Assert.DoesNotContain("fine-one", errors);
    }

    [Fact]
    public void Every_word_of_a_refusal_except_ok_counts_as_a_failure_in_the_history()
    {
        foreach (var code in new[] { "protected", "not_found", "busy", "unreachable", "timeout", "cancelled", "refused", "bad_answer", "api_too_old", "unhealthy", "failed", "self_unknown", "self_stop", "confirm_core", "confirm_down", "confirm_forget",
            "container_running", "in_use", "predefined", "name_taken", "not_running", "disk_full", "no_backup_dir", "copy_failed", "restore_failed", "exists", "expired", "no_tag", "bad_value" })
            if (DockerApp.Actions.ActionPlan.Word(code) == code) Assert.Contains(code, DockerApp.History.HistoryRules.Failures);
        Assert.Equal("danger", DockerApp.History.HistoryRules.State("name_taken", T0, T0));
        Assert.Equal("danger", DockerApp.History.HistoryRules.State("predefined", T0, T0));
    }

    [Fact]
    public async Task A_failed_update_is_still_listed_when_many_newer_events_wait()
    {
        await using var fake = new FakeEngine();
        await using var kit = await StartAsync(fake);
        await kit.ScalarAsync("insert into history (at, who_kind, who_id, action, stack, target, result) select now() - make_interval(secs => n), 'docker', 'docker', 'event.crash', 'demo', 'demo-web-' || n, 'ok' from generate_series(1, 201) n");
        await kit.ScalarAsync("insert into update_failures (stack, target, result, failed_at) values ('shop', 'registry.example.com/shop/api:9', 'rolled_back', now() - interval '1 day')");
        var db = kit.App.Services.GetRequiredService<NpgsqlDataSource>();
        await using var sql = new SqlScope(db);
        var needs = await kit.App.Services.GetRequiredService<EventStore>().NeedsAsync(sql, DateTimeOffset.UtcNow, TestContext.Current.CancellationToken);
        Assert.Equal(100, needs.Events.Count);
        Assert.Equal("shop", Assert.Single(needs.Updates).Stack);
    }
}
