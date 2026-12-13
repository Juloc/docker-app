using System.Net;
using System.Net.Sockets;
using System.Text;
using Base.Core;
using Base.Data;
using DockerApp.Docker;
using DockerApp.Machine;
using DockerApp.Stacks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DockerApp.Tests;

/// <summary>The app's own tables (migration 001 of the set "app"), the store over them, the files a stack's version is written to, the history line, the check of what is good, and the check through the proxy (decision 66). Needs the test database (BASE_TEST_DB).</summary>
public class StackTests
{
    private static async Task<AppKit> StartAsync() => await AppKit.StartAsync(background: false);

    private static NpgsqlDataSource Db(AppKit kit) => kit.App.Services.GetRequiredService<NpgsqlDataSource>();

    private static async Task<string?> FailsAsync(NpgsqlDataSource db, string sql, params object[] args)
    {
        try { await db.ExecAsync(sql, default, args); return null; }
        catch (PostgresException e) { return e.ConstraintName ?? e.SqlState; }
    }

    [Fact]
    public async Task The_tables_check_names_kinds_authors_and_keep_a_version_number_once_per_stack()
    {
        await using var kit = await StartAsync();
        var db = Db(kit);
        var id = Guid.NewGuid();
        foreach (var bad in new[] { "Web", "-web", "we b", "", new string('a', 64), "web;" })
            Assert.NotNull(await FailsAsync(db, "insert into stacks (id, name, kind) values ($1, $2, 'family')", Guid.NewGuid(), bad));
        Assert.NotNull(await FailsAsync(db, "insert into stacks (id, name, kind) values ($1, 'web', 'mine')", Guid.NewGuid()));
        Assert.Null(await FailsAsync(db, "insert into stacks (id, name, kind) values ($1, 'web', 'family')", id));
        Assert.NotNull(await FailsAsync(db, "insert into stacks (id, name, kind) values ($1, 'web', 'core')", Guid.NewGuid()));                           // the name is unique
        Assert.Null(await FailsAsync(db, "insert into stack_versions (id, stack_id, version, compose, author_kind) values ($1, $2, 1, 'x', 'person')", Guid.NewGuid(), id));
        Assert.NotNull(await FailsAsync(db, "insert into stack_versions (id, stack_id, version, compose, author_kind) values ($1, $2, 1, 'y', 'person')", Guid.NewGuid(), id));   // unique (stack, version)
        Assert.NotNull(await FailsAsync(db, "insert into stack_versions (id, stack_id, version, compose, author_kind) values ($1, $2, 2, 'y', 'robot')", Guid.NewGuid(), id));
        Assert.NotNull(await FailsAsync(db, "insert into stack_versions (id, stack_id, version, compose, author_kind) values ($1, $2, 0, 'y', 'person')", Guid.NewGuid(), id));
        Assert.NotNull(await FailsAsync(db, "insert into stack_versions (id, stack_id, version, compose, author_kind) values ($1, $2, 2, 'y', 'person')", Guid.NewGuid(), Guid.NewGuid()));   // a stack that is not there
        Assert.NotNull(await FailsAsync(db, "update stacks set current_version = 7 where id = $1", id));                                                // a version that is not there
        Assert.Null(await FailsAsync(db, "update stacks set current_version = 1 where id = $1", id));
        Assert.Null(await FailsAsync(db, "delete from stacks where id = $1", id));                                                                       // its versions go with it
        Assert.Equal(0L, await db.ScalarAsync<long>("select count(*) from stack_versions", default));
    }

