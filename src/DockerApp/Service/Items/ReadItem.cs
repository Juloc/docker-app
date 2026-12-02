using Base.Core;
using Base.Service;
using Npgsql;

namespace DockerApp.Items;

/// <summary>One entry of the person, for the detail, the form and the question before deleting it. The statement names the owner (DATA-03): another person's entry is "not found".</summary>
[Tool]
public sealed class ReadItem : Service<Guid, ItemRow>
{
    public override ServiceInfo Info => new(Op.Read, "items.read");

    private static ItemRow Row(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetBoolean(3), r.GetFieldValue<DateTimeOffset>(4));

    protected override async ValueTask<Result<ItemRow>> Run(Call<Guid> c)
    {
        var rows = await c.Sql.QueryAsync("select id, title, note, done, created_at from sk_items where id = $1 and user_id = $2", Row, c.Ct, c.In, c.UserId);
        return rows.Count == 1 ? rows[0] : Error.NotFound();
    }
}
