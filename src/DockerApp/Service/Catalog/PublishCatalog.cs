using Base.Core;
using Base.Data;
using Base.Service;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp;

/// <summary>What a person or a model asks of the store's catalog: only look (the dry run) or publish.</summary>
public sealed record PublishCatalogInput(bool? DryRun = null);

/// <summary>
/// Publishes the store catalog (decision 171, the owner's order "everything by MCP"): reads the new versions of the family's apps from the registry, adds only new versions, keeps a copy of the old file and swaps the new one in.
/// With <c>dryRun</c> nothing changes and the answer says what would be new. A tool too (slice 4b, decision 204, which replaces decision 183): routine, because nothing is deleted and the kept copy is the way back. One line of the history.
/// </summary>
[Tool]
public sealed class PublishCatalog(CatalogPublisher publisher, HistoryLog history, NpgsqlDataSource db, ILogger<PublishCatalog> log) : Service<PublishCatalogInput, PublishAnswer>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true };

    protected override async ValueTask<Result<PublishAnswer>> Run(Call<PublishCatalogInput> c)
    {
        var dry = c.In.DryRun == true;
        var result = await publisher.RunAsync(dry, c.Ct);
        if (!result.Ok || dry || result.Value.Unchanged) return result;
        var actor = Actor.Of(c.Caller);
        // an execute service has no transaction of the framework (SVC-01): the line has its own, and a line that cannot be written does not undo what is published
        try
        {
            await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
            await history.AddAsync(tx, new HistoryEntry(actor.Kind, actor.Id, actor.Chat, "catalog.publish", null, result.Value.Added.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), "ok"), CancellationToken.None);
            await tx.CommitAsync(CancellationToken.None);
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException) { log.LogWarning("The history line of the catalog publish was not written: {Reason}", e.GetType().Name); }
        return result;
    }
}
