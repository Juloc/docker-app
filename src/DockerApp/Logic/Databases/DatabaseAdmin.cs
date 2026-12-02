using System.Security.Cryptography;
using Base.Core;
using Base.Service;
using DockerApp.Databases;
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

    /// <summary>Makes the user and the database of generation 1. Conflict when either exists; what was made before a failure is taken away again.</summary>
    public static async Task<Result<MadeDatabase>> MakeAsync(NpgsqlDataSource server, string app, DbLimits limits, string password, CancellationToken ct)
    {
        if (!DbNames.ValidId(app)) return Error.Invalid("invalid", "Not a valid app id.");
        var role = DbNames.Role(app);
        var database = DbNames.Database(app);
        await using var conn = await server.OpenConnectionAsync(ct);
        if (await ScalarAsync<bool>(conn, "select exists (select 1 from pg_roles where rolname = $1) or exists (select 1 from pg_database where datname = $2)", ct, role, database))
            return Error.Conflict("db_exists", "This app has a database already.");
        var me = (await ScalarAsync<string>(conn, "select session_user", ct))!;
        var roleMade = false;
        try
        {
            // 1. the user: may sign in, may do nothing else, and has a connection limit
            await RunAsync(conn, "create role %I login nosuperuser nocreatedb nocreaterole noinherit noreplication nobypassrls connection limit %s password %L", ct, role, limits.Connections.ToString(), password);
            roleMade = true;
            // the installer may act as it for the next steps only (PostgreSQL 16 and later: a user that makes users is not a member of them, and an owner of another user's database must be able to SET ROLE)
            await RunAsync(conn, "grant %I to %I with inherit false, set true", ct, role, me);
            // the app's own id (a dash is an underscore in the user's name), so the page can name it and remove it by its id
            await RunAsync(conn, "comment on role %I is %L", ct, role, "app:" + app);
            // 2. the database, owned by that user
            await RunAsync(conn, "create database %I owner %I", ct, database, role);
            // 3. connect is taken away from everybody else (public has it by default)
            await RunAsync(conn, "set role %I", ct, role);
            try { await RunAsync(conn, "revoke all on database %I from public", ct, database); }
            finally { await new NpgsqlCommand("reset role", conn).ExecuteNonQueryAsync(CancellationToken.None); }
            // 4. the time limits, as defaults of that user in that database
            await RunAsync(conn, "alter role %I in database %I set statement_timeout = %L", ct, role, database, limits.StatementSeconds + "s");
            await RunAsync(conn, "alter role %I in database %I set idle_in_transaction_session_timeout = %L", ct, role, database, limits.IdleSeconds + "s");
            await RunAsync(conn, "alter role %I in database %I set lock_timeout = %L", ct, role, database, limits.LockSeconds + "s");
        }
        catch (PostgresException)
        {
            if (roleMade) await RemoveCoreAsync(conn, role, CancellationToken.None);
            return Error.Conflict("db_failed", "The server refused a step; nothing was kept.");
        }
        return new MadeDatabase(app, database, role, password);
    }

    /// <summary>
    /// Removes an app's databases and its user. Refused for a reserved id, for a user that does not look like an app's, for a user the installer cannot act as (so one it did not make: the core's users are out), and for
    /// a database that someone is connected to (no FORCE: a connection means the app still runs).
    /// </summary>
    public static async Task<Result<None>> RemoveAsync(NpgsqlDataSource server, string app, CancellationToken ct)
    {
        if (!DbNames.ValidId(app)) return Error.Invalid("invalid", "Not a valid app id.");
        var role = DbNames.Role(app);
        await using var conn = await server.OpenConnectionAsync(ct);
        if (!await ScalarAsync<bool>(conn, "select exists (select 1 from pg_roles where rolname = $1)", ct, role)) return Error.NotFound("db_missing", "This app has no database.");
        // one the installer made: it holds a membership with the right to SET ROLE (the grant of Make)
        if (!await ScalarAsync<bool>(conn, "select pg_has_role(current_user, $1, 'SET') and not (select rolsuper from pg_roles where rolname = $1)", ct, role))
            return Error.Forbidden("db_not_ours", "This database was not made by the installer.");
        try { await RemoveCoreAsync(conn, role, ct); }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.ObjectInUse) { return Error.Conflict("db_in_use", "Someone is still connected to this database."); }
        catch (PostgresException) { return Error.Conflict("db_failed", "The server refused a step."); }
        return default(None);
    }

    private static async Task RemoveCoreAsync(NpgsqlConnection conn, string role, CancellationToken ct)
    {
        // only databases this very user owns and that are named like an app's
        var names = new List<string>();
        await using (var cmd = new NpgsqlCommand("select d.datname from pg_database d join pg_roles r on r.oid = d.datdba where r.rolname = $1 and d.datname ~ ('^' || $1 || '_g[0-9]+$')", conn) { Parameters = { new() { Value = role } } })
        await using (var rows = await cmd.ExecuteReaderAsync(ct))
            while (await rows.ReadAsync(ct)) names.Add(rows.GetString(0));
        foreach (var name in names)
        {
            await RunAsync(conn, "set role %I", ct, role);
            try { await RunAsync(conn, "drop database %I", ct, name); }
            finally { await new NpgsqlCommand("reset role", conn).ExecuteNonQueryAsync(CancellationToken.None); }
        }
        await RunAsync(conn, "drop role %I", ct, role);
    }

    /// <summary>
    /// The apps' databases with size, connections and limits. Needs the installer to be a member of <c>pg_read_all_stats</c> (the size of a database it cannot open, the connections of others).
    /// </summary>
    public static async Task<(string Server, IReadOnlyList<DatabaseRow> Rows)> ListAsync(NpgsqlDataSource server, CancellationToken ct)
    {
        await using var conn = await server.OpenConnectionAsync(ct);
        var version = await ScalarAsync<string>(conn, "select current_setting('server_version')", ct) ?? "?";
        var rows = new List<DatabaseRow>();
        await using var cmd = new NpgsqlCommand("""
            select coalesce(substring(shobj_description(r.oid, 'pg_authid') from '^app:([a-z][a-z0-9-]*)$'), substr(r.rolname, 5)), d.datname, r.rolname, pg_database_size(d.oid), (select count(*) from pg_stat_activity a where a.datid = d.oid)::int, r.rolconnlimit,
                   (select setconfig from pg_db_role_setting s where s.setdatabase = d.oid and s.setrole = r.oid)
            from pg_database d join pg_roles r on r.oid = d.datdba
            where r.rolname ~ '^app_[a-z][a-z0-9_]*$' and d.datname ~ '^app_[a-z][a-z0-9_]*_g[0-9]+$' and d.datname like r.rolname || '\_g%'
            order by d.datname
            limit 200
            """, conn);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var config = reader.IsDBNull(6) ? [] : reader.GetFieldValue<string[]>(6);
            string? Setting(string key) => config.Select(c => c.Split('=', 2)).Where(p => p.Length == 2 && p[0] == key).Select(p => p[1]).FirstOrDefault();
            rows.Add(new DatabaseRow(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetInt64(3), reader.GetInt32(4), reader.GetInt32(5),
                Setting("statement_timeout"), Setting("idle_in_transaction_session_timeout"), Setting("lock_timeout")));
        }
        return (version, rows);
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
