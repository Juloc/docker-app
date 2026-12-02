using Base.Core;
using Base.Service;

namespace Base.Accounts;

/// <summary>What the password form sends: the current password and the new one.</summary>
public sealed record ChangePasswordInput(string Current, string Next)
{
    internal static (ChangePasswordInput Clean, Validator Check) Check(ChangePasswordInput input)
    {
        var v = new Validator();
        return (new ChangePasswordInput(DoorInput.Password(v, "current", input.Current), DoorInput.Password(v, "next", input.Next)), v);
    }
}

/// <summary>
/// Sets a new password (AUTH-10): the current one is asked every time, a session alone is not enough; every other device is signed out and this one stays; the change is in the history without the password. Wrong
/// attempts count per account and per address like a sign-in (AUTH-05). Any signed-in person, whatever the role (<see cref="Permissions.Session"/>). Execute, not Write: two passwords are hashed here (about 200 ms and
/// 64 MiB each, AUTH-01), which must not sit inside an open transaction or hold the request's connection; the logic owns its statements. So this service is exempt from the trip budgets (PERF-01).
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ChangePassword(AccountService accounts) : Service<ChangePasswordInput, None>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session) { Danger = Danger.Dangerous };

    protected override Error? Validate(ChangePasswordInput input) => ChangePasswordInput.Check(input).Check.Error;

    protected override async ValueTask<Result<None>> Run(Call<ChangePasswordInput> c)
    {
        var (i, _) = ChangePasswordInput.Check(c.In);
        var done = await accounts.ChangePasswordAsync(CallerIdentity.Of(c), i.Current, i.Next, c.Client.Address, c.Ct);
        return done.Ok ? new None() : done.Error!;
    }
}
