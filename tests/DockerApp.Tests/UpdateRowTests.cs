using DockerApp.Actions;
using DockerApp.Updates;

namespace DockerApp.Tests;

/// <summary>What a row of the updates says of a run (decision 245).</summary>
public class UpdateRowTests
{
    private static UpdateItem Item(params StepView[] steps) => new("lab", "lab", StepState.Run, null, steps);

    [Theory]
    [InlineData("copy", 0)]
    [InlineData("update", 2)]
    [InlineData("back", 3)]
    [InlineData("check", 4)]
    public void The_steps_of_a_run_stand_on_the_five_marks(string step, int mark)
    {
        Assert.Equal((mark, step), UpdatesList.Step(Item(new StepView("copy", StepState.Done, ""), new StepView(step, StepState.Run, ""))));
    }

    [Fact]
    public void Put_back_is_said_only_where_the_old_version_runs_again()
    {
        Assert.True(UpdatesList.PutBack("rolled_back"));
        Assert.True(UpdatesList.PutBack("no_address_range"));
        Assert.False(UpdatesList.PutBack("copy_failed"));
        Assert.False(UpdatesList.PutBack("rollback_failed"));
    }
}
