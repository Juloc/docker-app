using Microsoft.Extensions.Configuration;
using System.Text.RegularExpressions;
using DockerApp.Databases;
using DockerApp.Machine;
using Npgsql;

namespace DockerApp.Tests;

/// <summary>
/// The rights of the shared database server (DESIGN 5, step D2), proven on a throwaway PostgreSQL 18 that stands in for the machine's shared server: <c>deploy/shared-db/bootstrap.sql</c> is run on it (with its names
/// made unique), then the installer makes and removes app databases as the docker app does. The first user of the throwaway server is the test's own superuser (BASE_TEST_DB); the docker app never uses one.
/// </summary>
/// <summary>
/// The classes that use the stand-in server share ONE <see cref="SharedServer"/> and run one after the other: the bootstrap takes the public connect right off <c>postgres</c> and <c>template1</c> and the end gives it back,
/// so two servers side by side changed the same rows of <c>pg_database</c> at once ("tuple concurrently updated") and one class's end opened what the other class's tests prove closed (TEST-01).
/// </summary>
[CollectionDefinition(Name)]
public sealed class SharedServerCollection : ICollectionFixture<SharedServer>
{
    public const string Name = "shared database server";
}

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
        // psql asks for each password with \password; here it is a statement (the throwaway values are made up here, nobody keeps them), and the other psql lines (\set) are left out
        sql = Regex.Replace(sql, @"^\\password (\w+)$", m => $"alter role {m.Groups[1].Value} password 'pw-" + (m.Groups[1].Value.StartsWith("installer") ? InstallerPassword[3..] : Guid.NewGuid().ToString("N")) + "';", RegexOptions.Multiline);
        sql = Regex.Replace(sql, @"^\\.*$", "", RegexOptions.Multiline);
        foreach (var statement in sql.Split(";\n").Select(s => string.Join('\n', s.Split('\n').Where(l => !l.TrimStart().StartsWith("--")))).Where(s => s.Trim().Length > 0))
            await SuperAsync(statement);
        // the machine has one docker app (a pool of at most 4 within the installer's limit of 5); here every test of the collection starts its own app, and up to two live at once beside this
        // fixture's pool, so the stand-in's installer gets room for them (on a busy runner the limit of 5 failed whole groups of install tests with "too many connections")
        await SuperAsync($"alter role {Installer} connection limit 40");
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

    /// <summary>The installer's own session, for the statements a test wants to make as it.</summary>
    public async Task<T?> InstallerScalarAsync<T>(string sql)
    {
        await using var conn = await InstallerSource.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return await cmd.ExecuteScalarAsync() is T v ? v : default;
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

    /// <summary>A statement as the test's superuser inside one app database (to put a table where an install left one).</summary>
    public async Task SuperInAsync(string database, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(_super.ConnectionString) { Database = database, Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<T?> SuperScalarAsync<T>(string database, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(_super.ConnectionString) { Database = database, Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return await cmd.ExecuteScalarAsync() is T v ? v : default;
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

    public string NewApp(string prefix = "t") => prefix + Suffix[..5] + Interlocked.Increment(ref _n);
    private static int _n = 100;
}

[Collection(SharedServerCollection.Name)]
public class DatabaseTests(SharedServer server)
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
    public async Task A_database_made_again_for_a_restore_is_only_the_apps_own_keeps_its_owner_and_limits_and_leaves_the_others_alone()
    {
        var app = server.NewApp("pt-a");
        var other = server.NewApp("pt-b");
        var made = await MakeAsync(app, new DbLimits(5, 7, 40, 9));
        var beside = await MakeAsync(other);
        var otherOid = await server.InstallerScalarAsync<uint>($"select oid from pg_database where datname = '{beside.Database}'");
        var before = await server.InstallerScalarAsync<uint>($"select oid from pg_database where datname = '{made.Database}'");
        var again = await DatabaseAdmin.RecreateAsync(server.InstallerSource, app, made.Database, default);
        Assert.True(again.Ok, again.Error?.Code);
        Assert.NotEqual(before, await server.InstallerScalarAsync<uint>($"select oid from pg_database where datname = '{made.Database}'"));          // dropped and made again
        Assert.Equal(otherOid, await server.InstallerScalarAsync<uint>($"select oid from pg_database where datname = '{beside.Database}'"));         // another app's database is not touched
        Assert.Equal(made.Role, await server.InstallerScalarAsync<string>($"select r.rolname from pg_database d join pg_roles r on r.oid = d.datdba where d.datname = '{made.Database}'"));
        Assert.Equal("7s", await server.InstallerScalarAsync<string>($"select split_part(c, '=', 2) from pg_db_role_setting s join pg_database d on d.oid = s.setdatabase, unnest(s.setconfig) c where d.datname = '{made.Database}' and c like 'statement_timeout=%'"));
        // another app's database, or a name that is not the app's, is refused before anything is dropped
        Assert.Equal("invalid", (await DatabaseAdmin.RecreateAsync(server.InstallerSource, app, beside.Database, default)).Error!.Code);
        Assert.Equal("invalid", (await DatabaseAdmin.RecreateAsync(server.InstallerSource, "postgres", "postgres", default)).Error!.Code);
        Assert.Equal(otherOid, await server.InstallerScalarAsync<uint>($"select oid from pg_database where datname = '{beside.Database}'"));
    }

    [Fact]
    public async Task The_connection_limit_of_a_role_is_changed_within_the_range_only_and_an_unknown_role_is_not_found()
    {
        var app = server.NewApp();
        var made = await MakeAsync(app);
        var set = await DatabaseAdmin.SetConnectionLimitAsync(server.InstallerSource, app, 12, default);
        Assert.True(set.Ok, set.Error?.Code);
        Assert.Equal(6, set.Value);                                         // the answer is the limit before
        Assert.Equal(12, Assert.Single((await DatabaseAdmin.ListAsync(server.InstallerSource, default)).Rows, r => r.Role == made.Role).ConnectionLimit);
        Assert.Equal(12, await DatabaseAdmin.ConnectionLimitAsync(server.InstallerSource, app, default));
        foreach (var bad in new[] { 1, 101, 0, -5 })
        {
            var refused = await DatabaseAdmin.SetConnectionLimitAsync(server.InstallerSource, app, bad, default);
            Assert.False(refused.Ok);
            Assert.Equal("invalid", refused.Error!.Code);
        }
        Assert.Equal(12, await DatabaseAdmin.ConnectionLimitAsync(server.InstallerSource, app, default));   // unchanged by the refusals
        Assert.True((await DatabaseAdmin.SetConnectionLimitAsync(server.InstallerSource, app, DbLimits.MinConnections, default)).Ok);
        Assert.True((await DatabaseAdmin.SetConnectionLimitAsync(server.InstallerSource, app, DbLimits.MaxConnections, default)).Ok);
        var unknown = await DatabaseAdmin.SetConnectionLimitAsync(server.InstallerSource, server.NewApp(), 10, default);
        Assert.Equal("db_missing", unknown.Error!.Code);
        Assert.Null(await DatabaseAdmin.ConnectionLimitAsync(server.InstallerSource, server.NewApp(), default));
        Assert.Equal("invalid", (await DatabaseAdmin.SetConnectionLimitAsync(server.InstallerSource, "Not Valid", 10, default)).Error!.Code);
    }

    [Fact]
    public async Task The_connection_limit_of_a_role_the_installer_did_not_make_is_not_touched()
    {
        // a core user of the stand-in server and a role made by hand are out of reach of the installer's change
        Assert.Equal("invalid", (await DatabaseAdmin.SetConnectionLimitAsync(server.InstallerSource, "julos", 10, default)).Error!.Code);   // reserved id
        Assert.Equal("db_missing", (await DatabaseAdmin.SetConnectionLimitAsync(server.InstallerSource, "postgres-x", 10, default)).Error!.Code);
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

    [Fact]
    public async Task A_cancelled_request_after_the_user_was_made_still_ends_whole()
    {
        var app = server.NewApp();
        using var cancel = new CancellationTokenSource();
        var made = await DatabaseAdmin.MakeAsync(server.InstallerSource, app, DbLimits.Default, DatabaseAdmin.NewPassword(), cancel.Token, null, step => { if (step == "role") cancel.Cancel(); });
        Assert.True(made.Ok, made.Error?.Code);                              // the later steps did not take the request's token
        await using var c = server.AsApp(made.Value); await c.OpenAsync();
        Assert.Equal("30s", await ShowAsync(c, "statement_timeout"));        // even the last step ran
    }

    [Fact]
    public async Task Any_failure_after_the_user_was_made_takes_back_everything()
    {
        foreach (var failAfter in new[] { "role", "grant", "database", "revoke" })
        {
            var app = server.NewApp();
            var made = await DatabaseAdmin.MakeAsync(server.InstallerSource, app, DbLimits.Default, "x", default, null, step => { if (step == failAfter) throw new TimeoutException("simulated: not a server error"); });
            Assert.Equal("db_failed", made.Error?.Code);
            Assert.False(await server.SuperScalarAsync<bool>($"select exists (select 1 from pg_roles where rolname = 'app_{app}') or exists (select 1 from pg_database where datname = 'app_{app}_g1')"), failAfter);
        }
    }

    [Fact]
    public async Task A_user_left_without_a_database_is_listed_and_can_be_removed()
    {
        // what a make leaves when even the rollback failed: a user the installer made (so it holds a membership in it), nothing else
        var app = server.NewApp("o");
        await using (var conn = await server.InstallerSource.OpenConnectionAsync())
        {
            await using var create = new NpgsqlCommand($"create role app_{app} login nosuperuser", conn); await create.ExecuteNonQueryAsync();
            await using var comment = new NpgsqlCommand($"comment on role app_{app} is 'app:{app}'", conn); await comment.ExecuteNonQueryAsync();
        }
        var (_, rows) = await DatabaseAdmin.ListAsync(server.InstallerSource, default);
        var row = Assert.Single(rows, r => r.Role == "app_" + app);
        Assert.Equal((app, ""), (row.App, row.Database));
        Assert.True((await DatabaseAdmin.RemoveAsync(server.InstallerSource, app, default)).Ok);
        Assert.False(await server.SuperScalarAsync<bool>($"select exists (select 1 from pg_roles where rolname = 'app_{app}')"));
        // a user without its comment, for an id with a dash: named back by turning the underscores into dashes, so the remove can take it
        var dashed = server.NewApp("d-x");
        await using (var conn = await server.InstallerSource.OpenConnectionAsync())
        { await using var create = new NpgsqlCommand($"create role app_{dashed.Replace('-', '_')} login nosuperuser", conn); await create.ExecuteNonQueryAsync(); }
        Assert.Contains((await DatabaseAdmin.ListAsync(server.InstallerSource, default)).Rows, r => r.App == dashed);
        Assert.True((await DatabaseAdmin.RemoveAsync(server.InstallerSource, dashed, default)).Ok);
        // and a user of the same look that the first user made is neither listed nor removable
        var foreign = server.NewApp("f");
        await server.SuperAsync($"create role app_{foreign} login");
        Assert.DoesNotContain((await DatabaseAdmin.ListAsync(server.InstallerSource, default)).Rows, r => r.Role == "app_" + foreign);
        Assert.Equal("db_not_ours", (await DatabaseAdmin.RemoveAsync(server.InstallerSource, foreign, default)).Error?.Code);
        await server.SuperAsync($"drop role app_{foreign}");
    }

    [Fact]
    public async Task One_app_cannot_make_another_apps_removal_fail_halfway()
    {
        var a = await MakeAsync(server.NewApp());
        var b = await MakeAsync(server.NewApp());
        // a grants connect on its own database to b's user: dropping b's user would fail on it after b's database was dropped
        await using (var c = server.AsApp(a)) { await c.OpenAsync(); await using var grant = new NpgsqlCommand($"grant connect on database {a.Database} to {b.Role}", c); await grant.ExecuteNonQueryAsync(); }
        // b makes its own database a template: a template cannot be dropped
        await using (var c = server.AsApp(b)) { await c.OpenAsync(); await using var t = new NpgsqlCommand($"alter database {b.Database} is_template true", c); await t.ExecuteNonQueryAsync(); }
        var removed = await DatabaseAdmin.RemoveAsync(server.InstallerSource, b.App, default);
        Assert.True(removed.Ok, removed.Error?.Code);
        Assert.False(await server.SuperScalarAsync<bool>($"select exists (select 1 from pg_roles where rolname = '{b.Role}') or exists (select 1 from pg_database where datname = '{b.Database}')"));
        Assert.True(await server.SuperScalarAsync<bool>($"select exists (select 1 from pg_database where datname = '{a.Database}')"));     // a is untouched
        await using var again = server.AsApp(a); await again.OpenAsync();
    }

    [Fact]
    public async Task A_right_the_installer_cannot_take_away_refuses_the_removal_before_anything_is_dropped()
    {
        var app = server.NewApp();
        var made = await MakeAsync(app);
        // the first user (or a core user) gives the app's user a right on a core database: the installer cannot act as that database's owner
        await server.SuperAsync($"grant connect on database julos_{server.Suffix} to {made.Role}");
        Assert.Equal("db_blocked", (await DatabaseAdmin.RemoveAsync(server.InstallerSource, app, default)).Error?.Code);
        Assert.True(await server.SuperScalarAsync<bool>($"select exists (select 1 from pg_roles where rolname = '{made.Role}') and exists (select 1 from pg_database where datname = '{made.Database}')"));
        await server.SuperAsync($"revoke connect on database julos_{server.Suffix} from {made.Role}");
        Assert.True((await DatabaseAdmin.RemoveAsync(server.InstallerSource, app, default)).Ok);

        // a right inside another app's database cannot be cleared from outside it either: refused, nothing dropped; removing the granting app first frees it
        var granter = server.NewApp(); var holder = server.NewApp();
        var g = await MakeAsync(granter); var h = await MakeAsync(holder);
        await using (var c = server.AsApp(g))
        {
            await c.OpenAsync();
            await using var t = new NpgsqlCommand($"create table t (a int); grant select on t to {h.Role}", c); await t.ExecuteNonQueryAsync();
        }
        Assert.Equal("db_blocked", (await DatabaseAdmin.RemoveAsync(server.InstallerSource, holder, default)).Error?.Code);
        Assert.True(await server.SuperScalarAsync<bool>($"select exists (select 1 from pg_database where datname = '{h.Database}')"));
        Assert.True((await DatabaseAdmin.RemoveAsync(server.InstallerSource, granter, default)).Ok);
        Assert.True((await DatabaseAdmin.RemoveAsync(server.InstallerSource, holder, default)).Ok);
    }

    [Fact]
    public async Task The_installer_sees_no_query_text_of_another_user_and_no_wide_statistics_right()
    {
        var made = await MakeAsync(server.NewApp());
        Assert.False(await server.InstallerScalarAsync<bool>("select pg_has_role(current_user, 'pg_read_all_stats', 'MEMBER') or pg_has_role(current_user, 'pg_monitor', 'MEMBER')"));
        await using var c = server.AsApp(made); await c.OpenAsync();
        await using var slow = new NpgsqlCommand("select pg_sleep(6)", c);
        var running = slow.ExecuteNonQueryAsync();
        try
        {
            await Task.Delay(800);
            var query = await server.InstallerScalarAsync<string>($"select query from pg_stat_activity where usename = '{made.Role}' limit 1");
            Assert.DoesNotContain("pg_sleep", query);                         // the text is "<insufficient privilege>"
            Assert.Equal(made.Database, await server.InstallerScalarAsync<string>($"select datname from pg_stat_activity where usename = '{made.Role}' limit 1"));   // name and database are what the count needs
        }
        finally { await running; }
    }
}

public class RemoveGuardTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    private static ContainerRow C(string name, string? app, string? stack, string state) =>
        new("id", name, stack, null, app, null, state, state == "running", "none", 0, false, 0, null, [], null, CatalogHint.None);

    private static MachineView View(params ContainerRow[] rows) => new(null, Now.AddSeconds(-5), null, [new StackView("s", rows)], CatalogState.Missing);

    [Fact]
    public void A_running_container_of_the_app_blocks_the_removal_however_it_is_named()
    {
        Assert.False(RemoveGuard.MayRemove(View(C("x-1", "todo", null, "running")), "todo", Now, out var r1)); Assert.Equal("running", r1);
        Assert.False(RemoveGuard.MayRemove(View(C("app-todo-g2", null, null, "restarting")), "todo", Now, out _));
        Assert.False(RemoveGuard.MayRemove(View(C("todo-web-1", null, "todo", "running")), "todo", Now, out _));
        Assert.False(RemoveGuard.MayRemove(View(C("app-todo-g1", null, null, "paused")), "todo", Now, out _));
        Assert.False(RemoveGuard.MayRemove(View(C("app-todo-g1-web-1", null, null, "running")), "todo", Now, out _));   // a Compose name of a generation
        Assert.False(RemoveGuard.MayRemove(View(C("/app-todo-g1-1", null, null, "running")), "todo", Now, out _));
        Assert.False(RemoveGuard.MayRemove(View(C("app-todo-g1-web-api-1", null, null, "running")), "todo", Now, out _));    // a service with a dash
        Assert.False(RemoveGuard.MayRemove(View(C("app-todo-g1-web.v2-1", null, null, "running")), "todo", Now, out _));     // and with a dot
    }

    [Fact]
    public void A_stopped_container_or_another_app_does_not_block()
    {
        Assert.True(RemoveGuard.MayRemove(View(C("app-todo-g1", "todo", null, "exited"), C("app-todo2-g1", "todo2", null, "running"), C("app-notes-g1", "notes", null, "running")), "todo", Now, out _));
    }

    [Fact]
    public void An_app_whose_id_starts_like_another_is_not_blocked_by_it()
    {
        // todo-x's containers are named app-todo-x-g1...: they are todo-x's, not todo's (and todo's are not todo-x's)
        var machine = View(C("app-todo-x-g1", null, null, "running"), C("app-todo-x-g1-web-1", null, null, "running"), C("app-todo-g2-g1", null, null, "running"));
        Assert.True(RemoveGuard.MayRemove(machine, "todo", Now, out _));                 // app-todo-g2-g1 is generation 1 of the app todo-g2, not generation "g2-g1" of todo
        Assert.False(RemoveGuard.MayRemove(machine, "todo-g2", Now, out _));
        Assert.True(RemoveGuard.MayRemove(View(C("app-todo-x-g1", null, null, "running")), "todo", Now, out _));
        Assert.False(RemoveGuard.MayRemove(View(C("app-todo-x-g1", null, null, "running")), "todo-x", Now, out _));
    }

    [Fact]
    public void When_the_machine_is_not_known_or_not_fresh_nothing_is_removed()
    {
        Assert.False(RemoveGuard.MayRemove(MachineView.NotRead, "todo", Now, out var reason));
        Assert.Equal("unknown", reason);
        // a failed look keeps the old stacks and their time: that is no knowledge
        Assert.False(RemoveGuard.MayRemove(View(C("app-notes-g1", "notes", null, "running")) with { Error = "unreachable" }, "todo", Now, out reason));
        Assert.Equal("unknown", reason);
        Assert.False(RemoveGuard.MayRemove(View() with { At = null }, "todo", Now, out _));
        Assert.False(RemoveGuard.MayRemove(View() with { At = Now.AddSeconds(-61) }, "todo", Now, out _));
        Assert.True(RemoveGuard.MayRemove(View() with { At = Now.AddSeconds(-59) }, "todo", Now, out _));
    }
}

public sealed class SharedDbTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("shared-db-").FullName;
    private SharedDb Make(TimeSpan? grace = null) => new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["BASE_DATA"] = _dir }).Build()) { Grace = grace ?? TimeSpan.FromMilliseconds(50) };
    private void Write(string text) => File.WriteAllText(Path.Combine(_dir, "shared-db.conf"), text);
    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void A_changed_connection_string_makes_a_new_data_source_and_the_old_one_is_let_go()
    {
        using var shared = Make();
        Assert.False(shared.Configured);
        Write("Host=192.0.2.1;Database=postgres;Username=installer;Password=one;Timeout=1");
        var first = shared.Source;
        Assert.NotNull(first);
        Assert.Same(first, shared.Source);                                   // unchanged: the same one
        Write("Host=192.0.2.2;Database=postgres;Username=installer;Password=two;Timeout=1");
        var second = shared.Source;
        Assert.NotNull(second);
        Assert.NotSame(first, second);
        Assert.Contains("192.0.2.2", second.ConnectionString);                  // the new string is the one in use (the driver hides the password in it)
        // the old one is disposed after the grace time by a timer: wait for it instead of a fixed sleep, which a busy CI runner overran (dev went red, 2026-12-07)
        var until = DateTime.UtcNow.AddSeconds(15);
        Exception? last = null;
        while (DateTime.UtcNow < until)
        {
            try { first.OpenConnection().Dispose(); } catch (ObjectDisposedException) { return; } catch (Exception e) { last = e; }
            Thread.Sleep(100);
        }
        Assert.Fail("the old data source was not disposed: " + last?.GetType().Name);
    }

    [Theory]
    [InlineData("DOCKER_SHARED_DB=Host=192.0.2.1;Username=installer;Password=pw")]
    [InlineData("postgresql://installer:pw@192.0.2.1/postgres")]
    [InlineData("Hots=192.0.2.1;Password=pw")]
    public void A_setting_that_cannot_be_read_is_a_state_not_a_crash(string text)
    {
        using var shared = Make();
        Write(text);
        Assert.Null(shared.Source);
        Assert.True(shared.Configured);
        Assert.True(shared.Unreadable);
        Write("Host=192.0.2.1;Database=postgres;Username=installer;Password=pw");   // corrected: works without a restart
        Assert.NotNull(shared.Source);
        Assert.False(shared.Unreadable);
    }
}
