using System.Security.Cryptography;
using Base.Core;
using Base.Service;
using DockerApp.Databases;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace DockerApp;

/// <summary>
/// Makes, lists and removes an app's user and database on the shared server, as plain SQL by the installer (DESIGN 5.2, 5.3). The installer is the user of the connection; the first user is never used here.
/// Names and values never travel as text inside a statement of ours: the server's own <c>format()</c> quotes every identifier (%I) and literal (%L), and a name is checked against a pattern before that.
/// One statement per command, because CREATE DATABASE cannot run in a block.
/// </summary>
public static class DatabaseAdmin
{
    public static string NewPassword() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));

    /// <summary>
    /// Makes the user and the database of generation 1. Conflict when either exists. Once the user exists the request's token is let go: the steps after it and the rollback run to their end, so a cancelled or slow request
    /// leaves either all of it or nothing. Whatever fails after that point (any exception, not only the server's) takes away what was made; if even that fails, the user stays and the list shows it with a remove.
    /// <paramref name="afterStep"/> is for the tests only (it is called with the name of each step that has run).
    /// </summary>
    public static async Task<Result<MadeDatabase>> MakeAsync(NpgsqlDataSource server, string app, DbLimits limits, string password, CancellationToken ct, ILogger? log = null, Action<string>? afterStep = null)
    {
        if (!DbNames.ValidId(app)) return Error.Invalid("invalid", "Not a valid app id.");
        var role = DbNames.Role(app);
        var database = DbNames.Database(app);
        await using var conn = await server.OpenConnectionAsync(ct);
        if (await ScalarAsync<bool>(conn, "select exists (select 1 from pg_roles where rolname = $1) or exists (select 1 from pg_database where datname = $2)", ct, role, database))
            return Error.Conflict("db_exists", "This app has a database already.");
        var me = (await ScalarAsync<string>(conn, "select session_user", ct))!;
        var roleMade = false;
        var go = ct;
        try
        {
            // 1. the user: may sign in, may do nothing else, and has a connection limit
            await RunAsync(conn, "create role %I login nosuperuser nocreatedb nocreaterole noinherit noreplication nobypassrls connection limit %s password %L", go, role, limits.Connections.ToString(), password);
            roleMade = true;
            go = CancellationToken.None;
            afterStep?.Invoke("role");
            // the app's own id (a dash is an underscore in the user's name), so the page can name it and remove it by its id
            await RunAsync(conn, "comment on role %I is %L", go, role, "app:" + app);
            afterStep?.Invoke("comment");
            // the installer may act as it for the next steps only (PostgreSQL 16 and later: a user that makes users is not a member of them, and an owner of another user's database must be able to SET ROLE)
            await RunAsync(conn, "grant %I to %I with inherit false, set true", go, role, me);
            afterStep?.Invoke("grant");
            // 2. the database, owned by that user
            await RunAsync(conn, "create database %I owner %I", go, database, role);
            afterStep?.Invoke("database");
            // 3. connect is taken away from everybody else (public has it by default)
            await RunAsync(conn, "set role %I", go, role);
            try { await RunAsync(conn, "revoke all on database %I from public", go, database); }
            finally { await new NpgsqlCommand("reset role", conn).ExecuteNonQueryAsync(CancellationToken.None); }
            afterStep?.Invoke("revoke");
            // 4. the time limits, as defaults of that user in that database
            await RunAsync(conn, "alter role %I in database %I set statement_timeout = %L", go, role, database, limits.StatementSeconds + "s");
            await RunAsync(conn, "alter role %I in database %I set idle_in_transaction_session_timeout = %L", go, role, database, limits.IdleSeconds + "s");
            await RunAsync(conn, "alter role %I in database %I set lock_timeout = %L", go, role, database, limits.LockSeconds + "s");
        }
        catch (Exception e) when (roleMade || e is PostgresException)
        {
            log?.LogWarning(e, "Making the database of {App} failed", app);
            if (roleMade && !await RollBackAsync(server, role, log))
                return Error.Conflict("db_left", "The server refused a step and a part is left: the user is in the list, remove it there.");
            return Error.Conflict("db_failed", "The server refused a step; nothing was kept.");
        }
        return new MadeDatabase(app, database, role, password);
    }

    /// <summary>Takes away what a failed make left, on a connection of its own (the first may be broken by the failure), without the request's token. Never throws; false when something is left.</summary>
    private static async Task<bool> RollBackAsync(NpgsqlDataSource server, string role, ILogger? log)
    {
        try
        {
            await using var conn = await server.OpenConnectionAsync(CancellationToken.None);
            await DropAsync(conn, role, CancellationToken.None);
            return true;
        }
        catch (Exception e)
        {
            log?.LogError(e, "Taking back a half-made database of {Role} failed; the user stays in the list", role);
            return false;
        }
    }

    /// <summary>
    /// Removes an app's databases and its user. Refused for a reserved id, for a user that does not look like an app's, for a user the installer did not make (a membership in it: so the core's users and anything made by
    /// hand are out), for a database that someone is connected to (no FORCE: a connection means the app still runs), and for anything that would make the removal fail halfway: a right the user holds on something the
    /// installer cannot take away again. All of that is refused BEFORE a database is dropped. What an app's owner can do to make a removal fail is cleared first: its database may be made a template, and another app's database
    /// may have granted it connect (an app owner may grant on its own database).
    /// </summary>
    /// <summary>
    /// How many relations (tables, views, sequences, indexes ...) an app's database holds, looked at as the app's own user: zero means nothing was ever made in it (an install that failed before the app ran). Null when it cannot be told (the
    /// connection fails, the user cannot read): unsure is never zero (decision 73, nothing deletes data on a guess). The password is the one the install generated; it is not kept anywhere else.
    /// </summary>
    public static async Task<long?> CountRelationsAsync(string host, int port, string app, string password, CancellationToken ct)
    {
        try
        {
            var text = new NpgsqlConnectionStringBuilder { Host = host, Port = port, Database = DbNames.Database(app), Username = DbNames.Role(app), Password = password, Pooling = false, Timeout = 5, CommandTimeout = 10, GssEncryptionMode = GssEncryptionMode.Disable }.ConnectionString;
            await using var conn = new NpgsqlConnection(text);
            await conn.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand("select count(*) from pg_class c join pg_namespace n on n.oid = c.relnamespace where n.nspname not in ('pg_catalog', 'information_schema', 'pg_toast') and n.nspname not like 'pg_temp%'", conn);
            return (long?)await cmd.ExecuteScalarAsync(ct);
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or TimeoutException or IOException) { return null; }
    }

    public static async Task<Result<None>> RemoveAsync(NpgsqlDataSource server, string app, CancellationToken ct, ILogger? log = null, List<string>? dropped = null)
    {
        if (!DbNames.ValidId(app)) return Error.Invalid("invalid", "Not a valid app id.");
        var role = DbNames.Role(app);
        await using var conn = await server.OpenConnectionAsync(ct);
        if (!await ScalarAsync<bool>(conn, "select exists (select 1 from pg_roles where rolname = $1)", ct, role)) return Error.NotFound("db_missing", "This app has no database.");
        if (!await MadeByInstallerAsync(conn, role, ct)) return Error.Forbidden("db_not_ours", "This database was not made by the installer.");
        try
        {
            // a user whose make stopped before its own grant: the installer may give itself the right to act as it
            if (!await ScalarAsync<bool>(conn, "select pg_has_role(current_user, $1, 'SET')", ct, role))
                await RunAsync(conn, "grant %I to %I with inherit false, set true", ct, role, (await ScalarAsync<string>(conn, "select session_user", ct))!);

            // 1. look: what the user owns, who is connected, what else the server holds against the user
            var owned = await OwnedAsync(conn, role, ct);
            if (owned.Count > 0 && await ScalarAsync<bool>(conn, "select exists (select 1 from pg_stat_activity where datname = any($1))", ct, (object)owned.ToArray()))
                return Error.Conflict("db_in_use", "Someone is still connected to this database.");
            var blockers = await BlockersAsync(conn, role, owned, ct);
            if (blockers.Any(b => !b.Clearable)) return Error.Conflict("db_blocked", "The user holds rights the installer cannot take away; nothing was removed.");

            // 2. clear what the apps' own owners could have done (no drop yet)
            foreach (var b in blockers)
                await AsAsync(conn, b.Owner!, "revoke all on database %I from %I", ct, b.Database!, role);
            if ((await BlockersAsync(conn, role, owned, ct)).Count > 0) return Error.Conflict("db_blocked", "The user holds rights the installer cannot take away; nothing was removed.");
        }
        catch (PostgresException e) { log?.LogWarning(e, "Looking at the removal of {App} failed", app); return Error.Conflict("db_failed", "The server refused a step; nothing was removed."); }

        // 3. drop: the databases, then the user
        try { await DropAsync(conn, role, ct, dropped); }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.ObjectInUse) { return Error.Conflict("db_in_use", "Someone is still connected to this database."); }
        catch (PostgresException e)
        {
            log?.LogWarning(e, "Removing {App} stopped halfway", app);
            return Error.Conflict("db_left", "The server refused a step. A part may be removed; what is left stays in the list, try the remove again.");
        }
        return default(None);
    }

    /// <summary>The settings an app's role has in its database (the three time limits the make gives it); anything else is not put back.</summary>
    private static readonly string[] RoleSettingNames = ["statement_timeout", "idle_in_transaction_session_timeout", "lock_timeout"];

    /// <summary>
    /// Makes an app's database empty again for a restore of its dump (decision 187): drops THAT database (the app's own, named like its role, never another) and makes it again owned by the app's user, with the connect right taken from everybody else and the time
    /// limits the role had in it (they belong to the database and go with it). Refused for an id that is no app's, a user the installer did not make, a database that does not belong to the user and one that someone is connected to (no FORCE: the app must be stopped).
    /// Nothing is dropped before every refusal has been looked at; the answer is the database's name.
    /// </summary>
    public static async Task<Result<string>> RecreateAsync(NpgsqlDataSource server, string app, string database, CancellationToken ct, ILogger? log = null)
    {
        if (!DbNames.ValidId(app)) return Error.Invalid("invalid", "Not a valid app id.");
        var role = DbNames.Role(app);
        if (!System.Text.RegularExpressions.Regex.IsMatch(database, "^" + role + "_g[0-9]+$")) return Error.Invalid("invalid", "That is not the database of this app.");
        await using var conn = await server.OpenConnectionAsync(ct);
        if (!await ScalarAsync<bool>(conn, "select exists (select 1 from pg_roles where rolname = $1)", ct, role)) return Error.NotFound("db_missing", "This app has no database.");
        if (!await MadeByInstallerAsync(conn, role, ct)) return Error.Forbidden("db_not_ours", "This database was not made by the installer.");
        try
        {
            if (!await ScalarAsync<bool>(conn, "select pg_has_role(current_user, $1, 'SET')", ct, role))
                await RunAsync(conn, "grant %I to %I with inherit false, set true", ct, role, (await ScalarAsync<string>(conn, "select session_user", ct))!);
            if (await ScalarAsync<bool>(conn, "select exists (select 1 from pg_stat_activity where datname = $1)", ct, database)) return Error.Conflict("db_in_use", "Someone is still connected to this database.");
            var settings = new List<(string Name, string Value)>();
            await using (var cmd = new NpgsqlCommand("select s.setconfig from pg_db_role_setting s join pg_database d on d.oid = s.setdatabase join pg_roles r on r.oid = s.setrole where d.datname = $1 and r.rolname = $2", conn) { Parameters = { new() { Value = database }, new() { Value = role } } })
            await using (var rows = await cmd.ExecuteReaderAsync(ct))
                while (await rows.ReadAsync(ct))
                    foreach (var entry in rows.GetFieldValue<string[]>(0).Select(c => c.Split('=', 2)).Where(p => p.Length == 2 && RoleSettingNames.Contains(p[0])))
                        settings.Add((entry[0], entry[1]));
            if (await ScalarAsync<bool>(conn, "select exists (select 1 from pg_database d join pg_roles r on r.oid = d.datdba where d.datname = $1 and r.rolname <> $2)", ct, database, role)) return Error.Forbidden("db_not_ours", "This database is not the user's own.");
            if (await ScalarAsync<bool>(conn, "select exists (select 1 from pg_database where datname = $1)", ct, database))
            {
                await AsAsync(conn, role, "alter database %I is_template false", ct, database);
                await AsAsync(conn, role, "drop database %I", ct, database);
            }
            await RunAsync(conn, "create database %I owner %I", ct, database, role);
            await RunAsync(conn, "set role %I", ct, role);
            try { await RunAsync(conn, "revoke all on database %I from public", ct, database); }
            finally { await new NpgsqlCommand("reset role", conn).ExecuteNonQueryAsync(CancellationToken.None); }
            foreach (var (name, value) in settings) await RunAsync(conn, "alter role %I in database %I set %s = %L", ct, role, database, name, value);
        }
        catch (PostgresException e)
        {
            log?.LogWarning(e, "Making the database of {App} again failed", app);
            return Error.Conflict("db_failed", "The server refused a step.");
        }
        return database;
    }

    /// <summary>One the installer made: it holds a membership in it (the grant PostgreSQL 16 gives the maker of a role, or the one of Make), and it is no superuser.</summary>
    private static async Task<bool> MadeByInstallerAsync(NpgsqlConnection conn, string role, CancellationToken ct) =>
        await ScalarAsync<bool>(conn, "select not r.rolsuper and exists (select 1 from pg_auth_members m where m.roleid = r.oid and m.member = (select oid from pg_roles where rolname = current_user)) from pg_roles r where r.rolname = $1", ct, role);

    /// <summary>The connection limit of an app's role (-1: none), null when the role is not there or the server cannot be asked (the caller then takes the default).</summary>
    public static async Task<int?> ConnectionLimitAsync(NpgsqlDataSource server, string app, CancellationToken ct)
    {
        if (!DbNames.ValidId(app)) return null;
        try
        {
            await using var conn = await server.OpenConnectionAsync(ct);
            return await ScalarAsync<int?>(conn, "select rolconnlimit from pg_roles where rolname = $1", ct, DbNames.Role(app));
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or TimeoutException or IOException) { return null; }
    }

    /// <summary>
    /// Sets the connection limit of an app's role (the range of <see cref="DbLimits"/>, as the make takes it). Not found for a role that is not there, forbidden for one the installer did not make. The answer is the limit that was set before (-1: none).
    /// </summary>
    public static async Task<Result<int>> SetConnectionLimitAsync(NpgsqlDataSource server, string app, int connections, CancellationToken ct, ILogger? log = null)
    {
        if (!DbNames.ValidId(app)) return Error.Invalid("invalid", "Not a valid app id.");
        var v = new Validator();
        v.Int("connections", connections, DbLimits.MinConnections, DbLimits.MaxConnections);
        if (v.Error is { } wrong) return wrong;
        var role = DbNames.Role(app);
        await using var conn = await server.OpenConnectionAsync(ct);
        if (await ScalarAsync<int?>(conn, "select rolconnlimit from pg_roles where rolname = $1", ct, role) is not { } old) return Error.NotFound("db_missing", "This app has no database.");
        if (!await MadeByInstallerAsync(conn, role, ct)) return Error.Forbidden("db_not_ours", "This database was not made by the installer.");
        try { await RunAsync(conn, "alter role %I connection limit %s", ct, role, connections.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        catch (PostgresException e) { log?.LogWarning(e, "Changing the connection limit of {App} failed", app); return Error.Conflict("db_failed", "The server refused the change."); }
        return old;
    }

    private sealed record Blocker(string? Database, string? Owner, bool Clearable);

    /// <summary>The databases this very user owns that are named like an app's.</summary>
    private static async Task<List<string>> OwnedAsync(NpgsqlConnection conn, string role, CancellationToken ct)
    {
        var owned = new List<string>();
        await using var cmd = new NpgsqlCommand("select d.datname from pg_database d join pg_roles r on r.oid = d.datdba where r.rolname = $1 and d.datname ~ ('^' || $1 || '_g[0-9]+$') order by d.datname", conn) { Parameters = { new() { Value = role } } };
        await using var rows = await cmd.ExecuteReaderAsync(ct);
        while (await rows.ReadAsync(ct)) owned.Add(rows.GetString(0));
        return owned;
    }

    /// <summary>
    /// What the server records against the user besides its own databases (the shared dependency table, which every user may read): a right on another database (clearable when that database's owner is one the installer can
    /// act as), anything else (a right or an object in a database that is not the user's own, a tablespace): not clearable.
    /// </summary>
    private static async Task<List<Blocker>> BlockersAsync(NpgsqlConnection conn, string role, List<string> owned, CancellationToken ct)
    {
        var blockers = new List<Blocker>();
        await using var cmd = new NpgsqlCommand("""
            select s.classid = 'pg_database'::regclass, d.datname, o.rolname, s.deptype::text, s.dbid <> 0 and s.dbid = any (select oid from pg_database where datname = any($2)),
                   coalesce(pg_has_role(current_user, o.oid, 'SET') and not o.rolsuper, false)
            from pg_shdepend s
            join pg_roles r on r.oid = s.refobjid
            left join pg_database d on s.classid = 'pg_database'::regclass and d.oid = s.objid
            left join pg_roles o on o.oid = d.datdba
            where s.refclassid = 'pg_authid'::regclass and r.rolname = $1
            """, conn) { Parameters = { new() { Value = role }, new() { Value = owned.ToArray() } } };
        await using var rows = await cmd.ExecuteReaderAsync(ct);
        while (await rows.ReadAsync(ct))
        {
            var isDatabase = rows.GetBoolean(0);
            var name = rows.IsDBNull(1) ? null : rows.GetString(1);
            var ownerName = rows.IsDBNull(2) ? null : rows.GetString(2);
            if (isDatabase && name is not null && owned.Contains(name)) continue;       // its own database: goes with the drop
            if (!isDatabase && rows.GetBoolean(4)) continue;                             // something inside its own database: goes with the drop
            blockers.Add(new Blocker(name, ownerName, isDatabase && rows.GetString(3) == "a" && ownerName is not null && rows.GetBoolean(5)));
        }
        return blockers;
    }

    /// <summary>Runs one statement as another user (the installer's SET right), and back to itself.</summary>
    private static async Task AsAsync(NpgsqlConnection conn, string actor, string template, CancellationToken ct, params string[] values)
    {
        await RunAsync(conn, "set role %I", ct, actor);
        try { await RunAsync(conn, template, ct, values); }
        finally { await new NpgsqlCommand("reset role", conn).ExecuteNonQueryAsync(CancellationToken.None); }
    }

    /// <summary>Drops the user's databases (each made no template first: an owner may set that on its own database) and then the user.</summary>
    private static async Task DropAsync(NpgsqlConnection conn, string role, CancellationToken ct, List<string>? dropped = null)
    {
        foreach (var name in await OwnedAsync(conn, role, ct))
        {
            await AsAsync(conn, role, "alter database %I is_template false", ct, name);
            await AsAsync(conn, role, "drop database %I", ct, name);
            dropped?.Add(name);
        }
        await RunAsync(conn, "drop role %I", ct, role);
        dropped?.Add(role);
    }

    /// <summary>
    /// The apps' databases with size, connections and limits. A size is read by acting as the app's user (the installer holds SET on each user it made, so it needs no extra right to see a database it cannot open); connections
    /// are rows of the activity view, which show a database's name to everybody and the text of a query only to its own user. A user without a database (a make that stopped halfway) is listed with an empty database, so it can be removed.
    /// </summary>
    public static async Task<(string Server, IReadOnlyList<DatabaseRow> Rows)> ListAsync(NpgsqlDataSource server, CancellationToken ct)
    {
        await using var conn = await server.OpenConnectionAsync(ct);
        var version = await ScalarAsync<string>(conn, "select current_setting('server_version')", ct) ?? "?";
        var rows = new List<(DatabaseRow Row, bool CanSet)>();
        await using (var cmd = new NpgsqlCommand("""
            select coalesce(substring(shobj_description(r.oid, 'pg_authid') from '^app:([a-z][a-z0-9-]*)$'), replace(substr(r.rolname, 5), '_', '-')), coalesce(d.datname, ''), r.rolname,
                   (select count(*) from pg_stat_activity a where a.datid = d.oid)::int, r.rolconnlimit,
                   (select setconfig from pg_db_role_setting s where s.setdatabase = d.oid and s.setrole = r.oid),
                   pg_has_role(current_user, r.oid, 'SET')
            from pg_roles r
            left join pg_database d on d.datdba = r.oid and d.datname ~ '^app_[a-z][a-z0-9_]*_g[0-9]+$' and d.datname like r.rolname || '\_g%'
            where r.rolname ~ '^app_[a-z][a-z0-9_]*$' and not r.rolsuper
              and (d.oid is not null or exists (select 1 from pg_auth_members m where m.roleid = r.oid and m.member = (select oid from pg_roles where rolname = current_user)))
            order by r.rolname, d.datname
            limit 200
            """, conn))
        {
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var config = reader.IsDBNull(5) ? [] : reader.GetFieldValue<string[]>(5);
                string? Setting(string key) => config.Select(c => c.Split('=', 2)).Where(p => p.Length == 2 && p[0] == key).Select(p => p[1]).FirstOrDefault();
                rows.Add((new DatabaseRow(reader.GetString(0), reader.GetString(1), reader.GetString(2), 0, reader.GetInt32(3), reader.GetInt32(4),
                    Setting("statement_timeout"), Setting("idle_in_transaction_session_timeout"), Setting("lock_timeout")), reader.GetBoolean(6)));
            }
        }
        var sized = new List<DatabaseRow>();
        foreach (var (row, canSet) in rows)
            sized.Add(row.Database.Length > 0 && canSet ? row with { SizeBytes = await SizeAsync(conn, row.Role, row.Database, ct) } : row);
        return (version, sized);
    }

    /// <summary>The size of a database, asked as its own user. 0 when it cannot be read: the list never fails over one size.</summary>
    private static async Task<long> SizeAsync(NpgsqlConnection conn, string role, string database, CancellationToken ct)
    {
        try
        {
            await RunAsync(conn, "set role %I", ct, role);
            try { return await ScalarAsync<long>(conn, "select pg_database_size($1::name)", ct, database); }
            finally { await new NpgsqlCommand("reset role", conn).ExecuteNonQueryAsync(CancellationToken.None); }
        }
        catch (PostgresException) { return 0; }
    }

    private static async Task<T?> ScalarAsync<T>(NpgsqlConnection conn, string sql, CancellationToken ct, params object[] args)
    {
        await using var cmd = new NpgsqlCommand(sql, conn);
        foreach (var a in args) cmd.Parameters.Add(new NpgsqlParameter { Value = a });
        return await cmd.ExecuteScalarAsync(ct) is T value ? value : default;
    }

    /// <summary>Runs one statement made by the server's <c>format()</c>: the template has only %I (identifier), %L (literal) and %s (a number we made ourselves), and every value is a parameter of the one statement that builds it.</summary>
    private static async Task RunAsync(NpgsqlConnection conn, string template, CancellationToken ct, params string[] values)
    {
        var placeholders = string.Join(", ", values.Select((_, i) => "$" + (i + 2)));
        string sql;
        await using (var build = new NpgsqlCommand("select format($1" + (values.Length > 0 ? ", " + placeholders : "") + ")", conn))
        {
            build.Parameters.Add(new NpgsqlParameter { Value = template });
            foreach (var v in values) build.Parameters.Add(new NpgsqlParameter { Value = v });
            sql = (string)(await build.ExecuteScalarAsync(ct))!;
        }
        await using var run = new NpgsqlCommand(sql, conn);
        await run.ExecuteNonQueryAsync(ct);
    }

}
