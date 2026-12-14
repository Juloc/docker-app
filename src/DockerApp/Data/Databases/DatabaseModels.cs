using System.Text.RegularExpressions;
using Base.Core;

namespace DockerApp.Databases;

/// <summary>
/// The names of an app's user and database on the shared server (DESIGN 5.2): a dash in the app's id becomes an underscore, and every user and database starts with <c>app_</c>, so none can be
/// called like a core one (<c>julos</c>, <c>docker</c>, <c>proxy</c>, the first user, the installer).
/// </summary>
public static partial class DbNames
{
    /// <summary>Ids the design keeps for the core (DESIGN 4.3), and the installer's own.</summary>
    public static readonly string[] Reserved = ["postgres", "julos", "docker", "proxy", "filter", "core", "web", "db", "installer"];

    [GeneratedRegex(@"^[a-z][a-z0-9-]{0,31}$")] private static partial Regex IdPattern();
    [GeneratedRegex(@"^app_[a-z][a-z0-9_]{0,31}$")] private static partial Regex RolePattern();

    public static bool ValidId(string id) => IdPattern().IsMatch(id) && !Reserved.Contains(id);

    public static string Role(string id) => "app_" + id.Replace('-', '_');

    /// <summary>The database of one generation of an app (step D2 makes generation 1).</summary>
    public static string Database(string id, int generation = 1) => Role(id) + "_g" + generation;

    /// <summary>Whether a role name is one this app could have made. Anything else is never touched.</summary>
    public static bool IsAppRole(string role) => RolePattern().IsMatch(role);
}

/// <summary>What an app's user gets as defaults (DESIGN 5.3): the connection limit is the app's two pools plus two (one for the dump, one spare), the times are defaults the user could lift for itself (A6).</summary>
public sealed record DbLimits(int Connections, int StatementSeconds, int IdleSeconds, int LockSeconds)
{
    public static readonly DbLimits Default = new(6, 30, 60, 10);

    /// <summary>
    /// How many connections each of the app's two pools may hold (decision 155): the limit less two (one for a migration or a dump, one for a person's look), shared by the base's two pools, at least 1. The role's limit is the installer's, so only the
    /// installer can tell the app; Npgsql's own default of 100 per pool ends in "too many connections for role" under load.
    /// </summary>
    public int PoolSize => Math.Max(1, (Connections - 2) / 2);

    /// <summary>The pool size for a role's real limit (<c>rolconnlimit</c>): the default's when the role has none (-1), is not there (null) or has a limit below the range.</summary>
    public static int PoolFor(int? limit) => limit is >= MinConnections ? (Default with { Connections = limit.Value }).PoolSize : Default.PoolSize;

    /// <summary>The connection limit a role may be given (the one place: the make, the change of a limit and the forms).</summary>
    public const int MinConnections = 2, MaxConnections = 100;

    /// <summary>Records every wrong number by field name (FORM-02).</summary>
    public static DbLimits Check(Validator v, int? connections, int? statementSeconds) => new(
        v.Int("connections", connections ?? Default.Connections, MinConnections, MaxConnections),
        v.Int("statement", statementSeconds ?? Default.StatementSeconds, 1, 3600),
        Default.IdleSeconds, Default.LockSeconds);
}

/// <summary>One app's database as the server shows it.</summary>
public sealed record DatabaseRow(string App, string Database, string Role, long SizeBytes, int Connections, int ConnectionLimit, string? Statement, string? IdleInTransaction, string? Lock);

/// <summary>What the database page shows. <see cref="Error"/> is a fixed code when the last look failed; the rows are then the last good ones.</summary>
public sealed record DatabasesView(string? Error, DateTimeOffset? At, bool Configured, string? Server, IReadOnlyList<DatabaseRow> Databases)
{
    public static readonly DatabasesView NotRead = new("not_read", null, false, null, []);
}

/// <summary>A new database and its user. The password is shown once and kept nowhere (DESIGN 5.3).</summary>
public sealed record MadeDatabase(string App, string Database, string Role, string Password);
