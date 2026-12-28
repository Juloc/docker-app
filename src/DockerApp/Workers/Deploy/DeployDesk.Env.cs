using Base.Core;
using Base.Data;
using DockerApp.Stacks;
using DockerApp.Versions;

namespace DockerApp.Deploy;

// Decision 89: the settings (.env) of a stack are edited one variable at a time and saved as the NEXT version, rolled out like every other edit (SaveAsync). The note of the version names the variable, never its value.
public sealed partial class DeployDesk
{
    /// <summary>The note of a version made by a change of the settings: <c>env:add NAME</c>, <c>env:set NAME</c> or <c>env:remove NAME</c> (the page says it in words).</summary>
    public static string EnvNote(string op, string name) => "env:" + op + " " + name;

    public async Task<Result<SaveResult>> SaveEnvAsync(Actor actor, string? address, EnvSaveInput input, bool byClick, CancellationToken ct)
    {
        var stack = input.Stack;
        if (Refuse(stack, byClick, Health().ContainsKey(stack)) is { } refused) return refused;
        StackVersion? basis;
        await using (var tx = await SqlTx.BeginAsync(db, ct))
        {
            if (await stacks.FindAsync(tx, stack, ct) is not { } row) return Error.NotFound();
            if (Refuse(stack, byClick, Health().ContainsKey(stack), row.Kind) is { } core) return core;
            if (row.CurrentVersion is not { } current) return Error.Conflict("no_baseline", "This stack has no version that runs yet.");
            if (input.BaseVersion is { } b && b != current) return Error.Conflict("stale_base", "The stack has changed since this edit started.");
            basis = await stacks.VersionAsync(tx, row.Id, current, ct);
        }
        if (basis is null) return Error.Conflict("no_baseline", "This stack has no version that runs yet.");
        var parsed = EnvFile.Parse(basis.Env);
        if (parsed.Why is not null) return Error.Conflict("env_text_only", "The settings file cannot be changed here.");
        var exists = parsed.Vars.Any(v => v.Name == input.Name);
        var compose = basis.Compose;
        IReadOnlyList<string> own = [];
        string? next;
        switch (input.Op)
        {
            case "add":
                if (exists) return Error.Conflict("env_name_taken", "A variable of that name exists already.");
                // (decision 258) the value reaches a container only when the file names it: the same version gets both
                var referred = ComposeModel.Refer(compose, input.Name, input.Service);
                if (referred.Problem is { } problem) return Error.Conflict(problem, problem == "env_no_service" ? "Say which service gets the variable." : "The environment of the service cannot be changed here, so nothing was saved.");
                (compose, own) = (referred.Text!, referred.Own);
                next = EnvFile.Set(EnvFile.IsBlank(basis.Env) ? EnvFile.Header : basis.Env, input.Name, input.Value ?? "");
                break;
            case "set":
                if (!exists) return Error.NotFound();
                next = EnvFile.Set(basis.Env, input.Name, input.Value ?? "");
                break;
            default:
                if (!exists) return Error.NotFound();
                next = EnvFile.Remove(basis.Env, input.Name);
                compose = ComposeModel.Unrefer(compose, input.Name);
                break;
        }
        if (next is null) return Error.Invalid("invalid", "That cannot be written.");
        if (next == basis.Env) return Error.Conflict("env_unchanged", "Nothing changed.");
        var saved = await SaveAsync(actor, address, stack, compose, next, EnvNote(input.Op, input.Name), basis.Version, byClick, "stack.env", ct);
        return saved.Ok && own.Count > 0 ? saved.Value! with { Outcome = "env_own_value" } : saved;
    }
}