    [Fact]
    public async Task The_history_and_the_copies_keep_their_rules_and_have_the_indexes_the_pages_will_use()
    {
        await using var kit = await StartAsync();
        var db = Db(kit);
        Assert.Null(await FailsAsync(db, "insert into history (who_kind, action, stack, result) values ('docker', 'event.die', 'web', 'exited')"));
        Assert.NotNull(await FailsAsync(db, "insert into history (who_kind, action) values ('somebody', 'x')"));
        Assert.NotNull(await FailsAsync(db, "insert into history (who_kind, action, undo_state) values ('person', 'x', 'maybe')"));
        Assert.NotNull(await FailsAsync(db, "insert into history (who_kind, action) values ('person', '')"));
        var copy = Guid.NewGuid();
        Assert.NotNull(await FailsAsync(db, "insert into copies (id, kind, target, path, expires_at) values ($1, 'file', 'x', '/b', now() + interval '7 days')", copy));
        Assert.NotNull(await FailsAsync(db, "insert into copies (id, kind, target, path, expires_at) values ($1, 'volume', 'x', '/b', now() - interval '1 day')", copy));      // it cannot expire before it was made
        Assert.Null(await FailsAsync(db, "insert into copies (id, kind, target, path, size_bytes, expires_at) values ($1, 'volume', 'x', '/b', 10, now() + interval '7 days')", copy));
        Assert.Null(await FailsAsync(db, "insert into history (who_kind, action, copy_id, undo_state) values ('person', 'volume.delete', $1, 'available')", copy));
        Assert.Null(await FailsAsync(db, "delete from copies where id = $1", copy));                                                                     // the line stays, without its copy
        Assert.Equal(1L, await db.ScalarAsync<long>("select count(*) from history where action = 'volume.delete' and copy_id is null", default));
        var indexes = await db.QueryAsync("select indexdef from pg_indexes where schemaname = current_schema() and tablename = 'history'", r => r.GetString(0), default);
        Assert.Contains(indexes, i => i.Contains("(at DESC)"));
        Assert.Contains(indexes, i => i.Contains("(stack, at DESC)"));
    }

    [Fact]
    public async Task A_version_is_numbered_in_order_its_settings_are_sealed_and_open_only_through_the_store()
    {
        await using var kit = await StartAsync();
        var db = Db(kit);
        var store = kit.App.Services.GetRequiredService<StackStore>();
        await using var tx = await SqlTx.BeginAsync(db, default);
        var id = await store.CreateAsync(tx, new NewStack("web", "family", "app.example.com"), default);
        Assert.Equal(1, await store.AddVersionAsync(tx, id, new NewVersion("services: {}\n", "DB_PASSWORD=TOPSECRET\n", "first", "person", "Test Owner"), default));
        Assert.Equal(2, await store.AddVersionAsync(tx, id, new NewVersion("services: {a: {image: x:1}}\n", "", "no settings", "ai", "key", "a chat"), default));
        Assert.Null(await store.PreviousVersionAsync(tx, id, 1, default));
        Assert.Null(await store.PreviousVersionAsync(tx, id, 2, default));                                                        // version 1 never ran
        await store.SetCurrentAsync(tx, id, 1, default);
        Assert.Equal(1, await store.PreviousVersionAsync(tx, id, 2, default));
        await store.SetCurrentAsync(tx, id, 2, default);
        await store.SetDigestsAsync(tx, id, 1, new Dictionary<string, string> { ["web"] = "sha256:abc" }, default);
        var row = (await store.FindAsync(tx, "web", default))!;
        var one = (await store.VersionAsync(tx, id, 1, default))!;
        Assert.Equal((2, "app.example.com", true), (row.CurrentVersion, row.Address, row.AutoUpdate));
        Assert.Equal("DB_PASSWORD=TOPSECRET\n", one.Env);
        Assert.Equal("sha256:abc", one.Digests["web"]);
        Assert.Equal(("ai", "a chat", ""), ((await store.VersionAsync(tx, id, 2, default))!.AuthorKind, (await store.VersionAsync(tx, id, 2, default))!.Chat, (await store.VersionAsync(tx, id, 2, default))!.Env));
        // what the table holds is no text
        var raw = (await tx.QueryAsync("select env from stack_versions where version = 1", r => r.GetFieldValue<byte[]>(0), default)).Single();
        Assert.DoesNotContain("TOPSECRET", Encoding.UTF8.GetString(raw));
        Assert.Equal("null", (await tx.QueryAsync("select env from stack_versions where version = 2", r => r.IsDBNull(0) ? "null" : "set", default)).Single());          // no settings, no seal
        Assert.Null(await store.VersionAsync(tx, id, 9, default));
        await tx.CommitAsync(default);
        // a version cannot be moved to another row: opened with another row's id it does not open
        var secrets = kit.App.Services.GetRequiredService<Base.Accounts.SecretBox>();
        Assert.Null(secrets.Decrypt(raw, Guid.NewGuid()));
    }

