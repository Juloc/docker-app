using Base.Accounts;
using Base.Core;
using Base.Service;

namespace Base.Web;

/// <summary>The cookie of the pending row, the person of the session in this browser and the person the host named.</summary>
public sealed record HubJoinAsk(string? Token, Guid? Session, Guid? Host);

/// <summary>
/// What the page of the question shows (<see cref="HubJoins.LookAsync"/>). Public: the person may not be signed in yet; the proof is the cookie of the pending row, which only the browser that finished the flow at the hub has. Execute: the logic owns its statements.
/// </summary>
public sealed class ReadHubJoin(HubJoins joins, BaseAppOptions options) : Service<HubJoinAsk, HubLook>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override async ValueTask<Result<HubLook>> Run(Call<HubJoinAsk> c) => await joins.LookAsync(c.In.Token, c.In.Session, c.In.Host, options.HubAsksFirst, c.Ct);
}

/// <summary>A sign-out of the app ends the sign-in through the hub that waits in this browser: the value of its cookie names the row. Public, as the row's own proof is that value.</summary>
public sealed class DropHubJoin(HubJoins joins) : Service<string, None>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override async ValueTask<Result<None>> Run(Call<string> c)
    {
        await joins.DropAsync(c.In, c.Ct);
        return new None();
    }
}

/// <summary>The presses of the question's page.</summary>
public enum HubJoinStep
{
    /// <summary>Connect the hub's account with the account shown.</summary>
    Join,
    /// <summary>"Start new": no account here, make one.</summary>
    New,
    /// <summary>"I have an account" or "another account": sign in with it first.</summary>
    Declare,
    /// <summary>A code for the window a frame opens.</summary>
    Code,
    /// <summary>The window takes the code.</summary>
    Window,
}

/// <summary>One press. <see cref="Shown"/> is the account the page showed (compared, never used to find one), <see cref="Replaced"/> the session of this browser that a new one replaces, <see cref="Back"/> where the window of a frame goes on to.</summary>
public sealed record HubJoinPress(HubJoinStep Step, string? Token, Guid? Session, Guid? Host, Guid Shown = default, Guid? Replaced = null, string? Code = null, string? Back = null);

/// <summary>A session (join, new), a code (code), the window took the row (window), or none of it: the page goes on to the next step.</summary>
public sealed record HubJoinDone(SignedIn? Signed = null, string? Code = null, bool Window = false);

/// <summary>The presses of the question (AUTH-13): public for the same reason as <see cref="ReadHubJoin"/>. The checks are those of the logic, in one transaction for the join.</summary>
public sealed class PressHubJoin(HubJoins joins, HubSettingsStore settings, BaseAppOptions options, RateLimit limit) : Service<HubJoinPress, HubJoinDone>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override async ValueTask<Result<HubJoinDone>> Run(Call<HubJoinPress> c)
    {
        var p = c.In;
        var ip = c.Client.Address;
        if (!limit.Allow("hub-join", ip, 30, out var wait)) return Error.TooMany(wait);
        if (!(await settings.GetAsync(c.Ct)).Active) return Error.Conflict("hub.off", "Sign-in through the hub is off.");
        var proof = p.Session ?? p.Host;
        switch (p.Step)
        {
            case HubJoinStep.Join:
                return Signed(await joins.JoinAsync(p.Token, proof, p.Shown, ip, c.Client.UserAgent, p.Replaced, c.Ct));
            case HubJoinStep.New:
                // only from the question "do you have an account?": with a proof the question is the join, never a second person
                if ((await joins.LookAsync(p.Token, p.Session, p.Host, options.HubAsksFirst, c.Ct)).Step != HubStep.Choice) return new HubJoinDone();
                return Signed(await joins.FinishAsync(p.Token, proof, ip, c.Client.UserAgent, c.Ct));
            case HubJoinStep.Declare:
                await joins.DeclareAccountAsync(p.Token, c.Ct);
                return new HubJoinDone();
            case HubJoinStep.Code:
                return new HubJoinDone(Code: await joins.IssueWindowAsync(p.Token, c.Ct));
            default:
                return new HubJoinDone(Window: await joins.RedeemWindowAsync(p.Token, p.Code, p.Back, c.Ct));
        }
    }

    private static Result<HubJoinDone> Signed(Result<SignedIn> done) => done.Ok ? new HubJoinDone(done.Value) : done.Error!;
}
