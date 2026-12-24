using System.Diagnostics;
using Base.Data;
using DockerApp.Adopt;
using DockerApp.Deploy;
using DockerApp.Stacks;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DockerApp.Tests;

/// <summary>
/// A take-over of what runs with a REAL Docker (decisions 229, 230): an app on its default and an external network beside its database is changed beside the app, taken over and rolled out again, and still reaches its database; once from its file on the disk
/// and once rebuilt from the containers, which also holds the app's table of what a real engine says by itself. Only in the step of the build workflow that asks for it, on GitHub's throw-away runner.
/// </summary>
public sealed class DriftRealDockerTests : IAsyncLifetime
{
    private const string Mine = "dockerapp.roundtrip", Stack = "rtfaith", Self = "dockerapp-faith-self", Socket = "/var/run/docker.sock";
    private const string Why = "Runs only on GitHub's throw-away runner, in the step that asks for it.";

    private AppKit? _kit;
    private string _data = "", _self = "";
    private bool _network;

    public static bool Asked => Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" && Environment.GetEnvironmentVariable("DOCKERAPP_REAL_DOCKER") == "1";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private T Get<T>() where T : notnull => _kit!.App.Services.GetRequiredService<T>();

    private static string File(string extra) => $"""
        services:
          app:
            image: postgres:18
            restart: unless-stopped
            environment:
              POSTGRES_PASSWORD: test-throwaway
              PGPASSWORD: test-throwaway{extra}
            volumes:
              - appdata:/var/lib/postgresql
            networks:
              - default
              - proxy
          db:
            image: postgres:18
            restart: unless-stopped
            environment:
              POSTGRES_PASSWORD: test-throwaway
            volumes:
              - dbdata:/var/lib/postgresql
        volumes:
          appdata:
          dbdata:
        networks:
          proxy:
            external: true

        """;

    public async ValueTask InitializeAsync()
    {
        if (!Asked) return;
        var containers = await DockerAsync("ps", "-a", "--format", "{{.Names}}|{{.Label \"base.probe\"}}|{{.Label \"" + Mine + "\"}}");
        var foreign = containers.Split('\n', StringSplitOptions.RemoveEmptyEntries).Count(l => l.EndsWith("||", StringComparison.Ordinal));
        Assert.True(foreign == 0, $"Refused: this Docker holds {foreign} containers the test did not make.");
        _data = Directory.CreateTempSubdirectory("faithdata").FullName;
        await DockerAsync("network", "create", "--label", Mine + "=1", "proxy");
        _network = true;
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
        var file = Path.Combine(_data, "stacks", Stack, "compose.yml");
        if (System.IO.File.Exists(file)) await RunAsync("docker", "compose", "-p", Stack, "-f", file, "down", "-v", "--timeout", "2");
        await RunAsync("docker", "rm", "-f", "-v", Self);
        if (_network) await RunAsync("docker", "network", "rm", "proxy");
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

    /// <summary>The app asks the database by its service name; it is tried until the database is up.</summary>
    private static async Task ReachesAsync()
    {
        var (code, text, errors) = (1, "", "");
        for (var i = 0; i < 120 && code != 0; i++)
        {
            (code, text, errors) = await RunAsync("docker", "exec", Stack + "-app-1", "psql", "-h", "db", "-U", "postgres", "-Atc", "select 1");
            if (code != 0) await Task.Delay(500, Ct);
        }
        Assert.True(code == 0 && text.Trim() == "1", "the app does not reach its database: " + errors);
    }

    private async Task SeedAsync(string compose, string author)
    {
        var stacks = Get<StackStore>();
        await using var tx = await SqlTx.BeginAsync(Get<NpgsqlDataSource>(), Ct);
        var id = await stacks.CreateAsync(tx, new NewStack(Stack, "family"), Ct);
        await stacks.SetCurrentAsync(tx, id, await stacks.AddVersionAsync(tx, id, new NewVersion(compose, "", "first", author, "test"), Ct), Ct);
        await tx.CommitAsync(Ct);
    }

    private async Task<string> CurrentAsync() => (await Get<NpgsqlDataSource>().ScalarAsync<string>("select v.compose from stacks s join stack_versions v on v.stack_id = s.id and v.version = s.current_version where s.name = '" + Stack + "'", Ct))!;

    private async Task RollOutAsync()
    {
        var desk = Get<DeployDesk>();
        var done = await desk.UpdateAsync(new Actor("person", "Test Owner", null), null, Stack, null, true, Ct, wait: true);
        Assert.True(done.Ok, done.Error?.Code);
        var state = desk.Status(done.Value!.Job).Value!;
        Assert.True(state.State == "ok", state.State + " " + state.Code + " " + string.Join(" / ", state.Log));
    }

    [Fact(Skip = Why, SkipUnless = nameof(Asked))]
    public async Task A_stack_changed_beside_the_app_is_taken_over_rolled_out_and_still_reaches_its_database()
    {
        var person = new Actor("person", "Test Owner", null);
        var folder = Path.Combine(_data, "stacks", Stack);
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "compose.yml");
        await System.IO.File.WriteAllTextAsync(file, File(""), Ct);
        await SeedAsync(File(""), "person");
        await DockerAsync("compose", "-p", Stack, "-f", file, "up", "-d");
        await ReachesAsync();

        // changed beside the app: another program edits the file and brings it up
        var changed = File("\n      EXTRA: \"1\"");
        await System.IO.File.WriteAllTextAsync(file, changed, Ct);
        await DockerAsync("compose", "-p", Stack, "-f", file, "up", "-d");
        var found = await Get<DriftDesk>().CheckAsync(person, Stack, Ct);
        Assert.True(found.Code == "adopted", found.Code + " " + string.Join(", ", found.Missing));
        Assert.Equal(changed, await CurrentAsync());
        await RollOutAsync();
        await ReachesAsync();
        Assert.Equal("none", (await Get<DriftDesk>().CheckAsync(person, Stack, Ct)).Code);

        // the same containers with no file anywhere but a rebuilt one that lost the second network: rebuilt from the containers, with both
        await using (var tx = await SqlTx.BeginAsync(Get<NpgsqlDataSource>(), Ct))
        {
            await Get<StackStore>().DeleteAsync(tx, (await Get<StackStore>().FindAsync(tx, Stack, Ct))!.Id, Ct);
            await tx.CommitAsync(Ct);
        }
        await SeedAsync(Rebuild.Header + "\nservices:\n  app:\n    image: postgres:18\n  db:\n    image: postgres:18\n", "adopt");
        System.IO.File.Delete(file);
        var rebuilt = await Get<DriftDesk>().CheckAsync(person, Stack, Ct);
        Assert.True(rebuilt.Code == "adopted", rebuilt.Code + " " + string.Join(", ", rebuilt.Missing));
        var text = await CurrentAsync();
        Assert.StartsWith(Rebuild.Header, text);
        Assert.Contains("default: {}", text);
        Assert.Contains("proxy: {}", text);
        await RollOutAsync();
        await ReachesAsync();
    }
}
