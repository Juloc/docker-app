using System.Text.Json;
using DockerApp.Actions;
using DockerApp.Docker;
using DockerApp.Machine;
using DockerApp.Updates;

namespace DockerApp.Tests;

/// <summary>The pure logic of V1 (DESIGN 4.10): the load into rates and history, the steps of an action, the rules for stacks and updates, and the log decoder. No Docker, no database.</summary>
public class V1Tests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static ContainerRow Row(string name, string state = "running", string health = "none", int exit = 0, CatalogHint? catalog = null, DateTimeOffset? started = null, string? image = "x/y:1") =>
        new("id", name, "demo", "svc", null, image, state, state == "running", health, exit, false, 0, started, [], null, catalog ?? CatalogHint.None);

    // ---- the load

    [Fact]
    public void Dockers_stats_become_raw_numbers_and_a_wrong_kind_counts_as_zero()
    {
        var a = EngineParse.Stats(Json("""{"cpu_stats":{"cpu_usage":{"total_usage":1050000},"system_cpu_usage":11000000,"online_cpus":2},"precpu_stats":{"cpu_usage":{"total_usage":1000000},"system_cpu_usage":10000000},"memory_stats":{"usage":314572800,"limit":1073741824,"stats":{"inactive_file":104857600}},"networks":{"eth0":{"rx_bytes":1000,"tx_bytes":500},"eth1":{"rx_bytes":1,"tx_bytes":"x"}},"blkio_stats":{"io_service_bytes_recursive":[{"op":"read","value":4096},{"op":"Write","value":1024},{"op":"Total","value":5},"junk"]}}"""), "a");
        Assert.Equal(("a", 100L, 209715200L, 1073741824L, 1001L, 500L, 4096L, 1024L), (a.Name, a.CpuTenths, a.MemUsed, a.MemLimit, a.NetRx, a.NetTx, a.IoRead, a.IoWrite));
        Assert.Equal(new RawLoad("b", 0, 0, 0, 0, 0, 0, 0), EngineParse.Stats(Json("""{"cpu_stats":"no","memory_stats":{"usage":"x"},"networks":[1]}"""), "b"));
        // a container that used more than the machine has is the whole machine, never more
        Assert.Equal(2000L, EngineParse.Stats(Json("""{"cpu_stats":{"cpu_usage":{"total_usage":1500},"system_cpu_usage":1000,"online_cpus":2},"precpu_stats":{"cpu_usage":{"total_usage":0},"system_cpu_usage":0}}"""), "c").CpuTenths);
        Assert.Equal(60, new HostLoad(4, 1000, 10, 4).DiskPercent);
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
    public void A_stack_is_told_by_its_worst_container_and_a_newer_image_is_no_reason_to_look()
    {
        var newer = new CatalogHint(CatalogKind.Newer, "a", "1", "2", null, false);
        StackTag T(params ContainerRow[] rows) => Attention.TagOf(new StackView("s", rows));
        Assert.Equal(("ok", "state.tag.running"), (T(Row("a"), Row("b")).Kind, T(Row("a"), Row("b")).TextKey));
        Assert.Equal("state.tag.running", T(Row("a", catalog: newer)).TextKey);
        Assert.Equal(("danger", "state.tag.unhealthy"), (T(Row("a"), Row("b", health: "unhealthy"), Row("c", catalog: newer)).Kind, T(Row("a"), Row("b", health: "unhealthy")).TextKey));
        Assert.Equal("state.tag.stopped", T(Row("a", "exited"), Row("b", "exited")).TextKey);
        Assert.Equal("off", T(Row("a", "exited"), Row("b", "exited")).Kind);
        Assert.Equal("state.tag.partly", T(Row("a"), Row("b", "exited")).TextKey);
        Assert.Equal("state.tag.crashed", T(Row("a", "exited", exit: 3)).TextKey);
        Assert.Equal("state.tag.paused", T(Row("a", "paused")).TextKey);
        Assert.Equal("state.tag.stopped", Attention.TagOf(new StackView("s", [])).TextKey);
        var restarting = Attention.TagOf(new StackView("s", [Row("a", "restarting") with { Restarts = 3 }, Row("b") with { Restarts = 1 }]));
        Assert.Equal(("warn", "state.tag.restarting", 4), (restarting.Kind, restarting.TextKey, restarting.Count));
        Assert.Equal("state.tag.oom", Attention.TagOf(Row("a") with { OomKilled = true }).TextKey);
        Assert.Equal("state.tag.running", Attention.TagOf(Row("a")).TextKey);
    }

    [Fact]
    public void What_needs_a_look_is_what_is_not_in_order_the_worst_first_and_a_newer_image_is_left_out()
    {
        var newer = new CatalogHint(CatalogKind.Newer, "a", "1", "2", null, false);
        var view = new MachineView(null, Now, null, [new StackView("s", [Row("z-newer", catalog: newer), Row("m-crash", "exited", exit: 1), Row("a-sick", health: "unhealthy"), Row("fine"), Row("b-stopped", "exited"), Row("c-loop", "restarting")]), new StackView("t", [Row("oom") with { OomKilled = true }])], CatalogState.Ok);
        var items = Attention.Of(view);
        Assert.Equal(["a-sick", "m-crash", "oom", "c-loop"], items.Select(i => i.Container.Name));
        Assert.Equal([LookReason.Unhealthy, LookReason.Crashed, LookReason.OutOfMemory, LookReason.Restarting], items.Select(i => i.Reason));
        Assert.Equal("t", items[2].Stack);
        Assert.Null(Attention.ReasonOf(Row("fine")));
        Assert.Equal("s", StackMath.FindContainer(view, "fine")!.Value.Stack.Name);
        Assert.Null(StackMath.FindContainer(view, "nope"));
        Assert.Null(StackMath.Find(view, "nope"));
    }

    // ---- the day of the load

    private static readonly DateTimeOffset Noon = new(2026, 12, 7, 12, 0, 30, TimeSpan.Zero);

    [Fact]
    public void The_day_keeps_one_value_per_minute_and_averages_a_minute_that_is_looked_at_twice()
    {
        var day = new LoadHistory();
        Assert.Null(day.View(LoadSeries.Cpu, Noon));
        day.Add(Noon, 10, 100, 1, 2);
        day.Add(Noon.AddSeconds(20), 30, 300, 3, 4);                // the same minute: averaged
        day.Add(Noon.AddMinutes(1), 50, 500, 5, 6);
        var cpu = day.View(LoadSeries.Cpu, Noon.AddMinutes(1))!;
        Assert.Equal((2, 20, 50, 50), (cpu.Samples, cpu.Min, cpu.Max, cpu.Last));
        Assert.Equal(35, cpu.Avg);
        Assert.Equal((200, 3), (day.View(LoadSeries.Memory, Noon.AddMinutes(1))!.Min, day.View(LoadSeries.Network, Noon.AddMinutes(1))!.Min));
        Assert.Equal(LoadHistory.BarCount, cpu.Bars.Count);
        Assert.Equal(4, day.Views(Noon.AddMinutes(1)).Count);
        day.Add(Noon.AddMinutes(-5), 99, 0, 0, 0);                  // a clock that went back adds nothing
        Assert.Equal(2, day.View(LoadSeries.Cpu, Noon.AddMinutes(1))!.Samples);
    }

    [Fact]
    public void The_day_holds_1440_minutes_forgets_the_older_and_leaves_gaps_empty()
    {
        var day = new LoadHistory();
        for (var m = 0; m < LoadHistory.Capacity + 100; m++) day.Add(Noon.AddMinutes(m), m, 0, 0, 0);
        var end = Noon.AddMinutes(LoadHistory.Capacity + 99);
        var cpu = day.View(LoadSeries.Cpu, end)!;
        Assert.Equal(LoadHistory.Capacity, cpu.Samples);
        Assert.Equal(100, cpu.Min);                                  // the first hundred minutes are gone
        Assert.Equal(LoadHistory.Capacity + 99, cpu.Max);
        Assert.All(cpu.Bars, b => Assert.True(b >= 100));
        // what is older than a day at "now" is not in the view, and a day with a gap shows the gap as -1
        var later = new LoadHistory();
        later.Add(Noon, 5, 0, 0, 0);
        later.Add(Noon.AddHours(23), 7, 0, 0, 0);
        var bars = later.View(LoadSeries.Cpu, Noon.AddHours(23))!.Bars;
        Assert.Contains(-1.0, bars);
        Assert.Equal(7, bars[^1]);
        Assert.Null(later.View(LoadSeries.Cpu, Noon.AddHours(48)));
    }

    // ---- the overview from the last look

    [Fact]
    public void The_kind_of_a_stack_is_what_its_row_says_else_family_core_or_foreign_and_the_filters_cut_the_list()
    {
        var view = new MachineView(null, Now, new EngineInfo("27.4.1", "1.47"), [new StackView("apps", [Row("todo-1")]), new StackView("caddy", [Row("caddy-1")]), new StackView("paperless", [Row("p-1", health: "unhealthy"), Row("p-2")]), new StackView("mine", [Row("m-1")])], CatalogState.Ok,
            new StorageView("box", 3, 3000, [new VolumeSummary("mine_data", "local", 100, 1), new VolumeSummary("other", "local", -1, 0)]));
        var rows = new List<DockerApp.Stacks.StackRow> { new(Guid.NewGuid(), "mine", "family", Now, 2, true, "mine.example.com", "minedb") };
        var protectedNames = new HashSet<string> { "caddy" };
        var load = LoadView.NotRead;
        var all = OverviewBuild.Overview(view, load, rows, protectedNames);
        Assert.Equal([("apps", "family"), ("caddy", "core"), ("paperless", "foreign"), ("mine", "family")], all.Stacks.Select(s => (s.Name, s.Kind)));
        Assert.Equal([false, true, false, false], all.Stacks.Select(s => s.Protected));
        Assert.Equal([false, false, true, true], all.Stacks.Select(s => s.CanAct));          // not the family's loose containers, not a protected stack
        Assert.Equal(("mine.example.com", true, false), (all.Stacks[3].Address, all.Stacks[3].Adopted, all.Stacks[2].Adopted));
        Assert.Equal(("paperless", 1), (all.Look[0].Stack, all.Look.Count));
        Assert.Equal((1, 2), (all.Stacks[2].Running - 1, all.Stacks[2].Total));
        Assert.Equal(["paperless"], OverviewBuild.Lines(view, load, rows, protectedNames, "foreign").Select(s => s.Name));
        Assert.Equal(["apps", "mine"], OverviewBuild.Lines(view, load, rows, protectedNames, "family").Select(s => s.Name));
        Assert.Equal(["paperless"], OverviewBuild.Lines(view, load, rows, protectedNames, null, " PAPER ").Select(s => s.Name));
        Assert.Equal(("foreign", null, null), (OverviewBuild.ParseKind("foreign"), OverviewBuild.ParseKind("<script>"), OverviewBuild.ParseKind(null)));
        // the strip knows what it knows: no load yet leaves the load numbers out, the stores come from the last count
        Assert.Equal(("box", "27.4.1", null, 5, 1, 3, 2), (all.Strip.Machine, all.Strip.DockerVersion, all.Strip.CpuPercent, all.Strip.Total, all.Strip.Unhealthy, all.Strip.Images, all.Strip.Volumes));
        Assert.Equal([new VolumeSummary("mine_data", "local", 100, 1)], OverviewBuild.VolumesOf("mine", view.Storage));
        Assert.Empty(OverviewBuild.VolumesOf("apps", view.Storage));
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
    public void The_progress_moves_the_steps_and_a_later_phase_finishes_the_earlier_one()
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
    public void The_last_line_finishes_the_steps_and_marks_the_ones_with_a_failed_container()
    {
        var steps = ActionPlan.Progress(ActionPlan.Progress(ActionPlan.NewSteps("restart"), "stop", "a", "done"), "start", "a", "done");
        var done = ActionPlan.Finish(steps, [], ["a"]);
        Assert.Equal((StepState.Done, StepState.Done, StepState.Wait), (done[0].State, done[1].State, done[2].State));      // health is for the runner
        var failed = ActionPlan.Finish(steps, ["a"], ["a"]);
        Assert.Equal((StepState.Failed, StepState.Failed), (failed[0].State, failed[1].State));
        Assert.Equal("a, b", ActionPlan.Finish(ActionPlan.NewSteps("stop"), [], ["a", "b"])[0].Detail);                      // nothing reported: the names of the action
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
    [InlineData("anything Docker might say", "other")]
    [InlineData("<script>", "other")]
    public void An_outcome_is_a_word_from_a_closed_set(string code, string word) => Assert.Equal(word, ActionPlan.Word(code));

    // ---- the log stream

    private static byte[] Frame(int stream, string text)
    {
        var data = System.Text.Encoding.UTF8.GetBytes(text);
        return [(byte)stream, 0, 0, 0, (byte)(data.Length >> 24), (byte)(data.Length >> 16), (byte)(data.Length >> 8), (byte)data.Length, .. data];
    }

    private static List<LogLine> Decode(Action<LogDecoder> feed, bool finish = true)
    {
        var lines = new List<LogLine>();
        var decoder = new LogDecoder(lines.Add);
        feed(decoder);
        if (finish) decoder.Finish();
        return lines;
    }

    [Fact]
    public void A_framed_log_is_split_by_stream_and_a_line_is_text_with_its_clock_cut_from_the_stamp()
    {
        var lines = Decode(d => d.Feed([.. Frame(1, "2026-12-03T10:00:01.5Z <script>alert(1)</script>\n"), .. Frame(2, "2026-12-03T10:00:02.000000000Z \u001b[31mred\u001b[0m\u0007 err\n")]));
        Assert.Equal(new LogLine("2026-12-03T10:00:01.5Z", false, "<script>alert(1)</script>"), lines[0]);        // it stays text; the page writes it encoded
        Assert.Equal(new LogLine("2026-12-03T10:00:02.000000000Z", true, "red  err"), lines[1]);                  // no colour code, no control character
        Assert.Equal("10:00:01", MachineBodies.Clock(lines[0].Time));
        Assert.Equal("", MachineBodies.Clock("nonsense"));
    }

    [Fact]
    public void A_frame_may_arrive_in_pieces_and_a_line_may_span_frames()
    {
        var all = Frame(1, "a").Concat(Frame(1, "b\nc")).ToArray();
        var lines = Decode(d => { foreach (var b in all) d.Feed([b]); });                                         // one byte at a time
        Assert.Equal(["ab", "c"], lines.Select(l => l.Text));
        Assert.Empty(Decode(d => d.Feed(Frame(1, "ab\nc")[..^1]), finish: false));                                  // a frame that is not whole is not a line
    }

    [Fact]
    public void A_log_with_a_terminal_is_plain_text_and_a_long_line_is_cut()
    {
        var lines = Decode(d => d.Feed(System.Text.Encoding.UTF8.GetBytes("first line here\n" + new string('x', 900) + "\nrest")));
        Assert.Equal(["first line here", new string('x', LogDecoder.LineChars), "rest"], lines.Select(l => l.Text));
    }

    [Fact]
    public void A_frame_that_claims_to_be_huge_is_refused()
    {
        var huge = new byte[] { 1, 0, 0, 0, 0xFF, 0xFF, 0xFF, 0xFF, 1 };
        Assert.Throws<InvalidDataException>(() => new LogDecoder(_ => { }).Feed(huge));
    }
}
