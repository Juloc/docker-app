using Base.Core;
using Base.Service;

namespace DockerApp.Items;

public sealed record NewItem(string Title, string Note, bool Done = false);

/// <summary>
/// Writes one entry of the person (one call, one transaction). The input checks itself before anything is asked of the database (<see cref="ItemInput"/>). The statement names the owner (DATA-03).
/// </summary>
[Tool(Main = true)]
public sealed class CreateItem : Service<NewItem, Guid>
{
    public override ServiceInfo Info => new(Op.Write, "items.write");

    protected override Error? Validate(NewItem input) => ItemInput.Clean(input.Title, input.Note).Check.Error;

    protected override async ValueTask<Result<Guid>> Run(Call<NewItem> c)
    {
        var (title, note, _) = ItemInput.Clean(c.In.Title, c.In.Note);
        var id = Ids.New();
        await c.Tx.ExecAsync("insert into sk_items (id, user_id, title, note, done) values ($1, $2, $3, $4, $5)", c.Ct, id, c.UserId, title, note, c.In.Done);
        return id;
    }
}
