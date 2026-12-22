using Base.Core;
using Base.Data;
using DockerApp.Machine;
using DockerApp.Stacks;

namespace DockerApp.Install;

// Decision 209: install_app, reinstall_app, connect_app and answer_install ask nobody, so they take only the owner's own catalog and an address reachable at home. What goes beyond is refused with a code that names the tool that asks the person.
public sealed partial class InstallDesk
{
    private static Error FromSource => Error.Conflict("use_install_app_from_source", "An app of another source, or an address on the internet, needs a person's yes: call install_app_from_source.");

    /// <summary>Why an install (or, <paramref name="replace"/>, a reinstall) is not one that asks nobody, or null. A reinstall keeps the stack's own reach when none is asked.</summary>
    public async Task<Error?> OwnAtHomeProblemAsync(string app, string? reach, bool replace, CancellationToken ct)
    {
        if (reach == "internet") return FromSource;
        var data = catalog.Read();
        if (data.State != CatalogState.Ok) return null;                          // the start says so
        if (data.InstallOf(app) is not { } entry)
        {
            await using var look = await SqlTx.BeginAsync(db, ct);
            return await sources.EntryAsync(look, app, ct) is null ? null : FromSource;
        }
        string? kept = null;
        if (replace)
        {
            await using var tx = await SqlTx.BeginAsync(db, ct);
            kept = (await stacks.FindAsync(tx, app, ct))?.Reach;
        }
        return InstallRules.Reach(reach, kept, entry) == "internet" ? FromSource : null;
    }

    /// <summary>A connect also sets the address of an app that has none: at home that asks nobody, on the internet it is set_stack_address first.</summary>
    public async Task<Error?> ConnectAtHomeProblemAsync(string app, CancellationToken ct)
    {
        if (catalog.Read().InstallOf(app) is not { } entry) return null;
        StackRow? row;
        await using (var tx = await SqlTx.BeginAsync(db, ct)) row = await stacks.FindAsync(tx, app, ct);
        return row is { Address: null } && InstallRules.Reach(null, row.Reach, entry) == "internet"
            ? Error.Conflict("use_set_stack_address", "This app would get an address on the internet, which needs a person's yes: call set_stack_address, then connect_app.") : null;
    }

    /// <summary>The answer of a tool to the address question: refused when the app would then be reached from the internet, whether the answer says so or leaves it to what the job, the stack or the entry has.</summary>
    public async Task<Error?> AnswerAtHomeAsync(InstallAnswer answer, CancellationToken ct)
    {
        if (!_jobs.TryGetValue(answer.Id, out var job)) return Error.NotFound();
        if (answer.Reach != "none")
        {
            string? kept;
            await using (var tx = await SqlTx.BeginAsync(db, ct)) kept = (await stacks.FindAsync(tx, job.App, ct))?.Reach;
            var reach = answer.Reach ?? job.Reach ?? kept ?? (job.Entry is null ? catalog.Read().InstallOf(job.App)?.Reach : null) ?? "home";
            if (reach == "internet") return Error.Conflict("use_set_stack_reach", "An address on the internet needs a person's yes: answer with reach home, then call set_stack_reach.");
        }
        return Answer(answer.Id, answer, byPerson: false);
    }
}
