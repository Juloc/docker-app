using Base.Core;
using Base.Service;
using DockerApp.Machine;

namespace DockerApp.Updates;

/// <summary>One container whose image has a newer version in the catalog: from which version to which, and whether it may run already (the waiting days of DESIGN 2 are over, or it was allowed).</summary>
public sealed record UpdateRow(string Container, string App, string? From, string? To, bool MayRun, DateTimeOffset? MayRunFrom);

/// <summary>What the page "Updates and backups" shows: the newer images, the names that are on the newest, how many are not in the catalog, and what the catalog file of the machine said.</summary>
public sealed record UpdatesView(string? Error, CatalogState Catalog, IReadOnlyList<UpdateRow> Newer, IReadOnlyList<string> Newest, int Unknown, int Total)
{
    public static readonly UpdatesView NotRead = new("not_read", CatalogState.Missing, [], [], 0, 0);
}

/// <summary>
/// The newer images the catalog of this machine knows (V1 shows and changes nothing: updates and backups come in version 2). From the last look at the machine, in memory. Pure in <see cref="UpdatesBuild"/>.
/// </summary>
[Tool(Main = false)]
public sealed class ReadUpdates(MachineSnapshot snapshot) : Service<None, UpdatesView>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override ValueTask<Result<UpdatesView>> Run(Call<None> c) => ValueTask.FromResult<Result<UpdatesView>>(UpdatesBuild.Build(snapshot.Current));
}

public static class UpdatesBuild
{
    public static UpdatesView Build(MachineView view)
    {
        var rows = view.Stacks.SelectMany(s => s.Containers).ToList();
        var newer = rows.Where(r => r.Catalog.Kind == CatalogKind.Newer)
            .Select(r => new UpdateRow(r.Name, r.Catalog.AppId ?? r.Name, r.Catalog.Current, r.Catalog.Latest, r.Catalog.AllowedNow, r.Catalog.MayRunFrom))
            .OrderBy(u => u.Container, StringComparer.Ordinal).ToList();
        var newest = rows.Where(r => r.Catalog.Kind == CatalogKind.Current).Select(r => r.Catalog.AppId ?? r.Name).Distinct().Order(StringComparer.Ordinal).ToList();
        return new UpdatesView(view.Error, view.Catalog, newer, newest, rows.Count(r => r.Catalog.Kind == CatalogKind.Unknown), rows.Count);
    }
}
