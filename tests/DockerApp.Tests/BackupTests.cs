using DockerApp.Copies;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Service;
using Base.Web.Backup;
using DockerApp.Backup;
using DockerApp.Machine;
using DockerApp.Stacks;
using Base.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>
/// The backup of the whole machine (decision 188) on the stand-in engine, the stand-in `docker` and folders of its own: a set holds encrypted files, a manifest and the wrapped key and leaves no plain file; the fingerprints in the manifest fit the plain
/// content; a failing dump leaves no half set; retention runs only after a good set; the recovery key is shown once and wraps the backup key; the test restore finds a changed file; one run at a time. Needs the test database (BASE_TEST_DB).
/// </summary>
public class BackupTests
{
    private const string Secret = "TOPSECRET-in-the-env";
    private const string PgHeader = "PGDMP-made-up-header 17.5 (Debian 17.5-1.pgdg120+1) 17.5 (Debian 17.5-1.pgdg120+1) table data";

    private sealed class Rig : IAsyncDisposable
    {
        public required AppKit Kit;
        public required FakeEngine Engine;
        public required FakeCompose Compose;
        public required string Backup, Data, Target;
        public required NasDoorTests.NasApp Nas;
        public required NasDoorTests.ManualTime NasTime;
        public string? Second;
        public T Get<T>() where T : notnull => Kit.App.Services.GetRequiredService<T>();
        public BackupDesk Desk => Get<BackupDesk>();
        public string[] Sets() => [.. Directory.GetDirectories(Target).Select(Path.GetFileName).Order(StringComparer.Ordinal)!];
        public string SetDir(string name) => Path.Combine(Target, name);
        public async Task<string> ScalarAsync(string sql) => (await Kit.ScalarAsync(sql))?.ToString() ?? "";

        public async ValueTask DisposeAsync()
        {
            await Kit.DisposeAsync();
            Compose.Dispose();
            await Engine.DisposeAsync();
            try { Directory.Delete(Data, true); Directory.Delete(Backup, true); Directory.Delete(Target, true); if (Second is not null) Directory.Delete(Second, true); } catch (IOException) { }
        }

        public async Task<TOut> CallAsync<TService, TIn, TOut>(string token, TIn input) where TService : Service<TIn, TOut>
        {
            await using var scope = Kit.App.Services.CreateAsyncScope();
            var request = scope.ServiceProvider.GetRequiredService<RequestScope>();
            request.Enter();
            await request.ResolveCallerAsync(token, TestContext.Current.CancellationToken);
            var result = await request.Run(scope.ServiceProvider.GetRequiredService<TService>(), input, TestContext.Current.CancellationToken);
            Assert.True(result.Error is null, result.Error?.Code);
            return result.Value!;
        }

        /// <summary>The newest set's name, after a run.</summary>
        public string Newest() => Sets().Last();

        /// <summary>The folder row of the machine (it takes no set any more): where an older version left sets.</summary>
        public string Local => Path.Combine(Backup, "machine");

        /// <summary>Everything the run left below the backup folder: nothing but the empty folder of the folder target.</summary>
        public string[] BelowBackup() => [.. Directory.GetFileSystemEntries(Backup, "*", SearchOption.AllDirectories).Select(p => Path.GetRelativePath(Backup, p)).Order(StringComparer.Ordinal)];

        /// <summary>The weekly test restore reads the sets of the rows by itself (it does not wake the NAS): a copy of the newest set in the folder, and no NAS row, is what it can read.</summary>
        public async Task LeaveLocalCopyAsync()
        {
            var name = Newest();
            Directory.CreateDirectory(Path.Combine(Local, name));
            foreach (var f in Directory.GetFiles(SetDir(name))) File.Copy(f, Path.Combine(Local, name, Path.GetFileName(f)));
            await Kit.ScalarAsync("delete from backup_targets where source = 'nas'");
        }
    }

    private const string NasPin = "ssh-ed25519 SHA256:ungWv48Bz+pBQUDeXa4iI7ADYaOWF3qctBD/YfIAFa0";

    private sealed class NasLinksStub : INasLinks
    {
        public Task<NasLink?> FindAsync(CancellationToken ct) => Task.FromResult<NasLink?>(new NasLink("https://nas.example.com", "nas-key-throwaway", NasTargets.Scopes));
        public Task<bool> ExistsAsync(CancellationToken ct) => Task.FromResult(true);
    }

