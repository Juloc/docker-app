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
