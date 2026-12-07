using Base.Core;
using Base.Data;
using Base.Service;

namespace Base.Accounts;

// The services of passkeys (AUTH-17). The ceremony (begin and finish of a registration, a sign-in and a confirmation) is run by the raw doors of the host, which call these; the list, the page of one passkey, the rename and the
// removal are the pages' own. All of them are Execute services over PasskeyService (the library check and the lock take their own time and connections, so the framework opens no transaction), or reads on the request's connection.

/// <summary>The options of a sign-in with a passkey, for the person who has no session yet. Public: nobody needs to be signed in, the door checks the own origin and the address is throttled.</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class BeginPasskeyLogin(PasskeyService passkeys) : Service<None, PasskeyOptions>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override async ValueTask<Result<PasskeyOptions>> Run(Call<None> c) => await passkeys.BeginLoginAsync(c.Client.Address, c.Ct);
}

/// <summary>Checks the answer of the browser and signs the person in: the session has the strength <c>passkey</c> and a proof for the window of AUTH-15. Every failure is the same error.</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class FinishPasskeyLogin(PasskeyService passkeys) : Service<PasskeyAnswer, SignedIn>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override async ValueTask<Result<SignedIn>> Run(Call<PasskeyAnswer> c) => await passkeys.FinishLoginAsync(c.In, c.Client.Address, c.Client.UserAgent, c.Ct);
}

/// <summary>
/// The options for a new passkey. Adding one needs a fresh proof (AUTH-15, purpose <c>passkey.add</c>): a stolen cookie alone must not leave a way in that survives a new password. The answer is bound to the session that asked
/// (<see cref="FinishPasskeyRegistration"/>), so it needs no proof of its own.
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class BeginPasskeyRegistration(PasskeyService passkeys) : Service<None, PasskeyOptions>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session) { StepUp = "passkey.add" };

    protected override async ValueTask<Result<PasskeyOptions>> Run(Call<None> c) => await passkeys.BeginRegistrationAsync(CallerIdentity.Of(c), c.Client.Address, c.Ct);
}

/// <summary>Checks the answer and stores the new passkey under the name the person gave. The challenge is the one of this session, made after the proof, and works once.</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class FinishPasskeyRegistration(PasskeyService passkeys) : Service<PasskeyAnswer, PasskeyAdded>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session);

    protected override async ValueTask<Result<PasskeyAdded>> Run(Call<PasskeyAnswer> c) => await passkeys.FinishRegistrationAsync(CallerIdentity.Of(c), c.In, c.Client.Address, c.Ct);
}

/// <summary>The options for confirming a step with a passkey instead of the password (AUTH-15). It asks for no proof: it is the proof.</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class BeginPasskeyConfirm(PasskeyService passkeys) : Service<None, PasskeyOptions>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session);

    protected override async ValueTask<Result<PasskeyOptions>> Run(Call<None> c) => await passkeys.BeginConfirmAsync(CallerIdentity.Of(c), c.Client.Address, c.Ct);
}

/// <summary>Checks the answer; a good one stands for this session for the window of AUTH-15, like the password or a code. A wrong one frees nothing and is written to the history.</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class FinishPasskeyConfirm(PasskeyService passkeys) : Service<PasskeyAnswer, PasskeyConfirmed>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session);

    protected override async ValueTask<Result<PasskeyConfirmed>> Run(Call<PasskeyAnswer> c) => await passkeys.FinishConfirmAsync(CallerIdentity.Of(c), c.In, c.Client.Address, c.Ct);
}

/// <summary>One passkey of the person for the page that renames or removes it. Only the person's own: another person's id is "not found", the same answer as an id that does not exist (DATA-03).</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ReadPasskey : Service<Guid, PasskeyRow>
{
    public override ServiceInfo Info => new(Op.Read, Permissions.Session);

    protected override async ValueTask<Result<PasskeyRow>> Run(Call<Guid> c) =>
        await c.Sql.QueryAsync(PasskeyStore.OneSql, PasskeyStore.ReadRow, c.Ct, c.UserId, c.In) is [var row] ? row : Error.NotFound();
}

/// <summary>Renames a passkey of the person. The name is cleaned like every name (blanks folded, 1 to 60 characters); a wrong one stands at the field.</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class RenamePasskey(PasskeyService passkeys) : Service<PasskeyRename, None>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session);

    protected override Error? Validate(PasskeyRename input)
    {
        var v = new Validator();
        if (PasskeyRules.CleanName(input.Name) is null) v.Fail("name", string.IsNullOrWhiteSpace(input.Name) ? Validator.Required : Validator.TooLong);
        return v.Error;
    }

    protected override async ValueTask<Result<None>> Run(Call<PasskeyRename> c) =>
        await passkeys.RenameAsync(CallerIdentity.Of(c), c.In.Id, c.In.Name, c.Ct) is { Ok: false } failed ? failed.Error! : new None();
}

/// <summary>Removes a passkey of the person, after a fresh proof (AUTH-15, purpose <c>passkey.remove</c>); the other sessions that began with a passkey end (AUTH-17).</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class RemovePasskey(PasskeyService passkeys) : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session) { StepUp = "passkey.remove", Danger = Danger.Critical };

    protected override async ValueTask<Result<None>> Run(Call<Guid> c) =>
        await passkeys.RemoveAsync(CallerIdentity.Of(c), c.In, c.Client.Address, c.Ct) is { Ok: false } failed ? failed.Error! : new None();
}
