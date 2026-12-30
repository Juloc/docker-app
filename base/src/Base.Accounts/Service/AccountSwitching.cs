using Base.Core;
using Base.Service;

namespace Base.Accounts;

/// <summary>The accounts of the kept cookie, checked (decision 1156). Public: the sign-in page asks before anybody is signed in; the proof is the tokens themselves.</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ReadKeptAccounts(KeptSessions kept) : Service<string[], KeptList>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override async ValueTask<Result<KeptList>> Run(Call<string[]> c) => new KeptList(await kept.ReadAsync(c.In, c.Ct));
}

public sealed record KeptList(IReadOnlyList<KeptAccount> Accounts);

public enum KeptMove { Switch, Add, Remove }

/// <summary>One move on the kept accounts: the tokens of the kept cookie, the session a form named (nothing else of the form counts), the browser's mark, and the signed-in session as the page knows it (never from the request's fields; a public service gets no caller).</summary>
public sealed record KeptAsk(KeptMove Move, string[] Tokens, Guid Target, string Browser, KeptCurrent? Current);

/// <summary>The session that is active right now.</summary>
public sealed record KeptCurrent(Guid SessionId, Guid UserId, string Name);

/// <summary>What the move made. <paramref name="Kept"/> null: nothing changed and no cookie is written. <paramref name="Token"/>: the new session cookie of a switch.</summary>
public sealed record KeptDone(IReadOnlyList<string>? Kept, string? Token = null);

/// <summary>Switch, "another account" and remove. Public: with nobody signed in (after a sign-out) a kept account is still chosen by its own token.</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class MoveKeptAccount(KeptSessions kept) : Service<KeptAsk, KeptDone>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override async ValueTask<Result<KeptDone>> Run(Call<KeptAsk> c)
    {
        var q = c.In;
        (Guid, Guid, string)? current = q.Current is { } who ? (who.SessionId, who.UserId, who.Name) : null;
        switch (q.Move)
        {
            case KeptMove.Switch:
                return await kept.SwitchAsync(current, q.Tokens, q.Target, q.Browser, c.Client.Address, c.Ct) is { } done ? new KeptDone(done.Kept, done.Token) : new KeptDone(null);
            case KeptMove.Add:
                return new KeptDone(current is { } now ? await kept.AddAsync(now, q.Tokens, q.Browser, c.Client.Address, c.Ct) : null);
            default:
                return new KeptDone(await kept.RemoveAsync(q.Tokens, q.Target, c.Client.Address, c.Ct));
        }
    }
}

/// <summary>The part of a sign-out that several accounts add: the session answers nothing from here on and the app's hook runs (<see cref="IAccountSwitch"/>). The input is the browser's mark.</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class LeaveForSignOut(KeptSessions kept) : Service<string, None>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session);

    protected override async ValueTask<Result<None>> Run(Call<string> c)
    {
        await kept.SigningOutAsync(c.Caller.SessionId, c.UserId, c.In, c.Ct);
        return new None();
    }
}
