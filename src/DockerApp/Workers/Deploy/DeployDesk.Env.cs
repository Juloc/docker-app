using Base.Core;
using Base.Data;
using DockerApp.Stacks;

namespace DockerApp.Deploy;

// Decision 89: a change of the settings (.env) is saved as the NEXT version and rolled out like every other edit (SaveAsync). The note of the version names the variable, never its value.
public sealed partial class DeployDesk
{
    /// <summary>The note of a version made by a change of the settings: <c>env:add NAME</c>, <c>env:set NAME</c> or <c>env:remove NAME</c> (the page says it in words).</summary>
    public static string EnvNote(string op, string name) => "env:" + op + " " + name;

    /// <summary>The file and the settings a change starts from: the version that runs (<paramref name="baseVersion"/> must still be it), or what runs for a stack the app does not keep (number 0).</summary>
    public async Task<Result<(int Version, string Compose, string Env)>> BasisAsync(string stack, int? baseVersion, bool byClick, CancellationToken ct, DockerApp.Versions.Unkept? unkept = null)
    {
        if (Refuse(stack, byClick, Health().ContainsKey(stack)) is { } refused) return refused;
        await using var tx = await SqlTx.BeginAsync(db, ct);
        if (await stacks.FindAsync(tx, stack, ct) is not { } row)
            return unkept is null ? Error.NotFound() : Refuse(stack, byClick, Health().ContainsKey(stack), unkept.Kind) is { } notKept ? notKept : (0, unkept.Compose, unkept.Env);
        if (Refuse(stack, byClick, Health().ContainsKey(stack), row.Kind) is { } core) return core;
        if (row.CurrentVersion is not { } current || await stacks.VersionAsync(tx, row.Id, current, ct) is not { } version) return Error.Conflict("no_baseline", "This stack has no version that runs yet.");
        if (baseVersion is { } b && b != current) return Error.Conflict("stale_base", "The stack has changed since this edit started.");
        return (current, version.Compose, version.Env);
    }
}
