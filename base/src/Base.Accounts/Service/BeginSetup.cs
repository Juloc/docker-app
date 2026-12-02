using Base.Core;
using Base.Service;

namespace Base.Accounts;

/// <summary>What the first form of the setup sends: the code of the server log, the name and the password of the first account.</summary>
public sealed record BeginSetupInput(string Code, string User, string Password)
{
    /// <summary>Checks the shape only (what is there and how long). Whether the code is right, the name is allowed and the password strong enough is the logic's to say, and says nothing a guess could use.</summary>
    internal static (BeginSetupInput Clean, Validator Check) Check(BeginSetupInput input)
    {
        var v = new Validator();
        var code = v.Text("code", input.Code, 64);
        var user = v.Text("user", input.User, 100);
        var password = DoorInput.Password(v, "password", input.Password);
        return (new BeginSetupInput(code, user, password), v);
    }
}

/// <summary>
/// Step 1 of the first setup: the account is made, not yet confirmed, and the secret of the authenticator and the recovery codes come back to be shown once (AUTH-07, AUTH-09).
/// Execute, not Write: the password is hashed here (about 200 ms and 64 MiB, AUTH-01), which must not sit inside an open transaction or hold a connection of the request; the
/// logic owns its statements. So this service is exempt from the trip budgets.
/// </summary>
public sealed class BeginSetup(AccountService accounts) : Service<BeginSetupInput, SetupStart>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override Error? Validate(BeginSetupInput input) => BeginSetupInput.Check(input).Check.Error;

    protected override async ValueTask<Result<SetupStart>> Run(Call<BeginSetupInput> c)
    {
        var (i, _) = BeginSetupInput.Check(c.In);
        return await accounts.BeginSetupAsync(i.Code, i.User, i.Password, c.Client.Address, c.Ct);
    }
}
