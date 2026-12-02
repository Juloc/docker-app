using System.Text.RegularExpressions;
using DockerApp.Databases;
using DockerApp.Machine;
using Npgsql;

namespace DockerApp.Tests;

/// <summary>
/// The rights of the shared database server (DESIGN 5, step D2), proven on a throwaway PostgreSQL 18 that stands in for the machine's shared server: <c>deploy/shared-db/bootstrap.sql</c> is run on it (with its names
/// made unique), then the installer makes and removes app databases as the docker app does. The first user of the throwaway server is the test's own superuser (BASE_TEST_DB); the docker app never uses one.
/// </summary>
public sealed class SharedServer : IAsyncLifetime
{
    public readonly string Suffix = Guid.NewGuid().ToString("N")[..8];
    public string Installer => "installer_" + Suffix;
    public string Julos => "julos_" + Suffix;
    public string InstallerPassword { get; } = "pw-" + Guid.NewGuid().ToString("N");
    private NpgsqlConnectionStringBuilder _super = null!;
    public NpgsqlDataSource InstallerSource = null!;
    public string InstallerConnection = "";

    public async ValueTask InitializeAsync()
    {
        _super = new NpgsqlConnectionStringBuilder(TestDbGuard.Require("BASE_TEST_DB"));
        var sql = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "shared-db-bootstrap.sql"));
        sql = Regex.Replace(sql, @"\b(installer|julos|docker|proxy)\b", "$1_" + Suffix);
        foreach (var name in new[] { "installer", "julos", "docker", "proxy" }) sql = sql.Replace(":'" + name + "_password'", "'pw-" + (name == "installer" ? InstallerPassword[3..] : Guid.NewGuid().ToString("N")) + "'");
        foreach (var statement in sql.Split(";\n").Select(s => string.Join('\n', s.Split('\n').Where(l => !l.TrimStart().StartsWith("--")))).Where(s => s.Trim().Length > 0))
            await SuperAsync(statement);
        InstallerConnection = new NpgsqlConnectionStringBuilder(_super.ConnectionString) { Database = "postgres", Username = Installer, Password = "pw-" + InstallerPassword[3..], MaxPoolSize = 4 }.ConnectionString;
        InstallerSource = NpgsqlDataSource.Create(InstallerConnection);
    }

    public async ValueTask DisposeAsync()
    {
        InstallerSource.Dispose();
        NpgsqlConnection.ClearAllPools();
        // the stand-in server is a throwaway one, but its default databases get their public connect right back for the next test class
        await SuperAsync("grant connect on database postgres to public");
        await SuperAsync("grant connect on database template1 to public");
        // the app databases and users this class made (their names carry the suffix)
        var mine = Suffix[..5];
        foreach (var d in await NamesAsync($"select datname from pg_database where datname like 'app\\_%{mine}%'")) await SuperAsync($"drop database if exists {d} with (force)");
        foreach (var r in await NamesAsync($"select rolname from pg_roles where rolname like 'app\\_%{mine}%'")) await SuperAsync($"drop role if exists {r}");
        foreach (var d in new[] { "julos", "docker", "proxy" })
            await SuperAsync($"drop database if exists {d}_{Suffix} with (force)");
        foreach (var r in new[] { "julos", "docker", "proxy" }) await SuperAsync($"drop role if exists {r}_{Suffix}");
    }

    public async Task SuperAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(_super.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private async Task<List<string>> NamesAsync(string sql)
    {
        var names = new List<string>();
        await using var conn = new NpgsqlConnection(_super.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) names.Add(r.GetString(0));
        return names;
    }

    public async Task<T?> SuperScalarAsync<T>(string sql)
    {
        await using var conn = new NpgsqlConnection(_super.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return await cmd.ExecuteScalarAsync() is T v ? v : default;
    }

    /// <summary>A connection as an app's user, to the named database; no pool, so a closed connection is closed.</summary>
    public NpgsqlConnection AsApp(MadeDatabase made, string? database = null) =>
        new(new NpgsqlConnectionStringBuilder(_super.ConnectionString) { Database = database ?? made.Database, Username = made.Role, Password = made.Password, Pooling = false, Timeout = 5 }.ConnectionString);

    public string NewApp(string prefix = "t") => prefix + Suffix[..5] + Random.Shared.Next(100, 999);
}

public class DatabaseTests(SharedServer server) : IClassFixture<SharedServer>
{
    private static async Task<NpgsqlException> Fails(Func<Task> act) => await Assert.ThrowsAnyAsync<NpgsqlException>(act);

    private async Task<MadeDatabase> MakeAsync(string app, DbLimits? limits = null)
    {
        var made = await DatabaseAdmin.MakeAsync(server.InstallerSource, app, limits ?? DbLimits.Default, DatabaseAdmin.NewPassword(), default);
        Assert.True(made.Ok, made.Error?.Code);
        return made.Value;
    }

    private static async Task<string?> ShowAsync(NpgsqlConnection c, string setting)
    {
        await using var cmd = new NpgsqlCommand("show " + setting, c);
        return (string?)await cmd.ExecuteScalarAsync();
    }

    [Fact]
    public async Task An_app_gets_its_user_and_its_database_with_the_limits_as_defaults()
    {
        var app = server.NewApp("a-b");                                     // a dash in the id is an underscore in the names
        var made = await MakeAsync(app, new DbLimits(5, 7, 40, 9));
        Assert.Equal("app_" + app.Replace('-', '_'), made.Role);
        Assert.Equal(made.Role + "_g1", made.Database);
        await using var c = server.AsApp(made);
        await c.OpenAsync();
        Assert.Equal(("7s", "40s", "9s"), (await ShowAsync(c, "statement_timeout"), await ShowAsync(c, "idle_in_transaction_session_timeout"), await ShowAsync(c, "lock_timeout")));
        await using (var create = new NpgsqlCommand("create table t (a int)", c)) await create.ExecuteNonQueryAsync();   // it owns its database: it may build in it

        var (version, rows) = await DatabaseAdmin.ListAsync(server.InstallerSource, default);
        var row = Assert.Single(rows, r => r.Role == made.Role);
        Assert.Equal((app, made.Database, 5, "7s"), (row.App, row.Database, row.ConnectionLimit, row.Statement));
        Assert.True(row.SizeBytes > 0);
        Assert.Equal(1, row.Connections);                                   // this very connection
        Assert.StartsWith("18", version);                                   // the family's shared server is PostgreSQL 18 (DESIGN 6.1: the rights changed in 16)
    }

    [Fact]
    public async Task An_app_user_cannot_open_another_database_not_a_core_one_and_not_the_defaults()
    {
        var a = await MakeAsync(server.NewApp());
        var b = await MakeAsync(server.NewApp());
        foreach (var other in new[] { b.Database, "julos_" + server.Suffix, "docker_" + server.Suffix, "proxy_" + server.Suffix, "postgres", "template1" })
        {
            var e = await Fails(async () => { await using var c = server.AsApp(a, other); await c.OpenAsync(); });
            Assert.Equal("42501", (e as PostgresException)?.SqlState);       // insufficient_privilege: connect was taken away from everybody else
        }
        await using var own = server.AsApp(a); await own.OpenAsync();        // its own is open
    }

    [Fact]
    public async Task An_app_user_cannot_make_a_database_or_a_user_and_cannot_act_as_another()
    {
        var a = await MakeAsync(server.NewApp());
        var b = await MakeAsync(server.NewApp());
        await using var c = server.AsApp(a); await c.OpenAsync();
        foreach (var sql in new[] { "create database stolen_" + server.Suffix, "create role stolen_" + server.Suffix, "set role " + b.Role, "set role " + server.Installer, "set role " + server.Julos, "alter role " + b.Role + " password 'x'", "drop database " + b.Database })
        {
            var e = await Fails(async () => { await using var cmd = new NpgsqlCommand(sql, c); await cmd.ExecuteNonQueryAsync(); });
            Assert.Equal("42501", (e as PostgresException)?.SqlState);
        }
        await using var attempt = new NpgsqlCommand("select 1 from pg_database", c);
        await attempt.ExecuteScalarAsync();                                  // it may look at the catalog, which every user may; that is all
    }

    [Fact]
    public async Task The_installer_cannot_reach_the_core_databases_or_the_first_user()
    {
        await using var conn = await server.InstallerSource.OpenConnectionAsync();
        foreach (var sql in new[] { "set role " + server.Julos, "set role docker_" + server.Suffix, "drop role " + server.Julos, "drop database " + server.Julos, "alter role " + server.Julos + " password 'x'", "create database x_" + server.Suffix + " owner " + server.Julos })
        {
            var e = await Fails(async () => { await using var cmd = new NpgsqlCommand(sql, conn); await cmd.ExecuteNonQueryAsync(); });
            Assert.IsType<PostgresException>(e);
        }
        var denied = await Fails(async () =>
        {
            await using var c = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(server.InstallerConnection) { Database = "julos_" + server.Suffix, Pooling = false }.ConnectionString);
            await c.OpenAsync();
        });
        Assert.Equal("42501", (denied as PostgresException)?.SqlState);
        // and it never made them: the docker app's own removal refuses a core name and a user it did not make
        Assert.Equal("invalid", (await DatabaseAdmin.RemoveAsync(server.InstallerSource, "julos", default)).Error?.Code);
        // and it cannot make a user of more power than its own (a superuser, or one that bypasses the rights)
        foreach (var sql in new[] { "create role super_x_" + server.Suffix + " superuser", "create role bypass_x_" + server.Suffix + " bypassrls", "create role repl_x_" + server.Suffix + " replication" })
        {
            var e = await Fails(async () => { await using var cmd = new NpgsqlCommand(sql, conn); await cmd.ExecuteNonQueryAsync(); });
            Assert.Equal("42501", (e as PostgresException)?.SqlState);
        }
    }

    [Fact]
    public async Task The_connection_limit_holds()
    {
        var made = await MakeAsync(server.NewApp(), new DbLimits(3, 30, 60, 10));
        var open = new List<NpgsqlConnection>();
        try
        {
            for (var i = 0; i < 3; i++) { var c = server.AsApp(made); await c.OpenAsync(); open.Add(c); }
            var e = await Fails(async () => { await using var one = server.AsApp(made); await one.OpenAsync(); });
            Assert.Equal("53300", (e as PostgresException)?.SqlState);       // too_many_connections
        }
        finally { foreach (var c in open) await c.DisposeAsync(); }
        await using var again = server.AsApp(made); await again.OpenAsync();
    }

    [Fact]
    public async Task The_statement_limit_holds()
    {
        var made = await MakeAsync(server.NewApp(), new DbLimits(4, 1, 60, 10));
        await using var c = server.AsApp(made); await c.OpenAsync();
        var e = await Fails(async () => { await using var cmd = new NpgsqlCommand("select pg_sleep(4)", c); await cmd.ExecuteNonQueryAsync(); });
        Assert.Equal("57014", (e as PostgresException)?.SqlState);           // query_canceled by statement_timeout
    }

    [Fact]
    public async Task The_idle_in_transaction_limit_holds()
    {
        var made = await MakeAsync(server.NewApp(), new DbLimits(4, 30, 1, 10));
        await using var c = server.AsApp(made); await c.OpenAsync();
        await using (var begin = new NpgsqlCommand("begin", c)) await begin.ExecuteNonQueryAsync();
        await Task.Delay(2500);
        await Fails(async () => { await using var cmd = new NpgsqlCommand("select 1", c); await cmd.ExecuteNonQueryAsync(); });   // the server ended the session
    }

    [Fact]
    public async Task The_lock_wait_limit_holds()
    {
        var made = await MakeAsync(server.NewApp(), new DbLimits(4, 30, 30, 1));
        await using var a = server.AsApp(made); await a.OpenAsync();
        await using var b = server.AsApp(made); await b.OpenAsync();
        await using (var create = new NpgsqlCommand("create table t (a int)", a)) await create.ExecuteNonQueryAsync();
        await using (var hold = new NpgsqlCommand("begin; lock table t in access exclusive mode", a)) await hold.ExecuteNonQueryAsync();
        var e = await Fails(async () => { await using var cmd = new NpgsqlCommand("select * from t", b); await cmd.ExecuteNonQueryAsync(); });
        Assert.Equal("55P03", (e as PostgresException)?.SqlState);           // lock_not_available by lock_timeout
    }

    [Fact]
    public async Task Making_twice_is_refused_and_a_bad_id_never_reaches_the_server()
    {
        var app = server.NewApp();
        await MakeAsync(app);
        Assert.Equal("db_exists", (await DatabaseAdmin.MakeAsync(server.InstallerSource, app, DbLimits.Default, "x", default)).Error?.Code);
        foreach (var bad in new[] { "julos", "installer", "Upper", "a_b", "a b", "a;drop role x", "1abc", "", new string('a', 40), "a\"b", "a'b" })
            Assert.Equal("invalid", (await DatabaseAdmin.MakeAsync(server.InstallerSource, bad, DbLimits.Default, "x", default)).Error?.Code);
    }

    [Fact]
    public async Task A_dangerous_password_or_name_cannot_change_the_statement()
    {
        // the password goes through the server's quoting: a quote in it is a quote in the password
        var app = server.NewApp();
        var made = await DatabaseAdmin.MakeAsync(server.InstallerSource, app, DbLimits.Default, "it's'; drop role " + server.Installer + "; --", default);
        Assert.True(made.Ok);
        await using var c = server.AsApp(made.Value); await c.OpenAsync();
        await using var installer = await server.InstallerSource.OpenConnectionAsync();      // the installer is still there
    }

    [Fact]
    public async Task Removing_drops_the_databases_and_the_user_and_nothing_else()
    {
        var keep = await MakeAsync(server.NewApp());
        var app = server.NewApp();
        var made = await MakeAsync(app);
        Assert.True((await DatabaseAdmin.RemoveAsync(server.InstallerSource, app, default)).Ok);
        Assert.False(await server.SuperScalarAsync<bool>($"select exists (select 1 from pg_roles where rolname = '{made.Role}') or exists (select 1 from pg_database where datname = '{made.Database}')"));
        Assert.True(await server.SuperScalarAsync<bool>($"select exists (select 1 from pg_database where datname = '{keep.Database}')"));
        Assert.Equal("db_missing", (await DatabaseAdmin.RemoveAsync(server.InstallerSource, app, default)).Error?.Code);
    }

    [Fact]
    public async Task Removing_is_refused_while_someone_is_connected_and_for_a_user_the_installer_did_not_make()
    {
        var app = server.NewApp();
        var made = await MakeAsync(app);
        await using (var c = server.AsApp(made))
        {
            await c.OpenAsync();
            Assert.Equal("db_in_use", (await DatabaseAdmin.RemoveAsync(server.InstallerSource, app, default)).Error?.Code);   // no FORCE
        }
        // a role named like an app's, made by the first user: the installer holds no right on it
        var foreign = server.NewApp("f");
        await server.SuperAsync($"create role app_{foreign} login");
        await server.SuperAsync($"create database app_{foreign}_g1 owner app_{foreign}");
        Assert.Equal("db_not_ours", (await DatabaseAdmin.RemoveAsync(server.InstallerSource, foreign, default)).Error?.Code);
        Assert.True(await server.SuperScalarAsync<bool>($"select exists (select 1 from pg_database where datname = 'app_{foreign}_g1')"));
        await server.SuperAsync($"drop database app_{foreign}_g1");
        await server.SuperAsync($"drop role app_{foreign}");
        Assert.True((await DatabaseAdmin.RemoveAsync(server.InstallerSource, app, default)).Ok);
    }

    [Fact]
    public async Task The_list_shows_only_what_the_installer_made_and_nothing_of_the_core()
    {
        var made = await MakeAsync(server.NewApp());
        var (_, rows) = await DatabaseAdmin.ListAsync(server.InstallerSource, default);
        Assert.Contains(rows, r => r.Role == made.Role);
        Assert.All(rows, r => Assert.StartsWith("app_", r.Database));
        Assert.DoesNotContain(rows, r => r.Database.Contains(server.Suffix + "x"));
    }
}

