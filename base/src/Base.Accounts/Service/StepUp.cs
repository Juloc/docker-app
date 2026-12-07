using Base.Core;
using Base.Service;

namespace Base.Accounts;

/// <summary>How the person confirms it is them, and whether a proof of the last five minutes stands (AUTH-15): the way (<c>password</c>, <c>totp</c> or <c>hub</c>) and the end of the proof.</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ReadStepUp(AccountService accounts, PasskeyService passkeys) : Service<None, StepUpState>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session);

    protected override async ValueTask<Result<StepUpState>> Run(Call<None> c)
    {
        if (await accounts.StepUpStateAsync(CallerIdentity.Of(c), c.Ct) is not { } state) return Error.Unauthorized();
        // a passkey is a way to confirm only for a person who confirms with the password here (a local account), never for one who confirms at the hub
        return state.Way == StepUpWays.Password && !state.Fresh ? state with { Passkeys = await passkeys.CanConfirmAsync(c.UserId, c.Ct) } : state;
    }
}

/// <summary>What the confirm page sends: the proof (the current password, or a code) and what it is for (a short key of the app, written to the history).</summary>
public sealed record ConfirmInput(string Proof, string Purpose);

/// <summary>
/// "Confirm it is you" (AUTH-15): the current password (or, for a person of the hub with an authenticator here, a code) proves it; the proof then stands for this session for five minutes. A wrong proof counts per account
/// and per address like a sign-in (AUTH-05); both outcomes are written to the history with the purpose, never the proof. The hub's own way (a fresh sign-in there) is not here: it is the hub step of 1.0. Execute: the password is hashed here
/// (AUTH-01) and the logic owns its statements; the service is exempt from the trip budgets.
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ConfirmIdentity(AccountService accounts) : Service<ConfirmInput, None>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session) { Danger = Danger.Dangerous };

    protected override Error? Validate(ConfirmInput input)
    {
        var v = new Validator();
        if (string.IsNullOrEmpty(input.Proof)) v.Fail("proof", Validator.Required);
        else if (input.Proof.Length > PasswordPolicy.MaxLength) v.Fail("proof", Validator.TooLong);
        return v.Error;
    }

    protected override async ValueTask<Result<None>> Run(Call<ConfirmInput> c)
    {
        var done = await accounts.ConfirmAsync(CallerIdentity.Of(c), c.In.Proof, c.Client.Address, c.In.Purpose, c.Ct);
        if (done.Ok) return new None();
        // the logic names the field "current" (a password) or "code" (an authenticator code); the page has one field for the proof
        var e = done.Error!;
        return e.Fields is { Count: > 0 } ? new Error(e.Kind, e.Code, e.Message, new Dictionary<string, string> { ["proof"] = e.Fields.Values.First() }, e.RetryAfter) : e;
    }
}
