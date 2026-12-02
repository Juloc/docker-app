using Base.Core;
using Base.Service;

namespace DockerApp.Items;

/// <summary>The entries to delete together: the ids the person chose in the list.</summary>
public sealed record ItemIds(IReadOnlyList<Guid> Ids);

/// <summary>
/// Deletes the chosen entries of the person for good, together: ONE write service, ONE transaction, ONE statement, and it names the owner (DATA-03). An id that is not the person's own (or does not exist)
/// matches nothing and changes nothing: the answer is the same, so a list of ids cannot be used to find out what exists. The answer is how many entries went.
/// </summary>
[NoTool("the bulk delete of the list page; DeleteItem is the tool")]
public sealed class DeleteItems : Service<ItemIds, int>
{
    /// <summary>One page of the list holds at most this many rows, so no one asks for more than that at once.</summary>
    public const int Most = 200;

    public override ServiceInfo Info => new(Op.Write, "items.write") { Danger = Danger.Dangerous };

    protected override Error? Validate(ItemIds input) =>
        input.Ids.Count > Most ? Error.Invalid("too_many", $"At most {Most} entries at once.") : null;

    protected override async ValueTask<Result<int>> Run(Call<ItemIds> c)
    {
        if (c.In.Ids.Count == 0) return 0;
        return await c.Tx.ExecAsync("delete from sk_items where user_id = $1 and id = any($2)", c.Ct, c.UserId, c.In.Ids.ToArray());
    }
}
