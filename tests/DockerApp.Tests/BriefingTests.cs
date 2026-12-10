using DockerApp.Events;
using DockerApp.Machine;

namespace DockerApp.Tests;

/// <summary>What the first page tells: the counters, what must be done and what is risky (pure; the lines have one reason and one place to go).</summary>
public class BriefingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private static ContainerRow Box(string name, string state = "running", string health = "healthy", string? image = "a/b:1.4", int exit = 0, bool oom = false, int restarts = 0, long memLimit = 1 << 30, string? imageId = null) =>
        new("id-" + name, name, "s", null, null, image, state, state == "running", health, exit, oom, restarts, Now, [], null, CatalogHint.None, imageId, null, null, null, memLimit);

    private static MachineView View(params StackView[] stacks) => new(null, Now, null, stacks, CatalogState.Ok);

    private static StackView Stack(string name, params ContainerRow[] rows) => new(name, rows);

    [Fact]
    public void The_counters_count_what_runs_what_stopped_what_is_broken_and_the_restarts()
    {
        var view = View(Stack("s", Box("a"), Box("b", "exited"), Box("c", "exited", exit: 1, restarts: 2), Box("d", health: "unhealthy", restarts: 1)));
        Assert.Equal(new BriefCounts(2, 2, 2, 3, 4), BriefingBuild.Counts(view, 4));
        Assert.Null(BriefingBuild.Counts(view, null).Updates);
    }

    [Fact]
    public void What_is_broken_comes_first_and_leads_to_the_logs_or_to_the_container()
    {
        var view = View(Stack("shop", Box("ok"), Box("sick", health: "unhealthy"), Box("down", "exited", exit: 3), Box("held", "paused")));
        var todo = BriefingBuild.Todo(view, NeedList.Empty, 0);
        Assert.Equal(["sick", "down", "held"], todo.Select(l => l.Subject));
        Assert.Equal(["look.unhealthy", "look.crashed", "look.paused"], todo.Select(l => l.Key));
        Assert.Equal("/containers/sick?tab=logs", todo[0].Href);
        Assert.True(todo[0].Danger);
        Assert.Equal("/containers/held", todo[2].Href);              // a pause has no log to read
        Assert.False(todo[2].Danger);
        Assert.All(todo, l => Assert.Equal("shop", l.Stack));
    }

    [Fact]
    public void A_container_of_the_family_names_no_stack()
    {
        var view = View(Stack(StackMath.Apps, Box("todo", health: "unhealthy")));
        Assert.Null(BriefingBuild.Todo(view, NeedList.Empty, 0).Single().Stack);
    }

    [Fact]
    public void An_open_event_of_a_container_the_live_list_shows_is_left_out_and_the_others_have_one_button_that_marks_them_seen()
    {
        var view = View(Stack("shop", Box("sick", health: "unhealthy"), Box("fine")));
        var needs = new NeedList([new NeedEvent(7, EventKind.Unhealthy, "sick", "shop", 1, Now), new NeedEvent(8, EventKind.Crash, "fine", "shop", 3, Now)], [new NeedUpdate("shop", "bad_update", Now)]);
        var todo = BriefingBuild.Todo(view, needs, 0);
        Assert.DoesNotContain(todo, l => l.Key == "look.ev.unhealthy");
        var seen = Assert.Single(todo, l => l.Key == "look.ev.crash");
        Assert.True(seen.Post);
        Assert.Equal("/events/8/seen", seen.Href);
        Assert.Equal(3, seen.N);
        var failed = Assert.Single(todo, l => l.Key == "look.update_failed");
        Assert.Equal(("/updates", "shop", "bad_update"), (failed.Href, failed.Subject, failed.Word));
    }

    [Fact]
    public void A_stopped_container_beside_a_running_one_is_to_be_done_but_a_stopped_stack_is_not()
    {
        var view = View(Stack("blog", Box("web"), Box("worker", "exited")), Stack("media", Box("app", "exited")));
        var line = Assert.Single(BriefingBuild.Todo(view, NeedList.Empty, 0));
        Assert.Equal(("brief.do.stopped", "worker"), (line.Key, line.Subject));
    }

    [Fact]
    public void Stacks_that_are_not_kept_are_one_line_with_their_number()
    {
        var line = Assert.Single(BriefingBuild.Todo(View(), NeedList.Empty, 3));
        Assert.Equal(("brief.do.not_adopted", 3, "/adopt"), (line.Key, line.N, line.Href));
        Assert.Empty(BriefingBuild.Todo(View(), NeedList.Empty, 0));
    }

    [Fact]
    public void A_quiet_machine_has_nothing_to_do_and_nothing_risky()
    {
        var view = View(Stack("s", Box("a"), Box("b")));
        Assert.Empty(BriefingBuild.Todo(view, NeedList.Empty, 0));
        Assert.Empty(BriefingBuild.Risks(view, new HostLoad(4, 1 << 33, 100, 60)));
    }

    [Fact]
    public void Risks_are_one_line_per_kind_with_the_names_of_the_running_containers_only()
    {
        var view = View(Stack("s", Box("a", image: "a/b:latest"), Box("b", image: "a/b"), Box("c", image: "a/b@sha256:abc"), Box("d", health: "none"), Box("e", memLimit: 0), Box("f", "exited", health: "none", image: "a/b:latest", memLimit: 0)));
        var risks = BriefingBuild.Risks(view, null);
        Assert.Equal(["brief.risk.floating", "brief.risk.no_health", "brief.risk.no_limit"], risks.Select(r => r.Key));
        Assert.Equal((2, "a, b"), (risks[0].N, risks[0].Detail));       // a fingerprint pins a version; the stopped one is not counted
        Assert.Equal("d", risks[1].Detail);
        Assert.Equal("e", risks[2].Detail);
        Assert.DoesNotContain(risks, r => r.Danger);
    }

    [Fact]
    public void Many_names_are_cut_after_three()
    {
        Assert.Equal("a, b, c +2", BriefingBuild.Names(["a", "b", "c", "d", "e"]));
        Assert.Equal("a, b", BriefingBuild.Names(["a", "b"]));
    }

    [Theory]
    [InlineData(79, false, false)]
    [InlineData(80, true, false)]
    [InlineData(95, true, true)]
    public void A_disk_that_fills_up_is_risky_from_eighty_and_red_from_ninety(int used, bool shown, bool danger)
    {
        var risks = BriefingBuild.Risks(View(), new HostLoad(2, 1 << 30, 100, 100 - used));
        Assert.Equal(shown, risks.Any(r => r.Key == "brief.risk.disk"));
        if (shown) { var line = risks.Single(r => r.Key == "brief.risk.disk"); Assert.Equal((used, danger, "/cleanup"), (line.N, line.Danger, line.Href)); }
    }

    [Fact]
    public void Images_nobody_uses_count_from_half_a_gigabyte()
    {
        const long Gb = 1L << 30;
        ImageFacts Image(string id, long size) => new(id, ["x:" + id], [], null, null, size, null, null);
        var stack = Stack("s", Box("a", imageId: "used"));
        var storage = new StorageView(null, 3, 0, [], [Image("used", 5 * Gb), Image("old1", Gb / 4), Image("old2", Gb / 4)]);
        var view = new MachineView(null, Now, null, [stack], CatalogState.Ok, storage);
        Assert.Equal(Gb / 2, BriefingBuild.UnusedImageBytes(view));
        var line = Assert.Single(BriefingBuild.Risks(view, null), r => r.Key == "brief.risk.unused_images");
        Assert.Equal((2, Gb / 2), (line.N, line.Bytes));
        var small = view with { Storage = storage with { ImageList = [Image("used", Gb), Image("old", Gb / 8)] } };
        Assert.DoesNotContain(BriefingBuild.Risks(small, null), r => r.Key == "brief.risk.unused_images");
        Assert.Equal(0, BriefingBuild.UnusedImageBytes(View(stack)));
    }

    [Fact]
    public void The_biggest_users_are_five_at_most_the_biggest_first_and_a_quiet_one_is_left_out()
    {
        ContainerLoad Load(string n, double cpu, long mem) => new(n, cpu, mem, 0, 0, 0, 0, 0, []);
        var load = new LoadView(null, Now, new HostLoad(2, 1 << 33, 0, 0), new Dictionary<string, ContainerLoad>
        {
            ["a"] = Load("a", 20, 100), ["b"] = Load("b", 90, 300), ["c"] = Load("c", 0, 50), ["d"] = Load("d", 40, 0), ["e"] = Load("e", 10, 700), ["f"] = Load("f", 30, 20), ["g"] = Load("g", 50, 10),
        });
        Assert.Equal(["b", "g", "d", "f", "a"], BriefingBuild.Top(load, true).Select(t => t.Name));
        Assert.Equal(45, BriefingBuild.Top(load, true)[0].Value);             // a share of the machine's two cores
        Assert.Equal(["e", "b", "a", "c", "f"], BriefingBuild.Top(load, false).Select(t => t.Name));
        Assert.Empty(BriefingBuild.Top(LoadView.NotRead, true));
    }

    [Fact]
    public void The_disk_split_is_the_four_kinds_and_none_before_docker_has_counted()
    {
        Assert.Null(BriefingBuild.Disk(null));
        var split = BriefingBuild.Disk(new StorageView(null, 1, 100, [new VolumeSummary("v", null, 40, 1), new VolumeSummary("w", null, -1, 0)], null, null, 20, 5))!;
        Assert.Equal((100L, 20L, 40L, 5L, 165L), (split.Images, split.Containers, split.Volumes, split.Cache, split.Total));
    }
}
