using System.Diagnostics;
using Base.Data;
using DockerApp.Actions;
using DockerApp.Deploy;
using DockerApp.Stacks;
using DockerApp.Updates;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DockerApp.Tests;

/// <summary>
/// Updates with a REAL Docker and a real registry (decisions 246, 248): a kept app is brought to the newer tag by <c>update_apps</c> and pinned; a stack whose seccomp file is gone, and one whose container publishes a port its stored file does not, are
/// refused and keep their containers. Only in the step of the build workflow that asks for it, on GitHub's throw-away runner.
/// </summary>
public sealed class UpdateRealDockerTests : IAsyncLifetime
{
    private const string Mine = "dockerapp.roundtrip", Self = "dockerapp-upd-self", Socket = "/var/run/docker.sock";
    private const string Repository = "ghcr.io/traefik/whoami", Old = Repository + ":v1.10.4";
    private const string Why = "Runs only on GitHub's throw-away runner, in the step that asks for it.";
    private static readonly string[] Stacks = ["rtwho", "rtmiss", "rtmore"];

    private AppKit? _kit;
    private string _data = "", _self = "", _else = "";

    public static bool Asked => Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" && Environment.GetEnvironmentVariable("DOCKERAPP_REAL_DOCKER") == "1";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private T Get<T>() where T : notnull => _kit!.App.Services.GetRequiredService<T>();

    private static string File(string extra = "") => $"""
        services:
          who:
            image: {Old}
            restart: unless-stopped
        {extra}
        """;

    public async ValueTask InitializeAsync()
    {
        if (!Asked) return;
        var containers = await DockerAsync("ps", "-a", "--format", "{{.Names}}|{{.Label \"base.probe\"}}|{{.Label \"" + Mine + "\"}}");
        var foreign = containers.Split('\n', StringSplitOptions.RemoveEmptyEntries).Count(l => l.EndsWith("||", StringComparison.Ordinal));
        Assert.True(foreign == 0, $"Refused: this Docker holds {foreign} containers the test did not make.");
        _data = Directory.CreateTempSubdirectory("upddata").FullName;
        _else = Directory.CreateTempSubdirectory("updelse").FullName;
        _self = (await DockerAsync("run", "-d", "--name", Self, "--label", Mine + "=1", "--label", "com.docker.compose.project=" + Self, "--label", "com.docker.compose.service=app", "--network", "none", "postgres:18", "sleep", "900")).Trim().Split('\n')[^1];
        _kit = await AppKit.StartAsync(background: false, more: b =>
        {
            b.Configuration["DOCKER_SOCKET"] = Socket;
            b.Configuration["DOCKER_SELF_ID"] = _self;
            b.Configuration["BASE_DATA"] = _data;
            b.Configuration["DOCKER_DRIFT"] = "on";
            b.Services.AddSingleton(new GuardTiming(TimeSpan.FromSeconds(90), TimeSpan.FromSeconds(1), 2, TimeSpan.FromSeconds(90), TimeSpan.FromSeconds(90), TimeSpan.FromSeconds(90), TimeSpan.FromSeconds(1), 0));
        });
    }

    public async ValueTask DisposeAsync()
    {
        if (!Asked) return;
        foreach (var stack in Stacks) await RunAsync("docker", "compose", "-p", stack, "down", "-v", "--timeout", "2");
        await RunAsync("docker", "rm", "-f", "-v", Self);
        if (_kit is not null) await _kit.DisposeAsync();
    }

