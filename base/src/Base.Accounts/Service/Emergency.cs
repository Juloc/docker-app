using Base.Core;
using Base.Service;

namespace Base.Accounts;

/// <summary>
/// Is the emergency access open now (decision 384, AUTH-16): true from the start that a file in the data folder asked for it until its 30 minutes are over or an administrator was made. Public: the page asks before there is a session.
/// Execute: the answer is in memory, so it holds no connection and costs no trip.
/// </summary>
public sealed class ReadEmergencyOpen(AccountService accounts) : Service<None, bool>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override ValueTask<Result<bool>> Run(Call<None> c) => ValueTask.FromResult<Result<bool>>(accounts.EmergencyOpen);
}

/// <summary>
/// Step 1 of the emergency access: like <see cref="BeginSetup"/> (the code of the log, a name, a password; the account is made, not yet confirmed, and the key and the recovery codes come back to be shown once), but the code is the emergency code,
/// the window must be open, and the name must be one nobody has. Execute for the same reason as the setup: the password is hashed here (AUTH-01).
/// </summary>
public sealed class BeginEmergency(AccountService accounts) : Service<BeginSetupInput, SetupStart>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override Error? Validate(BeginSetupInput input) => BeginSetupInput.Check(input).Check.Error;

    protected override async ValueTask<Result<SetupStart>> Run(Call<BeginSetupInput> c)
    {
        var (i, _) = BeginSetupInput.Check(c.In);
        return await accounts.BeginEmergencyAsync(i.Code, i.User, i.Password, c.Client.Address, c.Ct);
    }
}

/// <summary>Step 2 of the emergency access: the first code of the authenticator confirms the new administrator, the code is dead, the window is closed and the person is signed in.</summary>
public sealed class FinishEmergency(AccountService accounts) : Service<FinishSetupInput, SignedIn>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override Error? Validate(FinishSetupInput input) => FinishSetupInput.Check(input).Check.Error;

    protected override async ValueTask<Result<SignedIn>> Run(Call<FinishSetupInput> c)
    {
        var (i, _) = FinishSetupInput.Check(c.In);
        return await accounts.FinishEmergencyAsync(i.Code, i.User, i.Totp, c.Client.Address, c.Client.UserAgent, c.Ct);
    }
}
