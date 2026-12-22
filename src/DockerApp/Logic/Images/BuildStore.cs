using System.Text.Json;
using Base.Core;
using Base.Data;
using Npgsql;

namespace DockerApp.Images;

/// <summary>The recipes and builds (decision 208): plain SQL, every method takes the transaction or the read scope of the caller. The rows are the machine's, not a person's (as the stacks are): the permission of the service is the owner check (DATA-03).</summary>
public sealed class BuildStore
{
    public const int KeepBuilds = 20;
    private const string RecipeColumns = "id, name, tag, source, url, branch, folder, dockerfile, place, created_at, created_by, created_kind, updated_at, updated_by, updated_kind";
    private const string BuildColumns = "id, recipe_id, image, job, state, queued_at, started_at, ended_at, size, image_id, step, code";

    private static RecipeRow Recipe(NpgsqlDataReader r) =>
        new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.TextOrNull(4), r.TextOrNull(5), r.TextOrNull(6), r.TextOrNull(7), r.GetString(8), r.Time(9), r.GetString(10), r.GetString(11), r.Time(12), r.GetString(13), r.GetString(14));

    private static BuildRow Build(NpgsqlDataReader r) =>
        new(r.GetInt64(0), r.GetGuid(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetInt64(3), r.GetString(4), r.Time(5), r.IsDBNull(6) ? null : r.Time(6), r.IsDBNull(7) ? null : r.Time(7), r.IsDBNull(8) ? null : r.GetInt64(8),
            r.TextOrNull(9), r.TextOrNull(10), r.TextOrNull(11));

    public async ValueTask<List<RecipeRow>> ListAsync(ISqlRead sql, CancellationToken ct) => await sql.QueryAsync($"select {RecipeColumns} from image_recipes order by name, tag", Recipe, ct);

    public async ValueTask<RecipeRow?> FindAsync(ISqlRead sql, Guid id, CancellationToken ct) => (await sql.QueryAsync($"select {RecipeColumns} from image_recipes where id = $1", Recipe, ct, id)).FirstOrDefault();

    /// <summary>The newest build of every recipe.</summary>
    public async ValueTask<Dictionary<Guid, BuildRow>> NewestAsync(ISqlRead sql, CancellationToken ct) =>
        (await sql.QueryAsync($"select distinct on (recipe_id) {BuildColumns} from image_builds order by recipe_id, id desc", Build, ct)).ToDictionary(b => b.RecipeId);

    public async ValueTask<BuildRow?> LastAsync(ISqlRead sql, Guid recipe, CancellationToken ct) =>
        (await sql.QueryAsync($"select {BuildColumns} from image_builds where recipe_id = $1 order by id desc limit 1", Build, ct, recipe)).FirstOrDefault();

    public async ValueTask<List<BuildLine>> LogAsync(ISqlRead sql, long build, CancellationToken ct) =>
        (await sql.QueryAsync("select log::text from image_builds where id = $1", r => r.TextOrNull(0), ct, build)).FirstOrDefault() is { } json ? JsonSerializer.Deserialize<List<BuildLine>>(json) ?? [] : [];

    /// <summary>The ok builds of a recipe: the references and image ids that came from it.</summary>
    public async ValueTask<List<(string Image, string Id)>> BuiltAsync(ISqlRead sql, Guid recipe, CancellationToken ct) =>
        await sql.QueryAsync("select image, image_id from image_builds where recipe_id = $1 and state = 'ok' and image_id is not null", r => (r.GetString(0), r.GetString(1)), ct, recipe);

    public async ValueTask<bool> TakenAsync(ISqlRead sql, string name, string tag, Guid? except, CancellationToken ct) =>
        (await sql.QueryAsync("select 1 from image_recipes where name = $1 and tag = $2 and ($3::uuid is null or id <> $3)", r => 1, ct, name, tag, except)).Count > 0;

    public async ValueTask<int> CountAsync(ISqlRead sql, CancellationToken ct) => (await sql.QueryAsync("select count(*)::int from image_recipes", r => r.GetInt32(0), ct)).Single();

    public async ValueTask<Guid> InsertAsync(SqlTx tx, RecipeValues v, string by, string kind, CancellationToken ct)
    {
        var id = Ids.New();
        await tx.ExecAsync("insert into image_recipes (id, name, tag, source, url, branch, folder, dockerfile, place, created_by, created_kind, updated_by, updated_kind) values ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $10, $11)", ct,
            id, v.Name, v.Tag, v.Source, v.Url, v.Branch, v.Folder, v.Dockerfile, v.Place, by, kind);
        return id;
    }

    public async ValueTask UpdateAsync(SqlTx tx, Guid id, RecipeValues v, string by, string kind, CancellationToken ct) =>
        await tx.ExecAsync("update image_recipes set name = $2, tag = $3, source = $4, url = $5, branch = $6, folder = $7, dockerfile = $8, place = $9, updated_at = now(), updated_by = $10, updated_kind = $11 where id = $1", ct,
            id, v.Name, v.Tag, v.Source, v.Url, v.Branch, v.Folder, v.Dockerfile, v.Place, by, kind);

    public async ValueTask DeleteAsync(SqlTx tx, Guid id, CancellationToken ct) => await tx.ExecAsync("delete from image_recipes where id = $1", ct, id);

    /// <summary>Puts a deleted recipe back with what says which images came from it (the restore of the tool door's delete).</summary>
    public async ValueTask RestoreAsync(SqlTx tx, RecipeRow r, IReadOnlyList<(string Image, string Id)> built, CancellationToken ct)
    {
        await tx.ExecAsync($"insert into image_recipes ({RecipeColumns}) values ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15)", ct,
            r.Id, r.Name, r.Tag, r.Source, r.Url, r.Branch, r.Folder, r.Dockerfile, r.Place, r.CreatedAt, r.CreatedBy, r.CreatedKind, r.UpdatedAt, r.UpdatedBy, r.UpdatedKind);
        foreach (var (image, id) in built)
            await tx.ExecAsync("insert into image_builds (recipe_id, image, state, actor_kind, actor, ended_at, image_id) values ($1, $2, 'ok', 'person', '', now(), $3)", ct, r.Id, image, id);
    }

    /// <summary>A new build, waiting. The logs of the recipe's older builds go, and rows beyond the newest <see cref="KeepBuilds"/> of each kind (ok and not ok) too.</summary>
    public async ValueTask<long> QueueAsync(SqlTx tx, Guid recipe, string image, string actorKind, string actor, CancellationToken ct)
    {
        var id = (await tx.QueryAsync("insert into image_builds (recipe_id, image, state, actor_kind, actor) values ($1, $2, 'queued', $3, $4) returning id", r => r.GetInt64(0), ct, recipe, image, actorKind, actor)).Single();
        await tx.ExecAsync("update image_builds set log = null where recipe_id = $1 and id <> $2 and log is not null", ct, recipe, id);
        await tx.ExecAsync("""
            delete from image_builds where recipe_id = $1 and id <> $2 and id not in (
              select id from (select id, row_number() over (partition by (state = 'ok') order by id desc) as n from image_builds where recipe_id = $1) x where x.n <= $3)
            """, ct, recipe, id, KeepBuilds);
        return id;
    }

    public async ValueTask SetJobAsync(SqlTx tx, long build, long job, CancellationToken ct) => await tx.ExecAsync("update image_builds set job = $2 where id = $1", ct, build, job);

    public async ValueTask RunningAsync(SqlTx tx, long build, DateTimeOffset at, CancellationToken ct) => await tx.ExecAsync("update image_builds set state = 'running', started_at = $2 where id = $1", ct, build, at);

    public async ValueTask EndAsync(SqlTx tx, long build, string state, DateTimeOffset at, long? size, string? imageId, string? step, string? code, IReadOnlyList<BuildLine> log, CancellationToken ct) =>
        await tx.ExecAsync("update image_builds set state = $2, ended_at = $3, size = $4, image_id = $5, step = $6, code = $7, log = $8::jsonb where id = $1", ct, build, state, at, size, imageId, step, code, JsonSerializer.Serialize(log));

    /// <summary>Every build still waiting or running belongs to a process that is gone: it becomes <c>interrupted</c>. Returns their ids.</summary>
    public async ValueTask<List<long>> InterruptAsync(SqlTx tx, DateTimeOffset at, CancellationToken ct) =>
        await tx.QueryAsync("update image_builds set state = 'interrupted', ended_at = $1, code = 'interrupted' where state in ('queued', 'running') returning id", r => r.GetInt64(0), ct, at);
}