    [Fact]
    public async Task Inputs_check_themselves_and_name_every_wrong_field_at_once()
    {
        var stack = new NewStack("Bad Name", "mine", "", new string('d', 64)).Check()!;
        Assert.Equal(["address", "database", "kind", "name"], stack.Fields!.Keys.Order());
        Assert.Null(new NewStack("web", "foreign").Check());
        var version = new NewVersion(" ", new string('e', NewVersion.MaxEnv + 1), new string('n', 501), "robot", new string('a', 65), new string('c', 101)).Check()!;
        Assert.Equal(["author", "author_id", "chat", "compose", "env", "note"], version.Fields!.Keys.Order());
        Assert.Null(new NewVersion("services: {}\n", "", "", "window", "").Check());
        var entry = new HistoryEntry("robot", new string('i', 65), null, "", new string('s', 64), null, new string('r', 301), null, "maybe").Check()!;
        Assert.Equal(["action", "result", "stack", "undo", "who", "who_id"], entry.Fields!.Keys.Order());
        Assert.Null(new HistoryEntry("docker", "", null, "event.die", "web", "web-1", "exited").Check());
        Assert.False(StackNames.IsValid("web\n"));                                                                  // `$` would let a newline through; the pattern ends with \z
    }

    [Fact]
    public async Task A_history_line_commits_or_goes_back_with_the_transaction_it_was_written_in()
    {
        await using var kit = await StartAsync();
        var db = Db(kit);
        var log = kit.App.Services.GetRequiredService<HistoryLog>();
        await using (var tx = await SqlTx.BeginAsync(db, default))
        {
            await log.AddAsync(tx, new HistoryEntry("person", "Test Owner", null, "stack.update", "web", "version 2", "started"), default);
            await tx.RollbackAsync();
        }
        Assert.Equal(0L, await db.ScalarAsync<long>("select count(*) from history", default));
        long id;
        await using (var tx = await SqlTx.BeginAsync(db, default))
        {
            id = await log.AddAsync(tx, new HistoryEntry("ai", "key", "a chat", "stack.update", "web", "version 2", "started"), default);
            await log.SetResultAsync(tx, id, "ok", default);
            await tx.CommitAsync(default);
        }
        Assert.Equal("ai|a chat|ok", await db.ScalarAsync<string>("select who_kind || '|' || chat || '|' || result from history where id = $1", default, id));
    }