public class RemoveGuardTests
{
    private static ContainerRow C(string name, string? app, string? stack, string state) =>
        new("id", name, stack, null, app, null, state, state == "running", "none", 0, false, 0, null, [], null, CatalogHint.None);

    private static MachineView View(params ContainerRow[] rows) => new(null, DateTimeOffset.UnixEpoch, null, [new StackView("s", rows)], CatalogState.Missing);

    [Fact]
    public void A_running_container_of_the_app_blocks_the_removal_however_it_is_named()
    {
        Assert.False(RemoveGuard.MayRemove(View(C("x-1", "todo", null, "running")), "todo", out var r1)); Assert.Equal("running", r1);
        Assert.False(RemoveGuard.MayRemove(View(C("app-todo-g2", null, null, "restarting")), "todo", out _));
        Assert.False(RemoveGuard.MayRemove(View(C("todo-web-1", null, "todo", "running")), "todo", out _));
        Assert.False(RemoveGuard.MayRemove(View(C("app-todo-g1", null, null, "paused")), "todo", out _));
    }

    [Fact]
    public void A_stopped_container_or_another_app_does_not_block()
    {
        Assert.True(RemoveGuard.MayRemove(View(C("app-todo-g1", "todo", null, "exited"), C("app-todo2-g1", "todo2", null, "running"), C("app-notes-g1", "notes", null, "running")), "todo", out _));
    }

    [Fact]
    public void When_the_machine_is_not_known_nothing_is_removed()
    {
        Assert.False(RemoveGuard.MayRemove(MachineView.NotRead, "todo", out var reason));
        Assert.Equal("unknown", reason);
    }
}
