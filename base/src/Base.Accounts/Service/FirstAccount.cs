using Base.Core;
using Base.Service;

namespace Base.Accounts;

/// <summary>The setup code of the server log, as the first page of the first start sends it.</summary>
public sealed record SetupCodeInput(string Code);

/// <summary>
/// The first page of the first start (decision 802): is the setup code right. Public: there is no account and no session. The gate is "no account can sign in" (AUTH-09), wrong codes count per address and lock with a doubling wait (AUTH-05), and nothing is changed
/// and the code is not used up. Execute: the logic owns its limiter.
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class CheckSetupCode(FirstAccountService first) : Service<SetupCodeInput, None>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override Error? Validate(SetupCodeInput input) { var v = new Validator(); v.Text("code", input.Code, 64); return v.Error; }

    protected override async ValueTask<Result<None>> Run(Call<SetupCodeInput> c) =>
        await first.CheckCodeAsync(c.In.Code, c.Client.Address, c.Ct) is { Ok: false } failed ? failed.Error! : new None();
}

/// <summary>The code, the name and the password of the first account, and what the welcome step chose (the language and the time zone, either may be empty).</summary>
public sealed record FirstAdminInput(string Code, string User, string Password, string? Language = null, string? Zone = null);

/// <summary>
/// The first account with a password while the second factor is optional (decision 802, AUTH-09, decision 789): the person is the administrator and is signed in; the answer is the session token, which the page puts into the cookie. Execute, not Write: the password is hashed
/// here (about 200 ms and 64 MiB, AUTH-01), which must not sit inside an open transaction; the logic owns its statements. Exempt from the trip budgets.
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class CreateFirstAdmin(FirstAccountService first) : Service<FirstAdminInput, SignedIn>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override Error? Validate(FirstAdminInput input)
    {
        var v = new Validator();
        v.Text("code", input.Code, 64);
        v.Text("user", input.User, 100);
        DoorInput.Password(v, "password", input.Password);
        return v.Error;
    }

    protected override async ValueTask<Result<SignedIn>> Run(Call<FirstAdminInput> c) =>
        await first.CreateWithPasswordAsync(c.In.Code, c.In.User, c.In.Password, c.In.Language, c.In.Zone, c.Client.Address, c.Client.UserAgent, c.Ct);
}

/// <summary>The setup code and the name of the first account, for the options of its passkey.</summary>
public sealed record FirstPasskeyBegin(string Code, string User);

/// <summary>
/// The options of the passkey that makes the first account (decision 802, AUTH-09, AUTH-17): the setup code is the proof and the challenge is bound to the person who begins (<see cref="FinishFirstPasskey"/>). Public. Execute.
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class BeginFirstPasskey(PasskeyService passkeys) : Service<FirstPasskeyBegin, PasskeyOptions>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override Error? Validate(FirstPasskeyBegin input) { var v = new Validator(); v.Text("code", input.Code, 64); v.Text("user", input.User, 100); return v.Error; }

    protected override async ValueTask<Result<PasskeyOptions>> Run(Call<FirstPasskeyBegin> c) => await passkeys.BeginFirstRegistrationAsync(c.In.Code, c.In.User, c.Client.Address, c.Ct);
}

/// <summary>The setup code, the name, the browser's answer of the registration (the credential as JSON text), and what the welcome step chose.</summary>
public sealed record FinishFirstPasskeyInput(string Code, string User, string Credential, string? Language = null, string? Zone = null);

/// <summary>
/// Finishes the first account with the passkey (decision 802): the setup code is used up once, the person is the administrator, active, signed in, and the recovery codes come back to be shown once (AUTH-07). A finish without the begin of this person, a second finish
/// and every wrong answer are refused. Execute.
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class FinishFirstPasskey(PasskeyService passkeys) : Service<FinishFirstPasskeyInput, InvitedByPasskey>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override Error? Validate(FinishFirstPasskeyInput input)
    {
        var v = new Validator();
        v.Text("code", input.Code, 64);
        v.Text("user", input.User, 100);
        if (v.Error is { } bad) return bad;
        return string.IsNullOrEmpty(input.Credential) || input.Credential.Length > 8192 ? Error.Invalid("passkey.failed", "The passkey could not be set up.") : null;
    }

    protected override async ValueTask<Result<InvitedByPasskey>> Run(Call<FinishFirstPasskeyInput> c) =>
        await passkeys.FinishFirstRegistrationAsync(c.In.Code, c.In.User, new PasskeyAnswer(c.In.Credential), c.In.Language, c.In.Zone, c.Client.Address, c.Client.UserAgent, c.Ct);
}
