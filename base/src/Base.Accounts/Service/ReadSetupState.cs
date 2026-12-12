using Base.Core;
using Base.Service;

namespace Base.Accounts;

/// <summary>
/// Is the first setup open: true while no account can sign in AND no hub sign-in is offered (AUTH-09, decision 463). Public: the door asks it before there is a session. A read on the request's read connection
/// with the statement of <see cref="UserStore"/> itself, so the sign-in page and the 0.x endpoint cannot disagree; the hub's part is <see cref="HubSignInOffer"/>, the same as <see cref="AccountService.SetupNeededAsync"/> asks.
/// </summary>
public sealed class ReadSetupState(HubSignInOffer hub) : Service<None, bool>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Read);

    protected override async ValueTask<Result<bool>> Run(Call<None> c) => (await DoorState.AskAsync(c, hub)).SetupOpen;
}

/// <summary>What the sign-in page needs to know: is the setup open, and is the app linked to a hub with no account yet (the hub is then the only way in).</summary>
public readonly record struct DoorState(bool SetupOpen, bool HubOnly)
{
    internal static async ValueTask<DoorState> AskAsync(Call<None> c, HubSignInOffer hub)
    {
        var any = (await c.Sql.QueryAsync(UserStore.AnyCanSignInSql, static r => r.GetBoolean(0), c.Ct))[0];
        var offered = hub.On;
        return new DoorState(!any && !offered, !any && offered);
    }
}

/// <summary>The two answers of <see cref="DoorState"/> in one read, so the sign-in page asks once.</summary>
public sealed class ReadDoorState(HubSignInOffer hub) : Service<None, DoorState>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Read);

    protected override async ValueTask<Result<DoorState>> Run(Call<None> c) => await DoorState.AskAsync(c, hub);
}
