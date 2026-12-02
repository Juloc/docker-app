using Base.Core;
using Base.Service;

namespace DockerApp.Items;

/// <summary>How many entries the person has: open, done and all.</summary>
public sealed record ItemCounts(int Open, int Done, int All);

/// <summary>
/// The numbers above the list. Counting is exactly what a list must not do in its own request (LIST-01), so this is a call of its own, made by <see cref="ItemCountsPart"/> after the page has been sent.
/// One statement; it names the owner (DATA-03).
/// </summary>
[Tool]
public sealed class CountItems : Service<None, ItemCounts>
{
    public override ServiceInfo Info => new(Op.Read, "items.read");

    protected override async ValueTask<Result<ItemCounts>> Run(Call<None> c)
    {
        var rows = await c.Sql.QueryAsync(
            "select count(*) filter (where not done)::int, count(*) filter (where done)::int, count(*)::int from sk_items where user_id = $1",
            static r => new ItemCounts(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2)), c.Ct, c.UserId);
        return rows[0];
    }
}
