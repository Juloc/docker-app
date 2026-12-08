using Base.Core;
using Base.Service;

namespace Base.Accounts;

/// <summary>
/// What the first step of the sign-in sends: the name and the password (decision 417), and, from the cookie and not from the form, the token of a device the person asked to be remembered (AUTH-18). The token only names a device; it is looked up by its hash
/// for THIS person and only after the password was right.
/// </summary>
public sealed record SignInInput(string User, string Password, string? Device = null)
{
    internal static (SignInInput Clean, Validator Check) Check(SignInInput input)
    {
        var v = new Validator();
        var user = v.Text("user", input.User, 100);
        var password = DoorInput.Password(v, "password", input.Password);
        return (new SignInInput(user, password, input.Device), v);
    }
}

/// <summary>What the second step sends: the token of the pending step (from its cookie), the code (of the app, or a recovery code) and whether the person ticked "Remember this device for 30 days" (AUTH-18).</summary>
public sealed record SignInCodeInput(string Step, string Code, bool Remember = false)
{
    internal static (SignInCodeInput Clean, Validator Check) Check(SignInCodeInput input)
    {
        var v = new Validator();
        var code = v.Text("code", input.Code, 40);
        return (new SignInCodeInput(input.Step, code, input.Remember), v);
    }
}

/// <summary>
/// The first step of the sign-in: name and password (AUTH-01, AUTH-05, AUTH-08). The answer never says which part was wrong. With a right password the answer is a pending second step, not a session (AUTH-06, decision 417), unless the person's remembered device comes with it: then the session is made at once (AUTH-18, decision 419). Execute, not Write: the password is
/// hashed here (about 200 ms and 64 MiB; the hasher gives the memory back afterwards, see LESSONS), which must not sit inside an open transaction or hold the request's
/// connection. So this service is exempt from the trip budgets (PERF-01). The token of the step comes back to the page, which puts it into its cookie; it is never logged.
/// </summary>
public sealed class SignIn(AccountService accounts) : Service<SignInInput, SignInBegun>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override Error? Validate(SignInInput input) => SignInInput.Check(input).Check.Error;

    protected override async ValueTask<Result<SignInBegun>> Run(Call<SignInInput> c)
    {
        var (i, _) = SignInInput.Check(c.In);
        return await accounts.BeginLoginAsync(i.User, i.Password, c.Client.Address, c.Ct, i.Device, c.Client.UserAgent);
    }
}

/// <summary>
/// The second step of the sign-in: the code for the pending step (AUTH-06, AUTH-07, AUTH-08). A right code makes the session; a wrong one counts against the address, the person and the step; a step that is gone says <see cref="AccountService.StepGone"/>.
/// The password is not in this call and nowhere on the way here.
/// </summary>
public sealed class SignInCode(AccountService accounts) : Service<SignInCodeInput, SignedIn>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override Error? Validate(SignInCodeInput input) => SignInCodeInput.Check(input).Check.Error;

    protected override async ValueTask<Result<SignedIn>> Run(Call<SignInCodeInput> c)
    {
        var (i, _) = SignInCodeInput.Check(c.In);
        return await accounts.FinishLoginAsync(i.Step, i.Code, c.Client.Address, c.Client.UserAgent, c.Ct, i.Remember);
    }
}

/// <summary>Is the pending step of this cookie open for this address (nothing is counted): true while it can still be used. Public: the page of the second step asks it before it shows the field.</summary>
public sealed class ReadSignInStep(AccountService accounts) : Service<string, bool>
{
    public override ServiceInfo Info => ServiceInfo.Public(Op.Execute);

    protected override async ValueTask<Result<bool>> Run(Call<string> c) => await accounts.SignInStepOpenAsync(c.In, c.Client.Address, c.Ct);
}
