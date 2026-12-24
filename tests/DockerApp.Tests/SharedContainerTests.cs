using System.Text.Json;
using DockerApp.Copies;
using DockerApp.Docker;
using DockerApp.Machine;

namespace DockerApp.Tests;

/// <summary>The container of the shared database is found by the host its connection names, wherever its stack is (the backup point of an update needs it).</summary>
public sealed class SharedContainerTests
{
    private static ContainerFacts Facts(string name, string stack, string service, string image, bool running, params string[] aliases)
    {
        var id = new string((char)('a' + name.Length % 6), 64);
        var json = JsonSerializer.Serialize(new
        {
            Id = id, Name = "/" + name,
            State = new { Status = running ? "running" : "exited", Running = running },
            Config = new { Image = image, Labels = new Dictionary<string, string> { ["com.docker.compose.project"] = stack, ["com.docker.compose.service"] = service } },
            NetworkSettings = new { Networks = new Dictionary<string, object> { ["db-apps"] = new { IPAddress = "172.18.0.2", Aliases = aliases, DNSNames = new[] { name } } } },
        });
        return EngineParse.Container(JsonDocument.Parse(json).RootElement.Clone())!;
    }

    [Fact]
    public void The_host_of_the_connection_finds_the_container_by_its_alias_in_any_stack()
    {
        var all = new[]
        {
            Facts("julos-db-1", "julos", "db", "postgres:18", true, "julos-db-1", "db", "shared-db"),
            Facts("finance-app-1", "finance", "app", "ghcr.io/example/finance:1", true),
            Facts("other-db-1", "other", "db2", "postgres:18", true),
        };
        Assert.Equal("julos-db-1", PointDesk.SharedContainer(all, "shared-db"));
        Assert.Equal("julos-db-1", PointDesk.SharedContainer(all, "julos-db-1"));
        Assert.Contains("shared-db", all[0].Aliases!);
    }

    [Fact]
    public void No_host_a_stopped_container_or_two_that_fit_find_none()
    {
        var running = Facts("a-db-1", "a", "db", "postgres:18", true, "db");
        var other = Facts("b-db-1", "b", "db", "postgres:18", true, "db");
        var stopped = Facts("c-db-1", "c", "pg", "postgres:18", false, "pg");
        Assert.Null(PointDesk.SharedContainer([running], null));
        Assert.Null(PointDesk.SharedContainer([running, other], "db"));
        Assert.Null(PointDesk.SharedContainer([stopped], "pg"));
        Assert.Equal("a-db-1", PointDesk.SharedContainer([running, stopped], "db"));
    }

    [Fact]
    public void The_exact_name_wins_then_an_alias_on_a_network_of_the_app_then_the_service()
    {
        var shared = Facts("shared-postgres-1", "infra", "postgres", "postgres:18", true, "db");
        var own = Facts("a-db-1", "a", "db", "postgres:18", true, "a-db");
        var other = Facts("b-db-1", "b", "db", "postgres:18", true, "b-db");
        var app = new HashSet<string> { "db-apps" };
        // several stacks have a service "db"; the alias on a network the app is on names one
        Assert.Equal("shared-postgres-1", PointDesk.SharedContainer([own, other, shared], "db", app));
        // the exact container name wins over an alias
        var named = Facts("db", "c", "pg", "postgres:18", true, "c-pg");
        Assert.Equal("db", PointDesk.SharedContainer([named, shared], "db", app));
        // an alias only on a network the app is not on does not count, then the one service of that name
        Assert.Equal("a-db-1", PointDesk.SharedContainer([own, shared], "db", new HashSet<string> { "elsewhere" }));
    }

    [Fact]
    public void Two_in_one_step_are_not_guessed_from()
    {
        var app = new HashSet<string> { "db-apps" };
        var first = Facts("x-pg-1", "x", "pg", "postgres:18", true, "db");
        var second = Facts("y-pg-1", "y", "pg", "postgres:18", true, "db");
        var service = Facts("z-db-1", "z", "db", "postgres:18", true, "z");
        Assert.Null(PointDesk.SharedContainer([first, second, service], "db", app));                       // two aliases
        Assert.Null(PointDesk.SharedContainer([Facts("a-db-1", "a", "db", "postgres:18", true, "a"), service], "db", app));   // two services
        Assert.Equal("z-db-1", PointDesk.SharedContainer([Facts("a-db-1", "a", "db", "nginx:1", true, "db"), service], "db", app));   // no postgres does not count
    }
}
