using Base.Core;
using Base.Service;
using DockerApp.Docker;
using DockerApp.Events;
using DockerApp.Stacks;
using DockerApp.Updates;

namespace DockerApp.Machine;

/// <summary>The filter of the stack list: a kind (family, foreign, core) and a word in the name (both come from the address, so the page works without script), and whether the open events and failed updates are wanted too (the first page asks, the list does not: it keeps its trips).</summary>
public sealed record StackFilter(string? Kind = null, string? Query = null, bool Needs = false, bool Pictures = false);

/// <summary>
/// The first page and the page of the stacks in one read: the last look at the machine and at the load (from memory), the app's own table of stacks (one read of the request's connection) and the protected list of the machine. Nothing
/// here asks Docker. A page that shows the load says so, and the worker then looks every 5 seconds (DECISIONS 35).
/// </summary>
[NoTool("it only feeds the pages")]
public sealed class ReadOverview(MachineSnapshot machine, LoadSnapshot load, StackStore stacks, DockerAccess docker, EventStore events, UpdateScanner scanner, TimeProvider time, CatalogFile catalog, UpdateStore pictures) : Service<StackFilter, OverviewView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override Error? Validate(StackFilter input) => input.Query is { Length: > 80 } ? Error.Invalid("invalid", "That search is too long.") : null;

    /// <summary>What needs a look besides the live state (slice 7): the open events, but not those of a container that the live list already shows, and the failed updates that are held back (one read of the request's connection).</summary>
    internal static async ValueTask<NeedList> NeedsAsync(EventStore events, Base.Data.SqlScope sql, IReadOnlyList<LookItem> look, DateTimeOffset now, CancellationToken ct)
    {
        var all = await events.NeedsAsync(sql, now, ct);
        return all with { Events = EventRules.Shown(all.Events, look) };
    }

    protected override async ValueTask<Result<OverviewView>> Run(Call<StackFilter> c)
    {
        load.Touch();
        var view = machine.Current;
        var built = OverviewBuild.Overview(view, load.Current, await stacks.ListAsync(c.Sql, c.Ct), docker.Shielded(view), OverviewBuild.ParseKind(c.In.Kind), c.In.Query, docker.OwnOf(view), null, catalog.Read());
        built = built with { Stacks = [.. built.Stacks.Select(l => l with { Held = scanner.Current.Stopped(l.Name), Update = scanner.Current.OnlySkipped(l.Name) ? null : l.Update })] };
        if (c.In.Pictures)
            built = built with
            {
                Pictures = await pictures.PicturesAsync(c.Sql, built.Stacks.Select(s => s.Name), c.Ct),
                Symbols = catalog.Read().Installs.Where(i => i.Symbol is not null).ToDictionary(i => i.AppId, i => i.Symbol!, StringComparer.Ordinal),
            };
        if (!c.In.Needs) return built;
        // the first page: what must be done and what is risky (the last lines of the history come as a part of their own, to keep the trips)
        var needs = await NeedsAsync(events, c.Sql, built.Look, time.GetUtcNow(), c.Ct);
        var found = scanner.Current;
        // (decision 219) only what still fits the stored versions is counted
        int? updates = !found.Made ? null : found.Candidates.Count == 0 ? 0 : UpdateRules.Offered(UpdateRules.Fitting(found.Candidates, await stacks.CurrentComposesAsync(c.Sql, c.Ct)), found.Stopped);
        var brief = BriefingBuild.Make(view, load.Current, needs, updates, OverviewBodies.NotAdopted(built.Stacks));
        return built with { Needs = needs, Brief = brief };
    }
}

/// <summary>The name of a stack, and for its page whether the open events and failed updates of the stack are wanted too (only its overview tab shows them).</summary>
public sealed record StackName(string Name, bool WithNeeds = false);

/// <summary>One stack with its containers, their load, its volumes and its row of the app's table; not found when no container of it is shown.</summary>
[Tool(Main = true)]
public sealed class ReadStackDetail(MachineSnapshot machine, LoadSnapshot load, StackStore stacks, DockerAccess docker, EventStore events, TimeProvider time, CatalogFile catalog, UpdateScanner scanner) : Service<StackName, StackDetail>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };

    protected override Error? Validate(StackName input) => EngineNames.IsPlain(input.Name) ? null : Error.NotFound();

    protected override async ValueTask<Result<StackDetail>> Run(Call<StackName> c)
    {
        load.Touch();
        var view = machine.Current;
        if (StackMath.Find(view, c.In.Name) is not { } stack) return Error.NotFound();
        var rows = await stacks.ListAsync(c.Sql, c.Ct);
        var now = load.Current;
        return new StackDetail(view.Error, OverviewBuild.Line(stack, now, rows, docker.Shielded(view), docker.OwnOf(view), view.Storage, null, catalog.Read()) with { Held = scanner.Current.Stopped(stack.Name) }, stack, now.Containers, now.Host, OverviewBuild.VolumesOf(stack.Name, view.Storage), rows.FirstOrDefault(r => r.Name == stack.Name),
            c.In.WithNeeds ? (await ReadOverview.NeedsAsync(events, c.Sql, Attention.Of(view), time.GetUtcNow(), c.Ct)).Of(stack.Name == StackMath.Apps ? null : stack.Name) : NeedList.Empty);
    }
}
