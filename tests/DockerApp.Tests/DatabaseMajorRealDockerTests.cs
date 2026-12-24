using System.Diagnostics;
using Base.Data;
using DockerApp.Copies;
using DockerApp.Deploy;
using DockerApp.Stacks;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DockerApp.Tests;

/// <summary>
/// The wall against another database major and the way back (decisions 221, 222) with a REAL Docker and the real images postgres:18 and postgres:19: rows are written on 18, the step to 19 is refused, the same step forced over the wall does not start, and the
/// way back brings 18 with the rows. Only in the step of the build workflow that asks for it, on GitHub's throw-away runner and as root (a copy of a volume is root's file, as on a machine, where the app is root).
/// </summary>
public sealed class DatabaseMajorRealDockerTests : IAsyncLifetime
{
    private const string Mine = "dockerapp.roundtrip", Stack = "rtdb", Self = "dockerapp-rt-self", Socket = "/var/run/docker.sock";
    private const string Why = "Runs only on GitHub's throw-away runner, in the step that asks for it.";

    private AppKit? _kit;
    private string _data = "", _backup = "", _self = "";

    public static bool Asked => Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" && Environment.GetEnvironmentVariable("DOCKERAPP_REAL_DOCKER") == "1";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private T Get<T>() where T : notnull => _kit!.App.Services.GetRequiredService<T>();

    private static string Compose(string major) => $"""
        services:
          db:
            image: postgres:{major}
            restart: unless-stopped
            environment:
              - POSTGRES_PASSWORD=test-throwaway
              - PGDATA=/var/lib/postgresql/pgdata
            volumes:
              - pgdata:/var/lib/postgresql
            healthcheck:
              test: ["CMD-SHELL", "pg_isready -h 127.0.0.1 -U postgres"]
              interval: 1s
              timeout: 5s
              retries: 30
        volumes:
          pgdata:

        """;

    public async ValueTask InitializeAsync()
    {
        if (!Asked) return;
        var containers = await DockerAsync("ps", "-a", "--format", "{{.Names}}|{{.Label \"base.probe\"}}|{{.Label \"" + Mine + "\"}}");
        var foreign = containers.Split('\n', StringSplitOptions.RemoveEmptyEntries).Count(l => l.EndsWith("||", StringComparison.Ordinal));
        Assert.True(foreign == 0, $"Refused: this Docker holds {foreign} containers the test did not make.");
        _data = Directory.CreateTempSubdirectory("rtdata").FullName;
        _backup = Directory.CreateTempSubdirectory("rtbackup").FullName;
        // the app must find its own container before it stops another one: a container that only waits stands in for it
        _self = (await DockerAsync("run", "-d", "--name", Self, "--label", Mine + "=1", "--label", "com.docker.compose.project=" + Self, "--label", "com.docker.compose.service=app", "--network", "none", VolumeCopies.ImageRef, "sleep", "900")).Trim().Split('\n')[^1];
        _kit = await AppKit.StartAsync(background: false, more: b =>
        {
            b.Configuration["DOCKER_SOCKET"] = Socket;
            b.Configuration["DOCKER_SELF_ID"] = _self;
            b.Configuration["BASE_DATA"] = _data;
            b.Configuration["DOCKER_BACKUP_DIR"] = _backup;
            b.Configuration["DOCKER_BACKUP_HOST_DIR"] = _backup;       // the test runs on the machine itself: the same path
            b.Configuration["DOCKER_POINTS"] = "on";
            b.Services.AddSingleton(new GuardTiming(TimeSpan.FromSeconds(90), TimeSpan.FromSeconds(1), 2, TimeSpan.FromSeconds(90), TimeSpan.FromSeconds(90), TimeSpan.FromSeconds(90), TimeSpan.FromSeconds(1), 0));
        });
    }

    public async ValueTask DisposeAsync()
    {
        if (!Asked) return;
        var file = Path.Combine(_data, "stacks", Stack, "compose.yml");
        if (File.Exists(file)) await RunAsync("docker", "compose", "-p", Stack, "-f", file, "down", "-v", "--timeout", "2");
        await RunAsync("docker", "rm", "-f", Self);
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

    private static Task<string> SqlAsync(string sql) => DockerAsync("exec", Stack + "-db-1", "psql", "-h", "127.0.0.1", "-U", "postgres", "-Atc", sql);

    private static async Task<string> ImageNowAsync() => (await DockerAsync("inspect", "--format", "{{.Config.Image}}", Stack + "-db-1")).Trim();

    [Fact(Skip = Why, SkipUnless = nameof(Asked))]
    public async Task A_step_to_postgres_19_is_refused_and_forced_it_is_taken_back_to_18_with_the_rows()
    {
        var person = new Actor("person", "Test Owner", null);
        var desk = Get<DeployDesk>();
        var db = Get<NpgsqlDataSource>();
        var stacks = Get<StackStore>();
        await using (var tx = await SqlTx.BeginAsync(db, Ct))
        {
            var id = await stacks.CreateAsync(tx, new NewStack(Stack, "family"), Ct);
            await stacks.AddVersionAsync(tx, id, new NewVersion(Compose("18"), "", "first", "person", "test"), Ct);
            await tx.CommitAsync(Ct);
        }
        var first = await desk.UpdateAsync(person, null, Stack, 1, true, Ct, wait: true, install: true);
        Assert.True(first.Ok, first.Error?.Code);
        await SqlAsync("create table keep(v int); insert into keep values (1), (2), (3)");

        var refused = await desk.SaveAsync(person, null, Stack, Compose("19"), null, "the next major", null, true, "stack.edit", Ct, wait: true);
        Assert.Equal("database_major", refused.Value!.DeployError);
        Assert.Equal("postgres:18", await ImageNowAsync());

        // the same step over the wall, as the app took it before there was one: 19 does not start on the data of 18
        var wall = Get<MajorWall>();
        wall.Off = true;
        var forced = await desk.SaveAsync(person, null, Stack, Compose("19"), null, "the next major", null, true, "stack.edit", Ct, wait: true);
        wall.Off = false;
        Assert.Equal("not_running", forced.Value!.DeployError);
        Assert.Equal("postgres:19", await ImageNowAsync());
        Assert.Contains("incompatible", (await RunAsync("docker", "logs", Stack + "-db-1")).Errors);

        var back = await desk.RestoreAsync(person, null, Stack, 1, true, Ct, wait: true);
        Assert.True(back.Ok && back.Value!.DeployError is null, back.Error?.Code ?? back.Value?.DeployError);
        Assert.Equal("postgres:18", await ImageNowAsync());
        Assert.Equal("3", (await SqlAsync("select count(*) from keep")).Trim());
        Assert.Equal("1", (await db.ScalarAsync<object>("select count(*)::text from update_point_files where kind = 'volume' and engine = 'postgres'", Ct))!.ToString());
    }
}
