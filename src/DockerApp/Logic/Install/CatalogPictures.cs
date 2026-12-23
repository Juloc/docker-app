using Base.Data;
using Npgsql;

namespace DockerApp.Install;

/// <summary>Which pictures an app of the catalog has (no bytes).</summary>
public sealed record CatalogAssetInfo(string App, string Kind, int Index, string? Caption);

/// <summary>The stored pictures of the family's apps (decision 216): written by the catalog build, served by the store's picture doors.</summary>
public class CatalogPictures(NpgsqlDataSource db)
{
    /// <summary>Replaces the pictures of each app named here (an empty list removes them); apps that are not named stay.</summary>
    public virtual async Task SaveAsync(IReadOnlyDictionary<string, IReadOnlyList<NewAsset>> byApp, CancellationToken ct)
    {
        await using var tx = await SqlTx.BeginAsync(db, ct);
        foreach (var (app, list) in byApp)
        {
            await tx.ExecAsync("delete from app_catalog_assets where app = $1", ct, app);
            foreach (var a in list) await tx.ExecAsync("insert into app_catalog_assets (app, kind, idx, content_type, bytes, sha256, caption) values ($1, $2, $3, $4, $5, $6, $7)", ct, app, a.Kind, a.Index, a.ContentType, a.Bytes, a.Sha256, a.Caption);
        }
        await tx.CommitAsync(ct);
    }

    public async ValueTask<List<CatalogAssetInfo>> ListAsync(ISqlRead sql, CancellationToken ct) =>
        await sql.QueryAsync("select app, kind, idx, caption from app_catalog_assets order by app, kind, idx", r => new CatalogAssetInfo(r.GetString(0), r.GetString(1), r.GetInt32(2), r.IsDBNull(3) ? null : r.GetString(3)), ct);

    public async ValueTask<StoredAsset?> AssetAsync(ISqlRead sql, string app, string kind, int index, CancellationToken ct) =>
        (await sql.QueryAsync("select content_type, bytes, sha256 from app_catalog_assets where app = $1 and kind = $2 and idx = $3", r => new StoredAsset(r.GetString(0), r.GetFieldValue<byte[]>(1), r.GetString(2)), ct, app, kind, index)).FirstOrDefault();
}
