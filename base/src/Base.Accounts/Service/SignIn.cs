using Base.Core;
using Base.Service;

namespace Base.Accounts;

/// <summary>What the sign-in form sends: the name, the password and the second factor (a code of the app, or a recovery code).</summary>
public sealed record SignInInput(string User, string Password, string Code)
{
    internal static (SignInInput Clean, Validator Check) Check(SignInInput input)
    {
        var v = new Validator();
        var user = v.Text("user", input.User, 100);
        var password = DoorInput.Password(v, "password", input.Password);
        var code = v.Text("code", input.Code, 40);
        return (new SignInInput(user, password, code), v);
    }
}

/// <summary>
/// Signs a person in with name, password and code (AUTH-01, AUTH-05, AUTH-08): the answer of the logic never says which part was wrong. Execute, not Write: the password is
/// hashed here (about 200 ms and 64 MiB; the hasher gives the memory back afterwards, see LESSONS), which must not sit inside an open transaction or hold the request's
/// connection. So this service is exempt from the trip budgets (PERF-01). The session token comes back to the page, which puts it into the cookie; it is never logged.
/// </summary>
public sealed class SignIn(AccountService accounts) : Service<SignInInput, SignedIn>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override Error? Validate(SignInInput input) => SignInInput.Check(input).Check.Error;

    protected override async ValueTask<Result<SignedIn>> Run(Call<SignInInput> c)
    {
        var (i, _) = SignInInput.Check(c.In);
        return await accounts.LoginAsync(i.User, i.Password, i.Code, c.Client.Address, c.Client.UserAgent, c.Ct);
    }
}
