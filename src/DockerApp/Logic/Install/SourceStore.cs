using Base.Accounts;
using Base.Core;
using Base.Data;

namespace DockerApp.Install;

/// <summary>A file to be stored as an entry of a source.</summary>
public sealed record NewEntry(string Path, string? AppId, string? Name, string? Tagline, string? Description, string? Category, string? IconUrl, string? Homepage, string Compose, string FieldsJson, string State, string? Error, IReadOnlyList<NewAsset>? Assets = null);

/// <summary>An entry as an install reads it: where it came from, its Compose text and the parsed block (JSON). <see cref="State"/> is <c>ok</c> or <c>needs_grant</c>.</summary>
public sealed record StoredEntry(Guid SourceId, string Source, string Path, string Name, string Compose, string FieldsJson, string State);

/// <summary>A source with what a fetch needs: where, and the token opened from its seal (null for a public source or one whose seal cannot be opened).</summary>
public sealed record SourceAccess(Guid Id, string Name, string Url, string Branch, string Folder, string? Token);

/// <summary>
/// The sources of apps and their entries (decision 182): plain SQL, a method takes the read scope or the transaction of its caller and never opens one (SVC-01). The token is sealed with <see cref="SecretBox"/> and bound to the id of its row; the only way out
/// is <see cref="AccessAsync"/>, which the fetch uses, and no record that a page or a tool shows has it.
/// </summary>
public sealed class SourceStore(SecretBox secrets)
{
    public async ValueTask<SourceList> ListAsync(ISqlRead sql, CancellationToken ct)
    {
        var raw = await sql.QueryAsync("select id, name, url, branch, folder, token_sealed is not null, state, last_fetch_at, last_error, added_at, added_by from app_sources order by added_at, id",
            r => (Id: r.GetGuid(0), Name: r.GetString(1), Url: r.GetString(2), Branch: r.GetString(3), Folder: r.GetString(4), Authed: r.GetBoolean(5), State: r.GetString(6), At: r.IsDBNull(7) ? (DateTimeOffset?)null : r.GetFieldValue<DateTimeOffset>(7),
                Error: r.IsDBNull(8) ? null : r.GetString(8), Added: r.GetFieldValue<DateTimeOffset>(9), By: r.GetString(10)), ct);
        var entries = await EntriesAsync(sql, ct);
        return new SourceList([.. raw.Select(s => new SourceRow(s.Id, s.Name, s.Url, s.Branch, s.Folder, s.Authed, s.State, s.At, s.Error, s.Added, s.By, entries.Count(e => e.SourceId == s.Id), entries.Count(e => e.SourceId == s.Id && e.State != "error")))], entries);
    }

