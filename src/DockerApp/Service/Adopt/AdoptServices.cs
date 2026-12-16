using Base.Core;
using Base.Service;
using DockerApp.Machine;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.Adopt;

// Slice 2, the take-over (DECISIONS 59, 68). The look is a read (it asks the table of stacks which projects are known), the take-over is one write; nothing here starts, stops or redeploys a container.

internal static class AdoptBuild
{
    public static AdoptRow Row(Analysis a, MachineView view) =>
        new(a.Project.Name, a.Project.Containers.Count, a.Project.Containers.Count(c => c.Running),
            view.Stacks.FirstOrDefault(s => s.Name == a.Project.Name) is { } s ? Attention.TagOf(s) : new StackTag("off", "state.tag.stopped", "pause"),
            a.Source, a.Check?.Refusals.Count ?? 0, a.Check?.Warnings.Count ?? 0, !a.CanAdopt, a.Kind);

    public static AdoptDetail Detail(Analysis a, MachineView view) =>
        new(Row(a, view), a.Compose, a.Check?.Refusals ?? [], a.Check?.Warnings ?? [], a.Blockers, a.Notes, a.EnvCount, a.NeedValues, a.Seen, a.Check?.Allowed ?? []);
}

/// <summary>
/// The Compose projects on this machine that the app does not keep yet, each with where its file was found (or that it was rebuilt), its state and what the check says. Asks Docker for the list of containers and reads the files under the roots the machine
/// mounts; the files are checked through <c>docker compose config</c>, so a look is kept for a few seconds. No file and no setting is in the answer (names, counts and codes only), so a model may read it.
/// </summary>
[Tool(Main = true)]
public sealed class ListAdoptable(AdoptDesk desk, StackStore stacks, ExceptionStore exceptions, MachineSnapshot machine) : Service<None, AdoptList>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override async ValueTask<Result<AdoptList>> Run(Call<None> c)
    {
        var known = (await stacks.ListAsync(c.Sql, c.Ct)).Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        var (items, error) = await desk.ListAsync(known, await exceptions.AllAsync(c.Sql, c.Ct), c.Ct);
        var view = machine.Current;
        return new AdoptList(error, [.. items.Select(a => AdoptBuild.Row(a, view))]);
    }
}

/// <summary>
/// What "Take over all" would do (decision 81), from the same look as the list: every stack with no blocker whose refusals are all ones an exception can allow is taken over, with those exceptions; core and shielded stacks (kind core, the protected list,
/// the app's own), stacks with a rule no exception can allow, and stacks whose file or settings could not be read, rebuilt ones and ones with settings that have no value (never taken over without their settings) are left out with the reason. Looks at the machine once for the whole list. Holds fingerprints and names only; not a tool, the owner decides.
/// </summary>
[NoTool("taking over is the owner's look-first decision (DECISIONS 59, 81)")]
public sealed class ReadAdoptAll(AdoptDesk desk, StackStore stacks, ExceptionStore exceptions, DockerApp.Docker.DockerAccess docker, MachineSnapshot machine, ILogger<ReadAdoptAll> log) : Service<None, AdoptAllPlan>
{
    public override ServiceInfo Info => new(Op.Read, "docker.write");

    protected override async ValueTask<Result<AdoptAllPlan>> Run(Call<None> c)
    {
        // one look at the machine for the list and for every take-over that follows (they are told so by AdoptInput.MachineFresh)
        try { await machine.RefreshAsync(c.Ct); }
        catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "Looking at the machine before taking over all failed"); }
        var known = (await stacks.ListAsync(c.Sql, c.Ct)).Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        var (found, error) = await desk.ListAsync(known, await exceptions.AllAsync(c.Sql, c.Ct), c.Ct);
        if (error is not null) return new AdoptAllPlan(error, [], []);
        var shielded = docker.Shielded(machine.Current);
        var items = new List<AdoptAllItem>();
        var left = new List<AdoptAllLeft>();
        foreach (var a in found)
        {
            var name = a.Project.Name;
            string? why =
                a.Kind == "core" || shielded.Contains(name) ? "core"
                : a.Notes.Any(n => n.Code == "env_unreadable") ? "env_unreadable"
                : a.Source is { Rebuilt: true, Reason: "unreadable" } ? "file_unreadable"
                : a.Source.Rebuilt || a.NeedValues.Count > 0 ? "needs_values"
                : a.Blockers.Count > 0 || a.Check is null ? "blocked"
                : a.Check.Refusals.Any(f => f.Needs is null) ? "refused"
                : null;
            if (why is not null) left.Add(new AdoptAllLeft(name, why));
            else items.Add(new AdoptAllItem(name, a.Kind, a.Seen, [.. a.Check!.Refusals.Select(f => f.Needs!.WithImage).Distinct()], a.Check.Warnings.Count));
        }
        return new AdoptAllPlan(null, items, left);
    }
}

/// <summary>
/// One project as the owner looks at it before taking it over: the file as text, the findings of the check, what blocks, the notes, and the fingerprint of what is shown. The file may hold a secret that was written into it, so this is no tool for a model;
/// the settings found beside it are never in the answer.
/// </summary>
[NoTool("a file may hold a secret that was written into it")]
public sealed class ReadAdoptable(AdoptDesk desk, StackStore stacks, ExceptionStore exceptions, MachineSnapshot machine) : Service<AdoptName, AdoptDetail>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { Secret = true };

    protected override Error? Validate(AdoptName input) => StackNames.IsValid(input.Name) ? null : Error.NotFound();

    protected override async ValueTask<Result<AdoptDetail>> Run(Call<AdoptName> c)
    {
        if (await stacks.FindAsync(c.Sql, c.In.Name, c.Ct) is not null) return Error.Conflict("already_adopted", "This stack is already taken over.");
        var (look, error) = await desk.OneAsync(c.In.Name, await exceptions.GrantsAsync(c.Sql, c.In.Name, c.Ct), c.Ct);
        if (error is not null) return Error.Conflict("docker_unavailable", "Docker cannot be asked now.");
        return look is null ? Error.NotFound() : AdoptBuild.Detail(look, machine.Current);
    }
}

/// <summary>
/// Takes one project over (DECISIONS 59): the owner has looked at its file and says yes. One write: the row of the stack with its kind, version 1 (the file, the settings sealed, who, the fingerprints of the images that run), and the history line; then the
/// files of the version are written to the stack's folder. The project is looked at AGAIN here and only what still has the fingerprint the owner saw is taken (<c>changed</c> otherwise), and a refusal of the check or a blocker stops it. Nothing is started,
/// stopped or redeployed: the containers stay as they are, and from now on the app's copy is the source. Not a tool for a model: it changes nothing on the machine, but it is the owner's look-first decision.
/// </summary>
[NoTool("taking over is the owner's look-first decision (DECISIONS 59)")]
public sealed class AdoptStack(AdoptDesk desk) : Service<AdoptInput, Adopted>
{
    public override ServiceInfo Info => new(Op.Write, "docker.write");

    protected override Error? Validate(AdoptInput input) => input.Check();

    protected override async ValueTask<Result<Adopted>> Run(Call<AdoptInput> c) =>
        await desk.TakeOverAsync(c.Tx, Actor.Of(c.Caller), c.Caller.Via == Via.Browser, c.In, automatic: false, c.Ct);
}
