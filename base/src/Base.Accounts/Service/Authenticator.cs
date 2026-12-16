using Base.Core;
using Base.Service;

namespace Base.Accounts;

/// <summary>The current password, asked before a new authenticator key is made.</summary>
public sealed record BeginAuthenticatorInput(string Current);

/// <summary>
/// Step 1 of a new authenticator (AUTH-07): with the current password the logic makes a new key and keeps it for ten minutes in memory; it counts only after <see cref="FinishAuthenticator"/>. The key and its address come back to be shown
/// once as text and as a QR code. Execute, not Write: the current password is checked here (a hash of about 200 ms and 64 MiB, AUTH-01), and the pending key lives in the logic, not in a table.
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class BeginAuthenticator(AccountService accounts) : Service<BeginAuthenticatorInput, TotpStart>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session) { Danger = Danger.Dangerous };

    protected override Error? Validate(BeginAuthenticatorInput input)
    {
        var v = new Validator();
        DoorInput.Password(v, "current", input.Current);
        return v.Error;
    }

    protected override async ValueTask<Result<TotpStart>> Run(Call<BeginAuthenticatorInput> c) =>
        await accounts.BeginTotpChangeAsync(CallerIdentity.Of(c), c.In.Current, c.Client.Address, c.Ct);
}

/// <summary>The first code of the new authenticator.</summary>
public sealed record FinishAuthenticatorInput(string Code);

/// <summary>
/// Step 2 of a new authenticator: the first code of the new key. Then the new key and NEW recovery codes apply, the old codes are dead, and every other device is signed out (AUTH-10). The codes come back to be shown once and are never
/// kept anywhere by the page. A wrong code counts like a failed sign-in (AUTH-05). Execute: the logic owns the pending key and its statements.
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class FinishAuthenticator(AccountService accounts) : Service<FinishAuthenticatorInput, string[]>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session) { Danger = Danger.Dangerous };

    protected override Error? Validate(FinishAuthenticatorInput input)
    {
        var v = new Validator();
        v.Text("code", input.Code, 40);
        return v.Error;
    }

    protected override async ValueTask<Result<string[]>> Run(Call<FinishAuthenticatorInput> c) =>
        await accounts.FinishTotpChangeAsync(CallerIdentity.Of(c), c.In.Code, c.Client.Address, c.Ct);
}

/// <summary>
/// Takes the authenticator away, with the current password (<c>BaseAppOptions.SecondFactor</c>, decision 769, AUTH-06, AUTH-10): only an app that signs in with a password alone allows it, any other answers "totp.required" and the last factor stays. The recovery codes go,
/// the other devices are signed out and the remembered devices forgotten. Execute: the current password is checked here (AUTH-01).
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class RemoveAuthenticator(AccountService accounts) : Service<BeginAuthenticatorInput, None>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session) { Danger = Danger.Dangerous };

    protected override Error? Validate(BeginAuthenticatorInput input)
    {
        var v = new Validator();
        DoorInput.Password(v, "current", input.Current);
        return v.Error;
    }

    protected override async ValueTask<Result<None>> Run(Call<BeginAuthenticatorInput> c)
    {
        var done = await accounts.RemoveTotpAsync(CallerIdentity.Of(c), c.In.Current, c.Client.Address, c.Ct);
        return done.Ok ? new None() : done.Error!;
    }
}
