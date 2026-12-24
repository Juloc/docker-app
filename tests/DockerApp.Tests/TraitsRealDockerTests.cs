using System.Diagnostics;
using Base.Data;
using DockerApp.Actions;
using DockerApp.Deploy;
using DockerApp.Stacks;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DockerApp.Tests;

/// <summary>
/// Every supported setting once with a REAL Docker (decision 249): a stack started from a file that says each of them is compared with what the engine says it runs, and neither side has anything the other has not. Only in the step of the build workflow that asks
/// for it, on GitHub's throw-away runner.
/// <para>Not tried here, because the runner cannot or the app refuses it: <c>gpus</c> and devices by kind (no such device); <c>cpu_rt_*</c>, <c>mem_swappiness</c>, <c>oom_kill_disable</c> (cgroup v2 has none); <c>blkio_config</c> (no disk weight);
/// <c>cpu_count</c>, <c>cpu_percent</c>, <c>isolation</c> (Windows); <c>storage_opt</c> (the runner's storage takes no size); <c>cgroup_parent</c> (depends on the runner's cgroup driver); another <c>runtime</c>; a <c>userns_mode</c> but <c>host</c> (no
/// remapping); <c>mac_address</c> (the engine keeps it with the network, so a container's own settings do not say it); <c>secrets</c>, <c>configs</c>, <c>volumes_from</c> (the compose check refuses them).</para>
/// </summary>
public sealed class TraitsRealDockerTests : IAsyncLifetime
{
    private const string Mine = "dockerapp.roundtrip", Self = "dockerapp-words-self", Stack = "rtwords", Volume = "rtwords-sub", Socket = "/var/run/docker.sock";
    private const string Why = "Runs only on GitHub's throw-away runner, in the step that asks for it.";

    private const string Text = """
        services:
          main:
            image: postgres:18
            entrypoint: ["sleep"]
            command: ["3600"]
            restart: "on-failure:3"
            hostname: words-main
            domainname: example.com
            user: "1000:1000"
            working_dir: /tmp
            tty: true
            stdin_open: true
            init: true
            read_only: true
            runtime: runc
            stop_signal: SIGINT
            stop_grace_period: 1m30s
            shm_size: 128mb
            mem_limit: 96m
            memswap_limit: 160m
            mem_reservation: 32m
            cpus: 0.29
            cpu_shares: 512
            cpuset: "0"
            pids_limit: 200
            oom_score_adj: 100
            cap_add: [NET_ADMIN]
            cap_drop: [MKNOD]
            group_add: ["999"]
            security_opt: ["no-new-privileges:true", "apparmor:unconfined", "seccomp:unconfined"]
            sysctls:
              net.core.somaxconn: "1024"
            ulimits:
              nofile:
                soft: 1024
                hard: 2048
              nproc: 4096
            devices: ["/dev/null:/dev/xnull:rw"]
            device_cgroup_rules: ["c 1:3 mr"]
            annotations:
              com.example.note: "yes"
            extra_hosts: ["example.com:192.0.2.1", "host.docker.internal:host-gateway"]
            dns: [192.0.2.53]
            dns_search: [example.com]
            dns_opt: ["ndots:2"]
            labels:
              com.example.word: "a$$b"
            environment:
              WORD: "c$$d"
            logging:
              driver: json-file
              options:
                max-size: 1m
            healthcheck:
              test: "true $$HOME"
              interval: 1m30s
              timeout: 5s
              retries: 3
              start_period: 1s
              start_interval: 500ms
            tmpfs: ["/run", "/tmp:size=1m,mode=1777"]
            ports: ["127.0.0.1:18091:80"]
            networks:
              default:
                aliases: [also-main]
              fixed:
                ipv4_address: 192.0.2.10
            volumes:
              - kept:/data:nocopy
              - /usr/share/doc:/mnt/short:ro,rslave
              - type: bind
                source: /usr/share/common-licenses
                target: /mnt/long
                bind:
                  propagation: rslave
              - type: volume
                source: sub
                target: /mnt/sub
                volume:
                  subpath: inner
              - type: tmpfs
                target: /mnt/cache
                tmpfs:
                  size: 1048576
                  mode: 0700
              - opts:/mnt/opts
          second:
            image: postgres:18
            entrypoint: sleep 3600
            ipc: shareable
            privileged: true
            cpu_quota: 50000
            cpu_period: 100000
            healthcheck:
              disable: true
            logging:
              driver: local
            deploy:
              resources:
                limits:
                  memory: 64m
                  pids: 100
                reservations:
                  memory: 16m
              restart_policy:
                condition: on-failure
                max_attempts: 2
          third:
            image: postgres:18
            command: sleep 3600
            pid: "service:second"
            ipc: "service:second"
            restart: unless-stopped
            depends_on: [second]
          hostns:
            image: postgres:18
            command: ["sleep", "3600"]
            network_mode: host
            pid: host
            ipc: host
            uts: host
            cgroup: host
            userns_mode: host
            restart: always
        networks:
          fixed:
            ipam:
              config:
                - subnet: 192.0.2.0/24
        volumes:
          kept:
          sub:
            external: true
            name: rtwords-sub
          opts:
            driver: local
            driver_opts:
              type: tmpfs
              device: tmpfs

        """;

