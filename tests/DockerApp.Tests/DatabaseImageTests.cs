using DockerApp.Stacks;

namespace DockerApp.Tests;

/// <summary>The engine and major of a database image and the wall against a move to another major (decision 221), pure.</summary>
public sealed class DatabaseImageTests
{
    [Theory]
    [InlineData("postgres:18.7", "postgres", "18")]
    [InlineData("docker.io/library/postgres:19.0-alpine3.22", "postgres", "19")]
    [InlineData("postgres:9.6-alpine", "postgres", "9.6")]
    [InlineData("postgis/postgis:18-3.6", "postgres", "18")]
    [InlineData("pgvector/pgvector:pg18", "postgres", "18")]
    [InlineData("pgvector/pgvector:0.8.1-pg17-trixie", "postgres", "17")]
    [InlineData("timescale/timescaledb:2.23.0-pg18", "postgres", "18")]
    [InlineData("ghcr.io/example/postgres:14-vectorchord0.4.3-pgvectors0.2.0", "postgres", "14")]
    [InlineData("mysql:8.4", "mysql", "8")]
    [InlineData("registry.example.com:5000/mariadb:11.8", "mariadb", "11")]
    [InlineData("mongo:8.0.4-noble", "mongo", "8")]
    [InlineData("redis:7.4-alpine", "redis", "7")]
    [InlineData("valkey/valkey:8", "valkey", "8")]
    [InlineData("postgres", "postgres", null)]
    [InlineData("postgres:latest", "postgres", null)]
    [InlineData("postgres:alpine", "postgres", null)]
    [InlineData("postgres@sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "postgres", null)]
    [InlineData("timescale/timescaledb:2.23.0", "postgres", null)]        // the leading number is the extension's
    [InlineData("nginx:1.29", null, null)]
    [InlineData("quay.io/example/postgres-exporter:v0.17", null, null)]
    [InlineData("mongo-express:1", null, null)]
    public void The_engine_and_major_are_read_from_the_reference(string image, string? engine, string? major)
    {
        var database = DatabaseImage.Of(image);
        Assert.Equal(engine, database?.Engine);
        Assert.Equal(major, database?.Major);
    }

    [Theory]
    [InlineData("postgres:18.7", "postgres:18.8", true)]
    [InlineData("postgres:18.7", "postgres:19.0", false)]
    [InlineData("postgres:18", "pgvector/pgvector:pg18", true)]
    [InlineData("postgres:latest", "postgres:latest", true)]
    [InlineData("postgres:latest", "postgres:18", false)]                  // what "latest" was cannot be told
    [InlineData("postgres:18", "postgres:latest", false)]
    [InlineData("mariadb:11.8", "mysql:11", false)]
    [InlineData("redis:8", "valkey/valkey:8", false)]
    [InlineData("postgres:18", "nginx:1", false)]
    [InlineData("nginx:1", "postgres:19", true)]                            // there was no database
    public void Data_is_kept_only_by_the_same_engine_and_major(string from, string to, bool keeps) => Assert.Equal(keeps, DatabaseImage.Keeps(from, to));

    [Fact]
    public void A_renamed_service_is_found_by_its_volume_and_an_earlier_version_goes_back_only_to_the_datas_major_while_the_database_is_down()
    {
        var now = new[] { new DatabaseNow("db", "postgres:18", true, ["demo_pg"]) };
        static IReadOnlyList<string> Mounts(string service) => service == "postgres" ? ["demo_pg"] : [];
        Assert.Equal("db", DatabaseRules.Moved(now, new Dictionary<string, string> { ["postgres"] = "postgres:19" }, Mounts, false));
        Assert.Null(DatabaseRules.Moved(now, new Dictionary<string, string> { ["web"] = "nginx:1" }, Mounts, false));
        var target = new Dictionary<string, string> { ["db"] = "postgres:18" };
        var broken = new DatabaseNow("db", "postgres:19", false, [], "postgres:18");
        Assert.Null(DatabaseRules.Moved([broken], target, Mounts, true));
        Assert.Equal("db", DatabaseRules.Moved([broken], target, Mounts, false));                                       // not a way back: refused
        Assert.Equal("db", DatabaseRules.Moved([broken with { RunsWell = true }], target, Mounts, true));               // the database runs well: the data is 19's
        Assert.Equal("db", DatabaseRules.Moved([broken], new Dictionary<string, string> { ["db"] = "postgres:17" }, Mounts, true));
    }
}
