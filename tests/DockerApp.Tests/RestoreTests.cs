using System.Security.Cryptography;
using System.Text;
using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Service;
using Base.Web;
using Base.Web.Backup;
using DockerApp.Backup;
using DockerApp.Copies;
using DockerApp.Deploy;
using DockerApp.Machine;
using DockerApp.Stacks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DockerApp.Tests;

/// <summary>
/// The restore from a machine backup on the running machine (decision 203): the rules that choose a stack's files and refuse core stacks (pure), and the job on the stand-in engine and the stand-in `docker`: a set is opened, today's state is kept as a point, the files are checked beside the live data,
/// the stack is stopped and the data put back, a failure puts the point back, a damaged or incomplete set changes nothing and leaves no plain file. Needs the test database (BASE_TEST_DB).
/// </summary>
public class RestoreTests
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
            try { Directory.Delete(Data, true); Directory.Delete(Backup, true); Directory.Delete(Target, true); } catch (IOException) { }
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
            b.Services.AddSingleton(p => new NasDoor(p.GetRequiredService<INasLinks>(), new NasDoorTests.ManualTime(), Microsoft.Extensions.Logging.Abstractions.NullLogger<NasDoor>.Instance, nasApp));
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
        var rig = new Rig { Kit = kit, Engine = engine, Compose = compose, Backup = backup, Data = data, Target = nasDir, Nas = nasApp };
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


    private static readonly Actor Person = new("person", "tester", null);

    private static string[] Entries(string folder) => Directory.Exists(folder) ? Directory.GetFileSystemEntries(folder) : [];

    private static string TempRoot(Rig rig) => Path.Combine(rig.Backup, BackupDesk.TempFolder);

    private static async Task<(string Set, RestoreDesk Desk)> MadeSetAsync(Rig rig)
    {
        rig.Engine.VolumesInUse.Clear();                                    // the stand-in `compose down` frees nothing by itself
        var outcome = await rig.Desk.RunAsync("daily");
        Assert.True(outcome.Ok, outcome.Code + " " + outcome.Step);
        return (outcome.Set!, rig.Get<RestoreDesk>());
    }

    private static async Task<JobRunInfo> FinishAsync(Rig rig, Result<RestoreStarted> started)
    {
        Assert.True(started.Error is null, started.Error?.Code);
        await rig.Get<RestoreDesk>().Idle.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        return (await rig.Get<JobRuns>().FindAsync(started.Value!.Job))!;
    }

    private static Manifest Mani(params ManifestFile[] files) => new("set-20261222-030000-daily", DateTimeOffset.UnixEpoch, "docker", "daily", files);

    private static ManifestFile F(string kind, string? stack, string part, long size = 10) => new("001-" + kind + ".enc", kind, stack, part, size, new string('a', 64), kind.StartsWith("db", StringComparison.Ordinal) ? "postgres" : null);

    [Fact]
    public void The_files_of_a_stack_are_its_own_databases_and_volumes_and_its_dump_on_the_shared_server_and_nothing_else()
    {
        var m = Mani(F("db_own", "wiki", "db"), F("volume", "wiki", "wiki_pages"), F("volume", "shop", "shop_data"), F("db_shared", "db", "app_wiki_g1"), F("db_shared", "db", "app_shop_g1"), F("db_globals", "db", "globals"), F("stacks", null, "stacks"), F("volume", "no-project", "orphan"));
        var wiki = RestoreRules.FilesOf(m, "wiki", "app_wiki_g1").Select(f => f.Kind + ":" + f.Part).Order().ToArray();
        Assert.Equal(["db_own:db", "db_shared:app_wiki_g1", "volume:wiki_pages"], wiki);
        Assert.Equal(["volume:shop_data"], RestoreRules.FilesOf(m, "shop", null).Select(f => f.Kind + ":" + f.Part));           // no database on the shared server: no shared dump, whatever the set holds
        Assert.DoesNotContain(RestoreRules.FilesOf(m, "wiki", "app_wiki_g1"), f => f.Kind is "db_globals" or "stacks");
        Assert.Empty(RestoreRules.FilesOf(m, "mail", "app_mail_g1"));                                                           // the app's database is not in the set
    }

    [Fact]
    public void Core_stacks_the_app_itself_the_shared_server_and_what_had_no_project_are_not_put_back_and_the_list_says_why()
    {
        Assert.Equal("core", RestoreRules.Refusal("docker-app", false, true));
        Assert.Equal("core", RestoreRules.Refusal("db", false, true));
        Assert.Equal("core", RestoreRules.Refusal("wiki", true, true));            // protected or core by the deploys' rule
        Assert.Equal("core", RestoreRules.Refusal("Not A Name", false, true));
        Assert.Equal("not_kept", RestoreRules.Refusal("no-project", false, true));
        Assert.Equal("not_kept", RestoreRules.Refusal("gone", false, false));
        Assert.Null(RestoreRules.Refusal("wiki", false, true));
        var contents = new List<ContentEntry> { new("db_own", "wiki", "db", 100, "postgres"), new("volume", "wiki", "wiki_pages", 50), new("volume", "wiki", "wiki_x", 5), new("db_shared", "db", "app_shop_g1", 70, "postgres"), new("db_own", "caddy", "x", 1),
            new("volume", "gone", "gone_v", 9), new("volume", "no-project", "orphan", 3), new("db_globals", "db", "globals", 1) };
        var kept = new Dictionary<string, string?> { ["wiki"] = null, ["shop"] = "app_shop_g1", ["caddy"] = null };
        var apps = RestoreRules.Apps(contents, kept, n => n == "caddy").ToDictionary(a => a.Stack);
        Assert.Equal("ok", apps["wiki"].State);
        Assert.Equal(155, apps["wiki"].Size);
        Assert.True(apps["wiki"].Database);
        Assert.Equal(["wiki_pages", "wiki_x"], apps["wiki"].Volumes);
        Assert.Equal("ok", apps["shop"].State);                                    // listed through its database on the shared server
        Assert.Equal(70, apps["shop"].Size);
        Assert.Equal("core", apps["caddy"].State);
        Assert.Equal("not_kept", apps["gone"].State);
        Assert.Equal("not_kept", apps["no-project"].State);
        Assert.DoesNotContain("db", apps.Keys);
    }

    [Fact]
    public void What_a_run_keeps_for_the_page_holds_names_and_sizes_only()
    {
        var json = RestoreRules.ContentsOf([F("db_own", "wiki", "db", 12), F("stacks", null, "stacks", 99)])!;
        Assert.DoesNotContain("aaaa", json);                                       // no fingerprint
        Assert.DoesNotContain(".enc", json);                                       // no file name
        Assert.DoesNotContain("stacks", json);                                       // the stored stacks (secrets) are no part of what a restore puts back
        var back = RestoreRules.ReadContents(json)!;
        var one = Assert.Single(back);
        Assert.Equal(("db_own", "wiki", "db", 12L), (one.Kind, one.Stack, one.Part, one.Size));
        Assert.Null(RestoreRules.ContentsOf([F("stacks", null, "stacks")]));
        Assert.Null(RestoreRules.ReadContents("not json"));
        Assert.Equal("restore-7-wiki", RestoreRules.PointJob(7, "wiki"));
    }

    [Fact]
    public async Task A_core_stack_a_stack_that_is_not_kept_and_a_stack_that_does_not_run_are_refused_before_anything_starts()
    {
        await using var rig = await StartAsync();
        var (set, desk) = await MadeSetAsync(rig);
        foreach (var core in new[] { "docker-app", "db", "caddy", "julos" })
            Assert.Equal("core_stack", (await desk.StartAsync(Person, set, core, null, default)).Error?.Code);
        Assert.Equal("not_kept", (await desk.StartAsync(Person, set, "nothing-here", null, default)).Error?.Code);
        Assert.Equal("set", (await desk.StartAsync(Person, "not-a-set", "demo", null, default)).Error?.Code);
        Assert.DoesNotContain("down", rig.Compose.ComposeCommands());
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from update_points"));
    }

    [Fact]
    public async Task A_stack_is_put_back_from_a_set_with_a_point_first_the_check_beside_the_data_and_no_plain_file_left()
    {
        await using var rig = await StartAsync();
        var (set, desk) = await MadeSetAsync(rig);
        rig.Engine.Made.Clear();
        var callsBefore = rig.Compose.Calls().Count;
        var job = await FinishAsync(rig, await desk.StartAsync(Person, set, "demo", null, default));
        Assert.True(job.Outcome == "ok", job.Outcome);
        Assert.Equal("ok", job.State);
        var commands = rig.Compose.Commands().Skip(callsBefore).ToArray();
        Assert.Contains("down", commands);
        Assert.True(Array.IndexOf(commands, "down") < Array.LastIndexOf(commands, "up"));        // stopped, put back, started
        Assert.Equal("1", await rig.ScalarAsync($"select count(*) from update_points where job = 'restore-{job.Id}-demo'"));       // today's state first, the way back
        Assert.Contains(rig.Engine.Made, h => h.Cmd[2].Contains("tar tzf"));                      // each archive listed beside the data
        Assert.Contains(rig.Engine.Made, h => h.Cmd[2].Contains("pg_restore --create"));          // each dump restored in a throw-away helper
        Assert.Contains(rig.Engine.Made, h => h.Cmd[2].Contains("tar xzf"));                      // the volume is filled from the set
        Assert.Contains(rig.Compose.Calls(), a => a[0] == "exec" && a.Contains("-i"));          // the dump was restored into the stack's database
        Assert.Empty(Entries(TempRoot(rig)));
        var run = await rig.Get<RestoreDesk>().PointsOfAsync(job.Id, default);
        Assert.Single(run);                                                                       // the way back is offered
    }

    [Fact]
    public async Task A_set_made_before_its_content_was_kept_offers_the_machines_apps_and_an_app_that_is_not_in_it_changes_nothing()
    {
        await using var rig = await StartAsync();
        var (set, desk) = await MadeSetAsync(rig);
        await rig.Kit.ScalarAsync("update backup_runs set contents = null");
        var admin = await rig.Kit.AddPersonAsync("admin", "admin");
        var ct = TestContext.Current.CancellationToken;
        async Task<string> PageAsync(string url) => await (await rig.Kit.Client.SendAsync(rig.Kit.Get(url, admin.Token), ct)).Content.ReadAsStringAsync(ct);

        var choose = await PageAsync("/backup/restore/" + set);
        Assert.Contains("value=\"demo\"", choose);
        Assert.DoesNotContain("value=\"all\"", choose);                                        // no "whole machine" tile
        Assert.DoesNotContain("<dt>Apps</dt>", choose);                                          // nothing is counted
        Assert.Contains("Der Satz wird zuerst geöffnet", choose);
        Assert.Contains("demo zurückspielen", await PageAsync("/backup/restore/" + set + "/confirm?stack=demo"));

        // an app that came to the machine after the set was made: the set is opened, and the job ends before anything stops
        var stacks = rig.Get<StackStore>();
        await using (var tx = await SqlTx.BeginAsync(rig.Get<Npgsql.NpgsqlDataSource>(), ct))
        {
            var id = await stacks.CreateAsync(tx, new NewStack("later", "family"), default);
            await stacks.AddVersionAsync(tx, id, new NewVersion("services:\n  web:\n    image: registry.example.com/later/web:1.0\n", "", "first", "adopt", "test"), default);
            await stacks.SetCurrentAsync(tx, id, 1, default);
            await tx.CommitAsync(default);
        }
        rig.Engine.AddProject("later", "web", "running");
        var before = rig.Compose.Calls().Count;
        var job = await FinishAsync(rig, await desk.StartAsync(Person, set, "later", null, default));
        Assert.Equal("rs_not_in_set", job.Outcome);
        Assert.DoesNotContain("down", rig.Compose.Commands().Skip(before));
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from update_points"));
    }

    /// <summary>The stack keeps the app's files, a secret and the database's files (in their own folder) in one volume.</summary>
    private static void OneVolume(FakeEngine engine)
    {
        engine.MountsOf["demo-web-1"] = [("demo_data", "/data", "app", false), ("demo_data", "/run/db-secret", "db-secret", true)];
        engine.MountsOf["demo-db-1"] = [("demo_data", "/var/lib/postgresql", "postgres", false), ("demo_data", "/run/db-secret", "db-secret", true)];
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_shared_volume_is_put_back_beside_the_databases_folder_and_never_removed_also_on_the_way_back(bool startFails)
    {
        await using var rig = await StartAsync();
        OneVolume(rig.Engine);
        var (set, desk) = await MadeSetAsync(rig);
        rig.Engine.Made.Clear();
        if (startFails) rig.Compose.FailOnce("up");
        var job = await FinishAsync(rig, await desk.StartAsync(Person, set, "demo", null, default));
        Assert.Equal(startFails ? "failed" : "ok", job.State);
        Assert.NotEqual("rs_not_back", job.Outcome);
        // the point before the swap leaves the database's folder out and says so for its way back
        Assert.Contains(rig.Engine.Made, h => h.Cmd[2].Contains("tar czf") && h.Cmd.Contains("--exclude=./postgres/*"));
        Assert.Equal("postgres", await rig.ScalarAsync("select array_to_string(keep, ',') from update_point_files where kind = 'volume' and name = 'demo_data'"));
        var merges = rig.Engine.Made.Where(h => h.Cmd[2] == VolumeCopies.MergeScript).ToList();
        Assert.Equal(startFails ? 2 : 1, merges.Count);                                                // the set's archive, and on a failure the point's copy
        Assert.All(merges, h => Assert.Equal("postgres", h.Cmd[^1]));
        Assert.DoesNotContain(rig.Engine.Requests(), r => r.StartsWith("DELETE") && r.Contains("/volumes/demo_data"));
        Assert.DoesNotContain(rig.Engine.Made, h => h.Cmd[2].Contains("tar xzf") && h.Cmd[2] != VolumeCopies.MergeScript);
        Assert.Empty(Entries(TempRoot(rig)));
    }

    [Fact]
    public async Task A_way_back_also_leaves_the_folder_the_database_has_moved_to_and_a_partial_copy_is_not_put_back_by_itself()
    {
        await using var rig = await StartAsync();
        OneVolume(rig.Engine);
        var (set, desk) = await MadeSetAsync(rig);
        var job = await FinishAsync(rig, await desk.StartAsync(Person, set, "demo", null, default));
        Assert.Equal("ok", job.Outcome);

        // the copy of the point lacks the database's folder: refused as a whole volume
        var copy = Guid.Parse(await rig.ScalarAsync("select copy_id::text from update_point_files where kind = 'volume' and keep is not null limit 1"));
        Assert.Equal("copy_partial", (await rig.Get<StorageDesk>().RestoreAsync(copy, _ => { }, default)).Code);

        // the version that is left now keeps its database in another folder of the volume; its database does not even run
        var moved = rig.Engine.AddProject("later", "db", "exited", image: "postgres:18");
        rig.Engine.MountsOf[moved] = [("demo_data", "/var/lib/postgresql", "pg18", false)];
        rig.Engine.Made.Clear();
        var back = await FinishAsync(rig, await desk.StartWayBackAsync(Person, job.Id, default));
        Assert.Equal("ok", back.Outcome);
        var merge = Assert.Single(rig.Engine.Made, h => h.Cmd[2] == VolumeCopies.MergeScript);
        Assert.Contains("postgres", merge.Cmd);
        Assert.Contains("pg18", merge.Cmd);
    }

    // ---- what runs is the stored version before a restore writes files from it (decision 213)

    private static string Image(string tag) => "registry.example.com/dr/web:" + tag;

    private static string Rendered(string project, string volume) =>
        "{\"name\":\"" + project + "\",\"services\":{\"web\":{\"image\":\"" + Image("1.0") + "\",\"environment\":{\"MODE\":\"prod\"},\"volumes\":[{\"type\":\"volume\",\"source\":\"data\",\"target\":\"/data\"}]}},\"volumes\":{\"data\":{\"name\":\"" + volume + "\"}},\"networks\":{\"default\":{\"name\":\"" + project + "_default\"}}}";

    private static async Task SeedAsync(Rig rig, string name, string compose)
    {
        var store = rig.Get<StackStore>();
        await using var tx = await SqlTx.BeginAsync(rig.Get<Npgsql.NpgsqlDataSource>(), TestContext.Current.CancellationToken);
        var id = await store.CreateAsync(tx, new NewStack(name, "family"), default);
        await store.AddVersionAsync(tx, id, new NewVersion(compose, "", "first", "adopt", "test"), default);
        await store.SetCurrentAsync(tx, id, 1, default);
        await tx.CommitAsync(default);
    }

    /// <summary>A kept stack "dr" whose container was brought to another image by hand: the stored version says 1.0, what runs says 2.0.</summary>
    private static async Task<(Rig Rig, string Box)> UpdatedByHandAsync()
    {
        var rig = await StartAsync(config: c => c["DOCKER_DRIFT"] = "on");
        await rig.Kit.ScalarAsync("delete from stacks where name = 'demo'");
        // a file that says what the added container has, rendered for real by the stand-in Compose: the take-over puts the running image into it
        await SeedAsync(rig, "dr", "# render\nservices:\n  web:\n    image: " + Image("1.0") + "\n    restart: unless-stopped\n    environment:\n      MODE: prod\n    ports:\n      - 127.0.0.1:8081:80\n    volumes:\n      - data:/data\nvolumes:\n  data:\n");
        var box = rig.Engine.AddProject("dr", "web", "running", image: Image("2.0"));
        rig.Engine.EnvOf[box] = ["MODE=prod", "PATH=/usr/bin"];
        rig.Engine.AddVolume("dr_data", "dr", "data");
        rig.Compose.Config(Rendered("dr", "dr_data"), "dr");
        return (rig, box);
    }

    private static Task<string> CurrentComposeAsync(Rig rig, string stack) =>
        rig.ScalarAsync($"select v.compose from stacks s join stack_versions v on v.stack_id = s.id and v.version = s.current_version where s.name = '{stack}'");

    [Fact]
    public async Task The_backup_takes_what_runs_so_its_stacks_file_holds_the_running_image()
    {
        var (rig, _) = await UpdatedByHandAsync();
        await using var __ = rig;
        var (set, _) = await MadeSetAsync(rig);
        Assert.Contains(Image("2.0"), await CurrentComposeAsync(rig, "dr"));
        var manifest = BackupRules.ReadManifest(await DecryptAsync(rig, set, "manifest.enc"))!;
        var stacks = System.Text.Encoding.UTF8.GetString(await DecryptAsync(rig, set, manifest.Files.Single(f => f.Kind == BackupRules.Stacks).File));
        Assert.Contains("registry.example.com/dr/web:2.0", stacks);
        Assert.DoesNotContain(manifest.Skipped ?? [], s => s.Reason == VolumeRules.RunningUnreadable);
    }

    [Fact]
    public async Task A_restore_and_its_way_back_start_what_ran_not_the_older_stored_version()
    {
        var (rig, box) = await UpdatedByHandAsync();
        await using var __ = rig;
        var (set, desk) = await MadeSetAsync(rig);
        rig.Engine.SetImage(box, Image("3.0"));                                              // updated by hand again, after the backup
        var job = await FinishAsync(rig, await desk.StartAsync(Person, set, "dr", null, default));
        Assert.True(job.Outcome == "ok", job.Outcome);
        Assert.Contains(Image("3.0"), await CurrentComposeAsync(rig, "dr"));

        rig.Engine.SetImage(box, Image("4.0"));
        var back = await FinishAsync(rig, await desk.StartWayBackAsync(Person, job.Id, default));
        Assert.True(back.Outcome == "ok", back.Outcome);
        Assert.Contains(Image("4.0"), await CurrentComposeAsync(rig, "dr"));
    }

    [Fact]
    public async Task A_restore_of_all_refuses_before_anything_stops_when_one_stacks_running_state_cannot_be_read()
    {
        var (rig, _) = await UpdatedByHandAsync();
        await using var __ = rig;
        // "zz" keeps a second service that does not run: its running state cannot be taken over
        await SeedAsync(rig, "zz", "services:\n  web:\n    image: " + Image("1.0") + "\n  worker:\n    image: " + Image("1.0") + "\n");
        rig.Engine.AddProject("zz", "web", "running", image: Image("1.0"));
        rig.Engine.AddVolume("zz_data", "zz", "data");
        rig.Compose.Config("{\"name\":\"zz\",\"services\":{\"web\":{\"image\":\"" + Image("1.0") + "\"},\"worker\":{\"image\":\"" + Image("1.0") + "\"}}}", "zz");
        var (set, desk) = await MadeSetAsync(rig);
        var manifest = BackupRules.ReadManifest(await DecryptAsync(rig, set, "manifest.enc"))!;
        Assert.Contains(manifest.Skipped!, s => s == new SkippedItem("zz", VolumeRules.RunningUnreadable));           // named, and the backup is good

        var before = rig.Compose.Calls().Count;
        var job = await FinishAsync(rig, await desk.StartAsync(Person, set, "all", null, default));
        Assert.Equal("rs_running_unreadable", job.Outcome);
        Assert.DoesNotContain("down", rig.Compose.Commands().Skip(before));                                           // "dr" comes first and was not stopped either
        var one = await FinishAsync(rig, await desk.StartAsync(Person, set, "zz", null, default));
        Assert.Equal("rs_running_unreadable", one.Outcome);
    }

    [Fact]
    public async Task A_set_without_a_manifest_changes_nothing()
    {
        await using var rig = await StartAsync();
        var (set, desk) = await MadeSetAsync(rig);
        File.Delete(Path.Combine(rig.SetDir(set), BackupRules.ManifestFileName));
        var callsBefore = rig.Compose.Calls().Count;
        var job = await FinishAsync(rig, await desk.StartAsync(Person, set, "demo", null, default));
        Assert.Equal("failed", job.State);
        Assert.Equal("rs_no_manifest", job.Outcome);
        Assert.DoesNotContain("down", rig.Compose.Commands().Skip(callsBefore));
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from update_points"));
        Assert.Empty(Entries(TempRoot(rig)));
    }

    [Fact]
    public async Task A_damaged_file_fails_beside_the_data_before_the_stack_is_stopped_and_leaves_no_temp_file()
    {
        await using var rig = await StartAsync();
        var (set, desk) = await MadeSetAsync(rig);
        var manifest = BackupRules.ReadManifest(await DecryptAsync(rig, set, "manifest.enc"))!;
        var file = Path.Combine(rig.SetDir(set), manifest.Files.First(f => f.Kind == "volume" && f.Stack == "demo").File);
        var bytes = await File.ReadAllBytesAsync(file);
        bytes[^3] ^= 0x55;
        await File.WriteAllBytesAsync(file, bytes);
        var callsBefore = rig.Compose.Calls().Count;
        var job = await FinishAsync(rig, await desk.StartAsync(Person, set, "demo", null, default));
        Assert.Equal("rs_corrupt", job.Outcome);
        Assert.DoesNotContain("down", rig.Compose.Commands().Skip(callsBefore));               // the live data was never touched
        Assert.Empty(Entries(TempRoot(rig)));
    }

    [Fact]
    public async Task When_the_start_fails_the_point_is_put_back_and_the_stack_started_again()
    {
        await using var rig = await StartAsync();
        var (set, desk) = await MadeSetAsync(rig);
        var callsBefore = rig.Compose.Calls().Count;
        rig.Compose.FailOnce("up");                                                                // the first `up` after the stop fails
        var job = await FinishAsync(rig, await desk.StartAsync(Person, set, "demo", null, default));
        Assert.Equal("failed", job.State);
        Assert.NotEqual("rs_not_back", job.Outcome);                                                // the old state is back
        Assert.True(job.Outcome is "rs_swap_failed" or "rs_start_failed", job.Outcome);
        var commands = rig.Compose.Commands().Skip(callsBefore).ToArray();
        Assert.True(commands.Count(c => c == "down") >= 2, string.Join(",", commands));            // stopped for the restore, and again before the point was put back
        Assert.Equal("up", commands[^1]);                                                          // and started at the end
        Assert.Empty(Entries(TempRoot(rig)));
        Assert.Equal("0", await rig.ScalarAsync("select count(*) from hub_messages where kind = 'restore_not_back'"));
    }

    [Fact]
    public async Task When_even_the_old_state_cannot_be_put_back_the_job_says_so_and_a_notice_is_queued()
    {
        await using var rig = await StartAsync();
        var (set, desk) = await MadeSetAsync(rig);
        rig.Compose.Fail("up");                                                                    // every start fails, the way back too
        var job = await FinishAsync(rig, await desk.StartAsync(Person, set, "demo", null, default));
        Assert.Equal("rs_not_back", job.Outcome);
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from hub_messages where kind = 'restore_not_back'"));
        Assert.Single(await desk.PointsOfAsync(job.Id, default));                                   // the point is kept
    }

    [Fact]
    public async Task The_way_back_of_a_finished_restore_stops_the_stack_puts_its_point_back_and_starts_it()
    {
        await using var rig = await StartAsync();
        var (set, desk) = await MadeSetAsync(rig);
        var job = await FinishAsync(rig, await desk.StartAsync(Person, set, "demo", null, default));
        Assert.Equal("ok", job.Outcome);
        var callsBefore = rig.Compose.Calls().Count;
        var back = await FinishAsync(rig, await desk.StartWayBackAsync(Person, job.Id, default));
        Assert.Equal("ok", back.Outcome);
        var commands = rig.Compose.Commands().Skip(callsBefore).ToArray();
        Assert.Contains("down", commands);
        Assert.Equal("up", commands[^1]);
        // a job that is no restore has no way back
        Assert.NotNull((await desk.StartWayBackAsync(Person, 999999, default)).Error);
    }

    [Fact]
    public async Task The_page_apps_come_from_what_the_run_kept_and_the_tools_are_marked_destructive_or_read_only()
    {
        await using var rig = await StartAsync();
        var (set, desk) = await MadeSetAsync(rig);
        var apps = (await desk.AppsAsync(set, default))!;
        var demo = Assert.Single(apps, a => a.Stack == "demo");
        Assert.Equal("ok", demo.State);
        Assert.True(demo.Database);
        Assert.Contains("demo_data", demo.Volumes);
        Assert.Null(await desk.AppsAsync("set-20200101-000000-daily", default));                      // a run that is not known
        Assert.Equal(Danger.Dangerous, new RestoreFromBackup(desk, rig.Get<HubPeople>()).Info.Danger);
        Assert.Equal(Danger.Dangerous, new RemoveNasBackupTarget(rig.Get<NasTargets>()).Info.Danger);
        Assert.Equal(Op.Read, new ReadBackupSet(rig.Get<BackupStore>(), desk, rig.Get<JobRuns>()).Info.Op);
    }

    [Fact]
    public async Task A_backup_never_starts_while_a_restore_runs_and_a_restore_never_while_a_backup_runs_and_the_lock_is_given_back()
    {
        await using var rig = await StartAsync();
        var (set, desk) = await MadeSetAsync(rig);
        var gate = rig.Get<MachineJobLock>();
        Assert.Null(gate.Holder);                                                                 // the backup that made the set gave it back
        // a restore holds it: every way to start a backup (the clock, a person, a tool) goes through TryStart and is refused with a fixed code
        Assert.True(gate.TryTake(MachineJobLock.Restore));
        Assert.False(rig.Desk.TryStart("manual", Person, out var refused));
        Assert.Equal("restore_running", (await refused).Code);
        Assert.False(rig.Desk.TryStart("daily", BackupDesk.Scheduled, out _));
        gate.Release(MachineJobLock.Restore);
        // a backup holds it: a restore is refused as backup_busy (and its own busy flag is not left taken)
        Assert.True(gate.TryTake(MachineJobLock.Backup));
        Assert.Equal("backup_busy", (await desk.StartAsync(Person, set, "demo", null, default)).Error?.Code);
        Assert.False(desk.Busy);
        gate.Release(MachineJobLock.Backup);
        // both ways end by giving the lock back
        var job = await FinishAsync(rig, await desk.StartAsync(Person, set, "demo", null, default));
        Assert.Equal("ok", job.Outcome);
        Assert.Null(gate.Holder);
        Assert.True(rig.Desk.TryStart("manual", Person, out var started));
        Assert.True((await started).Ok);
        Assert.Null(gate.Holder);
    }

    [Fact]
    public void The_lock_has_one_holder_even_when_many_ask_at_once()
    {
        var gate = new MachineJobLock();
        var got = 0;
        Parallel.For(0, 64, i => { if (gate.TryTake(i % 2 == 0 ? MachineJobLock.Backup : MachineJobLock.Restore)) Interlocked.Increment(ref got); });
        Assert.Equal(1, got);
        var holder = gate.Holder!;
        gate.Release(holder == MachineJobLock.Backup ? MachineJobLock.Restore : MachineJobLock.Backup);       // not the holder: no effect
        Assert.Equal(holder, gate.Holder);
        gate.Release(holder);
        Assert.Null(gate.Holder);
    }

    [Fact]
    public void The_point_must_cover_everything_the_restore_replaces()
    {
        var plan = new PointPlan([new OwnDb("db", "demo-db-1", "postgres", "demo_pg")], null, null, ["demo_data"], 0);
        var existing = new HashSet<string> { "demo_data", "demo_unmounted" };
        Assert.Empty(RestoreRules.Uncovered([F("volume", "demo", "demo_data"), F("db_own", "demo", "db")], plan, existing));
        Assert.Equal(["volume:demo_unmounted"], RestoreRules.Uncovered([F("volume", "demo", "demo_unmounted")], plan, existing));          // exists, but no running container mounts it: the point has no copy
        Assert.Empty(RestoreRules.Uncovered([F("volume", "demo", "demo_new")], plan, existing));                                           // does not exist now: nothing is overwritten
        Assert.Equal(["db_own:cache"], RestoreRules.Uncovered([F("db_own", "demo", "cache")], plan, existing));                           // a database in an image that is no known engine
        Assert.Equal(["db_shared:app_demo_g1"], RestoreRules.Uncovered([F("db_shared", "db", "app_demo_g1")], plan, existing));
        var withShared = plan with { SharedDatabase = "app_demo_g1", SharedContainer = "db-1" };
        Assert.Empty(RestoreRules.Uncovered([F("db_shared", "db", "app_demo_g1")], withShared, existing));
        Assert.Equal(["db_shared:app_demo_g1"], RestoreRules.Uncovered([F("db_shared", "db", "app_demo_g1")], withShared with { SharedContainer = null }, existing));
    }

    [Fact]
    public async Task A_restore_that_the_stop_of_the_app_interrupted_queues_the_notice_of_a_stack_that_may_stay_stopped()
    {
        await using var rig = await StartAsync();
        var runs = rig.Get<JobRuns>();
        var desk = rig.Get<RestoreDesk>();
        var one = await runs.StartAsync(RestoreRules.JobKind, "Restore demo", RestoreDesk.Steps, "set-20261222-030000-daily demo");
        var all = await runs.StartAsync(RestoreRules.JobKind, "Restore all", RestoreDesk.Steps, "set-20261222-030000-daily all");
        var done = await runs.StartAsync(RestoreRules.JobKind, "Restore wiki", RestoreDesk.Steps, "set-20261222-030000-daily wiki");
        await runs.EndAsync(done);                                                                // an ended restore is no concern
        await rig.Kit.ScalarAsync($"insert into update_points (id, job, stack, version_before, version_after, created_at, expires_at) values ('{Guid.NewGuid()}', 'restore-{all}-shop', 'shop', 1, 1, now(), now() + interval '7 days')");
        Assert.Equal(2, await desk.NoticeInterruptedAsync(default));                              // "demo" of the one job, "shop" of the point of the other
        Assert.Equal("2", await rig.ScalarAsync("select count(*) from hub_messages where kind = 'restore_not_back'"));
        Assert.Equal("1", await rig.ScalarAsync("select count(*) from hub_messages where kind = 'restore_not_back' and dedupe = 'restore_not_back:shop'"));
        Assert.True(one > 0);
    }

    [Fact]
    public void The_log_of_a_restore_never_holds_the_last_line_of_a_programs_error_output_which_can_quote_rows()
    {
        const string row = "ERROR: duplicate key value violates unique constraint; DETAIL: Key (email)=(ines@example.com) already exists; INSERT secret-row-data";
        var line = "{\"data\": \"failed\", \"step\": \"db_restore\", \"reason\": " + System.Text.Json.JsonSerializer.Serialize(row) + "}";
        var safe = RestoreRules.SafeNote(line);
        Assert.Equal("data=failed step=db_restore", safe);
        Assert.DoesNotContain("secret-row-data", safe);
        Assert.DoesNotContain("example.com", safe);
        Assert.Equal("unreadable", RestoreRules.SafeNote("not json " + row));
        Assert.Equal("step=xysecret", RestoreRules.SafeNote("{\"step\": \"x y\\n secret!\"}"));            // spaces, control characters and signs are cut
    }

    private static async Task<byte[]> DecryptAsync(Rig rig, string set, string file)
    {
        var key = (await rig.Get<BackupKeys>().BackupKeyAsync(default))!;
        using var plain = new MemoryStream();
        await EncryptedStream.DecryptAsync(new MemoryStream(await File.ReadAllBytesAsync(Path.Combine(rig.SetDir(set), file))), plain, key, default);
        return plain.ToArray();
    }
}
