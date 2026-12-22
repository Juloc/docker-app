using System.Diagnostics;
using System.Security.Cryptography;
using Base.Web.Backup;
using DockerApp.Backup;
using DockerApp.Copies;
using DockerApp.Docker;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>
/// The put-back of a volume a database shares (decision 207), against a REAL Docker: the script removes files, so it is tried only where nothing can be lost. These tests run ONLY in the step of the build workflow that asks for them, on GitHub's throw-away
/// runner (<c>GITHUB_ACTIONS</c> and <c>DOCKERAPP_REAL_DOCKER</c>), and every one first refuses a Docker that holds a container or a volume it did not make (the job's own PostgreSQL apart). They use the app's own strings and, where the runner's user can, its
/// own code: <see cref="VolumeCopies.StreamAsync"/>, <see cref="VolumeCopies.MergeArchiveAsync"/>, <see cref="PointDesk.PlanAsync"/>, <see cref="VolumeCopies.MergeScript"/>, <see cref="BackupTestDesk.RestScript"/> and the pinned helper image.
/// </summary>
public sealed class PutBackRealDockerTests : IAsyncLifetime
{
    private const string Mine = "dockerapp.roundtrip", Project = "dockerapp-rt", Socket = "/var/run/docker.sock";

    private readonly List<string> _volumes = [], _containers = [];
    private AppKit? _kit;
    private string _data = "", _backup = "", _compose = "";

    /// <summary>Public for the tests' own <c>SkipUnless</c>.</summary>
    public static bool Asked => Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" && Environment.GetEnvironmentVariable("DOCKERAPP_REAL_DOCKER") == "1";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private T Get<T>() where T : notnull => _kit!.App.Services.GetRequiredService<T>();

    private const string Why = "Runs only on GitHub's throw-away runner, in the step that asks for it.";

    public async ValueTask InitializeAsync()
    {
        if (!Asked) return;
        await RefuseAForeignDockerAsync();
        _data = Directory.CreateTempSubdirectory("rtdata").FullName;
        _backup = Directory.CreateTempSubdirectory("rtbackup").FullName;
        Directory.CreateDirectory(Path.Combine(_backup, "rt"));
        _kit = await AppKit.StartAsync(background: false, more: b =>
        {
            b.Configuration["DOCKER_SOCKET"] = Socket;
            b.Configuration["BASE_DATA"] = _data;
            b.Configuration["DOCKER_BACKUP_DIR"] = _backup;
            b.Configuration["DOCKER_BACKUP_HOST_DIR"] = _backup;       // the test runs on the machine itself: the same path
        });
    }

    public async ValueTask DisposeAsync()
    {
        if (!Asked || _kit is null) return;
        if (_compose.Length > 0) await RunAsync("docker", "compose", "-p", Project, "-f", _compose, "down", "-v", "--timeout", "2");
        foreach (var c in _containers) await RunAsync("docker", "rm", "-f", c);
        foreach (var v in _volumes) await RunAsync("docker", "volume", "rm", v);
        await _kit.DisposeAsync();
    }

    // ---- the docker program

