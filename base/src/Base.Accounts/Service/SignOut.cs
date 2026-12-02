using Base.Core;
using Base.Service;

namespace Base.Accounts;

/// <summary>
/// Ends the session of the caller on the server (AUTH-04): the row is deleted, so the cookie is worth nothing even if somebody kept it. Any signed-in person may do it, whatever
/// the role (<see cref="Permissions.Session"/>). Execute: the logic owns its statements, and the page clears the cookie.
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class SignOut(AccountService accounts) : Service<None, None>
{
    public override ServiceInfo Info => new(Op.Execute, Permissions.Session);

    protected override async ValueTask<Result<None>> Run(Call<None> c)
    {
        await accounts.LogoutSessionAsync(c.UserId, c.Caller.Name, c.Caller.SessionId, c.Client.Address, c.Ct);
        return new None();
    }
}

/// <summary>The shape checks the door's inputs share.</summary>
internal static class DoorInput
{
    /// <summary>A password is taken as typed (no trimming: a space may be part of it); it must be there and not longer than the policy allows.</summary>
    public static string Password(Validator v, string field, string? value)
    {
        if (string.IsNullOrEmpty(value)) { v.Fail(field, Validator.Required); return ""; }
        if (value.Length > PasswordPolicy.MaxLength) { v.Fail(field, Validator.TooLong); return ""; }
        return value;
    }
}