    private static async Task<(int Code, string Text, string Errors)> RunAsync(string program, params string[] args)
    {
        var start = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) start.ArgumentList.Add(a);
        using var p = Process.Start(start)!;
        var output = p.StandardOutput.ReadToEndAsync(Ct);
        var errors = p.StandardError.ReadToEndAsync(Ct);
        await p.WaitForExitAsync(Ct);
        return (p.ExitCode, await output, await errors);
    }

    private static async Task<string> DockerAsync(params string[] args)
    {
        var (code, text, errors) = await RunAsync("docker", args);
        Assert.True(code == 0, "docker " + string.Join(' ', args.Take(3)) + " ended with " + code + ": " + text + errors);
        return text;
    }

    private static async Task<string> IdsAsync(string stack) =>
        string.Join(",", (await DockerAsync("ps", "-a", "-q", "--no-trunc", "--filter", "label=com.docker.compose.project=" + stack)).Split('\n', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal));

    /// <summary>Keeps a stack with this stored file and starts it from the file in <paramref name="folder"/>.</summary>
    private async Task StartAsync(string stack, string stored, string started, string folder)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "compose.yml");
        await System.IO.File.WriteAllTextAsync(path, started, Ct);
        var store = Get<StackStore>();
        await using (var tx = await SqlTx.BeginAsync(Get<NpgsqlDataSource>(), Ct))
        {
            var id = await store.CreateAsync(tx, new NewStack(stack, "family"), Ct);
            await store.SetCurrentAsync(tx, id, await store.AddVersionAsync(tx, id, new NewVersion(stored, "", "first", "person", "test"), Ct), Ct);
            await tx.ExecAsync("update stacks set auto_update = true where id = $1", Ct, id);
            await tx.CommitAsync(Ct);
        }
        await DockerAsync("compose", "-p", stack, "-f", path, "up", "-d");
    }

    [Fact(Skip = Why, SkipUnless = nameof(Asked))]
    public async Task An_app_is_brought_to_the_newer_tag_and_the_stacks_that_would_lose_something_keep_their_containers()
    {
        var person = new Actor("person", "Test Owner", null);
        var folder = (string stack) => Path.Combine(_data, "stacks", stack);
        await StartAsync("rtwho", File(), File(), folder("rtwho"));

        var secured = File("    security_opt:\n      - seccomp:./gone.json");
        Directory.CreateDirectory(folder("rtmiss"));
        await System.IO.File.WriteAllTextAsync(Path.Combine(folder("rtmiss"), "gone.json"), "{\"defaultAction\":\"SCMP_ACT_ALLOW\"}", Ct);
        await StartAsync("rtmiss", secured, secured, folder("rtmiss"));
        System.IO.File.Delete(Path.Combine(folder("rtmiss"), "gone.json"));
        await using (var tx = await SqlTx.BeginAsync(Get<NpgsqlDataSource>(), Ct))
        {
            await Get<ExceptionStore>().AddAsync(tx, Guid.NewGuid(), "rtmiss", new StackException("security_opt", "seccomp:./gone.json", Image: Repository), "test", DateTimeOffset.UtcNow, "test", Ct);
            await tx.CommitAsync(Ct);
        }

        // started with one more published port than its stored file keeps
        await StartAsync("rtmore", File(), File("    ports:\n      - 127.0.0.1:18089:80"), Path.Combine(_else, "rtmore"));
        var (missing, more) = (await IdsAsync("rtmiss"), await IdsAsync("rtmore"));

        var (answer, error) = await Get<UpdatePlanner>().RunAsync(person, null, ["rtwho", "rtmiss", "rtmore"], false, Ct);
        Assert.True(error is null, error);
        var said = string.Join(", ", answer!.Apps.Select(a => a.App + "=" + a.Result));
        Assert.True(answer.Job is not null, said);
        Assert.Equal("rtmiss=side_file_missing, rtmore=runs_unlike_stored, rtwho=started", said);
        var runner = Get<UpdateRunner>();
        for (var i = 0; i < 600 && runner.Find(answer.Job) is not { Done: true }; i++) await Task.Delay(500, Ct);
        var item = Assert.Single(runner.Latest!.Items);
        Assert.True(item.State == StepState.Done && item.Code is null or "ok", item.State + " " + item.Code);
        var now = (await Get<NpgsqlDataSource>().ScalarAsync<string>("select v.compose from stacks s join stack_versions v on v.stack_id = s.id and v.version = s.current_version where s.name = 'rtwho'", Ct))!;
        Assert.DoesNotContain(Old, now);
        Assert.Matches("ghcr\\.io/traefik/whoami:v1\\.[0-9]+\\.[0-9]+@sha256:[0-9a-f]{64}", now);
        Assert.Contains("@sha256:", await DockerAsync("inspect", "--format", "{{.Config.Image}}", "rtwho-who-1"));

        var desk = Get<DeployDesk>();
        foreach (var (stack, code) in new[] { ("rtmiss", "side_file_missing"), ("rtmore", "runs_unlike_stored") })
        {
            var refused = await desk.UpdateAsync(person, null, stack, null, true, Ct, wait: true);
            // the check the finished run started may still look at the stack
            for (var i = 0; i < 100 && refused.Error?.Code == "deploy_busy"; i++)
            {
                await Task.Delay(200, Ct);
                refused = await desk.UpdateAsync(person, null, stack, null, true, Ct, wait: true);
            }
            Assert.Equal(code, refused.Error?.Code);
        }
        Assert.Equal(missing, await IdsAsync("rtmiss"));
        Assert.Equal(more, await IdsAsync("rtmore"));
    }
}
