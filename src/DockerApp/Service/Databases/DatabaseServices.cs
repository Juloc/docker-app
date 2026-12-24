using Base.Accounts;
using Base.Core;
using Base.Service;
using DockerApp.Machine;
using Base.Data;
using DockerApp.Deploy;
using DockerApp.Install;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.Databases;

/// <summary>The app databases on the shared server with size, connections and limits. From memory (a worker looks every 30 seconds); nothing here opens a connection. No password or secret is in the answer: the installer sees none.</summary>
[Tool(Main = true)]
public sealed class ReadDatabases(DatabaseSnapshot snapshot) : Service<None, DatabasesView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };

    protected override ValueTask<Result<DatabasesView>> Run(Call<None> c) => ValueTask.FromResult<Result<DatabasesView>>(snapshot.Current);
}

public sealed record MakeDatabaseInput(string App, int? Connections, int? StatementSeconds);

/// <summary>
/// Makes an app's user and database on the shared server as the installer (DESIGN 5.3). The new password is returned ONCE and kept nowhere. A step that reaches beyond this app (it makes a user on a server), so it asks for a fresh proof (AUTH-15).
/// Permission <c>docker.write</c>; the event goes to the security history without the password.
/// </summary>
[NoTool("it hands out a database password (step-up)")]
public sealed class MakeDatabase(SharedDb shared, DatabaseSnapshot snapshot, AuditStore audit, ILogger<MakeDatabase> log) : Service<MakeDatabaseInput, MadeDatabase>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { Secret = true };

    protected override Error? Validate(MakeDatabaseInput input)
    {
        var v = new Validator();
        if (!DbNames.ValidId(input.App ?? "")) v.Fail("app", Validator.NotValid);
        DbLimits.Check(v, input.Connections, input.StatementSeconds);
        return v.Error;
    }

    protected override async ValueTask<Result<MadeDatabase>> Run(Call<MakeDatabaseInput> c)
    {
        if (shared.Source is not { } source) return shared.Unreadable ? Error.Conflict("db_setting", "The setting of the shared database server cannot be read.") : Error.Conflict("db_not_configured", "This machine has no shared database server set up.");
        var v = new Validator();
        var limits = DbLimits.Check(v, c.In.Connections, c.In.StatementSeconds);
        var made = await DatabaseAdmin.MakeAsync(source, c.In.App, limits, DatabaseAdmin.NewPassword(), c.Ct, log);
        // the database exists and its password is shown once: nothing after this point may take the answer away (a failed note or look is logged; the watcher looks again)
        if (made.Ok) await After.RunAsync(audit, snapshot, log, c.Caller.Name, c.Client.Address, "docker.db.make", c.In.App + " connections=" + limits.Connections, c.Ct);
        return made;
    }
}

public sealed record RemoveDatabaseInput(string App);

/// <summary>
/// Removes an app's databases and its user. The person confirms in the dialog; it is refused while a container of that app still runs, and for anything the installer did not make (the core's databases are out of its reach).
/// Permission <c>docker.write</c>. A person's click on the databases page; a model has remove_database.
/// </summary>
[NoTool("a person's dialog on the databases page; a model has remove_database")]
public sealed class RemoveDatabaseByPerson(SharedDb shared, DatabaseSnapshot snapshot, MachineSnapshot machine, AuditStore audit, TimeProvider time, ILogger<RemoveDatabaseByPerson> log) : Service<RemoveDatabaseInput, None>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override Error? Validate(RemoveDatabaseInput input) => DatabaseRemoval.Check(input.App);

    protected override async ValueTask<Result<None>> Run(Call<RemoveDatabaseInput> c) => await DatabaseRemoval.RunAsync(shared, snapshot, machine, audit, time, log, c.Caller.Name, c.Client.Address, c.In.App, c.Ct);
}

