using Base.Core;
using Base.Service;
using DockerApp.Stacks;

namespace DockerApp;

/// <summary>What a person or a model asks of the store's catalog: only look (the dry run) or publish.</summary>
public sealed record PublishCatalogInput(bool? DryRun = null);

/// <summary>
/// Publishes the store catalog (decision 171, the owner's order "everything by MCP"): reads the new versions of the family's apps from the registry, adds only new versions, keeps a copy of the old file and swaps the new one in.
/// With <c>dryRun</c> nothing changes and the answer says what would be new. A person's act (decision 183): it has no tool mark, so the tool door neither lists nor runs it; only the Install page does; nothing is deleted and the copy is the way back. One line of the history.
/// </summary>
public sealed class PublishCatalog(CatalogPublisher publisher, HistoryLog history) : Service<PublishCatalogInput, PublishAnswer>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override async ValueTask<Result<PublishAnswer>> Run(Call<PublishCatalogInput> c)
    {
        var dry = c.In.DryRun == true;
        var result = await publisher.RunAsync(dry, c.Ct);
        if (!result.Ok || dry || result.Value.Unchanged) return result;
        var actor = Actor.Of(c.Caller);
        await history.AddAsync(c.Tx, new HistoryEntry(actor.Kind, actor.Id, actor.Chat, "catalog.publish", null, result.Value.Added.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), "ok"), c.Ct);
        return result;
    }
}
