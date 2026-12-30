using Base.Data;
using Base.Core;
using Base.Service;

namespace Base.Accounts;

/// <summary>What the password form sends: the current password, the new one, and whether every key is to end with it (the box "Also end all keys").</summary>
public sealed record ChangePasswordInput(string Current, string Next, bool EndKeys = false)
{
    internal static (ChangePasswordInput Clean, Validator Check) Check(ChangePasswordInput input)
    {
        var v = new Validator();
        return (new ChangePasswordInput(DoorInput.Password(v, "current", input.Current), DoorInput.Password(v, "next", input.Next), input.EndKeys), v);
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
        var done = await accounts.ChangePasswordAsync(CallerIdentity.Of(c), i.Current, i.Next, c.Client.Address, c.Ct, i.EndKeys);
        return done.Ok ? new None() : done.Error!;
    }
}

/// <summary>The new password of a person who has none.</summary>
public sealed record AddPasswordInput(string Next);

/// <summary>
/// A person who signed in with a passkey and has no password adds one (AUTH-17, decision 788): allowed only within ten minutes of that sign-in (the caller's confirmed time), otherwise "password.fresh" and the page asks for the passkey again. Execute: the password is hashed here (AUTH-01).
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class AddPassword(AccountService accounts) : Service<AddPasswordInput, None>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session) { Danger = Danger.Dangerous };

    protected override Error? Validate(AddPasswordInput input)
    {
        var v = new Validator();
        DoorInput.Password(v, "next", input.Next);
        return v.Error;
    }

    protected override async ValueTask<Result<None>> Run(Call<AddPasswordInput> c)
    {
        var done = await accounts.AddPasswordAsync(CallerIdentity.Of(c), c.Caller.ConfirmedAt, c.In.Next, c.Client.Address, c.Ct);
        return done.Ok ? new None() : done.Error!;
    }
}

/// <summary>
/// What the pages that end other devices need to know of the own account: has it a password, is it joined to the hub (which a password change leaves as it is), and has it a live key of the tool door (which stays unless the person says otherwise).
/// </summary>
public sealed record PasswordFacts(bool HasPassword, bool HubConnected, bool HasToolKeys = false);

/// <summary>Whether the person has a password (the page shows the change form or the form that adds one) and whether the hub is connected. Only the person's own row, by the statement (DATA-03).</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ReadHasPassword : Service<None, PasswordFacts>
{
    public override ServiceInfo Info => new(Op.Read, Permissions.Session);

    protected override async ValueTask<Result<PasswordFacts>> Run(Call<None> c) =>
        await c.Sql.QueryAsync("select password_hash <> '', hub_linked, exists (select 1 from access_tokens t where t.user_id = users.id and t.scope = 'tools' and t.revoked_at is null and t.expires_at > now()) from users where id = $1",
            static r => new PasswordFacts(r.GetBoolean(0), r.GetBoolean(1), r.GetBoolean(2)), c.Ct, c.UserId) is [var facts] ? facts : new PasswordFacts(false, false);
}
