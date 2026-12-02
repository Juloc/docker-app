using Base.Core;
using Base.Service;

namespace DockerApp.Items;

public sealed record ItemChange(Guid Id, string Title, string Note, bool Done);

/// <summary>Changes an entry of the person. The statement names the owner (DATA-03): an entry of another person is not found, as if it did not exist.</summary>
[Tool]
public sealed class UpdateItem : Service<ItemChange, None>
{
    public override ServiceInfo Info => new(Op.Write, "items.write");

    protected override Error? Validate(ItemChange input) => ItemInput.Clean(input.Title, input.Note).Check.Error;

    protected override async ValueTask<Result<None>> Run(Call<ItemChange> c)
    {
        var (title, note, _) = ItemInput.Clean(c.In.Title, c.In.Note);
        var changed = await c.Tx.ExecAsync("update sk_items set title = $3, note = $4, done = $5 where id = $1 and user_id = $2", c.Ct, c.In.Id, c.UserId, title, note, c.In.Done);
        return changed == 1 ? new None() : Error.NotFound();
    }
}