    /// <summary>Every file of every source, the first source added first. A valid entry whose id an earlier one has (of an earlier source, or of an earlier file of its own) is an error here: the first added wins.</summary>
    public async ValueTask<List<SourceEntryRow>> EntriesAsync(ISqlRead sql, CancellationToken ct)
    {
        var rows = await sql.QueryAsync("""
            select e.source_id, s.name, e.path, e.app_id, e.name, e.tagline, e.description, e.category, e.icon_url, e.homepage, e.state, e.error
            from app_source_entries e join app_sources s on s.id = e.source_id order by s.added_at, s.id, e.path
            """, r => new SourceEntryRow(r.GetGuid(0), r.GetString(1), r.GetString(2), Opt(r, 3), Opt(r, 4), Opt(r, 5), Opt(r, 6), Opt(r, 7), Opt(r, 8), Opt(r, 9), r.GetString(10), Opt(r, 11)), ct);
        var taken = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < rows.Count; i++)
        {
            var e = rows[i];
            if (e.State == "error" || e.AppId is null) continue;
            if (taken.TryGetValue(e.AppId, out var owner)) rows[i] = e with { State = "error", Error = "id: the same id comes from the source " + owner + ", added first" };
            else taken[e.AppId] = e.Source;
        }
        return rows;
    }

    /// <summary>The entries that are listed to the store: valid, the first of their id.</summary>
    public async ValueTask<List<ForeignEntry>> ListedAsync(ISqlRead sql, CancellationToken ct)
    {
        var composes = (await sql.QueryAsync("select source_id, path, compose, fields->'ui'->>'path' from app_source_entries", r => (Id: r.GetGuid(0), Path: r.GetString(1), Compose: r.IsDBNull(2) ? null : r.GetString(2), Start: r.IsDBNull(3) ? null : r.GetString(3)), ct)).ToDictionary(x => (x.Id, x.Path), x => x);
        var assets = (await AssetsAsync(sql, ct)).GroupBy(a => (a.SourceId, a.Path)).ToDictionary(g => g.Key, g => g.ToList());
        var urls = (await sql.QueryAsync("select id, url from app_sources", r => (Id: r.GetGuid(0), Url: r.GetString(1)), ct)).ToDictionary(x => x.Id, x => x.Url);
        return [.. (await EntriesAsync(sql, ct)).Where(e => e.State != "error" && e.AppId is not null).Select(e =>
        {
            var key = (e.SourceId, e.Path);
            var (compose, start) = composes.TryGetValue(key, out var own) ? (own.Compose, own.Start) : (null, null);
            var mine = assets.GetValueOrDefault(key) ?? [];
            return new ForeignEntry(e.AppId!, e.Name ?? e.AppId!, e.Source, e.Tagline, e.Description, e.State == "needs_grant", SocketAccess.OfCompose(compose),
                Category: e.Category, Homepage: SourceEntryParser.IsHomepage(e.Homepage) ? e.Homepage : null, StartPath: SourceEntryParser.IsUiPath(start) ? start : null,
                HasIcon: mine.Any(a => a.Kind == SourceImages.Icon), Shots: [.. mine.Where(a => a.Kind == SourceImages.Shot).OrderBy(a => a.Index).Take(SourceImages.MaxShots).Select(a => new ForeignShot(a.Index, a.Caption))],
                SourceUrl: urls.TryGetValue(e.SourceId, out var url) && SourceEntryParser.IsHomepage(url) ? url : null);
        })];
    }

    /// <summary>The app ids and names of the entries the store lists (one statement, for the search).</summary>
    public async ValueTask<List<(string App, string Label)>> NamesAsync(ISqlRead sql, CancellationToken ct) =>
        await sql.QueryAsync("select distinct on (e.app_id) e.app_id, coalesce(e.name, e.app_id) from app_source_entries e join app_sources s on s.id = e.source_id where e.app_id is not null and e.state <> 'error' order by e.app_id, s.added_at, s.id, e.path",
            r => (r.GetString(0), r.GetString(1)), ct);

    /// <summary>Which images every entry has (no bytes).</summary>
    public async ValueTask<List<AssetInfo>> AssetsAsync(ISqlRead sql, CancellationToken ct) =>
        await sql.QueryAsync("select source_id, path, kind, idx, caption from app_source_assets", r => new AssetInfo(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetInt32(3), Opt(r, 4)), ct);

    /// <summary>
    /// The stored image of the entry that the store lists for an app id (valid, the first of its id, the same choice as <see cref="EntryAsync"/>): the icon (<paramref name="kind"/> <c>icon</c>, index 0) or a screenshot; null when it has none.
    /// </summary>
    public async ValueTask<StoredAsset?> AssetAsync(ISqlRead sql, string appId, string kind, int index, CancellationToken ct) =>
        (await sql.QueryAsync("""
            select a.content_type, a.bytes, a.sha256
            from (select e.source_id, e.path from app_source_entries e join app_sources s on s.id = e.source_id where e.app_id = $1 and e.state <> 'error' order by s.added_at, s.id, e.path limit 1) f
            join app_source_assets a on a.source_id = f.source_id and a.path = f.path
            where a.kind = $2 and a.idx = $3
            """, r => new StoredAsset(r.GetString(0), r.GetFieldValue<byte[]>(1), r.GetString(2)), ct, appId, kind, index)).FirstOrDefault();

    public async ValueTask<SourceAccess?> AccessAsync(ISqlRead sql, Guid id, CancellationToken ct)
    {
        var row = (await sql.QueryAsync("select id, name, url, branch, folder, token_sealed from app_sources where id = $1",
            r => (Id: r.GetGuid(0), Name: r.GetString(1), Url: r.GetString(2), Branch: r.GetString(3), Folder: r.GetString(4), Sealed: r.IsDBNull(5) ? null : r.GetFieldValue<byte[]>(5)), ct, id)).FirstOrDefault();
        return row.Name is null ? null : new SourceAccess(row.Id, row.Name, row.Url, row.Branch, row.Folder, row.Sealed is null ? null : secrets.Decrypt(row.Sealed, row.Id));
    }

    /// <summary>The app ids that sources added before this one already have (valid entries): an entry of this source with one of them is not listed, so a fetch reads no images for it.</summary>
    public async ValueTask<HashSet<string>> IdsOfEarlierSourcesAsync(ISqlRead sql, Guid source, CancellationToken ct) =>
        [.. await sql.QueryAsync("""
            select e.app_id from app_source_entries e join app_sources s on s.id = e.source_id join app_sources me on me.id = $1
            where (s.added_at, s.id) < (me.added_at, me.id) and e.state <> 'error' and e.app_id is not null
            """, r => r.GetString(0), ct, source)];

    public async ValueTask<List<Guid>> IdsAsync(ISqlRead sql, CancellationToken ct) => await sql.QueryAsync("select id from app_sources order by added_at, id", r => r.GetGuid(0), ct);

    /// <summary>The sources that were never fetched or were fetched before <paramref name="before"/>: what the daily look takes.</summary>
    public async ValueTask<List<Guid>> DueAsync(ISqlRead sql, DateTimeOffset before, CancellationToken ct) =>
        await sql.QueryAsync("select id from app_sources where last_fetch_at is null or last_fetch_at < $1 order by added_at, id", r => r.GetGuid(0), ct, before);

    public async ValueTask<int> CountAsync(ISqlRead sql, CancellationToken ct) => (await sql.QueryAsync("select count(*)::int from app_sources", r => r.GetInt32(0), ct)).Single();

    public async ValueTask<bool> TakenAsync(ISqlRead sql, string name, string url, string branch, string folder, CancellationToken ct) =>
        (await sql.QueryAsync("select exists (select 1 from app_sources where lower(name) = lower($1) or (url = $2 and branch = $3 and folder = $4))", r => r.GetBoolean(0), ct, name, url, branch, folder)).Single();

    public async ValueTask<Guid> InsertAsync(SqlTx tx, string name, string url, string branch, string folder, string? token, string by, CancellationToken ct)
    {
        var id = Ids.New();
        await tx.ExecAsync("insert into app_sources (id, name, url, branch, folder, token_sealed, added_by) values ($1, $2, $3, $4, $5, $6, $7)", ct, id, name, url, branch, folder, token is { Length: > 0 } ? secrets.Encrypt(token, id) : null, by);
        return id;
    }

    /// <summary>How many installed apps came from the source (decision 184): the removal asks for a short yes when there are some.</summary>
    public async ValueTask<int> InstalledFromAsync(ISqlRead sql, Guid id, CancellationToken ct) =>
        (await sql.QueryAsync("select count(*)::int from stacks where source_id = $1", r => r.GetInt32(0), ct, id)).Single();

    /// <summary>The entry of an app id that the store lists (valid, the first of its id), with its Compose text and its parsed block; null when none.</summary>
    public async ValueTask<StoredEntry?> EntryAsync(ISqlRead sql, string appId, CancellationToken ct) =>
        (await sql.QueryAsync("""
            select e.source_id, s.name, e.path, e.name, e.compose, e.fields::text, e.state
            from app_source_entries e join app_sources s on s.id = e.source_id
            where e.app_id = $1 and e.state <> 'error' order by s.added_at, s.id, e.path limit 1
            """, r => new StoredEntry(r.GetGuid(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? appId : r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6)), ct, appId)).FirstOrDefault();

    public async ValueTask<bool> DeleteAsync(SqlTx tx, Guid id, CancellationToken ct) => await tx.ExecAsync("delete from app_sources where id = $1", ct, id) > 0;

    public async ValueTask SetResultAsync(SqlTx tx, Guid id, string state, string? error, DateTimeOffset at, CancellationToken ct) =>
        await tx.ExecAsync("update app_sources set state = $2, last_error = $3, last_fetch_at = $4 where id = $1", ct, id, state, error is { Length: > 300 } ? error[..300] : error, at);

    /// <summary>The files of the last fetch replace the earlier ones.</summary>
    public async ValueTask ReplaceEntriesAsync(SqlTx tx, Guid id, IReadOnlyList<NewEntry> entries, CancellationToken ct)
    {
        await tx.ExecAsync("delete from app_source_entries where source_id = $1", ct, id);
        foreach (var e in entries)
        {
            await tx.ExecAsync("insert into app_source_entries (source_id, path, app_id, name, tagline, description, category, icon_url, homepage, compose, fields, state, error) values ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11::jsonb, $12, $13)", ct,
                id, e.Path, e.AppId, e.Name, e.Tagline, e.Description, e.Category, e.IconUrl, e.Homepage, e.Compose, e.FieldsJson, e.State, e.Error is { Length: > 600 } ? e.Error[..600] : e.Error);
            // the images of the entry went with the old row (on delete cascade); these are the ones of this fetch
            foreach (var a in e.Assets ?? [])
                await tx.ExecAsync("insert into app_source_assets (source_id, path, kind, idx, content_type, bytes, sha256, caption) values ($1, $2, $3, $4, $5, $6, $7, $8)", ct, id, e.Path, a.Kind, a.Index, a.ContentType, a.Bytes, a.Sha256, a.Caption);
        }
    }

    private static string? Opt(Npgsql.NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
}
