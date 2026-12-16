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
}