/// <summary>Removes an app's databases and its user for good. DANGEROUS: the hub asks the person once per call (decision 178). Refused while a container of the app runs (<c>db_running</c>) and for anything the installer did not make.</summary>
[Tool(Main = true)]
public sealed class RemoveDatabase(SharedDb shared, DatabaseSnapshot snapshot, MachineSnapshot machine, AuditStore audit, TimeProvider time, ILogger<RemoveDatabase> log) : Service<RemoveDatabaseToolInput, None>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false, Danger = Danger.Dangerous };

    protected override Error? Validate(RemoveDatabaseToolInput input) => DatabaseRemoval.Check(input.App);

    protected override async ValueTask<Result<None>> Run(Call<RemoveDatabaseToolInput> c)
    {
        return await DatabaseRemoval.RunAsync(shared, snapshot, machine, audit, time, log, c.Caller.Name, c.Client.Address, c.In.App, c.Ct);
    }
}

internal static class DatabaseRemoval
{
    public static Error? Check(string? app)
    {
        var v = new Validator();
        if (!DbNames.ValidId(app ?? "")) v.Fail("app", Validator.NotValid);
        return v.Error;
    }

    public static async ValueTask<Result<None>> RunAsync(SharedDb shared, DatabaseSnapshot snapshot, MachineSnapshot machine, AuditStore audit, TimeProvider time, ILogger log, string caller, string? address, string app, CancellationToken ct)
    {
        if (shared.Source is not { } source) return shared.Unreadable ? Error.Conflict("db_setting", "The setting of the shared database server cannot be read.") : Error.Conflict("db_not_configured", "This machine has no shared database server set up.");
        // a fresh look right before the check: the one in memory may be old, and a failed look keeps the old stacks
        try { await machine.RefreshAsync(ct); }
        catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "Looking at the machine before a removal failed"); }
        if (!RemoveGuard.MayRemove(machine.Current, app, time.GetUtcNow(), out var reason))
            return reason == "unknown" ? Error.Conflict("db_cannot_tell", "What runs is not known right now.") : Error.Conflict("db_running", "A container of this app still runs.");
        var dropped = new List<string>();
        var removed = await DatabaseAdmin.RemoveAsync(source, app, ct, log, dropped);
        // a removal that stopped halfway (a database dropped, the user left) has changed the server too: it is noted, with what is gone
        if (removed.Ok || dropped.Count > 0)
            await After.RunAsync(audit, snapshot, log, caller, address, "docker.db.remove", removed.Ok ? app : app + " incomplete (" + removed.Error?.Code + "), dropped: " + string.Join(", ", dropped), ct);
        return removed;
    }
}

public sealed record SetLimitInput(string App, int? Connections);

/// <summary>What a change of the limit did: the limits before and after, and what happened to the app: <c>none</c> (no store app with a shared database, only the role changed), <c>unchanged</c> (its pool size is right already), <c>restarting</c> (a new version with the new pool size is rolled out) or <c>kept</c> (the roll-out was refused or failed, the app keeps its old pool size until its next update).</summary>
public sealed record LimitSet(int Old, int New, string Follow);

