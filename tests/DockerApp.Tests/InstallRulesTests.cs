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

    [Fact]
    public void The_settings_text_ends_the_connection_with_the_pool_size() =>
        Assert.Contains("DB_CONNECTION=Host=db.example.com;Port=5432;Database=d;Username=u;Password=p;Maximum Pool Size=2\n", InstallRules.EnvText("db.example.com", 5432, "d", "u", "p", 2));

    [Theory]
    [InlineData(6, 2)]
    [InlineData(2, 1)]
    [InlineData(3, 1)]
    [InlineData(10, 4)]
    public void The_pool_size_is_the_limit_less_two_shared_by_two_pools_and_at_least_one(int connections, int size) =>
        Assert.Equal(size, new DockerApp.Databases.DbLimits(connections, 30, 60, 10).PoolSize);

    [Fact]
    public void A_pool_size_is_added_once_to_the_connection_line_and_nothing_else_changes()
    {
        const string env = "A=1\nDB_CONNECTION=Host=h;Password=p\nB=2\n";
        var once = InstallRules.WithPoolSize(env, 2);
        Assert.Equal("A=1\nDB_CONNECTION=Host=h;Password=p;Maximum Pool Size=2\nB=2\n", once);
        Assert.Equal(once, InstallRules.WithPoolSize(once, 2));
        Assert.True(InstallRules.LacksPoolSize(env));
        Assert.False(InstallRules.LacksPoolSize(once));
    }

    [Theory]
    [InlineData("DB_CONNECTION=Host=h;Maximum Pool Size=9")]
    [InlineData("DB_CONNECTION=Host=h;maxpoolsize=9")]
    [InlineData("DB_CONNECTION=Host=h;MAXIMUM POOL SIZE = 9")]
    [InlineData("DB_CONNECTION=Host=h; MaxPoolSize =9;Pooling=true")]
    public void A_pool_size_that_is_there_is_kept(string env) => Assert.Equal(env + "\n", InstallRules.WithPoolSize(env + "\n", 2));

    [Fact]
    public void A_text_without_a_connection_line_is_unchanged_and_line_ends_stay()
    {
        Assert.Equal("A=1\nOTHER_DB_CONNECTION=x\n", InstallRules.WithPoolSize("A=1\nOTHER_DB_CONNECTION=x\n", 2));
        Assert.Equal("", InstallRules.WithPoolSize("", 2));
        Assert.False(InstallRules.LacksPoolSize("A=1\n"));
        Assert.Equal("A=1\r\nDB_CONNECTION=Host=h;Maximum Pool Size=3\r\nB=2\r\n", InstallRules.WithPoolSize("A=1\r\nDB_CONNECTION=Host=h\r\nB=2\r\n", 3));
    }
}