    private AppKit? _kit;
    private string _data = "", _self = "";

    public static bool Asked => Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" && Environment.GetEnvironmentVariable("DOCKERAPP_REAL_DOCKER") == "1";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private T Get<T>() where T : notnull => _kit!.App.Services.GetRequiredService<T>();

    public async ValueTask InitializeAsync()
    {
        if (!Asked) return;
        var containers = await DockerAsync("ps", "-a", "--format", "{{.Names}}|{{.Label \"base.probe\"}}|{{.Label \"" + Mine + "\"}}");
        var foreign = containers.Split('\n', StringSplitOptions.RemoveEmptyEntries).Count(l => l.EndsWith("||", StringComparison.Ordinal));
        Assert.True(foreign == 0, $"Refused: this Docker holds {foreign} containers the test did not make.");
        _data = Directory.CreateTempSubdirectory("worddata").FullName;
        await DockerAsync("volume", "create", "--label", Mine + "=1", Volume);
        await DockerAsync("run", "--rm", "--label", Mine + "=1", "-v", Volume + ":/v", "postgres:18", "mkdir", "-p", "/v/inner");
        _self = (await DockerAsync("run", "-d", "--name", Self, "--label", Mine + "=1", "--label", "com.docker.compose.project=" + Self, "--label", "com.docker.compose.service=app", "--network", "none", "postgres:18", "sleep", "900")).Trim().Split('\n')[^1];
        _kit = await AppKit.StartAsync(background: false, more: b =>
        {
            b.Configuration["DOCKER_SOCKET"] = Socket;
            b.Configuration["DOCKER_SELF_ID"] = _self;
            b.Configuration["BASE_DATA"] = _data;
            b.Configuration["DOCKER_DRIFT"] = "on";
        });
    }

    public async ValueTask DisposeAsync()
    {
        if (!Asked) return;
        await RunAsync("docker", "compose", "-p", Stack, "down", "-v", "--timeout", "2");
        await RunAsync("docker", "rm", "-f", "-v", Self);
        await RunAsync("docker", "volume", "rm", Volume);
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

    [Fact(Skip = Why, SkipUnless = nameof(Asked))]
    public async Task A_file_with_every_supported_setting_says_exactly_what_the_engine_runs()
    {
        var person = new Actor("person", "Test Owner", null);
        var folder = Path.Combine(_data, "stacks", Stack);
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "compose.yml");
        await System.IO.File.WriteAllTextAsync(file, Text, Ct);
        var stacks = Get<StackStore>();
        await using (var tx = await SqlTx.BeginAsync(Get<NpgsqlDataSource>(), Ct))
        {
            var id = await stacks.CreateAsync(tx, new NewStack(Stack, "family"), Ct);
            await stacks.SetCurrentAsync(tx, id, await stacks.AddVersionAsync(tx, id, new NewVersion(Text, "", "first", "person", "test"), Ct), Ct);
            await tx.CommitAsync(Ct);
        }
        await DockerAsync("compose", "-p", Stack, "-f", file, "up", "-d");

        var drift = Get<DriftDesk>();
        var both = await drift.CompareAsync(Stack, Text, "", Ct);
        Assert.True(both is not null, "the file could not be compared");
        Assert.True(both.Value.File.Count == 0 && both.Value.Runs.Count == 0, "only in the file: " + string.Join(", ", both.Value.File) + " | only in what runs: " + string.Join(", ", both.Value.Runs));
        var found = await drift.CheckAsync(person, Stack, Ct);
        Assert.True(found.Code == "none", found.Code + " " + string.Join(", ", found.Unlike) + " " + found.Text);
    }
}
