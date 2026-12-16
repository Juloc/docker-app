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

/// <summary>The token and the first code of the authenticator. <c>Later</c>: the person leaves the authenticator for later (only while the second factor is optional, decision 789); no code is asked.</summary>
public sealed record FinishInviteInput(string Token, string Code, bool Later = false);

/// <summary>
/// Step 2 behind the link: the first code (or "later", while the second factor is optional). The link is used up, the person is active and signed in (the token of the session goes to the page, which puts it into the cookie). A wrong code counts against the address (AUTH-05). Execute.
/// </summary>
public sealed class FinishInvite(PeopleService people) : Service<FinishInviteInput, SignedIn>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override Error? Validate(FinishInviteInput input)
    {
        if (InviteToken.Check(input.Token) is { } dead) return dead;
        var v = new Validator();
        if (!input.Later) v.Text("totp", input.Code, 40);
        return v.Error;
    }

    protected override async ValueTask<Result<SignedIn>> Run(Call<FinishInviteInput> c) =>
        await people.FinishInviteAsync(c.In.Token, c.In.Later ? null : c.In.Code, c.Client.Address, c.Client.UserAgent, c.Ct, c.In.Later);
}

/// <summary>
/// The options of the passkey that finishes an invitation (decision 788, AUTH-11, AUTH-17). Public: the link is the only proof, every try is limited per address, and a link that is wrong, used, out of date or replaced is the one dead-link answer. The challenge is bound to the invited person
/// (<see cref="FinishInvitePasskey"/>). Execute.
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class BeginInvitePasskey(PasskeyService passkeys) : Service<InviteToken, PasskeyOptions>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override Error? Validate(InviteToken input) => InviteToken.Check(input.Token);

    protected override async ValueTask<Result<PasskeyOptions>> Run(Call<InviteToken> c) => await passkeys.BeginInviteRegistrationAsync(c.In.Token, c.Client.Address, c.Ct);
}

/// <summary>The token of the link and the browser's answer of the registration (the credential as JSON text), and the name of the passkey (optional).</summary>
public sealed record FinishInvitePasskeyInput(string Token, string Credential, string? Name = null);

/// <summary>
/// Finishes the invitation with the passkey (decision 788): the link is used up once, the person is active, signed in, and the recovery codes come back to be shown once (AUTH-07). A finish without the begin of the same link, a second finish and every wrong answer are refused.
/// Execute: the library check and the writes take their own time and connections.
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class FinishInvitePasskey(PasskeyService passkeys) : Service<FinishInvitePasskeyInput, InvitedByPasskey>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override Error? Validate(FinishInvitePasskeyInput input)
    {
        if (InviteToken.Check(input.Token) is { } dead) return dead;
        return string.IsNullOrEmpty(input.Credential) || input.Credential.Length > 8192 ? Error.Invalid("passkey.failed", "The passkey could not be set up.") : null;
    }

    protected override async ValueTask<Result<InvitedByPasskey>> Run(Call<FinishInvitePasskeyInput> c) =>
        await passkeys.FinishInviteRegistrationAsync(c.In.Token, new PasskeyAnswer(c.In.Credential, c.In.Name), c.Client.Address, c.Client.UserAgent, c.Ct);
}
