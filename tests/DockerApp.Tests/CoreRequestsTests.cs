using System.Text.Json;
using DockerApp.Updates;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Base.Core;

namespace DockerApp.Tests;

/// <summary>The file contract with the machine's core program (docs/UPDATES-CONTRACT.md): the request names the stack and the versions and nothing to run, is written once, and is settled by a final answer; JulOS's word is read as it is.</summary>
public class CoreRequestsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("core-").FullName;
    private readonly ManualTime _time = new(new DateTimeOffset(2026, 12, 7, 3, 0, 0, TimeSpan.Zero));

    private CoreRequests Make() => new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["DOCKER_CORE_REQUESTS"] = _dir }).Build(), _time, NullLogger<CoreRequests>.Instance);

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void A_request_is_written_once_and_names_only_the_stack_and_the_versions()
    {
        var c = Make();
        Assert.Equal(CoreRequests.Asked, c.Ask("caddy", "1.0.0", "1.1.0", "window"));
        Assert.Equal("already_asked", c.Ask("caddy", "1.0.0", "1.1.0", "window"));
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(_dir, "update-caddy.request.json")));
        Assert.Equal(["asked_at", "by", "command", "from", "stack", "to", "v"], doc.RootElement.EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.Equal("core.update", doc.RootElement.GetProperty("command").GetString());
    }

    [Fact]
    public void A_name_or_a_version_that_is_not_plain_is_not_written()
    {
        var c = Make();
        Assert.Equal("bad_value", c.Ask("../x", "1", "2", "window"));
        Assert.Equal("bad_value", c.Ask("caddy", "1; rm -rf /", "2", "window"));
        Assert.Equal("bad_value", c.Ask("caddy", "1", "2", "robot"));
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public void An_answer_is_read_only_when_it_is_newer_than_the_request_and_a_final_one_settles_it()
    {
        var c = Make();
        c.Ask("caddy", "1", "2", "window");
        File.WriteAllText(Path.Combine(_dir, "update-caddy.result.json"), "{\"v\":1,\"state\":\"good\",\"at\":\"2026-12-07T02:00:00Z\"}");
        Assert.Null(c.Of("caddy")!.State);
        File.WriteAllText(Path.Combine(_dir, "update-caddy.result.json"), "{\"v\":1,\"state\":\"good\",\"at\":\"2026-12-07T03:00:00Z\"}");   // the very moment of the request is not later
        Assert.Null(c.Of("caddy")!.State);
        File.WriteAllText(Path.Combine(_dir, "update-caddy.result.json"), "{\"v\":1,\"state\":\"watching\",\"at\":\"2026-12-07T03:05:00Z\"}");
        var ask = c.Of("caddy");
        Assert.Equal("watching", ask!.State);
        c.Settle("caddy", ask);
        Assert.NotNull(c.Of("caddy"));
        File.WriteAllText(Path.Combine(_dir, "update-caddy.result.json"), "{\"v\":1,\"state\":\"good\",\"at\":\"2026-12-07T03:10:00Z\"}");
        c.Settle("caddy", c.Of("caddy"));
        Assert.Null(c.Of("caddy"));
        Assert.Equal(CoreRequests.Asked, c.Ask("caddy", "2", "3", "window"));
    }

    [Fact]
    public void A_stack_name_with_an_underscore_is_asked_for_as_the_stack_names_allow_it()
    {
        Assert.Equal(CoreRequests.Asked, Make().Ask("core_db", "1", "2", "window"));
    }

    [Fact]
    public void JulOS_activity_is_read_and_a_missing_or_broken_file_is_unknown()
    {
        var c = Make();
        Assert.Null(c.Activity());
        File.WriteAllText(Path.Combine(_dir, CoreRequests.ActivityFile), "nonsense");
        Assert.Null(c.Activity());
        File.WriteAllText(Path.Combine(_dir, CoreRequests.ActivityFile), "{\"v\":1,\"active_sessions\":0,\"at\":\"2026-12-07T02:59:00Z\"}");
        var a = c.Activity()!;
        Assert.Equal(0, a.ActiveSessions);
        Assert.False(UpdateRules.JulosInUse(a, _time.GetUtcNow()));
        // the one rule that matters: no file at all waits
        File.Delete(Path.Combine(_dir, CoreRequests.ActivityFile));
        Assert.True(UpdateRules.JulosInUse(c.Activity(), _time.GetUtcNow()));
    }
}
