using DockerApp.Docker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace DockerApp.Tests;

/// <summary>The <c>docker compose</c> runner against a stand-in program: an argument list and not a shell line, the commands, the time limit, the codes, the lines handed on, the small environment of the child.</summary>
public class ComposeCliTests
{
    private static ComposeCli Make(FakeCompose fake, string? data = null, Dictionary<string, string?>? more = null)
    {
        var settings = new Dictionary<string, string?> { ["DOCKER_CLI"] = fake.Cli, ["BASE_DATA"] = data ?? Path.Combine(Path.GetTempPath(), "composecli-data") };
        foreach (var (k, v) in more ?? []) settings[k] = v;
        return new ComposeCli(new ConfigurationBuilder().AddInMemoryCollection(settings).Build(), NullLogger<ComposeCli>.Instance);
    }

    [Fact]
    public async Task The_commands_are_argument_lists_in_the_order_project_file_env_command()
    {
        using var fake = new FakeCompose();
        fake.Config("{\"services\":{}}");
        var cli = Make(fake);
        Assert.Equal("{\"services\":{}}\n", (await cli.ConfigAsync("web", "/s/web/compose.yml", default)).Output);
        await cli.PullAsync("web", "/s/web/compose.yml", "/s/web/.env", null, default);
        await cli.UpAsync("web", "/s/web/compose.yml", "/s/web/.env", false, null, default);
        await cli.UpAsync("web", "/s/web/compose.yml", null, true, null, default);
        await cli.DownAsync("web", "/s/web/compose.yml", null, null, default);
        await cli.PsAsync("web", "/s/web/compose.yml", null, default);
        Assert.Equal(["config", "pull", "up", "up", "down", "ps"], fake.Commands());
        Assert.Equal("compose -p web -f /s/web/compose.yml --profile * config --format json --no-env-resolution", string.Join(' ', fake.Calls()[0]));
        Assert.Equal("compose -p web -f /s/web/compose.yml --env-file /s/web/.env pull", string.Join(' ', fake.Calls()[1]));
        Assert.Equal("up -d", fake.Rest(2));
        Assert.Equal("up -d --force-recreate", fake.Rest(3));
        Assert.Equal("down", fake.Rest(4));
        Assert.Equal("ps --all --format json", fake.Rest(5));
        Assert.DoesNotContain(fake.Calls(), a => a.Contains("--remove-orphans"));
    }

    [Fact]
    public async Task A_pull_that_fails_with_a_lease_that_does_not_exist_is_tried_once_more_and_any_other_failure_is_not()
    {
        using var fake = new FakeCompose();
        var cli = Make(fake);
        fake.LeaseOnce("pull");
        Assert.True((await cli.PullAsync("web", "/s/web/compose.yml", null, null, default)).Ok);
        Assert.Equal(["pull", "pull"], fake.Commands());
        fake.FailOnce("pull");                                                                  // another failure: no second try
        Assert.False((await cli.PullAsync("web", "/s/web/compose.yml", null, null, default)).Ok);
        Assert.Equal(3, fake.Commands().Length);
        fake.LeaseOnce("pull");                                                                 // the other pull (a project in place) has the same retry
        Assert.True((await cli.PullAsync("web", new ComposeCli.InPlace(["/s/web/compose.yml"], "/s/web"), null, default)).Ok);
        Assert.Equal(5, fake.Commands().Length);
    }

    [Fact]
    public async Task Text_with_spaces_or_shell_characters_stays_one_argument_and_runs_nothing()
    {
        using var fake = new FakeCompose();
        var marker = Path.Combine(Path.GetTempPath(), "composecli-marker-" + Guid.NewGuid().ToString("N"));
        var cli = Make(fake);
        await cli.ConfigAsync("web; touch " + marker, "/s/a b/$(touch " + marker + ")/compose.yml", default);
        var call = fake.Calls().Single();
        Assert.Equal("web; touch " + marker, call[2]);
        Assert.Equal("/s/a b/$(touch " + marker + ")/compose.yml", call[4]);
        Assert.False(File.Exists(marker));
    }

    [Fact]
    public async Task An_exit_code_that_is_not_zero_is_failed_with_the_lines_and_a_missing_program_is_unavailable()
    {
        using var fake = new FakeCompose();
        fake.Fail("up");
        var failed = await Make(fake).UpAsync("web", "/s/web/compose.yml", null, false, null, default);
        Assert.Equal("failed", failed.Code);
        Assert.Equal(1, failed.ExitCode);
        Assert.Contains("boom", failed.Tail);
        Assert.False(failed.Ok);
        var gone = await Make(fake, more: new() { ["DOCKER_CLI"] = "/nonexistent/docker" }).UpAsync("web", "/f", null, false, null, default);
        Assert.Equal("unavailable", gone.Code);
    }

    [Fact]
    public async Task A_command_that_takes_too_long_is_stopped_and_the_caller_leaving_is_an_exception()
    {
        using var fake = new FakeCompose();
        fake.Sleep("ps", 30);
        // the limits are fixed numbers: a caller that cancels shows the same path (the process is killed, the call ends at once)
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await Make(fake).PsAsync("web", "/f", null, cancel.Token));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), "the call waited for the program: " + watch.Elapsed);
    }

    [Fact]
    public async Task Every_line_of_both_streams_goes_to_the_callback_and_the_child_gets_a_small_environment()
    {
        using var fake = new FakeCompose();
        var lines = new List<string>();
        Environment.SetEnvironmentVariable("BASE_DB", "Host=secret;Password=hunter2");
        try
        {
            var result = await Make(fake, data: "/tmp/composecli-env", more: new() { ["DOCKER_SOCKET"] = "/run/x.sock" }).PullAsync("web", "/f", null, lines.Add, default);
            Assert.Equal(["Pulling web"], lines);
            Assert.Equal(["Pulling web"], result.Tail);
        }
        finally { Environment.SetEnvironmentVariable("BASE_DB", null); }
        var env = fake.LastEnvironment();
        Assert.DoesNotContain(env, e => e.StartsWith("BASE_DB", StringComparison.Ordinal));
        Assert.Contains("DOCKER_CONFIG=/tmp/composecli-env/docker", env);
        Assert.Contains("DOCKER_HOST=unix:///run/x.sock", env);
        Assert.Contains("HOME=/tmp/composecli-env/home", env);
    }

    [Fact]
    public async Task The_way_back_makes_only_the_named_services_again_and_then_brings_the_rest_up_with_a_plain_up()
    {
        using var fake = new FakeCompose();
        var cli = Make(fake);
        await cli.UpAsync("web", "/s/web/compose.yml", null, ["julos", "a.b-c_1"], null, default);
        await cli.UpAsync("web", "/s/web/compose.yml", null, [], null, default);
        await cli.UpAsync("web", "/s/web/compose.yml", null, (IReadOnlyList<string>?)null, null, default);
        var bad = await cli.UpAsync("web", "/s/web/compose.yml", null, ["ok", "--rm; x"], null, default);
        Assert.False(bad.Ok);
        Assert.Equal("up -d --force-recreate --no-deps julos a.b-c_1", fake.Rest(0));
        Assert.Equal("up -d", fake.Rest(1));
        Assert.Equal("up -d", fake.Rest(2));
        Assert.Equal("up -d", fake.Rest(3));
        Assert.Equal(4, fake.Calls().Count);
    }
}
