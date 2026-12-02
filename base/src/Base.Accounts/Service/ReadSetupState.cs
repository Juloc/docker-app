using Base.Core;
using Base.Service;

namespace Base.Accounts;

/// <summary>
/// Is the first setup open: true while no account can sign in (AUTH-09). Public: the door asks it before there is a session. A read on the request's read connection
/// with the statement of <see cref="UserStore"/> itself, so the sign-in page and the 0.x endpoint cannot disagree.
/// </summary>
public sealed class ReadSetupState : Service<None, bool>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Read);

    protected override async ValueTask<Result<bool>> Run(Call<None> c)
    {
        var rows = await c.Sql.QueryAsync(UserStore.AnyCanSignInSql, static r => r.GetBoolean(0), c.Ct);
        return !rows[0];
    }
}
