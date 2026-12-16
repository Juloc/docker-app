using DockerApp.Copies;
using DockerApp.Docker;
using Xunit;

namespace DockerApp.Tests;

/// <summary>Postgres commands run as the system user postgres and choose their database user inside the container; a failure says why in one safe line.</summary>
public sealed class PgExecTests
{
    [Fact]
    public void Postgres_runs_as_the_system_user_postgres_and_other_engines_as_the_image_default()
    {
        Assert.Equal("postgres", PointDesk.ExecUser("postgres"));
        Assert.Null(PointDesk.ExecUser("mariadb"));
        Assert.Null(PointDesk.ExecUser(null));
        // the database user falls back to postgres when the image's own user is refused on the local socket (peer)
        Assert.Contains("|| U=postgres", PointDesk.PgUser);
        foreach (var command in new[] { PointDesk.DumpCommand("postgres"), PointDesk.RestoreCommand("postgres"), PointDesk.SharedDumpCommand("app_x"), PointDesk.SharedRestoreCommand("app_x", "app_x") })
            Assert.StartsWith(PointDesk.PgUser, command[2]);
    }

    [Fact]
    public void The_reason_is_the_last_line_of_the_errors_printable_and_short()
    {
        Assert.Equal("pg_dump: error: connection failed", PointDesk.Reason(new ComposeResult("failed", 1, "", ["first", "pg_dump: error: connection\u0007 failed", " "])));
        Assert.Equal(200, PointDesk.Reason(new ComposeResult("failed", 1, "", [new string('x', 300)])).Length);
        Assert.Equal("timeout", PointDesk.Reason(new ComposeResult("timeout", -1, "", [])));
    }
}
