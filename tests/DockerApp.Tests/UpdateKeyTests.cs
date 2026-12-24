using DockerApp.Actions;
using DockerApp.Updates;

namespace DockerApp.Tests;

/// <summary>What the key of a row says of a run (decision 241).</summary>
public class UpdateKeyTests
{
    private static UpdateItem Item(StepState state, string? code = null, params StepView[] steps) => new("lab", "lab", state, code, steps);

    [Fact]
    public void A_key_says_where_the_run_is()
    {
        Assert.Equal("ready", UpdatesBodies.Job(null).Name);
        Assert.Equal("waiting", UpdatesBodies.Job(Item(StepState.Wait)).Name);
        var running = UpdatesBodies.Job(Item(StepState.Run, null, new StepView("copy", StepState.Done, ""), new StepView("check", StepState.Run, "")));
        Assert.Equal(("running", "upd.doing.check"), (running.Name, running.TextKey));
        Assert.Equal(75, running.Percent);                       // one step done, one half done, of the two here
        Assert.Equal("upd.doing.update", UpdatesBodies.Job(Item(StepState.Run)).TextKey);
        Assert.Equal("done", UpdatesBodies.Job(Item(StepState.Done)).Name);
        var failed = UpdatesBodies.Job(Item(StepState.Failed, "not_healthy"));
        Assert.Equal(("failed", "upd.err.not_healthy"), (failed.Name, failed.TextKey));
        Assert.Equal("upd.err.other", UpdatesBodies.Job(Item(StepState.Failed, "something_new")).TextKey);
    }
}