    private static async Task<Rig> StartAsync(Action<IDictionary<string, string?>>? config = null, Action<IServiceCollection>? services = null, Func<TargetRow, string?, IMachineTarget>? nasMake = null)
    {
        var nasApp = new NasDoorTests.NasApp { HostKey = NasPin };
        var nasTime = new NasDoorTests.ManualTime();
        var nasDir = Directory.CreateTempSubdirectory("nasfolder").FullName;
        var engine = new FakeEngine();
        var compose = new FakeCompose(engine);
        var data = Directory.CreateTempSubdirectory("backupdata").FullName;
        var backup = Directory.CreateTempSubdirectory("machinebackup").FullName;
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(compose.Cli)!, "exec-out"), PgHeader);
        var kit = await AppKit.StartAsync(background: false, more: b =>
        {
            services?.Invoke(b.Services);
            b.Services.AddSingleton<INasLinks>(new NasLinksStub());
            b.Services.AddSingleton(p => new NasDoor(p.GetRequiredService<INasLinks>(), nasTime, Microsoft.Extensions.Logging.Abstractions.NullLogger<NasDoor>.Instance, nasApp));
            b.Configuration["DOCKER_CLI"] = compose.Cli;
            b.Configuration["DOCKER_SOCKET"] = engine.Path;
            b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
            b.Configuration["BASE_DATA"] = data;
            b.Configuration["DOCKER_BACKUP_DIR"] = backup;
            b.Configuration["DOCKER_BACKUP_HOST_DIR"] = backup;
            var more = new Dictionary<string, string?>();
            config?.Invoke(more);
            foreach (var (k, v) in more) b.Configuration[k] = v;
        });
        var rig = new Rig { Kit = kit, Engine = engine, Compose = compose, Backup = backup, Data = data, Target = nasDir, Nas = nasApp, NasTime = nasTime };
        // one kept stack with a secret in its env
        var store = kit.App.Services.GetRequiredService<StackStore>();
        await using (var tx = await SqlTx.BeginAsync(kit.App.Services.GetRequiredService<Npgsql.NpgsqlDataSource>(), TestContext.Current.CancellationToken))
        {
            var id = await store.CreateAsync(tx, new NewStack("demo", "family"), default);
            await store.AddVersionAsync(tx, id, new NewVersion("services:\n  web:\n    image: registry.example.com/demo/web:1.0\n", "DB_PASSWORD=" + Secret + "\n", "first", "adopt", "test"), default);
            await store.SetCurrentAsync(tx, id, 1, default);
            await tx.CommitAsync(default);
        }
        await rig.Get<BackupStore>().EnsureDefaultTargetAsync(backup, default);              // the folder row: it takes no set
        var nasId = Guid.NewGuid();
        await rig.Get<BackupKeys>().SetTargetPasswordAsync(nasId, "made-up-password-0-0000", default);
        await rig.Kit.ScalarAsync($"insert into backup_targets (id, kind, name, path, host, port, user_name, host_key, source) values ('{nasId}', 'sftp', 'NAS', '/app-backup', '192.0.2.20', 22, 'app-backup', '{NasPin}', 'nas')");
        rig.Get<NasTargets>().Make = nasMake ?? ((_, _) => new FolderMachineTarget("NAS", nasDir));
        return rig;
    }

    private static async Task<byte[]> DecryptAsync(Rig rig, string set, string file)
    {
        var key = (await rig.Get<BackupKeys>().BackupKeyAsync(default))!;
        using var plain = new MemoryStream();
        await EncryptedStream.DecryptAsync(new MemoryStream(await File.ReadAllBytesAsync(Path.Combine(rig.SetDir(set), file))), plain, key, default);
        return plain.ToArray();
    }

    private static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    [Fact]
    public async Task A_set_holds_encrypted_files_a_manifest_and_the_wrapped_key_and_no_plain_file_is_left()
    {
        await using var rig = await StartAsync();
        Assert.True(await rig.Get<BackupKeys>().MakeRecoveryAsync(default));
        var outcome = await rig.Desk.RunAsync("manual");
        Assert.True(outcome.Ok, outcome.Code + " " + outcome.Step);
        var set = Assert.Single(rig.Sets());
        Assert.Equal(outcome.Set, set);
        var files = Directory.GetFiles(rig.SetDir(set)).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray();
        Assert.Contains("manifest.enc", files);
        Assert.Contains("key.wrapped", files);
        Assert.Equal(4, files.Count(f => f!.EndsWith(".enc", StringComparison.Ordinal) && f != "manifest.enc"));      // the dump of demo's database, the volume demo_data, the volume "orphan" that no project owns, the stacks
        // nothing of the content is readable in a file of the set (it is all encrypted), and the wrapped key is not the key
        foreach (var f in Directory.GetFiles(rig.SetDir(set)).Where(f => !f.EndsWith("key.wrapped", StringComparison.Ordinal)))
        {
            var text = Encoding.Latin1.GetString(await File.ReadAllBytesAsync(f));
            Assert.DoesNotContain("PGDMP", text);
            Assert.DoesNotContain(Secret, text);
        }
        // nothing is written on this machine: the backup folder holds only the empty folder of the folder row, which takes no set
        Assert.Equal(["machine"], rig.BelowBackup());
        if (!OperatingSystem.IsWindows()) Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(rig.SetDir(set), "manifest.enc")));
        Assert.Equal("ok", await rig.ScalarAsync("select state from backup_runs"));
        Assert.Equal("1", await rig.ScalarAsync("select targets_ok from backup_runs"));
    }

    [Fact]
    public async Task The_fingerprints_of_the_manifest_fit_the_plain_content_after_it_is_decrypted()
    {
        await using var rig = await StartAsync();
        var outcome = await rig.Desk.RunAsync("daily");
        Assert.True(outcome.Ok, outcome.Code);
        var set = rig.Newest();
        var manifest = BackupRules.ReadManifest(await DecryptAsync(rig, set, "manifest.enc"))!;
        Assert.Equal(set, manifest.Set);
        Assert.Equal("daily", manifest.Kind);
        Assert.Equal(4, manifest.Files.Count);
        foreach (var f in manifest.Files)
        {
            var plain = await DecryptAsync(rig, set, f.File);
            Assert.Equal(f.Size, plain.Length);
            Assert.Equal(f.Sha256, Sha(plain));
        }
        var db = manifest.Files.Single(f => f.Kind == "db_own");
        Assert.Equal(("demo", "db", "postgres"), (db.Stack, db.Part, db.Engine));
        Assert.Contains("PGDMP", Encoding.ASCII.GetString(await DecryptAsync(rig, set, db.File)));
        Assert.Equal(["demo_data", "orphan"], manifest.Files.Where(f => f.Kind == "volume").Select(f => f.Part).Order(StringComparer.Ordinal));
        // the stacks: every version, the env in clear (the set is encrypted)
        var stacks = Encoding.UTF8.GetString(await DecryptAsync(rig, set, manifest.Files.Single(f => f.Kind == "stacks").File));
        Assert.Contains("DB_PASSWORD=" + Secret, stacks);
        Assert.Contains("registry.example.com/demo/web:1.0", stacks);
        // the dump was made inside the database's own container, by the program the app already uses for the points
        Assert.Contains(rig.Compose.Calls(), a => a[0] == "exec" && a[1..4].SequenceEqual(["-u", "postgres", "demo-db-1"]) && a[^1].Contains("pg_dump -Fc"));
    }

    [Fact]
    public async Task The_recovery_key_is_shown_once_and_wraps_the_backup_key_and_a_new_one_wraps_it_again()
    {
        await using var rig = await StartAsync();
        var keys = rig.Get<BackupKeys>();
        Assert.False(await keys.HasRecoveryAsync(default));
        Assert.Null(await keys.PendingRecoveryAsync(default));
        // sets are made without a recovery key, and then carry no wrapped key
        Assert.True((await rig.Desk.RunAsync("manual")).Ok);
        Assert.False(File.Exists(Path.Combine(rig.SetDir(rig.Newest()), "key.wrapped")));
        await Task.Delay(1100, TestContext.Current.CancellationToken);               // the next set's name differs by its second
        Assert.True(await keys.MakeRecoveryAsync(default));
        var shown = await keys.PendingRecoveryAsync(default);
        Assert.NotNull(shown);
        Assert.Equal(52 + 12, shown!.Length);                                         // 52 characters of Base32 in groups of four
        var recovery = RecoveryKey.Parse(shown)!;
        Assert.True((await rig.Desk.RunAsync("manual")).Ok);
        var wrapped = RecoveryKey.FromFile(await File.ReadAllBytesAsync(Path.Combine(rig.SetDir(rig.Newest()), "key.wrapped")), BackupRules.WrapFormat)!;
        var key = (await keys.BackupKeyAsync(default))!;
        Assert.Equal(key, RecoveryKey.Unwrap(wrapped, recovery, BackupRules.WrapFormat));       // the recovery key gives the backup key back
        Assert.Null(RecoveryKey.Unwrap(wrapped, RecoveryKey.New(), BackupRules.WrapFormat));
        // "I saved it": gone for good, but the set still carries its wrapped key
        await keys.AcknowledgeAsync(default);
        Assert.Null(await keys.PendingRecoveryAsync(default));
        Assert.True(await keys.HasRecoveryAsync(default));
        Assert.Equal(0L, Convert.ToInt64(await rig.Kit.ScalarAsync("select count(*) from connection_keys where name = 'machine-backup-recovery'")));
        // a new recovery key: another one, wrapping the same backup key
        await Task.Delay(1100, TestContext.Current.CancellationToken);
        Assert.True(await keys.MakeRecoveryAsync(default));
        var second = RecoveryKey.Parse((await keys.PendingRecoveryAsync(default))!)!;
        Assert.NotEqual(recovery, second);
        Assert.True((await rig.Desk.RunAsync("manual")).Ok);
        var again = RecoveryKey.FromFile(await File.ReadAllBytesAsync(Path.Combine(rig.SetDir(rig.Newest()), "key.wrapped")), BackupRules.WrapFormat)!;
        Assert.Equal(key, RecoveryKey.Unwrap(again, second, BackupRules.WrapFormat));
        Assert.Null(RecoveryKey.Unwrap(again, recovery, BackupRules.WrapFormat));
    }

    [Fact]
    public async Task A_failing_dump_leaves_no_half_set_no_temp_file_no_manifest_and_a_hub_notice()
    {
        await using var rig = await StartAsync();
        rig.Compose.FailExec(1);                                                      // the dump of demo's database
        var outcome = await rig.Desk.RunAsync("daily");
        Assert.False(outcome.Ok);
        Assert.Equal(("dump_failed", "dumps"), (outcome.Code, outcome.Step));
        Assert.Empty(rig.Sets());                                                      // not even the folder of the set is left
        Assert.Equal(["machine"], rig.BelowBackup());
        Assert.Equal("failed", await rig.ScalarAsync("select state from backup_runs"));
        Assert.Equal("dumps", await rig.ScalarAsync("select step from backup_runs"));
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from hub_messages where kind = 'backup_failed'"));
        Assert.Equal("mb_dump_failed", await rig.ScalarAsync("select outcome from job_runs where kind = 'machine-backup'"));
    }

    [Fact]
    public async Task An_incomplete_set_is_removed_at_the_next_run_and_retention_runs_only_after_a_good_set()
    {
        await using var rig = await StartAsync();
        // five old complete sets (long past their days) and one incomplete one that an earlier run left
        string[] old = ["set-20260101-033000-daily", "set-20260102-033000-daily", "set-20260103-033000-daily", "set-20260104-033000-daily", "set-20260105-033000-daily"];
        foreach (var name in old) { Directory.CreateDirectory(rig.SetDir(name)); File.WriteAllText(Path.Combine(rig.SetDir(name), "manifest.enc"), "x"); }
        Directory.CreateDirectory(rig.SetDir("set-20261201-033000-daily")); File.WriteAllText(Path.Combine(rig.SetDir("set-20261201-033000-daily"), "001-db.enc"), "x");

        rig.Compose.FailExec(1);
        Assert.False((await rig.Desk.RunAsync("daily")).Ok);
        // a failed run removed the incomplete set (it has no manifest) but kept every complete set: retention did not run
        Assert.Equal(old, rig.Sets());

        Assert.True((await rig.Desk.RunAsync("daily")).Ok);
        // the new set and the two newest old ones stay (the newest three are always kept); the rest was over its 30 days
        var left = rig.Sets();
        Assert.Equal(3, left.Length);
        Assert.Contains(old[^1], left);
        Assert.Contains(old[^2], left);
        Assert.DoesNotContain(old[0], left);
    }

    [Fact]
    public async Task One_run_at_a_time_a_second_start_is_refused_busy()
    {
        await using var rig = await StartAsync();
        Assert.True(rig.Desk.TryStart("manual", DockerApp.Backup.BackupDesk.Scheduled, out var first));
        Assert.True(rig.Desk.Busy);
        Assert.False(rig.Desk.TryStart("manual", DockerApp.Backup.BackupDesk.Scheduled, out var second));
        Assert.Equal("busy", (await second).Code);
        Assert.True((await first).Ok);
        Assert.False(rig.Desk.Busy);
        Assert.Single(rig.Sets());
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from backup_runs"));
    }

    [Fact]
    public async Task The_start_of_a_person_answers_when_the_run_has_its_row_and_the_row_ends_before_its_job()
    {
        await using var rig = await StartAsync();
        var admin = await rig.Kit.AddPersonAsync("Test Admin", "admin");
        // the database notes how the run's row stands at the moment its job ends: a page that follows the job reads itself again then
        await rig.ScalarAsync("create table probe (state text)");
        await rig.ScalarAsync("create function probe_end() returns trigger language plpgsql as $$ begin if new.state <> 'running' then insert into probe select state from backup_runs where job_run = new.id; end if; return new; end $$");
        await rig.ScalarAsync("create trigger probe_end after update on job_runs for each row execute function probe_end()");
        await rig.CallAsync<RunMachineBackup, None, BackupStarted>(admin.Token, default);
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from backup_runs where job_run is not null"));
        await rig.Desk.Idle;
        Assert.Equal("ok", await rig.ScalarAsync("select string_agg(distinct state, ',') from probe"));
        var html = await (await rig.Kit.Client.SendAsync(rig.Kit.Get("/backup", admin.Token), TestContext.Current.CancellationToken)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("Größe (verschlüsselt)", html);
    }

    [Fact]
    public async Task The_test_restore_checks_a_stack_with_throw_away_helpers_and_finds_a_changed_file()
    {
        await using var rig = await StartAsync();
        var tests = rig.Get<BackupTestDesk>();
        Assert.Equal("none", (await tests.RunAsync(default))!.State);                  // no set yet: no failure, no notice
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from hub_messages where kind = 'backup_test_failed'"));

        Assert.True((await rig.Desk.RunAsync("daily")).Ok);
        await rig.LeaveLocalCopyAsync();
        rig.Engine.Made.Clear();
        var good = (await tests.RunAsync(default))!;
        Assert.True(good.State == "ok", good.Detail);
        Assert.Equal("demo", good.Stack);
        Assert.Contains("tables restored (postgres 17)", good.Detail);                  // the server of the dump's own major version
        Assert.Equal(new[] { "postgres:17", VolumeCopies.ImageRef }.Order(StringComparer.Ordinal).ToArray(), rig.Engine.Made.Select(h => h.Image).Order(StringComparer.Ordinal).ToArray());
        Assert.All(rig.Engine.Made, h => { Assert.Equal("1", h.Labels!["docker-app.test-restore"]); Assert.True(h.NoNetwork); });
        Assert.Contains(rig.Engine.Made, h => h.Cmd[2].Contains("pg_restore --create"));
        Assert.Contains(rig.Engine.Made, h => h.Cmd[2].Contains("tar tzf"));
        Assert.Contains(rig.Engine.Requests(), r => r.StartsWith("DELETE") && r.Contains("/containers/"));      // every helper is removed again
        Assert.Empty(Directory.GetFileSystemEntries(TempRoot(rig)));

        // a file that was changed on the target: its tag no longer fits
        var set = rig.Newest();
        var manifest = BackupRules.ReadManifest(await DecryptAsync(rig, set, "manifest.enc"))!;
        var dump = Path.Combine(rig.Local, set, manifest.Files.Single(f => f.Kind == "db_own").File);
        var original = await File.ReadAllBytesAsync(dump);
        var broken = (byte[])original.Clone();
        broken[^3] ^= 0x55;
        await File.WriteAllBytesAsync(dump, broken);
        await rig.Get<BackupStore>().SetStateAsync(BackupTestDesk.StackKey, BackupRules.LooseStack, default);      // the round robin is at "demo" again (the dump's stack)
        var corrupt = (await tests.RunAsync(default))!;
        Assert.Equal("failed", corrupt.State);
        Assert.StartsWith("corrupt ", corrupt.Detail);

        // a file that was replaced by another one, encrypted with the right key: the tag fits, the fingerprint does not
        var key = (await rig.Get<BackupKeys>().BackupKeyAsync(default))!;
        await using (var other = new FileStream(dump, FileMode.Create))
            await EncryptedStream.EncryptAsync(new MemoryStream(Encoding.ASCII.GetBytes("a different dump")), other, key, default);
        await rig.Get<BackupStore>().SetStateAsync(BackupTestDesk.StackKey, BackupRules.LooseStack, default);
        var changed = (await tests.RunAsync(default))!;
        Assert.Equal("failed", changed.State);
        Assert.StartsWith("sha_mismatch ", changed.Detail);
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from hub_messages where kind = 'backup_test_failed'"));      // a second one while the first still waits is the same notice (its dedupe key)
        Assert.Equal("4", await rig.ScalarAsync("select count(*) from backup_tests"));
    }

    [Fact]
    public async Task The_page_the_tools_and_the_poll_door_show_the_backup_and_no_key()
    {
        await using var rig = await StartAsync();
        var admin = await rig.Kit.AddPersonAsync("Test Admin", "admin");
        Assert.True((await rig.Desk.RunAsync("manual")).Ok);
        Assert.True(await rig.Get<BackupKeys>().MakeRecoveryAsync(default));
        var shown = (await rig.Get<BackupKeys>().PendingRecoveryAsync(default))!;
        var html = await (await rig.Kit.Client.SendAsync(rig.Kit.Get("/backup", admin.Token), TestContext.Current.CancellationToken)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains(shown, html);                                                  // the recovery key is on the page until "I saved it"
        Assert.Contains("name=\"act\"", html);
        // "I saved it" hides it for good
        var ack = await rig.Kit.Client.SendAsync(rig.Kit.Post("/backup", admin.Token, ("act", "ack")), TestContext.Current.CancellationToken);
        Assert.True((int)ack.StatusCode is >= 200 and < 400, ack.StatusCode.ToString());
        var later = await (await rig.Kit.Client.SendAsync(rig.Kit.Get("/backup", admin.Token), TestContext.Current.CancellationToken)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain(shown, later);
        // the page is for whoever may change settings only
        var viewer = await rig.Kit.AddPersonAsync("Test Viewer", "viewer");
        Assert.NotEqual(HttpStatusCode.OK, (await rig.Kit.Client.SendAsync(rig.Kit.Get("/backup", viewer.Token), TestContext.Current.CancellationToken)).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await rig.Kit.Client.SendAsync(rig.Kit.Get("/api/backup/job/1", viewer.Token), TestContext.Current.CancellationToken)).StatusCode);
        // the poll door answers the events of the run for the administrator
        var job = await rig.ScalarAsync("select job_run from backup_runs");
        var poll = await rig.Kit.Client.SendAsync(rig.Kit.Get("/api/backup/job/" + job + "?since=0&wait=0", admin.Token), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, poll.StatusCode);
        Assert.Contains("\"ok\"", await poll.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        // the read tool: sets and the last test, never a key
        var read = await rig.CallAsync<ReadMachineBackup, None, BackupView>(admin.Token, default);
        Assert.Equal("ok", read.Sets.First().State);
        Assert.True(read.RecoveryMade);
        Assert.DoesNotContain(shown, System.Text.Json.JsonSerializer.Serialize(read));
    }

    [Fact]
    public async Task A_person_with_the_recovery_key_opens_a_set_on_a_machine_with_nothing_else()
    {
        await using var rig = await StartAsync();
        var keys = rig.Get<BackupKeys>();
        Assert.True(await keys.MakeRecoveryAsync(default));
        var recovery = (await keys.PendingRecoveryAsync(default))!;
        Assert.True((await rig.Desk.RunAsync("manual")).Ok);
        var set = rig.SetDir(rig.Newest());
        var outFolder = Directory.CreateTempSubdirectory("backupopen").FullName;
        try
        {
            // the wrong key opens nothing and writes nothing
            var wrong = await BackupOpen.RunAsync(set, outFolder, new StringReader(RecoveryKey.Format(RecoveryKey.New())), new StringWriter(), new StringWriter(), default);
            Assert.Equal(3, wrong);
            Assert.Empty(Directory.GetFiles(outFolder));
            var listed = new StringWriter();
            Assert.Equal(0, await BackupOpen.RunAsync(set, outFolder, new StringReader(recovery.ToLowerInvariant().Replace("-", " ") + "\n"), listed, new StringWriter(), default));       // case, dashes and spaces do not matter
            var names = Directory.GetFiles(outFolder).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray();
            Assert.Equal(4, names.Length);
            Assert.Contains(names, n => n!.EndsWith(".dump", StringComparison.Ordinal));
            Assert.Contains(names, n => n!.EndsWith(".tar.gz", StringComparison.Ordinal));
            Assert.Contains(Secret, await File.ReadAllTextAsync(Path.Combine(outFolder, names.Single(n => n!.EndsWith(".json", StringComparison.Ordinal))!), TestContext.Current.CancellationToken));
            Assert.StartsWith("PGDMP", await File.ReadAllTextAsync(Path.Combine(outFolder, names.Single(n => n!.EndsWith(".dump", StringComparison.Ordinal))!), TestContext.Current.CancellationToken));
            Assert.DoesNotContain(recovery, listed.ToString());
            // a damaged file is found
            var file = Directory.GetFiles(set, "001-*").Single();
            var bytes = await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken);
            bytes[^2] ^= 0x33;
            await File.WriteAllBytesAsync(file, bytes, TestContext.Current.CancellationToken);
            Assert.Equal(4, await BackupOpen.RunAsync(set, outFolder, new StringReader(recovery), new StringWriter(), new StringWriter(), default));
        }
        finally { Directory.Delete(outFolder, true); }
    }

    [Fact]
    public void The_shared_server_is_found_by_the_host_of_its_connection_never_by_a_stack_name()
    {
        static DockerApp.Machine.ContainerFacts C(string name, string stack, string service, string image) =>
            new("id" + name, name, stack, service, null, null, image, null, "running", true, "none", 0, false, 0, null, [], null);
        var all = new[] { C("julos-db-1", "julos", "db", "postgres:18"), C("db-web-1", "db", "web", "nginx:1"), C("demo-db-1", "demo", "db", "postgres:17") };
        Assert.Null(BackupDesk.SharedContainer(all, "julos-db-1") is { } n && n != "julos-db-1" ? n : null);
        Assert.Equal("julos-db-1", BackupDesk.SharedContainer(all.Take(2), "db"));          // the service name "db" fits one postgres container here
        Assert.Null(BackupDesk.SharedContainer(all, "db"));                                  // two postgres containers have the service "db": nothing is guessed
        Assert.Null(BackupDesk.SharedContainer(all, null));
    }

    [Fact]
    public void The_rules_name_sets_pick_the_next_stack_read_the_dump_version_and_keep_the_clock()
    {
        var time = new DateTimeOffset(2026, 12, 16, 3, 30, 5, TimeSpan.Zero);
        var name = BackupRules.SetName(time, "daily");
        Assert.Equal("set-20261216-033005-daily", name);
        Assert.Equal((time, "daily"), BackupRules.ParseSet(name));
        Assert.Null(BackupRules.ParseSet("set-20261216-033005-weekly"));
        Assert.Null(BackupRules.ParseSet("../set-20261216-033005-daily"));
        Assert.True(FolderTarget.IsSafeName(BackupRules.FileName(7, "volume", "pages", "pages_data.v2")));
        Assert.True(FolderTarget.IsSafeName(BackupRules.FileName(8, "db_shared", "db", "we ird/na..me;x")));
        // round robin over the stacks, stored last one
        Assert.Equal("a", BackupRules.NextStack(["b", "a", "c"], null));
        Assert.Equal("b", BackupRules.NextStack(["b", "a", "c"], "a"));
        Assert.Equal("a", BackupRules.NextStack(["b", "a", "c"], "c"));
        Assert.Equal("c", BackupRules.NextStack(["b", "a", "c"], "b"));
        Assert.Null(BackupRules.NextStack([], "a"));
        // the server version in the header of a dump
        Assert.Equal(17, BackupRules.DumpMajor(Encoding.ASCII.GetBytes(PgHeader)));
        Assert.Equal(18, BackupRules.DumpMajor(Encoding.ASCII.GetBytes("xx 18.1 (Debian 18.1-1) yy")));
        Assert.Null(BackupRules.DumpMajor(Encoding.ASCII.GetBytes("DUMP-1")));
        Assert.Equal("18", BackupRules.PostgresTag(null));
        Assert.Equal("16", BackupRules.PostgresTag(16));
        // the clock: 03:30 in the zone, the last and the next due moment
        var berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
        Assert.Equal(new TimeOnly(3, 30), BackupRules.At(null));
        Assert.Equal(new TimeOnly(4, 5), BackupRules.At("04:05"));
        Assert.Equal(new TimeOnly(3, 30), BackupRules.At("25:99"));
        var at = new TimeOnly(3, 30);
        var now = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);                    // 11:00 in Berlin
        Assert.Equal(new DateTimeOffset(2026, 12, 16, 2, 30, 0, TimeSpan.Zero), BackupRules.LastDue(now, berlin, at));
        Assert.Equal(new DateTimeOffset(2026, 12, 17, 2, 30, 0, TimeSpan.Zero), BackupRules.NextDue(now, berlin, at));
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 2, 30, 0, TimeSpan.Zero), BackupRules.LastDue(new DateTimeOffset(2026, 12, 16, 1, 0, 0, TimeSpan.Zero), berlin, at));
    }

    // ---- the review fixes

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static string TempRoot(Rig rig) => Path.Combine(rig.Backup, BackupDesk.TempFolder);

    [Fact]
    public async Task What_a_kill_left_in_the_temp_folder_is_swept_at_the_start_at_every_run_and_every_test_but_not_what_is_really_going()
    {
        await using var rig = await StartAsync();
        var root = TempRoot(rig);
        void Leave(string name) { Directory.CreateDirectory(Path.Combine(root, name)); File.WriteAllText(Path.Combine(root, name, "d001.plain"), "PLAIN"); }
        // the start of the app
        Leave("deadrun");
        File.WriteAllText(Path.Combine(root, "stray.plain"), "PLAIN");
        await rig.Get<BackupClock>().SettleAsync();
        Assert.Empty(Directory.GetFileSystemEntries(root));
        // a run
        Leave("deadrun2");
        Assert.True((await rig.Desk.RunAsync("manual")).Ok);
        Assert.Empty(Directory.GetFileSystemEntries(root));
        // a test restore
        await rig.LeaveLocalCopyAsync();
        Leave("deadtest");
        Assert.Equal("ok", (await rig.Get<BackupTestDesk>().RunAsync(default))!.State);
        Assert.Empty(Directory.GetFileSystemEntries(root));
        // work that really goes on here is left alone
        var temps = rig.Get<BackupTemp>();
        using (temps.Begin("live")) { Leave("live"); Leave("dead"); Assert.Equal(1, temps.Sweep()); Assert.True(Directory.Exists(Path.Combine(root, "live"))); }
        Assert.Equal(1, temps.Sweep());
        Assert.Empty(Directory.GetFileSystemEntries(root));
    }

    [Fact]
    public async Task A_fault_in_the_retention_never_deletes_the_good_set()
    {
        if (OperatingSystem.IsWindows() || Environment.UserName == "root") return;
        await using var rig = await StartAsync();
        var old = rig.SetDir("set-20260101-033000-daily");
        Directory.CreateDirectory(Path.Combine(old, "locked"));
        File.WriteAllText(Path.Combine(old, "manifest.enc"), "x");
        File.WriteAllText(Path.Combine(old, "locked", "f"), "x");
        string[] more = ["set-20260102-033000-daily", "set-20260103-033000-daily", "set-20260104-033000-daily"];
        foreach (var name in more) { Directory.CreateDirectory(rig.SetDir(name)); File.WriteAllText(Path.Combine(rig.SetDir(name), "manifest.enc"), "x"); }
        File.SetUnixFileMode(Path.Combine(old, "locked"), UnixFileMode.UserRead | UnixFileMode.UserExecute);       // the old set cannot be removed
        try
        {
            var outcome = await rig.Desk.RunAsync("manual");
            Assert.True(outcome.Ok, outcome.Code);
            Assert.True(File.Exists(Path.Combine(rig.SetDir(outcome.Set!), "manifest.enc")));      // the new set stays, complete
            Assert.Equal("ok", await rig.ScalarAsync("select state from backup_runs"));
            Assert.Equal("0", await rig.ScalarAsync("select count(*) from hub_messages where kind = 'backup_failed'"));
        }
        finally { File.SetUnixFileMode(Path.Combine(old, "locked"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
    }

    [Fact]
    public async Task Any_fault_ends_the_run_as_failed_with_its_step_and_cleans_up()
    {
        await using var rig = await StartAsync();
        // a stored backup key that is no Base64: opening it throws a FormatException, which no filter of the run named
        var db = rig.Get<Npgsql.NpgsqlDataSource>();
        var id = Ids.New();
        await db.ExecAsync("insert into connection_keys (name, id, sealed) values ('machine-backup', $1, $2)", default, id, rig.Get<SecretBox>().Encrypt("***not base64***", id));
        var outcome = await rig.Desk.RunAsync("manual");
        Assert.False(outcome.Ok);
        Assert.Equal("failed", outcome.Code);
        Assert.Equal("failed", await rig.ScalarAsync("select state from backup_runs"));           // never left at "running"
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from hub_messages where kind = 'backup_failed'"));
        Assert.Empty(rig.Sets());
        Assert.Equal(["machine"], rig.BelowBackup());
        Assert.False(rig.Desk.Busy);
    }

    [Fact]
    public async Task A_test_restore_gives_each_helper_only_its_own_input_limits_and_a_throw_away_volume_and_never_writes_the_stacks_file()
    {
        await using var rig = await StartAsync();
        Assert.True((await rig.Desk.RunAsync("daily")).Ok);
        await rig.LeaveLocalCopyAsync();
        rig.Engine.Made.Clear();
        var result = (await rig.Get<BackupTestDesk>().RunAsync(default))!;
        Assert.True(result.State == "ok", result.Detail);
        var views = rig.Engine.Views.ToList();
        Assert.NotEmpty(views);
        foreach (var v in views.Where(v => v.Target is "/t" or "/in"))
        {
            Assert.True(v.ReadOnly);
            Assert.Single(v.Files);                                                            // its own file and nothing else
            Assert.DoesNotContain(v.Files, f => f.Contains("stacks", StringComparison.Ordinal));
        }
        Assert.All(views.Where(v => v.Target == "/out"), v => { Assert.False(v.ReadOnly); Assert.Empty(v.Files); });
        Assert.DoesNotContain(rig.Engine.Made.SelectMany(h => h.Mounts), m => m.Source.TrimEnd('/') == TempRoot(rig) || m.Source.Contains("test-", StringComparison.Ordinal) && m.Target == "/t" && !m.Source.EndsWith("/in", StringComparison.Ordinal));
        var pg = rig.Engine.Made.Single(h => h.Image.StartsWith("postgres:", StringComparison.Ordinal));
        Assert.Equal(1L << 30, pg.Memory);
        Assert.Equal(512, pg.Pids);
        Assert.All(pg.Tmpfs!, t => Assert.True(t.Size > 0));                                   // no tmpfs without a size
        var data = pg.Mounts.Single(m => m.Target == "/pgdata");
        Assert.Equal("volume", data.Type);
        Assert.StartsWith("dockerapp-restoretest-", data.Source);
        Assert.False(rig.Engine.HasVolume(data.Source));                                       // the throw-away volume is gone again
        Assert.Contains(rig.Engine.Requests(), r => r.StartsWith("POST") && r.Contains("/volumes/create"));
        Assert.Empty(Directory.GetFileSystemEntries(TempRoot(rig)));
    }

    [Fact]
    public async Task A_dump_that_does_not_restore_is_stored_with_the_helpers_exit_code_and_nothing_the_program_said()
    {
        await using var rig = await StartAsync();
        Assert.True((await rig.Desk.RunAsync("daily")).Ok);
        await rig.LeaveLocalCopyAsync();
        rig.Engine.HelperFails = true;
        var row = (await rig.Get<BackupTestDesk>().RunAsync(default))!;
        Assert.Equal("failed", row.State);
        Assert.Matches("^restore_failed [A-Za-z0-9._-]+ exit 1$", row.Detail);
    }

    [Fact]
    public async Task Containers_and_volumes_without_a_project_are_backed_up_and_what_cannot_be_is_named_in_the_set_and_on_the_page()
    {
        await using var rig = await StartAsync();
        rig.Engine.AddPlain("hand-pg", "postgres:17");
        rig.Engine.MountsOf["hand-pg"] = [("hand_pgdata", "/var/lib/postgresql/data", null, false)];
        rig.Engine.AddVolume("hand_pgdata");
        rig.Engine.AddVolume("loose_files");
        rig.Engine.AddPlain("hand-mongo", "mongo:7");
        var outcome = await rig.Desk.RunAsync("manual");
        Assert.True(outcome.Ok, outcome.Code + " " + outcome.Step);
        var manifest = BackupRules.ReadManifest(await DecryptAsync(rig, outcome.Set!, "manifest.enc"))!;
        Assert.Contains(manifest.Files, f => f.Kind == "db_own" && f.Stack == BackupRules.LooseStack && f.Part == "hand-pg" && f.Engine == "postgres");
        Assert.Contains(manifest.Files, f => f.Kind == "volume" && f.Stack == BackupRules.LooseStack && f.Part == "loose_files");
        Assert.DoesNotContain(manifest.Files, f => f.Part == "hand_pgdata");                   // a database's data is its dump, not a volume
        Assert.Contains(manifest.Skipped!, s => s.Item == "demo-web-1:/config" && s.Reason == "bind_mount");
        Assert.Contains(manifest.Skipped!, s => s.Item == "hand-mongo" && s.Reason == "no_dump_engine");
        // the same on the page
        var admin = await rig.Kit.AddPersonAsync("Test Admin", "admin");
        var html = await (await rig.Kit.Client.SendAsync(rig.Kit.Get("/backup", admin.Token), TestContext.Current.CancellationToken)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("demo-web-1:/config", html);
        Assert.Contains("Nicht gesichert", html);
    }

    [Fact]
    public async Task A_volume_that_changed_while_it_was_read_is_kept_and_marked_other_failures_still_fail_the_set()
    {
        await using var rig = await StartAsync();
        rig.Compose.RunExit(1);                                                        // tar: "a file changed as we read it"
        var outcome = await rig.Desk.RunAsync("manual");
        Assert.True(outcome.Ok, outcome.Code + " " + outcome.Step);
        var manifest = BackupRules.ReadManifest(await DecryptAsync(rig, outcome.Set!, "manifest.enc"))!;
        var volume = manifest.Files.First(f => f.Kind == "volume");
        Assert.All(manifest.Files.Where(f => f.Kind == "volume"), f => Assert.True(f.ChangedWhileRead));
        Assert.DoesNotContain(manifest.Files, f => f.Kind != "volume" && f.ChangedWhileRead);
        Assert.Contains("changed_while_read", Encoding.UTF8.GetString(BackupRules.WriteManifest(manifest)));
        Assert.Contains(volume.Part, await rig.ScalarAsync("select changed from backup_runs"));
        Assert.Equal(["machine"], rig.BelowBackup());
        // any other exit code of the archive fails the set
        rig.Compose.RunExit(2);
        var failed = await rig.Desk.RunAsync("manual");
        Assert.Equal(("volume_failed", "volumes"), (failed.Code, failed.Step));
    }

    [Fact]
    public async Task A_failed_daily_run_does_not_block_the_retry_which_comes_at_most_every_sixty_minutes_in_the_catch_up_window()
    {
        await using var rig = await StartAsync();
        var db = rig.Get<Npgsql.NpgsqlDataSource>();
        var zones = rig.Get<Zones>();
        var probe = rig.Get<BackupClock>();
        var due = BackupRules.LastDue(DateTimeOffset.UtcNow, zones.Default, probe.At);
        var time = new FixedTime(due.AddMinutes(30));
        var clock = new BackupClock(rig.Desk, rig.Get<BackupTestDesk>(), rig.Get<BackupStore>(), rig.Get<BackupTemp>(), rig.Get<JobRuns>(), zones, rig.Get<IConfiguration>(), time);
        // a daily run that failed five minutes after the due moment
        await db.ExecAsync("insert into backup_runs (id, set_name, kind, started_at, state, error) values ($1, 'set-20200101-000000-daily', 'daily', $2, 'failed', 'dump_failed')", default, Ids.New(), due.AddMinutes(5));
        Assert.DoesNotContain("daily", await clock.TickAsync(default));                        // too soon: 25 minutes since the failed try
        time.Now = due.AddMinutes(70);
        Assert.Contains("daily", await clock.TickAsync(default));                              // an hour since the failed try: tried again
        await rig.Desk.Idle;
        Assert.DoesNotContain("daily", await clock.TickAsync(default));                        // it ended ok: never twice for one due moment
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from backup_runs where state = 'ok'"));
        // a window that is over starts nothing
        time.Now = due.AddHours(7);
        await db.ExecAsync("delete from backup_runs where state = 'ok'", default);
        Assert.DoesNotContain("daily", await clock.TickAsync(default));
    }

    [Fact]
    public async Task A_daily_run_that_ended_with_backup_space_is_not_retried_but_a_dump_failure_still_is()
    {
        await using var rig = await StartAsync();
        var db = rig.Get<Npgsql.NpgsqlDataSource>();
        var zones = rig.Get<Zones>();
        var due = BackupRules.LastDue(DateTimeOffset.UtcNow, zones.Default, rig.Get<BackupClock>().At);
        var time = new FixedTime(due.AddMinutes(70));
        var clock = new BackupClock(rig.Desk, rig.Get<BackupTestDesk>(), rig.Get<BackupStore>(), rig.Get<BackupTemp>(), rig.Get<JobRuns>(), zones, rig.Get<IConfiguration>(), time);
        await db.ExecAsync("insert into backup_runs (id, set_name, kind, started_at, state, error) values ($1, 'set-20200101-000000-daily', 'daily', $2, 'failed', 'backup_space')", default, Ids.New(), due.AddMinutes(5));
        Assert.DoesNotContain("daily", await clock.TickAsync(default));                        // 65 minutes since a try with no room: not tried again
        time.Now = due.AddMinutes(200);
        Assert.DoesNotContain("daily", await clock.TickAsync(default));                        // nor later in the window
        await db.ExecAsync("update backup_runs set error = 'dump_failed'", default);
        time.Now = due.AddMinutes(70);
        Assert.Contains("daily", await clock.TickAsync(default));                              // any other failure keeps the hourly retry
        await rig.Desk.Idle;
    }

    [Fact]
    public async Task A_retry_is_not_started_while_the_NAS_refuses_for_its_hours_as_the_set_goes_to_the_NAS_only()
    {
        await using var rig = await StartAsync();
        var db = rig.Get<Npgsql.NpgsqlDataSource>();
        var zones = rig.Get<Zones>();
        var due = BackupRules.LastDue(DateTimeOffset.UtcNow, zones.Default, rig.Get<BackupClock>().At);
        var time = new FixedTime(due.AddMinutes(70));
        var clock = new BackupClock(rig.Desk, rig.Get<BackupTestDesk>(), rig.Get<BackupStore>(), rig.Get<BackupTemp>(), rig.Get<JobRuns>(), zones, rig.Get<IConfiguration>(), time);
        Assert.NotNull(await rig.Get<BackupStore>().NasTargetAsync(default));
        await db.ExecAsync("insert into backup_runs (id, set_name, kind, started_at, state, error) values ($1, 'set-20200101-000000-daily', 'daily', $2, 'failed', 'target_failed')", default, Ids.New(), due.AddMinutes(5));
        await db.ExecAsync("update backup_targets set last_code = 'nas_quiet_hours' where source = 'nas'", default);
        Assert.DoesNotContain("daily", await clock.TickAsync(default));                        // the NAS said its hours: no hourly try (and no notice) until the next night
        await db.ExecAsync("update backup_targets set last_code = 'nas_too_soon' where source = 'nas'", default);
        Assert.Contains("daily", await clock.TickAsync(default));                              // a refusal that passes within the hour keeps the retry
        await rig.Desk.Idle;
    }

    [Fact]
    public void Only_the_demo_disk_named_in_DOCKER_DEMO_DISK_takes_a_set_and_no_other_folder_does()
    {
        var folder = new TargetRow(Guid.Empty, "folder", "Second disk", "/tmp/demo-disk", true);
        Assert.True(BackupRules.FolderTakesSet(folder, "/tmp/demo-disk"));
        Assert.True(BackupRules.FolderTakesSet(folder, "/tmp/demo-disk/"));
        Assert.False(BackupRules.FolderTakesSet(folder, null));                                // a real machine sets nothing: no folder takes a set
        Assert.False(BackupRules.FolderTakesSet(folder, ""));
        Assert.False(BackupRules.FolderTakesSet(folder, "/tmp/other"));
        Assert.False(BackupRules.FolderTakesSet(folder, "tmp/demo-disk"));                      // only a full path
        Assert.False(BackupRules.FolderTakesSet(folder with { Kind = "sftp" }, "/tmp/demo-disk"));
    }

    [Fact]
    public void Only_a_retry_after_a_refusal_an_hour_does_not_change_leaves_the_NAS_asleep_and_only_backup_space_stops_the_retry()
    {
        Assert.True(BackupRules.SkipNas(true, "nas_quiet_hours"));
        Assert.True(BackupRules.SkipNas(true, "nas_daily_cap"));
        Assert.False(BackupRules.SkipNas(false, "nas_quiet_hours"));                           // the first try and a person's run always ask
        Assert.False(BackupRules.SkipNas(false, "nas_daily_cap"));
        Assert.False(BackupRules.SkipNas(true, "nas_too_soon"));                               // this one may pass an hour later
        Assert.False(BackupRules.SkipNas(true, "sftp_unreachable"));
        Assert.False(BackupRules.SkipNas(true, null));
        Assert.False(BackupRules.RetryHelps("backup_space"));
        Assert.True(BackupRules.RetryHelps("dump_failed"));
        Assert.True(BackupRules.RetryHelps(null));
    }

    [Theory]
    [InlineData("daily", true, 0)]       // a retry after a refusal: the NAS is not asked
    [InlineData("daily", false, 1)]      // the first try of a due moment asks
    [InlineData("manual", true, 1)]      // a person's run asks
    public async Task A_retry_does_not_wake_a_NAS_that_refused_the_earlier_try_with_quiet_hours(string kind, bool earlierTry, int wakes)
    {
        var (rig, nas, dir, second) = await StartWithNasAsync();
        await using var _ = rig;
        var db = rig.Get<Npgsql.NpgsqlDataSource>();
        await rig.Kit.ScalarAsync("update backup_targets set last_code = 'nas_quiet_hours' where source = 'nas'");
        if (earlierTry) await db.ExecAsync("insert into backup_runs (id, set_name, kind, started_at, state, error) values ($1, 'set-20200101-000000-daily', 'daily', $2, 'failed', 'dump_failed')", default, Ids.New(), DateTimeOffset.UtcNow.AddMinutes(-70));
        var outcome = await rig.Desk.RunAsync(kind);
        Assert.True(outcome.Ok, outcome.Code);                                                  // the other remote target took the set
        Assert.Single(Directory.GetDirectories(second));
        Assert.Equal(wakes, nas.Count("POST /api/nas/v1/leases"));
        Assert.Equal(wakes == 0 ? "nas_quiet_hours" : "", await rig.ScalarAsync("select last_code from backup_targets where source = 'nas'"));
        Assert.Equal(wakes == 0 ? "1" : "0", await rig.ScalarAsync("select targets_bad from backup_runs where state = 'ok'"));
        Assert.Equal(wakes == 0, !Directory.GetDirectories(dir).Any());
    }

    [Fact]
    public async Task The_recovery_key_is_removed_by_I_saved_it_only_after_it_was_shown_and_a_damaged_file_leaves_no_output_under_its_name()
    {
        await using var rig = await StartAsync();
        var keys = rig.Get<BackupKeys>();
        Assert.True(await keys.MakeRecoveryAsync(default));
        Assert.False(await keys.AcknowledgeAsync(default));                                    // never shown: it stays
        var shown = await keys.PendingRecoveryAsync(default);
        Assert.NotNull(shown);
        Assert.True(await keys.AcknowledgeAsync(default));
        Assert.Null(await keys.PendingRecoveryAsync(default));
        Assert.True(await keys.MakeRecoveryAsync(default));                                    // a new key is not shown yet
        Assert.False(await keys.AcknowledgeAsync(default));

        var recovery = (await keys.PendingRecoveryAsync(default))!;
        Assert.True((await rig.Desk.RunAsync("manual")).Ok);
        var set = rig.SetDir(rig.Newest());
        var file = Directory.GetFiles(set, "001-*").Single();
        var bytes = await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken);
        bytes[^2] ^= 0x33;
        await File.WriteAllBytesAsync(file, bytes, TestContext.Current.CancellationToken);
        var outFolder = Directory.CreateTempSubdirectory("backupopen").FullName;
        try
        {
            Assert.Equal(4, await BackupOpen.RunAsync(set, outFolder, new StringReader(recovery), new StringWriter(), new StringWriter(), default));
            Assert.Empty(Directory.GetFileSystemEntries(outFolder));                          // not even a partial file
        }
        finally { Directory.Delete(outFolder, true); }
    }

    /// The clock is read once: a name made again for the assert could fall on the next second and name a set that was never made.
    private static string[] RecentSets(params int[] daysAgo)
    {
        var now = DateTimeOffset.UtcNow;
        return [.. daysAgo.Select(d => BackupRules.SetName(now.AddDays(-d), "daily"))];
    }

    [Fact]
    public async Task A_stopped_stack_is_not_copied_and_is_named_as_not_backed_up()
    {
        await using var rig = await StartAsync();
        rig.Engine.AddVolume("idle_models", "idle", "models");                 // a stack with no running container (models that can be fetched again)
        var outcome = await rig.Desk.RunAsync("manual");
        Assert.True(outcome.Ok, outcome.Code + " " + outcome.Step);
        var manifest = BackupRules.ReadManifest(await DecryptAsync(rig, outcome.Set!, "manifest.enc"))!;
        Assert.DoesNotContain(manifest.Files, f => f.Part == "idle_models");
        Assert.Contains(manifest.Skipped!, s => s.Item == "idle_models" && s.Reason == "stack_stopped");
    }

    // ---- the set goes straight to the remote targets (decision 188, addendum 8)

    [Fact]
    public async Task A_run_writes_nothing_on_this_machine_the_NAS_holds_every_file_with_its_size_and_sha_and_the_helper_gets_no_folder_of_the_backup()
    {
        await using var rig = await StartAsync();
        Assert.True(await rig.Get<BackupKeys>().MakeRecoveryAsync(default));
        rig.Compose.RunOutputs("a-volume-archive-made-up");
        var outcome = await rig.Desk.RunAsync("manual");
        Assert.True(outcome.Ok, outcome.Code + " " + outcome.Step);
        // the folder row is in the table and enabled, and got no set; no .plain, no .enc, no set folder, no temp folder anywhere below the backup folder
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from backup_targets where kind = 'folder' and enabled"));
        Assert.Equal(["machine"], rig.BelowBackup());
        Assert.Empty(Directory.GetFileSystemEntries(rig.Local));
        // the NAS fake holds the set: the manifest, the wrapped key and every file; sizes and fingerprints fit the decrypted plain content
        var set = Assert.Single(rig.Sets());
        Assert.Equal(outcome.Set, set);
        var manifest = BackupRules.ReadManifest(await DecryptAsync(rig, set, "manifest.enc"))!;
        Assert.Equal(4, manifest.Files.Count);
        Assert.Equal(manifest.Files.Count + 2, Directory.GetFiles(rig.SetDir(set)).Length);          // the files, manifest.enc and key.wrapped
        foreach (var f in manifest.Files)
        {
            var plain = await DecryptAsync(rig, set, f.File);
            Assert.Equal(f.Size, plain.Length);
            Assert.Equal(f.Sha256, Sha(plain));
        }
        var volume = manifest.Files.First(f => f.Kind == "volume");
        Assert.Equal("a-volume-archive-made-up", Encoding.UTF8.GetString(await DecryptAsync(rig, set, volume.File)));
        Assert.Equal(Encoding.ASCII.GetByteCount(PgHeader), manifest.Files.Single(f => f.Kind == "db_own").Size);
        Assert.Equal(Directory.GetFiles(rig.SetDir(set)).Where(f => !f.EndsWith("key.wrapped", StringComparison.Ordinal) && !f.EndsWith("manifest.enc", StringComparison.Ordinal)).Sum(f => new FileInfo(f).Length), Convert.ToInt64(await rig.ScalarAsync("select size_bytes from backup_runs")));
        // the archive of a volume is made by a throw-away helper: the volume read only as its one mount, no network, no log driver (it would write the plain bytes into a file of the engine), no folder of the backup
        var runs = rig.Compose.Calls().Where(a => a[0] == "run").ToList();
        Assert.Equal(2, runs.Count);
        foreach (var call in runs)
        {
            var line = string.Join(' ', call);
            Assert.Contains("--rm", call);
            Assert.Contains("--network none", line);
            Assert.Contains("--log-driver none", line);
            Assert.Contains("--read-only", call);
            Assert.Contains(VolumeCopies.ImageRef, call);
            Assert.Single(call, a => a == "--mount");
            Assert.Contains(",readonly", call.Single(a => a.StartsWith("type=volume,", StringComparison.Ordinal)));
            Assert.DoesNotContain(call, a => a.Contains(rig.Backup, StringComparison.Ordinal) || a.StartsWith("type=bind", StringComparison.Ordinal));
            Assert.Equal(["tar", "czf", "-", "-C", "/vol", "."], call[^6..]);
        }
        Assert.Empty(rig.Engine.Made);                                                    // no helper through the engine either: the volume archive goes by the CLI
    }

    [Fact]
    public async Task A_target_that_fails_in_the_middle_of_a_file_is_dropped_its_half_set_is_removed_and_the_other_gets_the_whole_set()
    {
        await using var rig = await StartAsync();
        {
            await AddSecondAsync(rig, dir => new BreakingTarget(dir, 3));         // the third file it is given breaks after its first bytes
            var outcome = await rig.Desk.RunAsync("manual");
            Assert.True(outcome.Ok, outcome.Code + " " + outcome.Step);                    // the NAS took the set
            Assert.Equal("1", await rig.ScalarAsync("select targets_ok from backup_runs"));
            Assert.Equal("1", await rig.ScalarAsync("select targets_bad from backup_runs"));
            Assert.Equal(outcome.Set, Assert.Single(rig.Sets()));
            Assert.True(File.Exists(Path.Combine(rig.SetDir(outcome.Set!), "manifest.enc")));
            Assert.Empty(Directory.GetDirectories(rig.Second!));                          // its half set is gone
            Assert.Equal("1", await rig.ScalarAsync("select count(*) from hub_messages where kind = 'backup_target_failed'"));
            var manifest = BackupRules.ReadManifest(await DecryptAsync(rig, outcome.Set!, "manifest.enc"))!;
            foreach (var f in manifest.Files) Assert.Equal(f.Sha256, Sha(await DecryptAsync(rig, outcome.Set!, f.File)));
            Assert.Equal(["machine"], rig.BelowBackup());
        }
    }

    /// <summary>A remote target whose set breaks in the n-th put after it has read the first bytes of the stream (a connection that drops).</summary>
    private sealed class BreakingTarget(string root, int breakAt, Func<Exception>? fault = null, bool stall = false) : IMachineTarget
    {
        private readonly FolderMachineTarget _inner = new("Second", root);
        public string Name => "Second";
        public Task OpenAsync(CancellationToken ct) => _inner.OpenAsync(ct);
        public Task<IReadOnlyList<string>> ListSetsAsync(CancellationToken ct) => _inner.ListSetsAsync(ct);
        public async Task<IBackupTarget> SetAsync(string set, bool create, CancellationToken ct) => new BreakingSet(await _inner.SetAsync(set, create, ct), breakAt, fault, stall);
        public Task DeleteSetAsync(string set, CancellationToken ct) => _inner.DeleteSetAsync(set, ct);
        public Task<long?> FreeBytesAsync(CancellationToken ct) => _inner.FreeBytesAsync(ct);
        public ValueTask DisposeAsync() => _inner.DisposeAsync();
    }

    private sealed class BreakingSet(IBackupTarget inner, int breakAt, Func<Exception>? fault, bool stall) : IBackupTarget
    {
        private int _puts;
        public string Description => inner.Description;
        public Task OpenAsync(CancellationToken ct) => inner.OpenAsync(ct);
        public Task<IReadOnlyList<BackupTargetFile>> ListAsync(CancellationToken ct) => inner.ListAsync(ct);
        public Task<byte[]?> ReadAsync(string name, CancellationToken ct) => inner.ReadAsync(name, ct);
        public Task<Stream?> OpenReadAsync(string name, CancellationToken ct) => inner.OpenReadAsync(name, ct);
        public Task DeleteAsync(string name, CancellationToken ct) => inner.DeleteAsync(name, ct);
        public ValueTask DisposeAsync() => inner.DisposeAsync();

        public async Task PutAsync(string name, Stream content, CancellationToken ct)
        {
            if (++_puts < breakAt) { await inner.PutAsync(name, content, ct); return; }
            await content.ReadExactlyAsync(new byte[16], ct);
            if (stall) await new TaskCompletionSource().Task;                                  // a connection that hangs: it does not even look at the token
            throw fault?.Invoke() ?? new BackupTargetException("sftp_unreachable", "The connection broke.");
        }
    }

    [Theory]
    [InlineData(2)]       // a streamed file
    [InlineData(5)]       // the manifest, a small file from memory
    public async Task A_target_that_takes_no_step_for_too_long_is_dropped_and_the_run_does_not_hang(int stallAt)
    {
        await using var rig = await StartAsync();
        await AddSecondAsync(rig, dir => new BreakingTarget(dir, stallAt, stall: true));
        rig.Desk.StallLimit = TimeSpan.FromMilliseconds(400);
        var outcome = await rig.Desk.RunAsync("manual").WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        Assert.True(outcome.Ok, outcome.Code + " " + outcome.Step);
        Assert.Equal("1", await rig.ScalarAsync("select targets_ok from backup_runs"));
        Assert.Equal("1", await rig.ScalarAsync("select targets_bad from backup_runs"));
        Assert.True(File.Exists(Path.Combine(rig.SetDir(outcome.Set!), "manifest.enc")));
        Assert.Empty(Directory.GetDirectories(rig.Second!));
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from hub_messages where kind = 'backup_target_failed'"));
        Assert.Contains("keinen Schritt", await rig.ScalarAsync("select body from hub_messages where kind = 'backup_target_failed'"));
    }

    [Theory]
    [InlineData("io")]
    [InlineData("ssh")]
    [InlineData("disposed")]
    public async Task A_target_that_throws_any_other_error_is_dropped_like_one_with_a_code_and_the_other_gets_the_file(string kind)
    {
        await using var rig = await StartAsync();
        Func<Exception> fault = kind switch { "io" => () => new IOException("made up"), "ssh" => () => new InvalidOperationException("made up"), _ => () => new ObjectDisposedException("made up") };
        await AddSecondAsync(rig, dir => new BreakingTarget(dir, 2, fault));
        var outcome = await rig.Desk.RunAsync("manual").WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        Assert.True(outcome.Ok, outcome.Code + " " + outcome.Step);
        Assert.Equal("1", await rig.ScalarAsync("select targets_ok from backup_runs"));
        Assert.Equal("1", await rig.ScalarAsync("select targets_bad from backup_runs"));
        Assert.Equal(outcome.Set, Assert.Single(rig.Sets()));
        Assert.Empty(Directory.GetDirectories(rig.Second!));
        Assert.Contains("nicht annehmen", await rig.ScalarAsync("select body from hub_messages where kind = 'backup_target_failed'"));
        var manifest = BackupRules.ReadManifest(await DecryptAsync(rig, outcome.Set!, "manifest.enc"))!;
        foreach (var f in manifest.Files) Assert.Equal(f.Sha256, Sha(await DecryptAsync(rig, outcome.Set!, f.File)));
    }

    [Fact]
    public async Task A_local_set_is_removed_only_when_every_one_of_its_files_is_on_the_NAS_with_the_same_size()
    {
        await using var rig = await StartAsync();
        var sets = RecentSets(8, 7, 6);
        string same = sets[0], extra = sets[1], other = sets[2];
        void Put(string root, string set, string file, string text) { Directory.CreateDirectory(Path.Combine(root, set)); File.WriteAllText(Path.Combine(root, set, file), text); }
        foreach (var name in sets) { Put(rig.Target, name, "manifest.enc", "m"); Put(rig.Target, name, "001-db.enc", "12345"); Put(rig.Local, name, "manifest.enc", "m"); }
        Put(rig.Local, same, "001-db.enc", "12345");                  // all of it is on the NAS
        Put(rig.Local, extra, "001-db.enc", "12345");
        Put(rig.Local, extra, "002-only-here.enc", "x");              // a file the NAS lacks
        Put(rig.Local, other, "001-db.enc", "123456");                // the same name, another size
        Assert.True((await rig.Desk.RunAsync("daily")).Ok);
        Assert.Equal(new[] { extra, other }.Order(StringComparer.Ordinal), Directory.GetDirectories(rig.Local).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.True(Directory.Exists(rig.SetDir(same)));
    }

    [Fact]
    public async Task A_dump_that_ends_with_an_exit_code_that_is_not_zero_after_its_bytes_went_out_fails_the_run_and_leaves_no_half_set()
    {
        await using var rig = await StartAsync();
        rig.Compose.FailExecLate(1);                                                        // the dump prints its bytes, then exits 1
        var outcome = await rig.Desk.RunAsync("daily");
        Assert.Equal(("dump_failed", "dumps"), (outcome.Code, outcome.Step));
        Assert.Empty(rig.Sets());                                                           // the file that was already on the NAS went with its set
        Assert.Equal(["machine"], rig.BelowBackup());
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from hub_messages where kind = 'backup_failed'"));
        Assert.Equal("failed", await rig.ScalarAsync("select state from backup_runs"));
    }

    [Fact]
    public async Task A_piece_that_may_not_be_empty_and_is_fails_the_run_empty_and_leaves_no_half_set()
    {
        await using var rig = await StartAsync();
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(rig.Compose.Cli)!, "exec-out"), "");
        var outcome = await rig.Desk.RunAsync("daily");
        Assert.Equal(("empty", "dumps"), (outcome.Code, outcome.Step));
        Assert.Empty(rig.Sets());
        Assert.Equal(["machine"], rig.BelowBackup());
    }

    [Fact]
    public async Task A_run_with_only_a_folder_on_this_machine_fails_with_no_target_and_writes_nothing()
    {
        await using var rig = await StartAsync();
        await rig.Kit.ScalarAsync("delete from backup_targets where source = 'nas'");
        var outcome = await rig.Desk.RunAsync("manual");
        Assert.Equal(("no_target", "dumps"), (outcome.Code, outcome.Step));
        Assert.Equal(["machine"], rig.BelowBackup());
        Assert.DoesNotContain(rig.Compose.Calls(), a => a[0] is "exec" or "run");            // nothing was dumped for nobody
    }

    [Fact]
    public async Task A_set_that_an_earlier_version_left_in_a_folder_is_removed_only_when_the_NAS_holds_it_with_its_manifest()
    {
        await using var rig = await StartAsync();
        var sets = RecentSets(5, 4, 3);
        string held = sets[0], lacking = sets[1], halfOnNas = sets[2];
        foreach (var name in sets) { Directory.CreateDirectory(Path.Combine(rig.Local, name)); File.WriteAllText(Path.Combine(rig.Local, name, "manifest.enc"), "x"); }
        Directory.CreateDirectory(rig.SetDir(held)); File.WriteAllText(Path.Combine(rig.SetDir(held), "manifest.enc"), "x");               // the NAS holds it
        Directory.CreateDirectory(rig.SetDir(halfOnNas)); File.WriteAllText(Path.Combine(rig.SetDir(halfOnNas), "001-db.enc"), "x");          // the NAS has only a half of it (no manifest)

        // a run that fails removes nothing local
        rig.Compose.FailExec(1);
        Assert.False((await rig.Desk.RunAsync("daily")).Ok);
        Assert.Equal(sets.Order(StringComparer.Ordinal), Directory.GetDirectories(rig.Local).Select(Path.GetFileName).Order(StringComparer.Ordinal));

        // a good run removes the set the NAS holds, and only that one
        File.Delete(Path.Combine(Path.GetDirectoryName(rig.Compose.Cli)!, "fail-exec-1"));
        Assert.True((await rig.Desk.RunAsync("daily")).Ok);
        Assert.Equal(new[] { lacking, halfOnNas }.Order(StringComparer.Ordinal), Directory.GetDirectories(rig.Local).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.True(File.Exists(Path.Combine(rig.SetDir(held), "manifest.enc")));          // the NAS keeps its own copy
        Assert.Empty(Directory.GetFileSystemEntries(rig.Local, "*.enc", SearchOption.TopDirectoryOnly));
    }

    [Fact]
    public async Task Nothing_local_is_removed_when_the_NAS_did_not_take_part_in_the_run()
    {
        var (rig, nas, dir, second) = await StartWithNasAsync();
        await using var _ = rig;
        var name = RecentSets(3)[0];
        Directory.CreateDirectory(Path.Combine(rig.Local, name)); File.WriteAllText(Path.Combine(rig.Local, name, "manifest.enc"), "x");
        Directory.CreateDirectory(Path.Combine(dir, name)); File.WriteAllText(Path.Combine(dir, name, "manifest.enc"), "x");
        nas.Script = c => c == "POST /api/nas/v1/leases" ? NasDoorTests.NasApp.Refuse(System.Net.HttpStatusCode.Forbidden, "quiet_hours") : null;
        var outcome = await rig.Desk.RunAsync("manual");
        Assert.True(outcome.Ok, outcome.Code);                                              // the second target took the set; the NAS could not be asked
        Assert.Single(Directory.GetDirectories(second));
        Assert.Single(Directory.GetDirectories(rig.Local));                                  // the NAS could not say it holds the set: it stays
    }

    // ---- the test restore of a set that is only on the NAS (decision 206)

    private const string Lease = "POST /api/nas/v1/leases", Release = "DELETE /api/nas/v1/leases/lease-1";

    /// <summary>A NAS that sleeps outside its hours: it takes a lease only with a person's confirmation.</summary>
    private static void Sleeping(NasDoorTests.NasApp nas) =>
        nas.Script = c => c == Lease && !nas.Bodies[^1].Contains("\"confirmed\":true", StringComparison.Ordinal) ? NasDoorTests.NasApp.Refuse(System.Net.HttpStatusCode.Forbidden, "quiet_hours") : null;

    private sealed class HookTarget(IMachineTarget inner, Func<CancellationToken, Task> onList) : IMachineTarget
    {
        public string Name => inner.Name;
        public Task OpenAsync(CancellationToken ct) => inner.OpenAsync(ct);
        public async Task<IReadOnlyList<string>> ListSetsAsync(CancellationToken ct) { await onList(ct); return await inner.ListSetsAsync(ct); }
        public Task<IBackupTarget> SetAsync(string set, bool create, CancellationToken ct) => inner.SetAsync(set, create, ct);
        public Task DeleteSetAsync(string set, CancellationToken ct) => inner.DeleteSetAsync(set, ct);
        public Task<long?> FreeBytesAsync(CancellationToken ct) => inner.FreeBytesAsync(ct);
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }

    [Fact]
    public async Task A_click_on_the_page_wakes_a_sleeping_NAS_and_tests_the_set_that_is_only_there()
    {
        await using var rig = await StartAsync();
        Assert.True((await rig.Desk.RunAsync("daily")).Ok);
        Sleeping(rig.Nas);
        var admin = await rig.Kit.AddPersonAsync("admin", "admin");
        var (asked, released) = (rig.Nas.Count(Lease), rig.Nas.Count(Release));
        await rig.Kit.Client.SendAsync(rig.Kit.Post("/backup", admin.Token, ("act", "test")), TestContext.Current.CancellationToken);
        Assert.Equal("ok", await rig.ScalarAsync("select state from backup_tests"));
        Assert.Equal(asked + 1, rig.Nas.Count(Lease));
        Assert.Equal(released + 1, rig.Nas.Count(Release));
        Assert.Contains(rig.Nas.Bodies, b => b.Contains("\"reason\":\"Test-Wiederherstellung\",\"minutes\":120,\"confirmed\":true", StringComparison.Ordinal) && b.Contains("local:" + admin.Id.ToString("N"), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_a_person_a_NAS_outside_its_hours_is_refused_with_its_code_and_nothing_is_stored_or_told()
    {
        await using var rig = await StartAsync();
        Assert.True((await rig.Desk.RunAsync("daily")).Ok);
        Sleeping(rig.Nas);
        var outcome = await rig.Get<BackupTestDesk>().TryRunAsync(null, default);
        Assert.Null(outcome.Row);
        Assert.Equal("nas_quiet_hours", outcome.Refused);
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from backup_tests"));
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from hub_messages where kind = 'backup_test_failed'"));
        Assert.Null(rig.Get<MachineJobLock>().Holder);
    }

    [Fact]
    public async Task A_local_folder_that_holds_the_newest_set_is_tested_and_the_NAS_is_left_asleep()
    {
        await using var rig = await StartAsync();
        Assert.True((await rig.Desk.RunAsync("daily")).Ok);
        var name = rig.Newest();
        Directory.CreateDirectory(Path.Combine(rig.Local, name));
        foreach (var f in Directory.GetFiles(rig.SetDir(name))) File.Copy(f, Path.Combine(rig.Local, name, Path.GetFileName(f)));
        var asked = rig.Nas.Count(Lease);
        Assert.Equal("ok", (await rig.Get<BackupTestDesk>().RunAsync(default))!.State);
        Assert.Equal(asked, rig.Nas.Count(Lease));
    }

    [Fact]
    public async Task The_NASs_lease_is_released_after_a_failed_test_and_after_a_cancelled_one()
    {
        await using var rig = await StartAsync();
        Assert.True((await rig.Desk.RunAsync("daily")).Ok);
        var tests = rig.Get<BackupTestDesk>();
        var released = rig.Nas.Count(Release);
        rig.Engine.HelperFails = true;
        Assert.Equal("failed", (await tests.RunAsync(default))!.State);
        Assert.Equal(released + 1, rig.Nas.Count(Release));
        rig.Engine.HelperFails = false;

        using var stop = new CancellationTokenSource();
        rig.Get<NasTargets>().Make = (_, _) => new HookTarget(new FolderMachineTarget("NAS", rig.Target), ct => { stop.Cancel(); ct.ThrowIfCancellationRequested(); return Task.CompletedTask; });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tests.RunAsync(stop.Token));
        Assert.Equal(released + 2, rig.Nas.Count(Release));
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from backup_tests"));
        Assert.Null(rig.Get<MachineJobLock>().Holder);
        Assert.False(tests.Busy);
    }

    [Fact]
    public async Task A_lease_that_ends_under_the_test_is_no_failed_test()
    {
        await using var rig = await StartAsync();
        Assert.True((await rig.Desk.RunAsync("daily")).Ok);
        rig.Get<NasTargets>().Make = (_, _) => new HookTarget(new FolderMachineTarget("NAS", rig.Target), async ct =>
        {
            rig.Nas.Script = c => c.EndsWith("/renew", StringComparison.Ordinal) ? NasDoorTests.NasApp.Refuse(System.Net.HttpStatusCode.NotFound, "lease_not_found") : null;
            await rig.NasTime.AdvanceAsync(NasSession.RenewEvery + TimeSpan.FromSeconds(1));
        });
        var outcome = await rig.Get<BackupTestDesk>().TryRunAsync(null, default);
        Assert.Null(outcome.Row);
        Assert.Equal("nas_lease_not_found", outcome.Refused);
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from backup_tests"));
    }

    [Fact]
    public async Task A_test_is_refused_while_a_restore_or_a_backup_runs_and_wakes_nothing()
    {
        await using var rig = await StartAsync();
        var gate = rig.Get<MachineJobLock>();
        var tests = rig.Get<BackupTestDesk>();
        foreach (var (holder, code) in new[] { (MachineJobLock.Restore, "restore_busy"), (MachineJobLock.Backup, "backup_busy") })
        {
            Assert.True(gate.TryTake(holder));
            Assert.Equal(code, (await tests.TryRunAsync("local:someone", default)).Refused);
            gate.Release(holder);
        }
        Assert.Equal(0, rig.Nas.Count(Lease));
    }

    private static BackupClock ClockAt(Rig rig, Func<DateTimeOffset, DateTimeOffset> at)
    {
        var zones = rig.Get<Zones>();
        var due = BackupRules.LastDue(DateTimeOffset.UtcNow, zones.Default, rig.Get<BackupClock>().At);
        return new BackupClock(rig.Desk, rig.Get<BackupTestDesk>(), rig.Get<BackupStore>(), rig.Get<BackupTemp>(), rig.Get<JobRuns>(), zones, rig.Get<IConfiguration>(), new FixedTime(at(due)));
    }

    [Fact]
    public async Task The_weekly_test_runs_inside_the_daily_run_on_the_one_wake_of_the_night()
    {
        await using var rig = await StartAsync();
        var clock = ClockAt(rig, due => due.AddMinutes(30));
        var did = await clock.TickAsync(default);
        Assert.Contains("daily", did);
        Assert.Contains("test", did);
        await rig.Desk.Idle;
        Assert.Equal("ok", await rig.ScalarAsync("select state from backup_tests"));
        Assert.Equal(1, rig.Nas.Count(Lease));
        Assert.Equal(1, rig.Nas.Count(Release));
        Assert.Null(rig.Get<MachineJobLock>().Holder);
        Assert.Empty(await clock.TickAsync(default));                                        // done for this night, and no test of its own beside the NAS
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from backup_tests"));
    }

    [Fact]
    public async Task A_failed_weekly_test_is_tried_again_the_next_night_with_the_same_stack_and_a_good_one_waits_a_week()
    {
        await using var rig = await StartAsync();
        Assert.True((await rig.Desk.RunAsync("daily")).Ok);
        rig.Engine.HelperFails = true;
        var failed = (await rig.Get<BackupTestDesk>().RunAsync(default))!;
        Assert.Equal("failed", failed.State);
        rig.Engine.HelperFails = false;
        await Task.Delay(1100, TestContext.Current.CancellationToken);                        // a set's name has whole seconds
        Assert.Contains("test", await ClockAt(rig, due => due.AddDays(1).AddMinutes(30)).TickAsync(default));
        await rig.Desk.Idle;
        Assert.Equal("ok " + failed.Stack, await rig.ScalarAsync("select state || ' ' || stack from backup_tests order by run_at desc limit 1"));
        await Task.Delay(1100, TestContext.Current.CancellationToken);
        Assert.DoesNotContain("test", await ClockAt(rig, due => due.AddDays(2).AddMinutes(30)).TickAsync(default));
        await rig.Desk.Idle;
    }

    [Fact]
    public async Task Without_a_NAS_a_failed_test_is_not_repeated_every_minute_but_after_the_next_night()
    {
        await using var rig = await StartAsync();
        Assert.True((await rig.Desk.RunAsync("daily")).Ok);
        await rig.LeaveLocalCopyAsync();
        rig.Engine.HelperFails = true;
        Assert.Equal("failed", (await rig.Get<BackupTestDesk>().RunAsync(default))!.State);
        rig.Engine.HelperFails = false;
        Assert.DoesNotContain("test", await ClockAt(rig, _ => DateTimeOffset.UtcNow.AddMinutes(1)).TickAsync(default));
        await rig.Desk.Idle;
        var next = ClockAt(rig, due => due.AddDays(1).AddHours(7));                           // past the night's window, so no daily run stands in the way
        Assert.Contains("test", await next.TickAsync(default));
        Assert.Equal("2", await rig.ScalarAsync("select count(*) from backup_tests"));
    }

    [Fact]
    public async Task A_NAS_that_cannot_be_woken_at_night_is_no_failed_test_and_the_test_stays_due()
    {
        await using var rig = await StartAsync();
        rig.Nas.Script = c => c == Lease ? NasDoorTests.NasApp.Refuse(System.Net.HttpStatusCode.Forbidden, "quiet_hours") : null;
        Assert.Contains("test", await ClockAt(rig, due => due.AddMinutes(30)).TickAsync(default));
        await rig.Desk.Idle;
        var outcome = await rig.Get<BackupTestDesk>().RunInBackupAsync(null, default);          // and a run without the NAS's lease does not wake it for the test
        Assert.Equal("nas_not_held", outcome.Refused);
        Assert.Equal(1, rig.Nas.Count(Lease));
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from backup_tests"));
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from hub_messages where kind = 'backup_test_failed'"));
    }

    [Fact]
    public async Task A_machine_without_a_NAS_keeps_the_clocks_own_weekly_test()
    {
        await using var rig = await StartAsync();
        Assert.True((await rig.Desk.RunAsync("daily")).Ok);
        await rig.LeaveLocalCopyAsync();
        Assert.Contains("test", await ClockAt(rig, due => due.AddHours(7)).TickAsync(default));
        Assert.Equal("ok", await rig.ScalarAsync("select state from backup_tests"));
    }

    [Fact]
    public async Task Back_up_now_by_day_is_the_persons_wake_on_the_page_and_no_persons_for_a_call_nobody_approved()
    {
        await using var rig = await StartAsync();
        Sleeping(rig.Nas);
        var admin = await rig.Kit.AddPersonAsync("admin", "admin");
        var ct = TestContext.Current.CancellationToken;
        // a call nobody approved: the tool door with an access token (a session token is the person in the browser), the tool freed by its row
        string token;
        var data = rig.Get<DataSources>().Write;
        await using (var tx = await SqlTx.BeginAsync(data, ct))
        {
            token = (await new AccessTokenStore(data).CreateAsync(tx, admin.Id, admin.Id, "laptop", 30, false, DateTimeOffset.UtcNow, ct))!.Token;
            await tx.CommitAsync(ct);
        }
        await rig.Kit.ScalarAsync($"insert into freed_tools (user_id, tool, mode, freed_at) values ('{admin.Id}', 'run_machine_backup', 'free', now()) returning 1");
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/mcp/v1") { Content = new StringContent("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"run_machine_backup\",\"arguments\":{}}}", Encoding.UTF8, "application/json") };
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
        var answer = await (await rig.Kit.Client.SendAsync(request, ct)).Content.ReadAsStringAsync(ct);
        Assert.Contains("\"isError\":false", answer);
        await rig.Desk.Idle;
        Assert.Equal("failed", await rig.ScalarAsync("select state from backup_runs"));
        Assert.DoesNotContain(rig.Nas.Bodies, b => b.Contains("confirmed", StringComparison.Ordinal) || b.Contains("person", StringComparison.Ordinal));
        await rig.Kit.Client.SendAsync(rig.Kit.Post("/backup", admin.Token, ("act", "run")), TestContext.Current.CancellationToken);
        await rig.Desk.Idle;
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from backup_runs where state = 'ok'"));
        Assert.Contains(rig.Nas.Bodies, b => b.Contains("\"reason\":\"Sicherung jetzt\",\"minutes\":120,\"confirmed\":true", StringComparison.Ordinal) && b.Contains("local:" + admin.Id.ToString("N"), StringComparison.Ordinal));
    }

    // ---- a volume a database shares with others (decision 207)

    /// <summary>The stack "demo" keeps everything in ONE volume: the app's files and a secret, the database's files in their own folder, and a finished job that mounts all of it.</summary>
    private static void OneVolume(FakeEngine engine, string? databaseFolder = "postgres")
    {
        engine.MountsOf["demo-web-1"] = [("demo_data", "/data", "app", false), ("demo_data", "/run/db-secret", "db-secret", true)];
        engine.MountsOf["demo-db-1"] = [("demo_data", "/var/lib/postgresql", databaseFolder, false), ("demo_data", "/run/db-secret", "db-secret", true)];
        var init = engine.AddProject("demo", "init", "exited");
        engine.MountsOf[init] = [("demo_data", "/vol", null, false)];
    }

    [Fact]
    public async Task A_volume_the_database_shares_is_in_the_set_without_the_databases_folder_and_the_test_restore_looks_at_it()
    {
        await using var rig = await StartAsync();
        OneVolume(rig.Engine);
        var outcome = await rig.Desk.RunAsync("daily");
        Assert.True(outcome.Ok, outcome.Code + " " + outcome.Step);
        var manifest = BackupRules.ReadManifest(await DecryptAsync(rig, rig.Newest(), "manifest.enc"))!;
        var volume = Assert.Single(manifest.Files, f => f.Kind == BackupRules.Volume && f.Part == "demo_data");
        Assert.Equal(["postgres"], volume.Without);
        Assert.Contains(rig.Compose.Calls(), a => a[0] == "run" && a.Contains("--exclude=./postgres/*"));
        Assert.Contains(manifest.Files, f => f.Kind == BackupRules.DbOwn && f.Stack == "demo");                 // the database's own files are its dump
        Assert.DoesNotContain(manifest.Skipped ?? [], s => s.Item == "demo_data");

        await rig.LeaveLocalCopyAsync();
        rig.Engine.Made.Clear();
        await rig.Get<BackupStore>().SetStateAsync(BackupTestDesk.StackKey, BackupRules.LooseStack, default);      // the round robin is at "demo"
        var test = (await rig.Get<BackupTestDesk>().RunAsync(default))!;
        Assert.True(test.State == "ok", test.Detail);
        var look = Assert.Single(rig.Engine.Made, h => h.Cmd[2] == BackupTestDesk.RestScript);
        Assert.Equal("postgres", look.Cmd[^1]);
        var live = Assert.Single(look.Mounts, m => m.Target == "/live");
        Assert.True(live.ReadOnly);
        Assert.Equal("demo_data", live.Source);
    }

    [Fact]
    public async Task A_shared_volume_the_database_mounts_whole_is_named_as_not_backed_up_and_told_once()
    {
        await using var rig = await StartAsync();
        OneVolume(rig.Engine, databaseFolder: null);
        Assert.True((await rig.Desk.RunAsync("daily")).Ok);
        var manifest = BackupRules.ReadManifest(await DecryptAsync(rig, rig.Newest(), "manifest.enc"))!;
        Assert.DoesNotContain(manifest.Files, f => f.Part == "demo_data");
        Assert.Contains(manifest.Skipped!, s => s == new SkippedItem("demo_data", VolumeRules.DatabaseWhole));
        Assert.Contains("demo: demo_data", await rig.ScalarAsync("select body from hub_messages where kind = 'backup_gap'"));
        await rig.Kit.ScalarAsync("delete from hub_messages");
        await Task.Delay(1100, TestContext.Current.CancellationToken);                        // a set's name has whole seconds
        Assert.True((await rig.Desk.RunAsync("manual")).Ok);
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from hub_messages where kind = 'backup_gap'"));      // the last good set had the same gap
        await rig.Kit.ScalarAsync("update backup_runs set skipped = null");                  // a last set that did not have it (its stack stood still that night)
        await Task.Delay(1100, TestContext.Current.CancellationToken);
        Assert.True((await rig.Desk.RunAsync("manual")).Ok);
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from hub_messages where kind = 'backup_gap'"));      // told already

        // backed up again, then broken again: told anew
        rig.Engine.MountsOf["demo-db-1"] = [("demo_data", "/var/lib/postgresql", "postgres", false), ("demo_data", "/run/db-secret", "db-secret", true)];
        await Task.Delay(1100, TestContext.Current.CancellationToken);
        Assert.True((await rig.Desk.RunAsync("manual")).Ok);
        rig.Engine.MountsOf["demo-db-1"] = [("demo_data", "/var/lib/postgresql", null, false), ("demo_data", "/run/db-secret", "db-secret", true)];
        await Task.Delay(1100, TestContext.Current.CancellationToken);
        Assert.True((await rig.Desk.RunAsync("manual")).Ok);
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from hub_messages where kind = 'backup_gap'"));
    }

    // ---- decision 210: import roots, the key beside, folders that can be made again

    [Fact]
    public async Task The_import_roots_are_in_the_set_encrypted_opened_by_backup_open_and_a_bind_of_them_is_not_named_as_left_out()
    {
        var root = Directory.CreateTempSubdirectory("keptstacks").FullName;
        Directory.CreateDirectory(Path.Combine(root, "shop"));
        File.WriteAllText(Path.Combine(root, "shop", ".env"), "TOKEN=" + Secret);
        // the folder the demo's web container binds (/srv/config on the host) is the app's import root here
        await using var rig = await StartAsync(config: c => c["DOCKER_IMPORT_ROOTS"] = "/srv/config=" + root);
        Assert.True((await rig.Desk.RunAsync("daily")).Ok);
        var manifest = BackupRules.ReadManifest(await DecryptAsync(rig, rig.Newest(), "manifest.enc"))!;
        var file = Assert.Single(manifest.Files, f => f.Kind == BackupRules.Folders);
        Assert.Equal("/srv/config", file.Part);
        Assert.DoesNotContain(manifest.Skipped ?? [], l => l.Item == "demo-web-1:/config");       // the bind of that folder is not left out: it is in the set
        Assert.DoesNotContain(Secret, System.Text.Encoding.Latin1.GetString(await File.ReadAllBytesAsync(Path.Combine(rig.SetDir(rig.Newest()), file.File))));
        var plain = await DecryptAsync(rig, rig.Newest(), file.File);
        using (var tar = new System.Formats.Tar.TarReader(new System.IO.Compression.GZipStream(new MemoryStream(plain), System.IO.Compression.CompressionMode.Decompress)))
        {
            var names = new List<string>();
            while (tar.GetNextEntry() is { } e) names.Add(e.Name);
            Assert.Contains("shop/.env", names);
        }
        await rig.LeaveLocalCopyAsync();
        var test = (await rig.Get<BackupTestDesk>().RunAsync(default))!;
        Assert.True(test.State == "ok", test.Detail);
        Directory.Delete(root, true);
    }

    [Fact]
    public async Task The_key_beside_the_NAS_is_written_by_the_run_and_removed_after_the_person_switched_back()
    {
        await using var rig = await StartAsync();
        var nas = (await rig.Get<BackupStore>().NasTargetAsync(default))!;
        var admin = await rig.Kit.AddPersonAsync("admin", "admin");
        await rig.Kit.Client.SendAsync(rig.Kit.Post("/backup/targets/" + nas.Id.ToString("N") + "/key", admin.Token, ("mode", "beside")), TestContext.Current.CancellationToken);
        await rig.Get<KeyDesk>().Idle;
        Assert.Equal("beside", await rig.ScalarAsync("select key_mode from backup_targets where source = 'nas'"));
        Assert.True((await rig.Desk.RunAsync("manual")).Ok);
        var folder = Path.Combine(rig.Target, "key");
        var file = Assert.Single(Directory.GetFiles(folder));
        Assert.Equal("True", await rig.ScalarAsync("select key_there from backup_targets where source = 'nas'"));
        Assert.Equal((await rig.Get<BackupKeys>().BackupKeyAsync(default))!, KeyBeside.Read(await File.ReadAllBytesAsync(file)));

        // the set opens with the file alone
        var set = Directory.GetDirectories(rig.Target).Select(Path.GetFileName).Single(n => BackupRules.ParseSet(n!) is not null)!;
        var output = Directory.CreateTempSubdirectory("opened").FullName;
        Assert.Equal(0, await BackupOpen.RunAsync(rig.SetDir(set), output, TextReader.Null, TextWriter.Null, TextWriter.Null, TestContext.Current.CancellationToken, folder));
        Assert.Contains(Directory.GetFiles(output), f => f.EndsWith(".dump", StringComparison.Ordinal));
        Directory.Delete(output, true);

        await rig.Kit.Client.SendAsync(rig.Kit.Post("/backup/targets/" + nas.Id.ToString("N") + "/key", admin.Token, ("mode", "recovery")), TestContext.Current.CancellationToken);
        await rig.Get<KeyDesk>().Idle;
        Assert.False(Directory.Exists(folder));
        Assert.Equal("False", await rig.ScalarAsync("select key_there from backup_targets where source = 'nas'"));
    }

    [Fact]
    public async Task A_folder_a_label_names_is_left_out_of_the_set_named_as_such_and_tells_no_notice()
    {
        await using var rig = await StartAsync();
        rig.Engine.SetLabel("demo-web-1", VolumeRules.SkipLabel, "/data/cache");
        rig.Engine.MountsOf["demo-web-1"] = [("demo_data", "/data", null, false)];
        Assert.True((await rig.Desk.RunAsync("daily")).Ok);
        var manifest = BackupRules.ReadManifest(await DecryptAsync(rig, rig.Newest(), "manifest.enc"))!;
        var volume = Assert.Single(manifest.Files, f => f.Part == "demo_data");
        Assert.Equal(["cache"], volume.Skip);
        Assert.Null(volume.Without);
        Assert.Contains(rig.Compose.Calls(), a => a[0] == "run" && a.Contains("--exclude=./cache/*"));
        Assert.Contains(manifest.Skipped!, s => s == new SkippedItem("demo_data/cache", VolumeRules.MadeAgain));
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from hub_messages where kind = 'backup_gap'"));
    }

    [Fact]
    public async Task The_emergency_sheet_has_empty_lines_and_prints_no_secret()
    {
        await using var rig = await StartAsync();
        var admin = await rig.Kit.AddPersonAsync("admin", "admin");
        await rig.Get<BackupKeys>().MakeRecoveryAsync(default);
        var key = (await rig.Get<BackupKeys>().PendingRecoveryAsync(default))!;
        var page = await (await rig.Kit.Client.SendAsync(rig.Kit.Get("/backup/emergency-sheet", admin.Token), TestContext.Current.CancellationToken)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("Notfall-Blatt", page);
        Assert.Contains("____ - ____", page);
        Assert.DoesNotContain(key.Split(['-', ' '], StringSplitOptions.RemoveEmptyEntries)[0] + "-", page);
    }

    // ---- the NAS as a target (decision 188, addendum 3)

    /// <summary>The rig of every test has the NAS (its set folder is <c>Target</c>) as its one remote target and the machine's own folder row, which takes no set. This one has a second remote target too (an own SFTP row whose set folder is <c>Second</c>), for what must go on when one fails.</summary>
    private static async Task<(Rig Rig, NasDoorTests.NasApp Nas, string Dir, string Second)> StartWithNasAsync(Func<TargetRow, string?, IMachineTarget>? make = null)
    {
        var rig = await StartAsync(nasMake: make);
        await AddSecondAsync(rig);
        return (rig, rig.Nas, rig.Target, rig.Second!);
    }

    private static async Task AddSecondAsync(Rig rig, Func<string, IMachineTarget>? open = null)
    {
        var second = Directory.CreateTempSubdirectory("secondfolder").FullName;
        rig.Second = second;
        await rig.Kit.ScalarAsync($"insert into backup_targets (id, kind, name, path, host, port, user_name, host_key) values ('{Guid.NewGuid()}', 'sftp', 'Second', '/b', '192.0.2.30', 22, 'u', '{NasPin}')");
        rig.Desk.MakeTarget = (row, password) => open is null ? new FolderMachineTarget(row.Name, second) : open(second);
    }

    [Fact]
    public async Task A_run_wakes_the_NAS_writes_the_set_to_it_and_deletes_the_lease_after_the_end()
    {
        await using var rig = await StartAsync();
        var (nas, dir) = (rig.Nas, rig.Target);
        var outcome = await rig.Desk.RunAsync("manual");
        Assert.True(outcome.Ok, outcome.Code + " " + outcome.Step);
        Assert.Single(Directory.GetDirectories(dir));
        Assert.Equal(1, nas.Count("POST /api/nas/v1/leases"));
        Assert.Equal(1, nas.Count("DELETE /api/nas/v1/leases/lease-1"));
        Assert.Equal("1", await rig.ScalarAsync("select targets_ok from backup_runs"));
        Assert.Equal("", await rig.ScalarAsync("select last_code from backup_targets where source = 'nas'"));
        // the page's read does not wake the NAS and shows the row as the NAS
        var before = nas.Calls.Count;
        var view = await rig.CallAsync<ReadMachineBackup, None, BackupView>((await rig.Kit.AddPersonAsync("admin", "admin")).Token, default);
        Assert.Equal(before, nas.Calls.Count);
        Assert.Contains(view.Targets, t => t.Source == "nas" && t.LastCode is null);
        Assert.True(view.NasConnected);
    }

    [Fact]
    public async Task A_NAS_that_cannot_be_woken_fails_with_its_code_and_the_other_targets_still_run()
    {
        var (rig, nas, dir, second) = await StartWithNasAsync();
        await using var _ = rig;
        nas.Script = c => c == "POST /api/nas/v1/leases" ? NasDoorTests.NasApp.Refuse(System.Net.HttpStatusCode.Forbidden, "quiet_hours") : null;
        var outcome = await rig.Desk.RunAsync("manual");
        Assert.True(outcome.Ok, outcome.Code);
        Assert.Single(Directory.GetDirectories(second));
        Assert.Empty(Directory.GetDirectories(dir));
        Assert.Equal("nas_quiet_hours", await rig.ScalarAsync("select last_code from backup_targets where source = 'nas'"));
        Assert.Equal("1", await rig.ScalarAsync("select targets_bad from backup_runs"));
        Assert.Equal(0, nas.Count("DELETE /api/nas/v1/leases/lease-1"));                // no lease was made
    }

    [Fact]
    public async Task A_run_that_ends_ok_with_a_failed_target_queues_one_notice_that_names_the_target_and_the_code()
    {
        var (rig, nas, _, _) = await StartWithNasAsync();
        await using var _ = rig;
        nas.Script = c => c == "POST /api/nas/v1/leases" ? NasDoorTests.NasApp.Refuse(System.Net.HttpStatusCode.ServiceUnavailable, "nas.host_not_found") : null;
        var outcome = await rig.Desk.RunAsync("manual");
        Assert.True(outcome.Ok, outcome.Code);
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from hub_messages where kind = 'backup_target_failed'"));
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from hub_messages where kind = 'backup_failed'"));
        var body = await rig.ScalarAsync("select body from hub_messages where kind = 'backup_target_failed'");
        Assert.Contains("NAS: ", body);
        Assert.Contains("findet das NAS", body);
        Assert.Equal("nas_host_not_found", await rig.ScalarAsync("select last_code from backup_targets where source = 'nas'"));
    }

    [Fact]
    public async Task A_NAS_that_fails_to_sign_in_fails_alone_and_its_lease_is_deleted()
    {
        var (rig, nas, _, _) = await StartWithNasAsync((_, _) => new SftpMachineTarget("NAS", "127.0.0.1", 1, "u", NasPin, "/b", "x"));
        await using var _ = rig;
        var outcome = await rig.Desk.RunAsync("manual");
        Assert.True(outcome.Ok, outcome.Code);
        Assert.Equal("sftp_unreachable", await rig.ScalarAsync("select last_code from backup_targets where source = 'nas'"));
        Assert.Equal(1, nas.Count("DELETE /api/nas/v1/leases/lease-1"));
        Assert.Equal(0, nas.Count("POST /api/nas/v1/backup-target"));                    // not a refused sign-in: no rotation
    }

    [Fact]
    public async Task A_changed_host_key_fails_the_NAS_target_only_and_pins_nothing()
    {
        var (rig, nas, dir, _) = await StartWithNasAsync();
        await using var _ = rig;
        nas.HostKey = "ssh-ed25519 SHA256:abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQ";
        var outcome = await rig.Desk.RunAsync("manual");
        Assert.True(outcome.Ok, outcome.Code);
        Assert.Equal("host_key_changed", await rig.ScalarAsync("select last_code from backup_targets where source = 'nas'"));
        Assert.Equal(NasPin, await rig.ScalarAsync("select host_key from backup_targets where source = 'nas'"));
        Assert.Empty(Directory.GetDirectories(dir));
        Assert.Equal(1, nas.Count("DELETE /api/nas/v1/leases/lease-1"));
    }
}
