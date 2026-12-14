using DockerApp.Install;

namespace DockerApp.Tests;

public class InstallRulesTests
{
    [Theory]
    [InlineData(null, false, true)]     // never started: nothing ran with the password, no count needed
    [InlineData(0L, false, true)]
    [InlineData(0L, true, true)]        // started and empty
    [InlineData(null, true, false)]     // started and unsure keeps it
    [InlineData(3L, true, false)]
    [InlineData(3L, false, true)]       // a count is not looked at before a start
    public void A_database_this_job_made_is_dropped_unstarted_or_when_empty(long? relations, bool started, bool may) =>
        Assert.Equal(may, InstallRules.MayDropDatabase(relations, started));
}
