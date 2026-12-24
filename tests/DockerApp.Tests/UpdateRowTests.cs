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

    private const string Print = "@sha256:93f0000000000000000000000000000000000000000000000000000000000000";

    [Theory]
    [InlineData("registry.example.com/team/app:0.2.1", "registry.example.com/team/app:1.0.1-dev.4" + Print, "upd.why.runs_other", "0.2.1 1.0.1-dev.4")]
    [InlineData("registry.example.com/team/app:0.2.1", "web: registry.example.com/team/app:1.0.1-dev.4" + Print, "upd.why.runs_other", "0.2.1 1.0.1-dev.4")]
    [InlineData("registry.example.com/team/app:0.2.1", "registry.example.com/team/app" + Print, "upd.why.runs_other_unknown", "")]
    [InlineData("postgres:18", "postgres:18" + Print, "upd.why.runs_same", "18")]
    public void A_reason_names_versions_and_never_a_reference_or_a_fingerprint(string stored, string runs, string key, string values)
    {
        var why = UpdatesList.RunsOther(stored, runs);
        Assert.Equal(key, why.Key);
        Assert.Equal(values, string.Join(' ', why.Values.Select(v => v.Item2)));
    }

    [Fact]
    public void A_tag_that_moved_is_named_without_the_fingerprint() => Assert.Equal("18", UpdatesList.MovedTag("18 64c8b0d31e4a"));

    [Fact]
    public void A_kept_back_stack_never_counts_and_a_stack_counts_once()
    {
        static UpdateCandidate Of(string stack, string service) =>
            new(stack, "family", service, "registry.example.com/a:1", "registry.example.com/a@sha256:0", "1", "2", "catalog", "major", null, null, null, false, true, false, true);
        var found = new[] { Of("fotos", "web"), Of("fotos", "bilder"), Of("rezepte", "web"), Of("garten", "web") };
        Assert.Equal(2, UpdateRules.Offered(found, stack => stack == "garten"));
    }

    [Fact]
    public void Update_all_takes_the_rows_with_an_update_key_and_no_new_major()
    {
        static UpdateRow Of(string stack, string state, string? code = null, bool major = false) =>
            new(new(stack, "family", "web", "registry.example.com/a:1", "registry.example.com/a@sha256:0", "1", "2", "catalog", major ? "major" : "minor", null, null, null, major, true, false, true), state, code, null);
        var view = UpdatesView.NotRead with
        {
            Rows = [Of("fotos", "ready"), Of("rezepte", "held"), Of("kopie", "failed", "copy_failed"), Of("zurueck", "failed", "rolled_back"), Of("neu", "major", major: true), Of("garten", "runs_unlike_stored"), Of("warten", "waiting")],
        };
        Assert.Equal(["fotos", "rezepte", "kopie"], UpdatesList.ForAll(view));
        Assert.Empty(UpdatesList.ForAll(view with { Running = new("0", false) }));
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
