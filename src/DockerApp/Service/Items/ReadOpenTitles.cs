using Base.Core;
using Base.Service;

namespace DockerApp.Items;

/// <summary>The titles of the person's open entries, the context of the question. Only the person's own, by the statement itself (DATA-03); at most 30, newest first.</summary>
[Tool]
public sealed class ReadOpenTitles : Service<None, string[]>
{
    public override ServiceInfo Info => new(Op.Read, "items.read");

    protected override async ValueTask<Result<string[]>> Run(Call<None> c) =>
        (await c.Sql.QueryAsync("select title from sk_items where user_id = $1 and not done order by id desc limit 30", static r => r.GetString(0), c.Ct, c.UserId)).ToArray();
}
