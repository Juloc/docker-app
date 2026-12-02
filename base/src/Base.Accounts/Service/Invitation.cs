using Base.Core;
using Base.Service;

namespace Base.Accounts;

/// <summary>The token of an invitation link, as the address carries it.</summary>
public sealed record InviteToken(string Token)
{
    /// <summary>The shape only: a link has at most 100 characters (the logic's own limit). Whether it is a link that works is the logic's to say, and it says the same thing for every kind of dead link (AUTH-11).</summary>
    internal static Error? Check(string token) => string.IsNullOrEmpty(token) || token.Length > 100 ? Error.Forbidden("invite.invalid", "This invitation link is not valid (anymore).") : null;
}

/// <summary>
/// Looks at an invitation link (AUTH-11): who is invited and in which role. Public: the link is the only proof, so it needs no session. Every try is limited per address, and a link that is wrong, used, out of date or replaced
/// gives one and the same answer, which says nothing about which of these it was. Execute: the logic owns its statements and its limiter.
/// </summary>
public sealed class CheckInvite(PeopleService people) : Service<InviteToken, InviteInfo>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override Error? Validate(InviteToken input) => InviteToken.Check(input.Token);

    protected override async ValueTask<Result<InviteInfo>> Run(Call<InviteToken> c) =>
        await people.CheckInviteAsync(c.In.Token, c.Client.Address, c.Ct);
}

/// <summary>The token and the password the invited person chose.</summary>
public sealed record BeginInviteInput(string Token, string Password);

/// <summary>
/// Step 1 behind the link: the invited person chooses a password; the answer is the authenticator key and the recovery codes, shown once. Nothing counts before step 2. Execute, not Write: the password is hashed here (about 200 ms and
/// 64 MiB, AUTH-01); the logic owns its statements and the limit per address. The service is exempt from the trip budgets.
/// </summary>
public sealed class BeginInvite(PeopleService people) : Service<BeginInviteInput, SetupStart>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override Error? Validate(BeginInviteInput input)
    {
        if (InviteToken.Check(input.Token) is { } dead) return dead;
        var v = new Validator();
        DoorInput.Password(v, "password", input.Password);
        return v.Error;
    }

    protected override async ValueTask<Result<SetupStart>> Run(Call<BeginInviteInput> c) =>
        await people.BeginInviteAsync(c.In.Token, c.In.Password, c.Client.Address, c.Ct);
}

/// <summary>The token and the first code of the authenticator.</summary>
public sealed record FinishInviteInput(string Token, string Code);

/// <summary>Step 2 behind the link: the first code. The link is used up, the person is active and signed in (the token of the session goes to the page, which puts it into the cookie). A wrong code counts against the address (AUTH-05). Execute.</summary>
public sealed class FinishInvite(PeopleService people) : Service<FinishInviteInput, SignedIn>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override Error? Validate(FinishInviteInput input)
    {
        if (InviteToken.Check(input.Token) is { } dead) return dead;
        var v = new Validator();
        v.Text("totp", input.Code, 40);
        return v.Error;
    }

    protected override async ValueTask<Result<SignedIn>> Run(Call<FinishInviteInput> c) =>
        await people.FinishInviteAsync(c.In.Token, c.In.Code, c.Client.Address, c.Client.UserAgent, c.Ct);
}
