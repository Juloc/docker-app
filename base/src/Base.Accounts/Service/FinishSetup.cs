using Base.Core;
using Base.Service;

namespace Base.Accounts;

/// <summary>What the second form of the setup sends: the code and the name of step 1 again, and the first code of the authenticator; the language and the time zone the welcome step chose (decision 802, optional).</summary>
public sealed record FinishSetupInput(string Code, string User, string Totp, string? Language = null, string? Zone = null)
{
    internal static (FinishSetupInput Clean, Validator Check) Check(FinishSetupInput input)
    {
        var v = new Validator();
        return (new FinishSetupInput(v.Text("code", input.Code, 64), v.Text("user", input.User, 100), v.Text("totp", input.Totp, 40), input.Language, input.Zone), v);
    }
}

/// <summary>
/// Step 2 of the first setup: the first code of the authenticator confirms the account, the setup is over, and the person is signed in (the session token comes back to the page,
/// which puts it into the cookie). Execute, not Write: the logic owns its statements and the check of the code and the limiter (AUTH-05); it hashes nothing but belongs with step 1.
/// </summary>
public sealed class FinishSetup(AccountService accounts, FirstAccountService first) : Service<FinishSetupInput, SignedIn>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override Error? Validate(FinishSetupInput input) => FinishSetupInput.Check(input).Check.Error;

    protected override async ValueTask<Result<SignedIn>> Run(Call<FinishSetupInput> c)
    {
        var (i, _) = FinishSetupInput.Check(c.In);
        var done = await accounts.FinishSetupAsync(i.Code, i.User, i.Totp, c.Client.Address, c.Client.UserAgent, c.Ct);
        if (done.Ok) await first.DefaultsForAsync(done.Value.User, i.Language, i.Zone, c.Ct);
        return done;
    }
}
