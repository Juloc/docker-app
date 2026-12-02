using Base.Accounts;
using Base.Core;
using Base.Service;
using DockerApp.Machine;

namespace DockerApp.Databases;

/// <summary>The app databases on the shared server with size, connections and limits. From memory (a worker looks every 30 seconds); nothing here opens a connection. No password or secret is in the answer: the installer sees none.</summary>
[Tool(Main = true)]
public sealed class ReadDatabases(DatabaseSnapshot snapshot) : Service<None, DatabasesView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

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
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { StepUp = "docker.db.make", Secret = true };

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

public sealed record RemoveDatabaseInput(string App, string Typed);

/// <summary>
/// Removes an app's databases and its user. The person types the app's id again; it is refused while a container of that app still runs, and for anything the installer did not make (the core's databases are out of its reach).
/// A step with a step-up. Permission <c>docker.write</c>.
/// </summary>
[NoTool("it removes a database for good (step-up)")]
public sealed class RemoveDatabase(SharedDb shared, DatabaseSnapshot snapshot, MachineSnapshot machine, AuditStore audit, TimeProvider time, ILogger<RemoveDatabase> log) : Service<RemoveDatabaseInput, None>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { StepUp = "docker.db.remove" };

    protected override Error? Validate(RemoveDatabaseInput input)
    {
        var v = new Validator();
        if (!DbNames.ValidId(input.App ?? "")) v.Fail("app", Validator.NotValid);
        else if (!string.Equals(input.Typed?.Trim(), input.App, StringComparison.Ordinal)) v.Fail("typed", Validator.NotValid);
        return v.Error;
    }

    protected override async ValueTask<Result<None>> Run(Call<RemoveDatabaseInput> c)
    {
        if (shared.Source is not { } source) return shared.Unreadable ? Error.Conflict("db_setting", "The setting of the shared database server cannot be read.") : Error.Conflict("db_not_configured", "This machine has no shared database server set up.");
        // a fresh look right before the check: the one in memory may be old, and a failed look keeps the old stacks
        try { await machine.RefreshAsync(c.Ct); }
        catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "Looking at the machine before a removal failed"); }
        if (!RemoveGuard.MayRemove(machine.Current, c.In.App, time.GetUtcNow(), out var reason))
            return reason == "unknown" ? Error.Conflict("db_cannot_tell", "What runs is not known right now.") : Error.Conflict("db_running", "A container of this app still runs.");
        var dropped = new List<string>();
        var removed = await DatabaseAdmin.RemoveAsync(source, c.In.App, c.Ct, log, dropped);
        // a removal that stopped halfway (a database dropped, the user left) has changed the server too: it is noted, with what is gone
        if (removed.Ok || dropped.Count > 0)
            await After.RunAsync(audit, snapshot, log, c.Caller.Name, c.Client.Address, "docker.db.remove", removed.Ok ? c.In.App : c.In.App + " incomplete (" + removed.Error?.Code + "), dropped: " + string.Join(", ", dropped), c.Ct);
        return removed;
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
