using Base.Core;
using Base.Service;

namespace DockerApp.Items;

public sealed record DoneChange(Guid Id, bool Done);

/// <summary>Ticks an entry off, or opens it again (the tick of a row of the list). The statement names the owner (DATA-03).</summary>
[Tool(Main = true)]
public sealed class SetItemDone : Service<DoneChange, None>
{
    public override ServiceInfo Info => new(Op.Write, "items.write");

    protected override async ValueTask<Result<None>> Run(Call<DoneChange> c)
    {
        var changed = await c.Tx.ExecAsync("update sk_items set done = $3 where id = $1 and user_id = $2", c.Ct, c.In.Id, c.UserId, c.In.Done);
        return changed == 1 ? new None() : Error.NotFound();
    }
}
