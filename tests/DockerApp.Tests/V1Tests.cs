using System.Text.Json;
using DockerApp.Actions;
using DockerApp.Machine;
using DockerApp.Updates;
using Microsoft.Extensions.Configuration;

namespace DockerApp.Tests;

/// <summary>The pure logic of V1 (DESIGN 4.10): the load into rates and history, the steps of an action, the rules for stacks and updates, and what the client sends to the filter. No Docker, no database.</summary>
public class V1Tests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    private static FilterAnswer Answer(string json) => new(true, "ok", JsonDocument.Parse(json).RootElement.Clone());

    private static ContainerRow Row(string name, string state = "running", string health = "none", int exit = 0, CatalogHint? catalog = null, DateTimeOffset? started = null, string? image = "x/y:1") =>
        new("id", name, "demo", "svc", null, image, state, state == "running", health, exit, false, 0, started, [], null, catalog ?? CatalogHint.None);

    // ---- the load

    [Fact]
    public void The_filters_stats_become_raw_numbers_and_a_wrong_kind_counts_as_zero()
    {
        var look = LoadMath.Parse(Answer("""{"containers":[{"name":"a","cpu_tenths":153,"mem_used":100,"mem_limit":200,"net_rx":5,"net_tx":6,"io_read":7,"io_write":"x"},{"name":3},"junk"],"host":{"cpus":4,"mem_total":1000,"disk_total":10,"disk_free":4}}"""), Now)!;
        var a = Assert.Single(look.Containers);
        Assert.Equal(("a", 153L, 100L, 5L, 6L, 7L, 0L), (a.Name, a.CpuTenths, a.MemUsed, a.NetRx, a.NetTx, a.IoRead, a.IoWrite));
        Assert.Equal((4, 1000L), (look.Host.Cpus, look.Host.MemTotal));
        Assert.Equal(60, look.Host.DiskPercent);
        Assert.Null(LoadMath.Parse(new FilterAnswer(false, "unreachable", default), Now));
        Assert.Empty(LoadMath.Parse(Answer("""{"containers":"no"}"""), Now)!.Containers);
    }

    [Theory]
    [InlineData(100L, 600L, 5.0, 100.0)]
    [InlineData(600L, 100L, 5.0, 0.0)]              // a counter that went back (a restart) is no negative rate
    [InlineData(100L, 600L, 0.0, 0.0)]              // no time has passed
    public void A_rate_is_what_the_counter_grew_by_over_the_seconds(long before, long after, double seconds, double rate) => Assert.Equal(rate, LoadMath.Rate(before, after, seconds));

    [Fact]
    public void The_first_look_has_no_rates_and_the_second_has()
    {
        var one = new RawLoad("a", 250, 10, 20, 1000, 2000, 3000, 4000);
        var two = one with { NetRx = 2000, NetTx = 4000, IoRead = 5000, IoWrite = 4000 };
        var first = LoadMath.Make(one, null, 0, []);
        Assert.Equal((25.0, 0.0, 0.0), (first.Cpu, first.NetIn, first.DiskRead));
        var second = LoadMath.Make(two, one, 10, []);
        Assert.Equal((100.0, 200.0, 200.0, 0.0), (second.NetIn, second.NetOut, second.DiskRead, second.DiskWrite));
    }

    [Fact]
    public void The_ten_minutes_are_one_average_per_minute_the_oldest_first_and_the_running_minute_last()
    {
        var samples = new List<(DateTimeOffset, double)>
        {
            (Now.AddSeconds(-5), 10), (Now.AddSeconds(-15), 30),                    // the running minute: 20
            (Now.AddSeconds(-70), 40),                                               // one minute back
            (Now.AddMinutes(-9).AddSeconds(-10), 60),                                // nine minutes back: the first bar
            (Now.AddMinutes(-11), 99),                                               // too old: left out
            (Now.AddSeconds(10), 99),                                                // from the future: left out
        };
        var minutes = LoadMath.AverageMinutes(samples, Now);
        Assert.Equal(LoadMath.Minutes, minutes.Count);
        Assert.Equal((60.0, 0.0, 40.0, 20.0), (minutes[0], minutes[5], minutes[8], minutes[9]));
        Assert.All(LoadMath.AverageMinutes([], Now), v => Assert.Equal(0, v));
    }

    [Fact]
    public void A_stack_takes_the_sum_of_its_running_containers_and_a_stopped_one_adds_nothing()
    {
        ContainerLoad L(string n, double cpu) => new(n, cpu, 100, 1000, 10, 20, 1, 2, Enumerable.Repeat(cpu, LoadMath.Minutes).ToList());
        var view = new LoadView(null, Now, new HostLoad(4, 1000, 0, 0), new Dictionary<string, ContainerLoad> { ["a"] = L("a", 40), ["b"] = L("b", 20) });
        var sum = view.Sum("s", ["a", "b", "stopped"]);
        Assert.Equal((60.0, 200L, 20.0), (sum.Cpu, sum.MemUsed, sum.NetIn));
        Assert.All(sum.CpuMinutes, v => Assert.Equal(60, v));
        Assert.Equal(15, view.MachineCpu);
        Assert.Equal(100, new LoadView(null, Now, new HostLoad(1, 1, 0, 0), new Dictionary<string, ContainerLoad> { ["a"] = L("a", 400) }).MachineCpu);       // never more than the whole machine
        Assert.Equal(25, StackMath.CpuShare(L("a", 100), new HostLoad(4, 0, 0, 0)));
    }

    // ---- the rules for stacks

    [Fact]
    public void A_stack_is_summed_up_by_its_worst_container()
    {
        var newer = new CatalogHint(CatalogKind.Newer, "a", "1", "2", null, false);
        StackState S(params ContainerRow[] rows) => StackMath.StateOf(new StackView("s", rows));
        Assert.Equal(StackState.Fine, S(Row("a"), Row("b")));
        Assert.Equal(StackState.Look, S(Row("a"), Row("b", health: "unhealthy"), Row("c", catalog: newer)));
        Assert.Equal(StackState.Newer, S(Row("a", catalog: newer)));
        Assert.Equal(StackState.Stopped, S(Row("a", "exited"), Row("b", "exited")));
        Assert.Equal(StackState.Look, S(Row("a", "exited", exit: 3)));
        Assert.Equal(CatalogKind.Newer, StackMath.CatalogOf([Row("a", catalog: newer), Row("b")]));
        Assert.Equal(CatalogKind.None, StackMath.CatalogOf([Row("a")]));
    }

    [Fact]
    public void The_chips_count_and_filter_the_same_way()
    {
        var rows = new[] { Row("a"), Row("b", "exited"), Row("c", health: "unhealthy"), Row("d", "exited", exit: 1) };
        Assert.Equal((4, 2, 2, 2), StackMath.Counts(rows));
        Assert.Equal(["a", "c"], rows.Where(r => StackMath.Matches(r, Show.Running)).Select(r => r.Name));
        Assert.Equal(["b", "d"], rows.Where(r => StackMath.Matches(r, Show.Stopped)).Select(r => r.Name));
        Assert.Equal(["c", "d"], rows.Where(r => StackMath.Matches(r, Show.Look)).Select(r => r.Name));
        Assert.Equal((Show.All, Show.Look, Show.All), (StackMath.ParseShow(null), StackMath.ParseShow("look"), StackMath.ParseShow("<script>")));
        Assert.Equal("database", StackMath.IconOf(Row("a", image: "docker.io/library/postgres:18")));
        Assert.Equal("bolt", StackMath.IconOf(Row("a", image: "x/web:1")));
    }

    [Fact]
    public void What_needs_a_look_comes_first_and_a_newer_image_comes_after()
    {
        var newer = new CatalogHint(CatalogKind.Newer, "a", "1", "2", null, false);
        var view = new MachineView(null, Now, null, [new StackView("s", [Row("z-newer", catalog: newer), Row("a-sick", health: "unhealthy"), Row("fine")])], CatalogState.Ok);
        Assert.Equal(["a-sick", "z-newer"], StackMath.NeedAttention(view).Select(c => c.Name));
        Assert.Equal("s", StackMath.FindContainer(view, "fine")!.Value.Stack.Name);
        Assert.Null(StackMath.FindContainer(view, "nope"));
        Assert.Null(StackMath.Find(view, "nope"));
    }

    [Fact]
    public void The_updates_page_lists_newer_images_and_what_is_on_the_newest()
    {
        var newer = new CatalogHint(CatalogKind.Newer, "caddy", "2.8", "2.9", null, true);
        var current = new CatalogHint(CatalogKind.Current, "todo", "1", "1", null, false);
        var view = new MachineView(null, Now, null, [new StackView("s", [Row("caddy-1", catalog: newer), Row("todo-1", catalog: current), Row("x-1", catalog: new CatalogHint(CatalogKind.Unknown, null, null, null, null, false))])], CatalogState.Ok);
        var updates = UpdatesBuild.Build(view);
        var row = Assert.Single(updates.Newer);
        Assert.Equal(("caddy-1", "caddy", "2.8", "2.9", true), (row.Container, row.App, row.From, row.To, row.MayRun));
        Assert.Equal(["todo"], updates.Newest);
        Assert.Equal((1, 3), (updates.Unknown, updates.Total));
    }

    // ---- the steps of an action

    [Fact]
    public void A_verb_has_its_steps_and_a_restart_shows_all_three()
    {
        Assert.Equal(["stop"], ActionPlan.StepKeys("stop"));
        Assert.Equal(["start", "health"], ActionPlan.StepKeys("start"));
        Assert.Equal(["stop", "start", "health"], ActionPlan.StepKeys("restart"));
        Assert.All(ActionPlan.NewSteps("restart"), s => Assert.Equal(StepState.Wait, s.State));
    }

    [Fact]
    public void The_filters_progress_moves_the_steps_and_a_later_phase_finishes_the_earlier_one()
    {
        var steps = ActionPlan.NewSteps("restart");
        steps = ActionPlan.Progress(steps, "stop", "web-1", "begin");
        Assert.Equal((StepState.Run, "web-1"), (steps[0].State, steps[0].Detail));
        steps = ActionPlan.Progress(steps, "stop", "db-1", "done");
        steps = ActionPlan.Progress(steps, "stop", "db-1", "done");                   // the same name twice is one name
        Assert.Equal("web-1, db-1", steps[0].Detail);
        steps = ActionPlan.Progress(steps, "start", "db-1", "begin");
        Assert.Equal((StepState.Done, StepState.Run, StepState.Wait), (steps[0].State, steps[1].State, steps[2].State));
        Assert.Equal(steps, ActionPlan.Progress(steps, "nonsense", "x", "begin"));      // a phase or state that is not ours changes nothing
        Assert.Equal(steps, ActionPlan.Progress(steps, "start", "x", "exploded"));
        steps = ActionPlan.Progress(steps, "start", "web-1", "failed");
        Assert.Equal(StepState.Failed, steps[1].State);
        steps = ActionPlan.Progress(steps, "start", "db-2", "done");                    // a failed step stays failed
        Assert.Equal(StepState.Failed, steps[1].State);
    }

    [Fact]
    public void The_last_line_of_the_filter_finishes_the_steps_and_marks_the_ones_with_a_failed_container()
    {
        var steps = ActionPlan.Progress(ActionPlan.Progress(ActionPlan.NewSteps("restart"), "stop", "a", "done"), "start", "a", "done");
        var done = ActionPlan.Finish(steps, [], ["a"]);
        Assert.Equal((StepState.Done, StepState.Done, StepState.Wait), (done[0].State, done[1].State, done[2].State));      // health is for the runner
        var failed = ActionPlan.Finish(steps, ["a"], ["a"]);
        Assert.Equal((StepState.Failed, StepState.Failed), (failed[0].State, failed[1].State));
        Assert.Equal("a, b", ActionPlan.Finish(ActionPlan.NewSteps("stop"), [], ["a", "b"])[0].Detail);                      // nothing reported: the names of the action
        Assert.Equal(["x", "y"], ActionPlan.FailedOf(JsonDocument.Parse("""{"failed":["x",3,"y"]}""").RootElement));
        Assert.Empty(ActionPlan.FailedOf(JsonDocument.Parse("""{"failed":"no"}""").RootElement));
    }

    [Fact]
    public void The_bar_counts_finished_steps_whole_and_the_running_one_half_and_is_never_full_before_the_end()
    {
        var steps = ActionPlan.NewSteps("restart");
        Assert.Equal(0, ActionPlan.Percent(steps, false));
        steps = [steps[0] with { State = StepState.Done }, steps[1] with { State = StepState.Run }, steps[2]];
        Assert.Equal(50, ActionPlan.Percent(steps, false));
        Assert.Equal(100, ActionPlan.Percent([.. steps.Select(s => s with { State = StepState.Done })], true));
        Assert.Equal(99, ActionPlan.Percent([.. steps.Select(s => s with { State = StepState.Done })], false));
    }

    [Fact]
    public void Healthy_again_means_running_and_not_unhealthy_and_waits_for_a_check_that_has_not_answered()
    {
        var old = Now.AddMinutes(-1);
        Assert.Equal(ContainerHealth.Ok, ActionPlan.Health([Row("a", health: "healthy"), Row("b", started: old)], Now));
        Assert.Equal(ContainerHealth.Pending, ActionPlan.Health([Row("a", health: "starting")], Now));
        Assert.Equal(ContainerHealth.Pending, ActionPlan.Health([Row("a", started: Now.AddSeconds(-1))], Now));              // up for a moment, no check: wait a little
        Assert.Equal(ContainerHealth.Pending, ActionPlan.Health([Row("a", "restarting")], Now));
        Assert.Equal(ContainerHealth.Failed, ActionPlan.Health([Row("a", health: "healthy"), Row("b", "exited", exit: 1)], Now));
        Assert.Equal(ContainerHealth.Failed, ActionPlan.Health([Row("a", health: "unhealthy")], Now));
        Assert.Equal(ContainerHealth.Pending, ActionPlan.Health([], Now));
    }

    [Theory]
    [InlineData("ok", "ok")]
    [InlineData("protected", "protected")]
    [InlineData("anything the filter might say", "other")]
    [InlineData("<script>", "other")]
    public void An_outcome_is_a_word_from_a_closed_set(string code, string word) => Assert.Equal(word, ActionPlan.Word(code));

    // ---- what the client sends

    private static FilterClient Client(string socket) => new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["DOCKER_FILTER_SOCKET"] = socket }).Build());

    [Fact]
    public async Task A_name_that_is_not_a_plain_name_never_reaches_the_filter()
    {
        await using var filter = new FakeFilter();
        var client = Client(filter.Path);
        foreach (var bad in new[] { "", "a b", "../x", "x;y", "a\"b", "a\nb", "ok\n", "-x", new string('a', 129), "ä" })
        {
            Assert.Equal("bad_value", (await client.ActAsync("container", "stop", bad, _ => { }, default)).Code);
            Assert.Equal("bad_value", (await client.LogsAsync(bad, 10, false, default)).Code);
            Assert.Equal("bad_value", (await client.FollowAsync(bad, 10, false, _ => { }, default)).Code);
        }
        foreach (var (scope, verb) in new[] { ("pod", "stop"), ("container", "kill"), ("container", "remove"), ("project", "exec"), ("", "") })
            Assert.Equal("bad_value", (await client.ActAsync(scope, verb, "ok", _ => { }, default)).Code);
        Assert.Equal("bad_value", (await client.LogsAsync("ok", 0, false, default)).Code);
        Assert.Equal("bad_value", (await client.LogsAsync("ok", 201, false, default)).Code);
        Assert.Equal("bad_value", (await client.FollowAsync("ok", 201, false, _ => { }, default)).Code);
        Assert.Empty(filter.SeenCommands());
    }

    [Fact]
    public async Task The_client_sends_exactly_the_lines_of_the_filters_commands_and_hands_on_the_progress()
    {
        await using var filter = new FakeFilter();
        var client = Client(filter.Path);
        var progress = new List<string>();
        var done = await client.ActAsync("project", "restart", "demo", p => progress.Add(p.GetProperty("phase").GetString() + ":" + p.GetProperty("name").GetString() + ":" + p.GetProperty("state").GetString()), default);
        Assert.True(done.Ok);
        Assert.Equal(["stop:demo-web-1:begin", "stop:demo-web-1:done", "stop:demo-db-1:begin", "stop:demo-db-1:done", "start:demo-db-1:begin", "start:demo-db-1:done", "start:demo-web-1:begin", "start:demo-web-1:done"], progress);
        Assert.True((await client.ActAsync("container", "stop", "demo-web-1", _ => { }, default)).Ok);
        Assert.True((await client.LogsAsync("demo-web-1", 100, false, default)).Ok);
        var lines = new List<string>();
        Assert.True((await client.FollowAsync("demo-web-1", 100, false, l => lines.Add(l.GetProperty("m").GetString()!), default)).Ok);
        Assert.Equal(["live line"], lines);
        Assert.True((await client.AskAsync(FilterCommand.Stats, default)).Ok);
        Assert.Equal(["{\"cmd\":\"project.restart\",\"project\":\"demo\"}", "{\"cmd\":\"container.stop\",\"name\":\"demo-web-1\"}", "{\"cmd\":\"logs\",\"name\":\"demo-web-1\",\"lines\":100}",
            "{\"cmd\":\"logs.follow\",\"name\":\"demo-web-1\",\"lines\":100}", "{\"cmd\":\"stats\"}"], filter.SeenCommands());
    }

    [Fact]
    public async Task Only_a_caller_who_may_write_asks_for_the_logs_of_protected_containers()
    {
        await using var filter = new FakeFilter();
        var client = Client(filter.Path);
        Assert.True((await client.LogsAsync("demo-web-1", 5, true, default)).Ok);
        Assert.True((await client.FollowAsync("demo-web-1", 5, true, _ => { }, default)).Ok);
        Assert.True((await client.LogsAsync("demo-web-1", 5, false, default)).Ok);
        Assert.Equal(["{\"cmd\":\"logs\",\"name\":\"demo-web-1\",\"lines\":5,\"protected_ok\":true}", "{\"cmd\":\"logs.follow\",\"name\":\"demo-web-1\",\"lines\":5,\"protected_ok\":true}",
            "{\"cmd\":\"logs\",\"name\":\"demo-web-1\",\"lines\":5}"], filter.SeenCommands());
    }

    [Fact]
    public async Task A_refusal_of_the_filter_is_its_code_and_nothing_else()
    {
        await using var filter = new FakeFilter { RefuseWrites = "protected" };
        var refused = await Client(filter.Path).ActAsync("project", "stop", "julos", _ => { }, default);
        Assert.Equal((false, "protected"), (refused.Ok, refused.Code));
    }

    [Fact]
    public void A_log_line_is_read_by_kind_and_the_clock_is_cut_from_the_stamp()
    {
        var line = LogFeed.ParseLine(JsonDocument.Parse("""{"t":"2026-12-03T10:00:01.5Z","s":"err","m":"<script>alert(1)</script>"}""").RootElement)!;
        Assert.Equal((true, "<script>alert(1)</script>"), (line.Err, line.Text));                       // it stays text; the page writes it encoded
        Assert.Equal(new LogLine("", false, ""), LogFeed.ParseLine(JsonDocument.Parse("""{"t":5,"s":null,"m":{"a":1}}""").RootElement));
        Assert.Null(LogFeed.ParseLine(JsonDocument.Parse("[1]").RootElement));
        Assert.Equal("10:00:01", MachineBodies.Clock(line.Time));
        Assert.Equal("", MachineBodies.Clock("nonsense"));
        Assert.Equal(2, LogFeed.ParseLines(JsonDocument.Parse("""{"lines":[{"m":"a"},{"m":"b"},7]}""").RootElement).Count);
    }
}
