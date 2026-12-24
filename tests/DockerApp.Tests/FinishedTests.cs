using DockerApp.Deploy;
using DockerApp.Machine;
using DockerApp.Stacks;

namespace DockerApp.Tests;

/// <summary>A container that ran to its end as its stack asks is finished, not stopped (decision 247): it counts neither as running nor in the total.</summary>
public class FinishedTests
{
    private const string Waits = "init:service_completed_successfully:false,db:service_healthy:false";

    [Theory]
    [InlineData("exited", 0, false, "init", Waits, true)]
    [InlineData("exited", 1, false, "init", Waits, false)]                                                  // an init that failed stays a problem
    [InlineData("running", 0, false, "init", Waits, false)]
    [InlineData("exited", 0, true, "init", Waits, false)]                                                   // ended for memory
    [InlineData("exited", 0, false, "init", "init:service_started:false", false)]                           // nobody waits for its end
    [InlineData("exited", 0, false, "init", null, false)]                                                   // stopped by a person: `restart: no` says nothing
    [InlineData("exited", 0, false, "db", Waits, false)]
    public void A_container_is_finished_only_when_another_one_waits_for_its_end(string state, int exit, bool oom, string service, string? depends, bool finished) =>
        Assert.Equal(finished, ContainerRow.IsFinished(state, exit, oom, service, [null, depends]));

    [Fact]
    public void One_dependant_that_waits_for_the_end_is_enough() =>
        Assert.True(ContainerRow.IsFinished("exited", 0, false, "init", ["init:service_started:false", "init:service_completed_successfully:true"]));

    private static ContainerFacts Box(string name, string service, string state, int exit = 0, string? depends = null) =>
        new(name.PadRight(64, '0'), name, "app", service, depends, null, "registry.example.com/app/" + service + ":1.0", null, state, state == "running", "none", exit, false, 0, null, [], null);

    private static (MachineView View, StackLine Line) Look(params ContainerFacts[] boxes)
    {
        var view = MachineBuild.Build(boxes, null, CatalogData.Missing, DateTimeOffset.UtcNow);
        return (view, OverviewBuild.Line(Assert.Single(view.Stacks), LoadView.NotRead, [], new HashSet<string>()));
    }

    [Fact]
    public void An_app_with_a_finished_init_runs_and_is_counted_without_it()
    {
        var (view, line) = Look(Box("app-init-1", "init", "exited"), Box("app-web-1", "web", "running", depends: "init:service_completed_successfully:false"), Box("app-db-1", "db", "running"));
        Assert.Equal((2, 2, "state.tag.running"), (line.Running, line.Total, line.Tag.TextKey));
        Assert.Equal("running", StackReach.StateOf(line.Running, line.Total));
        Assert.Equal((2, 2, 0), (view.Count, view.Healthy, view.NeedLook));
        var strip = OverviewBuild.Strip(view, LoadView.NotRead);
        Assert.Equal((2, 2), (strip.Running, strip.Total));
        Assert.Equal((2, 0, 0), (BriefingBuild.Counts(view, null).Running, BriefingBuild.Counts(view, null).Stopped, BriefingBuild.StoppedBesideRunning(view).Count));
        var list = ListBuild.Containers(view, LoadView.NotRead, new HashSet<string>(), null, null);
        Assert.Equal(new ContainerCounts(2, 2, 0, 0), list.Counts);
        Assert.Equal("state.tag.finished", list.Lines.Single(l => l.Row.Service == "init").Tag.TextKey);
    }

    [Fact]
    public void A_failed_init_is_a_problem_and_a_stopped_stack_with_a_finished_init_is_stopped()
    {
        var (_, failed) = Look(Box("app-init-1", "init", "exited", exit: 1), Box("app-web-1", "web", "running", depends: "init:service_completed_successfully:false"));
        Assert.Equal((1, 2, "state.tag.crashed"), (failed.Running, failed.Total, failed.Tag.TextKey));
        var (_, down) = Look(Box("app-init-1", "init", "exited"), Box("app-web-1", "web", "exited", depends: "init:service_completed_successfully:false"));
        Assert.Equal((0, 1, "state.tag.stopped"), (down.Running, down.Total, down.Tag.TextKey));
        Assert.Equal("stopped", StackReach.StateOf(down.Running, down.Total));
        var (_, only) = Look(Box("app-init-1", "init", "exited"), Box("app-web-1", "web", "running"));
        Assert.Equal((1, 2, "state.tag.partly"), (only.Running, only.Total, only.Tag.TextKey));              // nobody waits for it: stopped, as before
    }
}
