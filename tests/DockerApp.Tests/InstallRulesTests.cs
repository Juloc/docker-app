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

    [Fact]
    public void SetPoolSize_adds_a_pool_size_to_a_connection_line_without_one()
    {
        Assert.Equal("A=1\nDB_CONNECTION=Host=h;Password=p;Maximum Pool Size=4\nB=2\n", InstallRules.SetPoolSize("A=1\nDB_CONNECTION=Host=h;Password=p\nB=2\n", 4));
        Assert.Equal("DB_CONNECTION=Host=h;Maximum Pool Size=4", InstallRules.SetPoolSize("DB_CONNECTION=Host=h;", 4));
    }

    [Theory]
    [InlineData("DB_CONNECTION=Host=h;Maximum Pool Size=9;Pooling=true", "DB_CONNECTION=Host=h;Maximum Pool Size=4;Pooling=true")]
    [InlineData("DB_CONNECTION=Host=h;maxpoolsize=9", "DB_CONNECTION=Host=h;maxpoolsize=4")]
    [InlineData("DB_CONNECTION=Host=h; MaxPoolSize =9;Pooling=true", "DB_CONNECTION=Host=h; MaxPoolSize =4;Pooling=true")]
    [InlineData("DB_CONNECTION=Host=h;MAXIMUM POOL SIZE = 9", "DB_CONNECTION=Host=h;MAXIMUM POOL SIZE = 4")]
    public void SetPoolSize_replaces_a_pool_size_that_is_there_and_keeps_its_key(string env, string expected) => Assert.Equal(expected + "\n", InstallRules.SetPoolSize(env + "\n", 4));

    [Fact]
    public void SetPoolSize_leaves_other_lines_and_a_text_without_a_connection_line_alone()
    {
        Assert.Equal("A=1\nOTHER_DB_CONNECTION=x\n", InstallRules.SetPoolSize("A=1\nOTHER_DB_CONNECTION=x\n", 4));
        Assert.Equal("", InstallRules.SetPoolSize("", 4));
        Assert.Equal("A=1\r\nDB_CONNECTION=Host=h;Maximum Pool Size=3\r\nB=Maximum Pool Size=9\r\n", InstallRules.SetPoolSize("A=1\r\nDB_CONNECTION=Host=h;Maximum Pool Size=8\r\nB=Maximum Pool Size=9\r\n", 3));
        Assert.Equal(InstallRules.SetPoolSize("DB_CONNECTION=Host=h\n", 4), InstallRules.SetPoolSize(InstallRules.SetPoolSize("DB_CONNECTION=Host=h\n", 4), 4));
        Assert.True(InstallRules.HasConnection("A=1\nDB_CONNECTION=x\n"));
        Assert.False(InstallRules.HasConnection("A=1\n"));
    }

    [Theory]
    [InlineData(null, 2)]
    [InlineData(-1, 2)]
    [InlineData(1, 2)]
    [InlineData(6, 2)]
    [InlineData(12, 5)]
    [InlineData(100, 49)]
    public void The_pool_size_follows_the_real_limit_and_falls_back_to_the_default(int? limit, int pool) => Assert.Equal(pool, DockerApp.Databases.DbLimits.PoolFor(limit));

    [Theory]
    [InlineData("      BASE_PROXY_TRUSTED: other\n", "other")]
    [InlineData("      - BASE_PROXY_TRUSTED=192.0.2.0/24,caddy\n", "192.0.2.0/24,caddy")]
    [InlineData("      - \"BASE_PROXY_TRUSTED=other\"\n", "other")]
    [InlineData("      - BASE_PROXY_TRUSTED\n", "")]
    [InlineData("      - A=b\n", null)]
    public void The_proxy_trust_value_of_a_file_is_read_and_written_as_it_was(string lines, string? value)
    {
        var compose = "services:\n  web:\n    image: x\n    environment:\n" + lines;
        Assert.Equal(value, InstallRules.ProxyTrustedOf(compose, "web"));
        if (value is null) return;
        foreach (var bare in new[] { "services:\n  web:\n    image: x\n", "services:\n  web:\n    image: x\n    environment:\n      - A=b\n" })
            Assert.Equal(value, InstallRules.ProxyTrustedOf(InstallRules.WithProxyTrusted(bare, "web", value), "web"));
    }

    // ---- BASE_PROXY_TRUSTED (decision 198)

    [Fact]
    public void The_proxy_trust_line_goes_into_a_map_block_a_list_block_or_a_new_block()
    {
        Assert.Equal("services:\n  web:\n    image: x\n    environment:\n      BASE_PROXY_TRUSTED: caddy\n      A: b\n",
            InstallRules.WithProxyTrusted("services:\n  web:\n    image: x\n    environment:\n      A: b\n", "web"));
        Assert.Equal("services:\n  web:\n    image: x\n    environment:\n      - BASE_PROXY_TRUSTED=caddy\n      - A=b\n", InstallRules.WithProxyTrusted("services:\n  web:\n    image: x\n    environment:\n      - A=b\n", "web"));
        Assert.Equal("services:\n  web:\n    environment:\n      BASE_PROXY_TRUSTED: caddy\n    image: x\n  db:\n    image: y\n", InstallRules.WithProxyTrusted("services:\n  web:\n    image: x\n  db:\n    image: y\n", "web"));
    }

    [Theory]
    [InlineData("services:\n  web:\n    environment:\n      BASE_PROXY_TRUSTED: other\n")]
    [InlineData("services:\n  web:\n    environment:\n      - BASE_PROXY_TRUSTED=other\n")]
    [InlineData("services:\n  web:\n    environment:\n      - \"BASE_PROXY_TRUSTED=other\"\n")]
    public void A_proxy_trust_value_the_file_has_stays(string compose) => Assert.Equal(compose, InstallRules.WithProxyTrusted(compose, "web"));

    [Fact]
    public void The_proxy_trust_line_leaves_another_service_a_missing_service_and_flow_style_alone()
    {
        const string two = "services:\n  web:\n    image: x\n  worker:\n    image: y\n";
        Assert.DoesNotContain("worker:\n    environment", InstallRules.WithProxyTrusted(two, "web"));
        Assert.Equal(two, InstallRules.WithProxyTrusted(two, "nope"));
        const string flow = "services:\n  web:\n    environment: {A: b}\n";
        Assert.Equal(flow, InstallRules.WithProxyTrusted(flow, "web"));
        const string flowList = "services:\n  web:\n    environment: [A=b]\n";
        Assert.Equal(flowList, InstallRules.WithProxyTrusted(flowList, "web"));
    }

    [Fact]
    public void A_catalog_entry_gets_the_proxy_trust_line_on_the_service_that_joins_the_proxy_and_an_entry_without_that_network_stays()
    {
        CatalogInstall Entry(string compose) => new("a", "A", "ghcr.io/example/a", compose, "web", 80, false, "home", false, []);
        var behind = InstallRules.Render(Entry("services:\n  web:\n    image: {{image}}\n    environment:\n      - A=b\n    networks:\n      - proxy\nnetworks:\n  proxy:\n    external: true\n"), "sha256:0123");
        Assert.Contains("      - BASE_PROXY_TRUSTED=caddy\n", behind);
        Assert.DoesNotContain("BASE_PROXY_TRUSTED", InstallRules.Render(Entry("services:\n  web:\n    image: {{image}}\n"), "sha256:0123"));
    }

    [Fact]
    public void An_entry_of_a_source_gets_the_proxy_trust_line_only_when_its_ui_service_declares_BASE_DATA()
    {
        var plain = StoreEntryRules.Compose("services:\n  web:\n    image: x\n    environment:\n      - A=b\n", "web", []);
        Assert.DoesNotContain("BASE_PROXY_TRUSTED", plain);
        var baseApp = StoreEntryRules.Compose("services:\n  web:\n    image: x\n    environment:\n      - BASE_DATA=/data\n", "web", []);
        Assert.Contains("- BASE_PROXY_TRUSTED=caddy", baseApp);
        Assert.Contains("- proxy", baseApp);
        var map = StoreEntryRules.Compose("services:\n  web:\n    image: x\n    environment:\n      BASE_DATA: /data\n      BASE_PROXY_TRUSTED: other\n", "web", []);
        Assert.Contains("BASE_PROXY_TRUSTED: other", map);
        Assert.DoesNotContain("caddy", map);
    }
}