    private static async Task<(int Code, string Text)> RunAsync(string program, params string[] args)
    {
        var start = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) start.ArgumentList.Add(a);
        using var p = Process.Start(start)!;
        var output = p.StandardOutput.ReadToEndAsync(Ct);
        var errors = p.StandardError.ReadToEndAsync(Ct);
        await p.WaitForExitAsync(Ct);
        return (p.ExitCode, await output + (p.ExitCode == 0 ? "" : await errors));
    }

    private static async Task<string> DockerAsync(params string[] args)
    {
        var (code, text) = await RunAsync("docker", args);
        Assert.True(code == 0, "docker " + string.Join(' ', args.Take(3)) + " ended with " + code + ": " + text);
        return text;
    }

    private static async Task RefuseAForeignDockerAsync()
    {
        var containers = await DockerAsync("ps", "-a", "--format", "{{.Names}}|{{.Label \"base.probe\"}}|{{.Label \"" + Mine + "\"}}");
        var foreign = containers.Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(l => l.EndsWith("||", StringComparison.Ordinal)).ToList();
        var own = (await DockerAsync("volume", "ls", "-q", "--filter", "label=" + Mine)).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Concat((await DockerAsync("volume", "ls", "-q", "--filter", "label=base.probe")).Split('\n', StringSplitOptions.RemoveEmptyEntries)).ToHashSet();
        var volumes = (await DockerAsync("volume", "ls", "-q")).Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(v => !own.Contains(v)).ToList();
        Assert.True(foreign.Count == 0 && volumes.Count == 0, $"Refused: this Docker holds {foreign.Count} containers and {volumes.Count} volumes the test did not make.");
    }

    private async Task<string> VolumeAsync(string name, params string[] options)
    {
        var full = Project + "-" + name;
        await DockerAsync(["volume", "create", "--label", Mine + "=1", .. options, full]);
        _volumes.Add(full);
        return full;
    }

    /// <summary>A shell of the helper image on a whole volume, as the test's own hands (to make and to look at files).</summary>
    private static Task<string> ShellAsync(string volume, string script) =>
        DockerAsync("run", "--rm", "--label", Mine + "=1", "--network", "none", "-v", volume + ":/vol", VolumeCopies.ImageRef, "sh", "-c", script);

    /// <summary>Every name below the volume's root with its kind, owner, mode and content (a link: where it points). <paramref name="times"/> adds size, inode and the time of the last change, for "not touched at all".</summary>
    private static Task<string> ListingAsync(string volume, string start = ".", string prune = "", bool times = false) =>
        ShellAsync(volume, "cd /vol && find " + start + (prune.Length > 0 ? " -path ./" + prune + " -prune -o" : "") + " -print | sort | while IFS= read -r x; do "
            + "if [ -L \"$x\" ]; then c=\"link:$(readlink \"$x\")\"; elif [ -f \"$x\" ]; then c=$(sha256sum < \"$x\" | cut -c1-64); else c=-; fi; "
            + "echo \"$x|$(stat -c '%F|%u:%g|%a" + (times ? "|%s|%i|%Y" : "") + "' \"$x\")|$c\"; done");

    /// <summary>The archive the machine backup makes of a volume (the app's own call), as a file in the backup folder.</summary>
    private async Task<(string Name, string Sha)> ArchiveAsync(string volume, string name, IReadOnlyList<string> without)
    {
        var path = Path.Combine(_backup, "rt", name);
        var made = await Get<VolumeCopies>().StreamAsync(Get<ComposeCli>(), volume, async (stream, token) =>
        {
            await using var file = File.Create(path);
            await stream.CopyToAsync(file, token);
        }, Ct, without);
        Assert.True(made.Ok, "the archive: " + made.Code);
        return (name, Sha(path));
    }

    private static string Sha(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    /// <summary>The put-back the way the desks do it (the app's own helper, over the engine).</summary>
    private Task<string> MergeAsync(string volume, (string Name, string Sha) archive) =>
        Get<VolumeCopies>().MergeArchiveAsync(volume, ["postgres"], Path.Combine(_backup, "rt"), archive.Name, archive.Sha, Ct);

    /// <summary>The same script run by the docker program with the helper's hardening, to see its exit code.</summary>
    private async Task<(int Code, string Text)> MergeExitAsync(string volume, string file, string sha, params string[] keeps) =>
        await RunAsync("docker", ["run", "--rm", "--label", Mine + "=1", "--network", "none", "--read-only", "--security-opt", "no-new-privileges",
            "--mount", "type=volume,source=" + volume + ",target=/vol,volume-nocopy", "--mount", "type=bind,source=" + Path.Combine(_backup, "rt") + ",target=/backup,readonly",
            VolumeCopies.ImageRef, "sh", "-c", VolumeCopies.MergeScript, file, sha, .. keeps]);

    // ---- what is in the volume

    /// <summary>The app's part, the database's folder (with a marker) and the secret: odd names, a link, other owners and modes.</summary>
    private const string Fill = """
        set -e
        mkdir -p /vol/app/postgres /vol/app/x "/vol/app/dir with space" /vol/app/ro /vol/postgres /vol/db-secret
        echo keep > /vol/app/postgres/keep.txt
        echo 17 > /vol/app/x/PG_VERSION
        echo no > /vol/app/x/PG_VERSION.old
        echo one > /vol/app/a.txt
        echo hidden > /vol/app/.hidden
        echo spaced > "/vol/app/dir with space/a file"
        ln -s a.txt /vol/app/link
        echo ro > /vol/app/ro/f
        printf throwaway-local > /vol/db-secret/password
        chown -R 1000:1000 /vol/app
        chmod 750 /vol/app/ro
        chmod 440 /vol/app/ro/f
        chown 999:1000 /vol/db-secret /vol/db-secret/password
        chmod 750 /vol/db-secret
        chmod 400 /vol/db-secret/password
        chown 999:999 /vol/postgres
        """;

    private const string Change = """
        set -e
        echo changed > /vol/app/a.txt
        echo changed > /vol/app/postgres/keep.txt
        rm /vol/app/.hidden /vol/app/link "/vol/app/dir with space/a file"
        echo new > /vol/app/new.txt
        mkdir /vol/app/more /vol/top
        echo new > /vol/app/more/.y
        echo new > /vol/top/z
        chmod 600 /vol/app/ro/f
        chown 0:0 /vol/app/x
        chmod 600 /vol/db-secret/password
        printf other > /vol/db-secret/password
        """;

    /// <summary>A database's folder without a database: what the refusals and the other cases must leave alone.</summary>
    private const string FakeDatabase = "mkdir -p /vol/postgres/18 && echo 18 > /vol/postgres/18/PG_VERSION && echo data > /vol/postgres/18/base && chown -R 999:999 /vol/postgres && chmod 700 /vol/postgres/18";

    // ---- 1: the round trip with a real database

    private string WriteCompose(string volume)
    {
        var file = Path.Combine(_data, "compose.yml");
        File.WriteAllText(file, $$"""
            services:
              db:
                image: postgres:18
                labels: { {{Mine}}: "1" }
                environment: { POSTGRES_PASSWORD_FILE: /run/db-secret/password }
                volumes:
                  - { type: volume, source: data, target: /var/lib/postgresql, volume: { subpath: postgres } }
                  - { type: volume, source: data, target: /run/db-secret, volume: { subpath: db-secret } }
              app:
                image: {{VolumeCopies.ImageRef}}
                labels: { {{Mine}}: "1", {{VolumeRules.SkipLabel}}: /data/cache }
                command: ["sleep", "900"]
                user: "1000:1000"
                volumes:
                  - { type: volume, source: data, target: /data, volume: { subpath: app } }
                  - { type: volume, source: data, target: /run/db-secret, volume: { subpath: db-secret } }
            volumes:
              data: { name: {{volume}}, external: true }

            """);
        return file;
    }

    private Task<string> ComposeAsync(params string[] args) => DockerAsync(["compose", "-p", Project, "-f", _compose, .. args]);

    private async Task<string> SqlAsync(string sql)
    {
        for (var i = 0; ; i++)
        {
            var (code, text) = await RunAsync("docker", "compose", "-p", Project, "-f", _compose, "exec", "-T", "-u", "postgres", "db", "psql", "-h", "127.0.0.1", "-U", "postgres", "-d", "postgres", "-Atq", "-v", "ON_ERROR_STOP=1", "-c", sql);
            // the server's own start runs a first one that does not listen on TCP: asked over TCP, a good answer is the real server's
            if (code == 0) return text.Trim();
            Assert.True(i < 90, "the database did not answer: " + text);
            await Task.Delay(1000, Ct);
        }
    }

    [Fact(Skip = Why, SkipUnless = nameof(Asked))]
    public async Task A_shared_volume_goes_back_beside_a_running_and_beside_a_stopped_postgres_and_the_database_keeps_its_rows()
    {
        var volume = await VolumeAsync("data");
        await ShellAsync(volume, Fill);
        await ShellAsync(volume, "mkdir -p /vol/app/cache/deep && echo made > /vol/app/cache/one && echo made > /vol/app/cache/deep/two && echo made > /vol/app/cache/.three && chown -R 1000:1000 /vol/app/cache && chmod 700 /vol/app/cache");
        _compose = WriteCompose(volume);
        await ComposeAsync("up", "-d", "--quiet-pull");
        await SqlAsync("create table notes(body text); insert into notes values ('at the backup')");

        // the app's own look at the real engine: the database's folder is found through the subpath
        var shown = await Get<DockerAccess>().ContainersAsync(Ct);
        Assert.True(shown.Ok, shown.Code);
        var plan = await Get<PointDesk>().PlanAsync(Project, null, [.. shown.Value!.Where(c => c.Stack == Project)], Ct);
        Assert.Equal(["postgres"], plan.Keep(volume));
        Assert.Equal(["app/cache", "postgres"], plan.Left(volume).Order(StringComparer.Ordinal));      // the label of the app's service, found on the real engine
        Assert.Contains(volume, plan.Volumes);
        var archive = await ArchiveAsync(volume, "round.tar.gz", plan.Left(volume));
        var full = await ListingAsync(volume, prune: "postgres");
        Assert.Contains("./app/cache/deep/two|", full);
        // what comes back: everything, and the folder that can be made again empty, with its owner and mode
        var before = string.Join('\n', full.Split('\n').Where(l => !l.StartsWith("./app/cache/", StringComparison.Ordinal)));
        Assert.Contains("./app/cache|directory|1000:1000|700|-", before);
        Assert.Contains("./app/postgres/keep.txt|", before);
        async Task<string> FolderAsync() => (await ListingAsync(volume, "./postgres")).Split('\n')[0];       // the database's folder itself: its owner and mode
        var folder = await FolderAsync();

        await ShellAsync(volume, Change);
        await SqlAsync("update notes set body = 'of now'");
        await ComposeAsync("stop", "--timeout", "2", "app");
        Assert.Equal("ok", await MergeAsync(volume, archive));                                          // beside the RUNNING database
        Assert.Equal(before, await ListingAsync(volume, prune: "postgres"));
        Assert.Equal("of now", await SqlAsync("select body from notes"));
        Assert.Equal(folder, await FolderAsync());
        await SqlAsync("insert into notes values ('written after')");

        await ShellAsync(volume, Change);
        await ComposeAsync("down", "--timeout", "30");
        var stopped = await ListingAsync(volume, "./postgres", times: true);
        Assert.Equal("ok", await MergeAsync(volume, archive));                                          // beside the STOPPED database
        Assert.Equal(before, await ListingAsync(volume, prune: "postgres"));
        Assert.Equal(stopped, await ListingAsync(volume, "./postgres", times: true));                   // not one file of it was written
        Assert.StartsWith("./postgres|directory|999:", stopped);
        await ComposeAsync("up", "-d");
        Assert.Equal("of now\nwritten after", await SqlAsync("select body from notes order by body"));
    }

    // ---- 2: every refusal leaves the volume as it was

    [Fact(Skip = Why, SkipUnless = nameof(Asked))]
    public async Task A_put_back_that_is_refused_changes_nothing()
    {
        var volume = await VolumeAsync("refuse");
        await ShellAsync(volume, Fill);
        await ShellAsync(volume, FakeDatabase);
        var good = await ArchiveAsync(volume, "good.tar.gz", ["postgres"]);
        await ShellAsync(volume, Change);
        var bytes = await File.ReadAllBytesAsync(Path.Combine(_backup, "rt", good.Name), Ct);
        await File.WriteAllBytesAsync(Path.Combine(_backup, "rt", "cut.tar.gz"), bytes[..(bytes.Length / 2)], Ct);
        var whole = await ListingAsync(volume, times: true);

        async Task RefusedAsync(string what, int? exit, string file, string sha, params string[] keeps)
        {
            var (code, text) = await MergeExitAsync(volume, file, sha, keeps);
            Assert.True(exit is { } e ? code == e : code != 0, what + " ended with " + code + ": " + text);
            Assert.Equal(whole, await ListingAsync(volume, times: true));
            TestContext.Current.TestOutputHelper!.WriteLine(what + ": refused with exit " + code + ", the volume is unchanged");
        }

        await RefusedAsync("a wrong fingerprint", null, good.Name, new string('0', 64), "postgres");
        await RefusedAsync("an archive that is cut off", null, "cut.tar.gz", Sha(Path.Combine(_backup, "rt", "cut.tar.gz")), "postgres");

        await ShellAsync(volume, "ln -s postgres /vol/database-link");
        whole = await ListingAsync(volume, times: true);
        await RefusedAsync("a database folder that is a link", 4, good.Name, good.Sha, "database-link");
        await RefusedAsync("a database folder behind a link", 4, good.Name, good.Sha, "database-link/18");

        await ShellAsync(volume, "rm /vol/database-link && mkdir /vol/other && echo 18 > /vol/other/PG_VERSION");
        whole = await ListingAsync(volume, times: true);
        await RefusedAsync("database files outside the database's folder", 5, good.Name, good.Sha, "postgres");
        await ShellAsync(volume, "rm -r /vol/other");
        whole = await ListingAsync(volume, times: true);
        await RefusedAsync("database files when the folder is named wrong", 5, good.Name, good.Sha, "somewhere-else");

        // a database that moved to another folder of the volume: refused while only the old one is named, done when both are, and neither folder is touched
        await ShellAsync(volume, "mkdir -p /vol/pg18/docker && echo 18 > /vol/pg18/docker/PG_VERSION && echo rows > /vol/pg18/docker/base");
        whole = await ListingAsync(volume, times: true);
        await RefusedAsync("a database that moved, only its old folder named", 5, good.Name, good.Sha, "postgres");
        var old = await ListingAsync(volume, "./postgres", times: true);
        var moved = await ListingAsync(volume, "./pg18", times: true);
        var both = await MergeExitAsync(volume, good.Name, good.Sha, "pg18", "postgres");
        Assert.True(both.Code == 0, "both folders named ended with " + both.Code + ": " + both.Text);
        Assert.Equal(old, await ListingAsync(volume, "./postgres", times: true));
        Assert.Equal(moved, await ListingAsync(volume, "./pg18", times: true));
    }

    // ---- 3: a database folder that is not there

    [Fact(Skip = Why, SkipUnless = nameof(Asked))]
    public async Task A_database_folder_that_is_missing_is_made_empty_with_its_owner_and_mode()
    {
        var source = await VolumeAsync("source");
        await ShellAsync(source, Fill);
        await ShellAsync(source, FakeDatabase);
        await ShellAsync(source, "chmod 710 /vol/postgres");
        var archive = await ArchiveAsync(source, "missing.tar.gz", ["postgres"]);
        var empty = await VolumeAsync("empty");

        Assert.Equal("ok", await MergeAsync(empty, archive));
        Assert.Equal(await ListingAsync(source, prune: "postgres"), await ListingAsync(empty, prune: "postgres"));
        Assert.Equal("./postgres|directory|999:999|710|-", (await ListingAsync(empty, "./postgres")).Trim());

        // and into a volume that does not exist, the app's own way of a whole unpack: the same files, owners and modes, links too
        var made = Project + "-made";
        _volumes.Add(made);
        Assert.Equal("ok", await Get<VolumeCopies>().RestoreArchiveAsync(made, new Dictionary<string, string> { [Mine] = "1" }, Path.Combine(_backup, "rt"), archive.Name, archive.Sha, Ct));
        Assert.Equal(await ListingAsync(empty), await ListingAsync(made));
    }

    // ---- 4: an unpack that fails half way

    [Fact(Skip = Why, SkipUnless = nameof(Asked))]
    public async Task An_unpack_that_runs_out_of_room_leaves_the_database_alone_and_the_way_back_repairs_the_rest()
    {
        var volume = await VolumeAsync("small", "--driver", "local", "--opt", "type=tmpfs", "--opt", "device=tmpfs", "--opt", "o=size=6m");
        var holder = Project + "-holder";                                                     // a tmpfs volume keeps its files only while something mounts it
        await DockerAsync("run", "-d", "--name", holder, "--label", Mine + "=1", "--network", "none", "-v", volume + ":/vol", VolumeCopies.ImageRef, "sleep", "900");
        _containers.Add(holder);
        await ShellAsync(volume, Fill);
        await ShellAsync(volume, FakeDatabase);
        var now = await ArchiveAsync(volume, "point.tar.gz", ["postgres"]);                   // the point taken before
        var state = await ListingAsync(volume, prune: "postgres");
        var database = await ListingAsync(volume, "./postgres", times: true);
        var big = await VolumeAsync("big");
        await ShellAsync(big, Fill);
        await ShellAsync(big, FakeDatabase);
        await ShellAsync(big, "dd if=/dev/urandom of=/vol/app/big bs=1M count=12 2>/dev/null");
        var tooBig = await ArchiveAsync(big, "big.tar.gz", ["postgres"]);

        Assert.Equal("restore_failed", await MergeAsync(volume, tooBig));
        var half = await ListingAsync(volume, prune: "postgres");
        TestContext.Current.TestOutputHelper!.WriteLine("after the failed unpack (the app's part is not the old and not the new state):\n" + half);
        Assert.NotEqual(state, half);
        Assert.Equal(database, await ListingAsync(volume, "./postgres", times: true));

        Assert.Equal("ok", await MergeAsync(volume, now));                                    // the way back
        Assert.Equal(state, await ListingAsync(volume, prune: "postgres"));
        Assert.Equal(database, await ListingAsync(volume, "./postgres", times: true));
    }

    // ---- 5: the listing of the test restore

    [Fact(Skip = Why, SkipUnless = nameof(Asked))]
    public async Task The_test_restore_fails_an_empty_archive_only_when_the_live_volume_holds_files()
    {
        var full = await VolumeAsync("full");
        await ShellAsync(full, Fill);
        await ShellAsync(full, FakeDatabase);
        var withFiles = await ArchiveAsync(full, "full.tar.gz", ["postgres"]);
        var bare = await VolumeAsync("bare");
        await ShellAsync(bare, "mkdir /vol/app /vol/db-secret");
        await ShellAsync(bare, FakeDatabase);
        var without = await ArchiveAsync(bare, "bare.tar.gz", ["postgres"]);

        var made = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
        async Task<int> ListAsync(string live, string file) => (await RunAsync("docker", "run", "--rm", "--label", Mine + "=1", "--network", "none", "--read-only", "--security-opt", "no-new-privileges",
            "--mount", "type=bind,source=" + Path.Combine(_backup, "rt") + ",target=/t,readonly", "--mount", "type=volume,source=" + live + ",target=/live,readonly,volume-nocopy",
            VolumeCopies.ImageRef, "sh", "-c", BackupTestDesk.RestScript, file, made, "postgres")).Code;

        Assert.Equal(0, await ListAsync(full, withFiles.Name));
        Assert.Equal(0, await ListAsync(bare, without.Name));                                  // only the database's files are there: they are its dump's
        await Task.Delay(1100, Ct);
        await ShellAsync(bare, "echo now > /vol/app/file");
        Assert.Equal(0, await ListAsync(bare, without.Name));                                  // written after the set was made: no fault of the set
        await ShellAsync(bare, "touch -d '2020-01-01 00:00:00' /vol/app/file");
        Assert.Equal(5, await ListAsync(bare, without.Name));                                  // older than the set, and the set holds no file: it is missing
    }
}
