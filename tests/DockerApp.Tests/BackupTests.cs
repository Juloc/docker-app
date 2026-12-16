using System.Net;
using System.Security.Cryptography;
using System.Text;
using Base.Core;
using Base.Data;
using Base.Service;
using Base.Web.Backup;
using DockerApp.Backup;
using DockerApp.Stacks;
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
            try { Directory.Delete(Data, true); Directory.Delete(Backup, true); } catch (IOException) { }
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
    }

    private static async Task<Rig> StartAsync()
    {
        var engine = new FakeEngine();
        var compose = new FakeCompose(engine);
        var data = Directory.CreateTempSubdirectory("backupdata").FullName;
        var backup = Directory.CreateTempSubdirectory("machinebackup").FullName;
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(compose.Cli)!, "exec-out"), PgHeader);
        var kit = await AppKit.StartAsync(background: false, more: b =>
        {
            b.Configuration["DOCKER_CLI"] = compose.Cli;
            b.Configuration["DOCKER_SOCKET"] = engine.Path;
            b.Configuration["DOCKER_SELF_ID"] = FakeEngine.SelfId;
            b.Configuration["BASE_DATA"] = data;
            b.Configuration["DOCKER_BACKUP_DIR"] = backup;
            b.Configuration["DOCKER_BACKUP_HOST_DIR"] = backup;
        });
        var rig = new Rig { Kit = kit, Engine = engine, Compose = compose, Backup = backup, Data = data, Target = Path.Combine(backup, "machine") };
        // one kept stack with a secret in its env
        var store = kit.App.Services.GetRequiredService<StackStore>();
        await using (var tx = await SqlTx.BeginAsync(kit.App.Services.GetRequiredService<Npgsql.NpgsqlDataSource>(), TestContext.Current.CancellationToken))
        {
            var id = await store.CreateAsync(tx, new NewStack("demo", "family"), default);
            await store.AddVersionAsync(tx, id, new NewVersion("services:\n  web:\n    image: registry.example.com/demo/web:1.0\n", "DB_PASSWORD=" + Secret + "\n", "first", "adopt", "test"), default);
            await store.SetCurrentAsync(tx, id, 1, default);
            await tx.CommitAsync(default);
        }
        await rig.Get<BackupStore>().EnsureDefaultTargetAsync(backup, default);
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
        Assert.Equal(3, files.Count(f => f!.EndsWith(".enc", StringComparison.Ordinal) && f != "manifest.enc"));      // the dump of demo's database, the volume demo_data, the stacks
        // nothing of the content is readable in a file of the set (it is all encrypted), and the wrapped key is not the key
        foreach (var f in Directory.GetFiles(rig.SetDir(set)).Where(f => !f.EndsWith("key.wrapped", StringComparison.Ordinal)))
        {
            var text = Encoding.Latin1.GetString(await File.ReadAllBytesAsync(f));
            Assert.DoesNotContain("PGDMP", text);
            Assert.DoesNotContain(Secret, text);
        }
        // no plain file anywhere: the private temp folder is empty and the backup folder holds nothing but the target
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(rig.Backup, BackupDesk.TempFolder)));
        Assert.Empty(Directory.GetFiles(rig.Backup, "*", SearchOption.TopDirectoryOnly));
        Assert.Empty(Directory.GetFiles(rig.Backup, "*.plain", SearchOption.AllDirectories));
        if (!OperatingSystem.IsWindows()) Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(rig.SetDir(set), "manifest.enc")));
        Assert.Equal("ok", await rig.ScalarAsync("select state from backup_runs"));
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
        Assert.Equal(3, manifest.Files.Count);
        foreach (var f in manifest.Files)
        {
            var plain = await DecryptAsync(rig, set, f.File);
            Assert.Equal(f.Size, plain.Length);
            Assert.Equal(f.Sha256, Sha(plain));
        }
        var db = manifest.Files.Single(f => f.Kind == "db_own");
        Assert.Equal(("demo", "db", "postgres"), (db.Stack, db.Part, db.Engine));
        Assert.Contains("PGDMP", Encoding.ASCII.GetString(await DecryptAsync(rig, set, db.File)));
        Assert.Equal("demo_data", manifest.Files.Single(f => f.Kind == "volume").Part);
        // the stacks: every version, the env in clear (the set is encrypted)
        var stacks = Encoding.UTF8.GetString(await DecryptAsync(rig, set, manifest.Files.Single(f => f.Kind == "stacks").File));
        Assert.Contains("DB_PASSWORD=" + Secret, stacks);
        Assert.Contains("registry.example.com/demo/web:1.0", stacks);
        // the dump was made inside the database's own container, by the program the app already uses for the points
        Assert.Contains(rig.Compose.Calls(), a => a[0] == "exec" && a[1] == "demo-db-1" && a[^1].Contains("pg_dump -Fc"));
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
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(rig.Backup, BackupDesk.TempFolder)));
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
    public async Task The_test_restore_checks_a_stack_with_throw_away_helpers_and_finds_a_changed_file()
    {
        await using var rig = await StartAsync();
        var tests = rig.Get<BackupTestDesk>();
        Assert.Equal("none", (await tests.RunAsync(default))!.State);                  // no set yet: no failure, no notice
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from hub_messages where kind = 'backup_test_failed'"));

        Assert.True((await rig.Desk.RunAsync("daily")).Ok);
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
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(rig.Backup, BackupDesk.TempFolder)));

        // a file that was changed on the target: its tag no longer fits
        var set = rig.Newest();
        var manifest = BackupRules.ReadManifest(await DecryptAsync(rig, set, "manifest.enc"))!;
        var dump = Path.Combine(rig.SetDir(set), manifest.Files.Single(f => f.Kind == "db_own").File);
        var original = await File.ReadAllBytesAsync(dump);
        var broken = (byte[])original.Clone();
        broken[^3] ^= 0x55;
        await File.WriteAllBytesAsync(dump, broken);
        var corrupt = (await tests.RunAsync(default))!;
        Assert.Equal("failed", corrupt.State);
        Assert.StartsWith("corrupt ", corrupt.Detail);

        // a file that was replaced by another one, encrypted with the right key: the tag fits, the fingerprint does not
        var key = (await rig.Get<BackupKeys>().BackupKeyAsync(default))!;
        await using (var other = new FileStream(dump, FileMode.Create))
            await EncryptedStream.EncryptAsync(new MemoryStream(Encoding.ASCII.GetBytes("a different dump")), other, key, default);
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
            Assert.Equal(3, names.Length);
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
}
