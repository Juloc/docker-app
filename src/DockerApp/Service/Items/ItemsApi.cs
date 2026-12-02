using Base.Core;
using Base.Service;

namespace DockerApp.Items;

/// <param name="Limit">How many entries at most, 1 to 100.</param>
public sealed record ApiItemsQuery(int Limit);

/// <summary>
/// The JSON door of the list for a caller that is not a page (a phone app): <c>GET /api/v1/items?limit=20</c> with the session cookie. The same guard as a page's: a session, the permission <c>items.read</c>; the answer is the person's own
/// newest entries (the statement names the owner, DATA-03). A service gets <see cref="ServiceEndpointAttribute"/> only when something other than a page calls it.
/// </summary>
[ServiceEndpoint("GET", "/api/v1/items")]
[NoTool("the door's own copy of ReadItems")]
public sealed class ApiReadItems : Service<ApiItemsQuery, IReadOnlyList<ItemRow>>
{
    public override ServiceInfo Info => new(Op.Read, "items.read");

    protected override Error? Validate(ApiItemsQuery input) => input.Limit is >= 1 and <= 100 ? null : Error.Invalid("invalid", "The limit is 1 to 100.");

    protected override async ValueTask<Result<IReadOnlyList<ItemRow>>> Run(Call<ApiItemsQuery> c) =>
        await c.Sql.QueryAsync("select id, title, note, done, created_at from sk_items where user_id = $1 order by id desc limit $2",
            static r => new ItemRow(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetBoolean(3), r.GetFieldValue<DateTimeOffset>(4)), c.Ct, c.UserId, c.In.Limit);
}

/// <summary>Adds one entry through the JSON door: <c>POST /api/v1/items</c> with <c>{"title": "...", "note": "..."}</c>, a changing request, so it carries the Origin of the app and <c>X-Base: 1</c>. The answer is the id.</summary>
[ServiceEndpoint("POST", "/api/v1/items")]
[NoTool("the door's own copy of CreateItem")]
public sealed class ApiCreateItem : Service<NewItem, Guid>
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

/// <summary>Removes every finished entry of the person: a dangerous step, so it declares a step-up (AUTH-15). Through the JSON door it answers <c>403 stepup.needed</c> with the purpose until the session was confirmed in the last five minutes, as 0.x did.</summary>
[ServiceEndpoint("POST", "/api/v1/items/purge")]
[NoTool("has a step-up")]
public sealed class ApiPurgeDone : Service<None, int>
{
    public override ServiceInfo Info => new(Op.Write, "items.write") { StepUp = "items.purge" };

    protected override async ValueTask<Result<int>> Run(Call<None> c) =>
        await c.Tx.ExecAsync("delete from sk_items where user_id = $1 and done", c.Ct, c.UserId);
}
