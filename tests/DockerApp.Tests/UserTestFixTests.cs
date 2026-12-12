using DockerApp.Install;

namespace DockerApp.Tests;

/// <summary>Round 1 of the user test (docs/USER-TEST-2026-12-12.md): the pure parts of the fixes.</summary>
public class UserTestFixTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void An_empty_reach_field_is_no_answer_and_passes_the_check(string? field)
    {
        Assert.Null(InstallRules.Asked(field));
        Assert.Null(InstallChecks.Reach(InstallRules.Asked(field)));   // F29: "Bitte prüfe die markierten Felder" with no field
    }

    [Theory]
    [InlineData("home")]
    [InlineData("internet")]
    public void A_given_reach_stays(string field)
    {
        Assert.Equal(field, InstallRules.Asked(field));
        Assert.Null(InstallChecks.Reach(field));
    }

    [Fact]
    public void The_empty_word_itself_is_still_refused_by_the_check()
    {
        Assert.NotNull(InstallChecks.Reach(""));
    }
}