    [Fact]
    public async Task A_stacks_files_are_written_whole_for_the_app_alone_and_a_scratch_copy_goes_away()
    {
        var data = Directory.CreateTempSubdirectory("stackfiles").FullName;
        try
        {
            var files = new StackFiles(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["BASE_DATA"] = data }).Build());
            var paths = files.Write("web", "services: {}\n", "A=1\n");
            Assert.Equal(Path.Combine(data, "stacks", "web", "compose.yml"), paths.Compose);
            files.Write("web", "services: {a: {image: x:2}}\n", "");
            Assert.Equal("services: {a: {image: x:2}}\n", File.ReadAllText(paths.Compose));
            Assert.Equal("", File.ReadAllText(paths.Env));                                                              // the .env file is there even without settings
            Assert.Equal(new[] { ".env", "compose.yml" }, Directory.GetFiles(Path.Combine(data, "stacks", "web")).Select(Path.GetFileName).Order());     // no temporary file is left
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(paths.Compose));
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(paths.Env));
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Path.Combine(data, "stacks", "web")));
            }
            string scratchFolder;
            using (var scratch = files.Scratch("web", "services: {}\n", "SECRET=1\n"))
            {
                scratchFolder = Path.GetDirectoryName(scratch.Paths.Compose)!;
                Assert.Equal("SECRET=1\n", File.ReadAllText(scratch.Paths.Env));
                Assert.Equal("services: {a: {image: x:2}}\n", File.ReadAllText(paths.Compose));                         // the stack's own file is not touched
            }
            Assert.False(Directory.Exists(scratchFolder));
            foreach (var bad in new[] { "../x", "A", "a/b", "", "-x", "web\n" }) Assert.Throws<ArgumentException>(() => files.Write(bad, "x", ""));
        }
        finally { Directory.Delete(data, true); }
    }

    private static ContainerFacts Box(string service, string image, string state = "running", string health = "none", int exit = 0, int restarts = 0) =>
        new("id", "demo-" + service + "-1", "demo", service, null, null, image, "sha256:0", state, state == "running", health, exit, false, restarts, null, [], null);

    [Fact]
    public void A_container_is_fine_when_it_runs_healthy_or_is_a_one_shot_that_ended_well_and_good_needs_the_right_images()
    {
        Assert.True(GuardWatch.Fine(Box("web", "x:1")));
        Assert.True(GuardWatch.Fine(Box("web", "x:1", health: "healthy")));
        Assert.False(GuardWatch.Fine(Box("web", "x:1", health: "unhealthy")));
        Assert.False(GuardWatch.Fine(Box("web", "x:1", health: "starting")));
        Assert.True(GuardWatch.Fine(Box("init", "x:1", "exited", exit: 0)));
        Assert.False(GuardWatch.Fine(Box("init", "x:1", "exited", exit: 3)));
        Assert.False(GuardWatch.Fine(Box("web", "x:1", "restarting")));
        var want = new Dictionary<string, string> { ["web"] = "x:2" };
        Assert.True(GuardWatch.IsGood([Box("web", "x:2"), Box("db", "postgres:18")], want));
        Assert.False(GuardWatch.IsGood([Box("web", "x:1"), Box("db", "postgres:18")], want));                          // the old version still runs: not a good update
        Assert.False(GuardWatch.IsGood([Box("web", "x:2", health: "unhealthy")], want));
        Assert.False(GuardWatch.IsGood([], want));
        Assert.False(GuardWatch.IsGood([Box("db", "postgres:18")], want));                                              // the changed service does not run at all
        Assert.False(GuardWatch.IsGood([Box("web", "x:2"), Box("web", "x:1")], want));
        Assert.True(GuardWatch.BrokenForGood([Box("web", "x:2", "dead")]));
        Assert.True(GuardWatch.BrokenForGood([Box("web", "x:2", "exited", exit: 1)]));
        Assert.True(GuardWatch.BrokenForGood([Box("web", "x:2", restarts: 4)]));
        Assert.False(GuardWatch.BrokenForGood([Box("web", "x:2", "exited", exit: 0), Box("db", "postgres:18", restarts: 3)]));
    }

    private sealed class OneAnswer(string status) : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        public string? Request;

        public int Port { get; private set; }

        public OneAnswer Start()
        {
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = Task.Run(async () =>
            {
                using var client = await _listener.AcceptTcpClientAsync();
                var stream = client.GetStream();
                var buffer = new byte[1024];
                var n = await stream.ReadAsync(buffer);
                Request = Encoding.ASCII.GetString(buffer, 0, n);
                await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Length: 0\r\n\r\n"));
            });
            return this;
        }

        public void Dispose() => _listener.Stop();
    }

    [Fact]
    public async Task The_check_through_the_proxy_asks_for_the_host_and_wants_the_status_of_the_row_and_nothing_else()
    {
        var probe = new HealthProbe(new ConfigurationBuilder().Build());
        using (var proxy = new OneAnswer("200 OK").Start())
            Assert.True(await probe.OkAsync(new DeployHealth("app.example.com", "/health", 200, false, proxy.Port), default));
        using (var proxy = new OneAnswer("200 OK").Start())
        {
            await probe.OkAsync(new DeployHealth("app.example.com", "/health", 200, false, proxy.Port), default);
            Assert.StartsWith("GET /health HTTP/1.1\r\nHost: app.example.com\r\n", proxy.Request);
        }
        using (var proxy = new OneAnswer("302 Found").Start())
            Assert.False(await probe.OkAsync(new DeployHealth("app.example.com", "/", 200, false, proxy.Port), default));        // a redirect is not followed and is not the status
        using (var proxy = new OneAnswer("503 Service Unavailable").Start())
            Assert.False(await probe.OkAsync(new DeployHealth("app.example.com", "/", 200, false, proxy.Port), default));
        using (var proxy = new OneAnswer("204 No Content").Start())
            Assert.True(await probe.OkAsync(new DeployHealth("app.example.com", "/", 204, false, proxy.Port), default));
        int closed;
        using (var l = new TcpListener(IPAddress.Loopback, 0)) { l.Start(); closed = ((IPEndPoint)l.LocalEndpoint).Port; }
        Assert.False(await probe.OkAsync(new DeployHealth("app.example.com", "/", 200, false, closed), default));              // nothing listens: not good, and no exception
    }
}