/// <summary>
/// Changes the connection limit of an app's role (a tool too, decision 167: it may restart the app, like the reinstall). When the app is a store app with a shared database and its running settings have a <c>DB_CONNECTION</c>, a new version of the stack carries the pool size of the new limit
/// (decision 158) and is rolled out through the deploy desk; a refused roll-out leaves the limit changed. Permission <c>docker.write</c>; the event goes to the security history.
/// </summary>
[Tool(Main = true)]
public sealed class SetDatabaseLimit(SharedDb shared, DatabaseSnapshot snapshot, StackStore stacks, DeployDesk deploy, NpgsqlDataSource db, AuditStore audit, ILogger<SetDatabaseLimit> log) : Service<SetLimitInput, LimitSet>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true };

    protected override Error? Validate(SetLimitInput input)
    {
        var v = new Validator();
        if (!DbNames.ValidId(input.App ?? "")) v.Fail("app", Validator.NotValid);
        v.Int("connections", input.Connections, DbLimits.MinConnections, DbLimits.MaxConnections);
        return v.Error;
    }

    protected override async ValueTask<Result<LimitSet>> Run(Call<SetLimitInput> c)
    {
        if (shared.Source is not { } source) return shared.Unreadable ? Error.Conflict("db_setting", "The setting of the shared database server cannot be read.") : Error.Conflict("db_not_configured", "This machine has no shared database server set up.");
        var limit = c.In.Connections!.Value;
        var set = await DatabaseAdmin.SetConnectionLimitAsync(source, c.In.App, limit, c.Ct, log);
        if (!set.Ok) return set.Error!;
        await After.RunAsync(audit, snapshot, log, c.Caller.Name, c.Client.Address, "docker.db.limit", c.In.App + " " + set.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + " -> " + limit.ToString(System.Globalization.CultureInfo.InvariantCulture), c.Ct);
        var how = "none";
        try { how = await FollowAsync(c, limit); }
        catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "The pool size of {App} could not follow its new limit", c.In.App); how = "kept"; }
        return new LimitSet(set.Value, limit, how);
    }

    /// <summary>The running version of the app's stack when its pool size follows the role's limit: a stack of that name with a shared database whose settings have a <c>DB_CONNECTION</c>; null for anything else.</summary>
    public static async Task<StackVersion?> FollowingAsync(StackStore stacks, NpgsqlDataSource db, string app, CancellationToken ct)
    {
        await using var tx = await SqlTx.BeginAsync(db, ct);
        if (await stacks.FindAsync(tx, app, ct) is not { CurrentVersion: { } running } row || !await stacks.SharedDbAsync(tx, app, ct)) return null;
        return await stacks.VersionAsync(tx, row.Id, running, ct) is { } now && InstallRules.HasConnection(now.Env) ? now : null;
    }

    /// <summary>The pool size of the app's stack follows the limit: a new version with it, rolled out. See <see cref="LimitSet"/> for the answers.</summary>
    private async Task<string> FollowAsync(Call<SetLimitInput> c, int limit)
    {
        await deploy.TakeRunningAsync(Actor.Of(c.Caller), c.In.App, c.Ct);                   // (decision 213) the pool size goes into the version that runs
        if (await FollowingAsync(stacks, db, c.In.App, c.Ct) is not { } now) return "none";
        var env = InstallRules.SetPoolSize(now.Env, DbLimits.PoolFor(limit));
        if (env == now.Env) return "unchanged";
        var saved = await deploy.SaveAsync(Actor.Of(c.Caller), c.Client.Address, c.In.App, now.Compose, env, "connection limit " + limit.ToString(System.Globalization.CultureInfo.InvariantCulture), now.Version, false, "db.limit", c.Ct);
        return saved.Ok && saved.Value.DeployError is null ? "restarting" : "kept";
    }
}

public sealed record ReadLimitInput(string App);

public sealed record LimitView(string App, int Limit, bool Restarts);

/// <summary>What the form of a limit shows: the limit now, and whether the change restarts the app (its pool size follows). From memory and one look at the stack.</summary>
[NoTool("it only feeds the page")]
public sealed class ReadDatabaseLimit(DatabaseSnapshot snapshot, StackStore stacks, NpgsqlDataSource db) : Service<ReadLimitInput, LimitView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.write");

    protected override Error? Validate(ReadLimitInput input) => DbNames.ValidId(input.App ?? "") ? null : Error.Invalid("invalid", "Not a valid app id.");

    protected override async ValueTask<Result<LimitView>> Run(Call<ReadLimitInput> c)
    {
        if (snapshot.Current.Databases.FirstOrDefault(r => r.App == c.In.App) is not { } row) return Error.NotFound();
        return new LimitView(row.App, row.ConnectionLimit, await SetDatabaseLimit.FollowingAsync(stacks, db, c.In.App, c.Ct) is not null);
    }
}

/// <summary>What follows a change that has happened on the server: the note in the security history and a new look at the list. The change cannot be taken back, so neither may fail the answer (the password of a made database is shown once): a failure is logged.</summary>
internal static class After
{
    public static async Task RunAsync(AuditStore audit, DatabaseSnapshot snapshot, ILogger log, string caller, string? address, string action, string detail, CancellationToken ct)
    {
        // the note is written even if the request has been cancelled meanwhile
        try { await audit.AddAsync(caller, action, address, detail, CancellationToken.None); }
        catch (Exception e) { log.LogError(e, "The note of {Action} for {Detail} could not be written", action, detail); }
        try { await snapshot.RefreshAsync(ct); }
        catch (Exception e) { log.LogWarning(e, "Looking at the shared databases after {Action} failed", action); }
    }
}
