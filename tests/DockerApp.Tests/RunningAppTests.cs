using DockerApp.Install;

namespace DockerApp.Tests;

/// <summary>Which version of an app runs, and whether another is older (decision 227), pure.</summary>
public sealed class RunningAppTests
{
    [Theory]
    [InlineData("1.0.0", "1.0.1", true)]
    [InlineData("1.0.1", "1.0.0", false)]
    [InlineData("1.0.0", "1.0.0", false)]                 // the same: a repair
    [InlineData("1.0.0-dev.4", "1.0.0", true)]            // a release stands above its own dev versions
    [InlineData("1.0.0", "1.0.0-dev.4", false)]
    [InlineData("1.0.0-dev.4", "1.0.0-dev.12", true)]
    [InlineData("1.2.5", "1.2", false)]                   // only what both say is compared
    [InlineData("1.1.0", "1.2", true)]
    [InlineData("1.0.0", "v2", true)]
    public void Older_is_said_only_of_what_both_say(string offered, string running, bool older) => Assert.Equal(older, RunningApp.Older(offered, running));
}
