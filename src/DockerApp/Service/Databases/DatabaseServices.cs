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
public sealed class MakeDatabase(SharedDb shared, DatabaseSnapshot snapshot, AuditStore audit) : Service<MakeDatabaseInput, MadeDatabase>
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
        if (shared.Source is not { } source) return Error.Conflict("db_not_configured", "This machine has no shared database server set up.");
        var v = new Validator();
        var limits = DbLimits.Check(v, c.In.Connections, c.In.StatementSeconds);
        var made = await DatabaseAdmin.MakeAsync(source, c.In.App, limits, DatabaseAdmin.NewPassword(), c.Ct);
        if (made.Ok)
        {
            await audit.AddAsync(c.Caller.Name, "docker.db.make", c.Client.Address, c.In.App + " connections=" + limits.Connections, c.Ct);
            await snapshot.RefreshAsync(c.Ct);
        }
        return made;
    }
}

public sealed record RemoveDatabaseInput(string App, string Typed);

/// <summary>
/// Removes an app's databases and its user. The person types the app's id again; it is refused while a container of that app still runs, and for anything the installer did not make (the core's databases are out of its reach).
/// A step with a step-up. Permission <c>docker.write</c>.
/// </summary>
[NoTool("it removes a database for good (step-up)")]
public sealed class RemoveDatabase(SharedDb shared, DatabaseSnapshot snapshot, MachineSnapshot machine, AuditStore audit) : Service<RemoveDatabaseInput, None>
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
        if (shared.Source is not { } source) return Error.Conflict("db_not_configured", "This machine has no shared database server set up.");
        if (!RemoveGuard.MayRemove(machine.Current, c.In.App, out var reason))
            return reason == "unknown" ? Error.Conflict("db_cannot_tell", "What runs is not known right now.") : Error.Conflict("db_running", "A container of this app still runs.");
        var removed = await DatabaseAdmin.RemoveAsync(source, c.In.App, c.Ct);
        if (removed.Ok)
        {
            await audit.AddAsync(c.Caller.Name, "docker.db.remove", c.Client.Address, c.In.App, c.Ct);
            await snapshot.RefreshAsync(c.Ct);
        }
        return removed;
    }
}
