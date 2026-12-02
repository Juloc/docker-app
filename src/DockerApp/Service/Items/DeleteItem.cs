using Base.Core;
using Base.Service;

namespace DockerApp.Items;

/// <summary>Deletes an entry of the person for good. The statement names the owner (DATA-03).</summary>
[Tool(Main = true)]
public sealed class DeleteItem : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Write, "items.write") { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        var deleted = await c.Tx.ExecAsync("delete from sk_items where id = $1 and user_id = $2", c.Ct, c.In, c.UserId);
        return deleted == 1 ? new None() : Error.NotFound();
    }
}
